using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Cue.App.Input;
using Cue.App.Pc;
using Cue.App.Screen;
using Cue.Core;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;

namespace Cue.WindowsCheck;

/// <summary>
/// Reading, clicking, typing and pictures on a real Windows desktop. Each check opens what it needs and closes it again.
/// What an app received is read back by other means than Cue's own (a second UI Automation client, the window title, the
/// clipboard), so a wrong answer cannot confirm itself. Notes hold times, since speed is part of the job.
/// </summary>
public static partial class ScreenInputChecks
{
    private static readonly Lazy<Eyes> EyesOnce = new(() => new Eyes());
    internal static Eyes Eyes => EyesOnce.Value;
    private static readonly Lazy<Hands> HandsOnce = new(() => new Hands(Eyes));
    internal static Hands Hands => HandsOnce.Value;

    // ---- rules, no window needed -----------------------------------------------------------------------------------

    /// <summary>The rules that choose, order and name controls, and the key names. Runs on any system.</summary>
    public static Task<(bool Ok, string Note)> Rules(string outDir)
    {
        var wrong = new List<string>();
        void Is(string what, bool ok) { if (!ok) wrong.Add(what); }
        var frame = new Box(0, 0, 1000, 800);
        var order = 0;
        Node N(int type, string name, double x, double y, double w = 80, double h = 24, bool invokes = false, string aria = "", bool web = false, bool dialog = false, bool popup = false, string value = "",
            bool toggles = false, int toggle = 0, bool selects = false, bool selected = false, bool password = false, bool focused = false, string inside = "", string id = "", bool texts = false, bool focusable = false, bool expands = false) =>
            new()
            {
                Type = type, Name = name, Box = new Box(x, y, w, h), Order = order++, Invokes = invokes, Aria = aria, Framework = web ? "Chrome" : "Win32", Dialog = dialog, Popup = popup,
                Value = value, Values = value.Length > 0 || type == Kind.Edit, Toggles = toggles, Toggle = toggle, Selects = selects, Selected = selected, Password = password,
                Focused = focused, Inside = inside, Id = id, Texts = texts, Focusable = focusable, Expands = expands, HasKids = type == Kind.Document,
            };
        Choose.Picked Pick(int most, params Node[] nodes) => Choose.Pick(nodes, frame, 1, most);
        string Show(Choose.Picked p) => string.Join(" | ", p.Controls.Select(c => $"{c.N} {c.Role} {c.Label}"));

        // Reading order, menus first, repeats gone.
        var a = Pick(220, N(Kind.Button, "Right", 500, 101), N(Kind.Button, "Left", 10, 100), N(Kind.Edit, "Name", 10, 50), N(Kind.MenuItem, "Copy", 300, 300, popup: true),
            N(Kind.Text, "Left", 14, 104, 40, 16, invokes: true), N(Kind.Button, "Gone", 10, 900), N(Kind.Button, "Left", 10, 100));
        Is("order: " + Show(a), Show(a) == "1 menuitem Copy | 2 field Name | 3 button Left | 4 button Right");
        Is("numbers", a.Controls.Select(c => c.N).SequenceEqual(Enumerable.Range(1, 4)) && a.Nodes.Count == 4 && a.Nodes[0].Name == "Copy");

        // A thousand rows never push out the toolbar.
        order = 0;
        var many = Enumerable.Range(0, 1000).Select(i => N(Kind.ListItem, "Row " + i, 10, 100 + i * 0.6, 600, 20)).Concat(Enumerable.Range(0, 40).Select(i => N(Kind.Button, "Tool " + i, i * 24, 10, 22, 22))).ToArray();
        var b = Pick(100, many);
        Is("crowd", b.Cut && b.Controls.Count == 100 && b.Controls.Count(c => c.Role == "button") == 40 && b.Controls.Any(c => c.Label == "Row 0"));
        // The rows that were left out are the last ones, and from where on is known.
        Is("cut from", b.Rest is { From: var y } && b.Controls.Where(c => c.Role == "listitem").All(c => c.Box.Y < y) && b.Controls.Count(c => c.Role == "listitem") == 60 && a.Rest is null);

        // A screen that holds more than one list: page by page all of it, with one row twice, and the toolbar on every list.
        foreach (var (tall, columns, high) in new[] { (38, 12, 20.0), (58, 7, 13), (10, 60, 60), (300, 1, 2.5) })
        {
            order = 0;
            var pane = new Box(0, 40, 1000, 760);
            Node[] crowd = [N(Kind.Button, "Compose", 5, 5), .. Enumerable.Range(0, tall).SelectMany(r => Enumerable.Range(0, columns).Select(k => N(k % 3 == 2 ? Kind.Link : k % 3 == 1 ? Kind.CheckBox : Kind.Button, $"Cell {r}-{k}", k * 990.0 / columns, 42 + r * high + k % 3, 900.0 / columns, 12)))];
            var there = new HashSet<string>();
            double? after = null;
            var (lists, seam, toolbar) = (0, true, true);
            for (; lists < 12; )
            {
                var one = Choose.Pick(crowd, frame, 1, part: pane, after: after);
                var labels = one.Controls.Select(c => c.Label).ToList();
                seam &= lists == 0 || labels.Any(there.Contains) && labels.Any(l => l != "Compose" && there.Contains(l));
                toolbar &= labels.Contains("Compose");
                there.UnionWith(labels);
                lists++;
                if (one.Rest is null) break;
                if (one.Rest.Next <= (after ?? 0)) { lists = 99; break; }
                after = one.Rest.Next;
                // The next list begins with a control of this one, and another page has none like it.
                var begins = Extent.First(one.Nodes, pane, one.Rest.Next);
                seam &= begins is not null && Extent.StillThere(crowd, begins) && !Extent.StillThere(crowd.Select(n => N(n.Type, n.Name + " new", n.Box.X, n.Box.Y, n.Box.W, n.Box.H)), begins);
            }
            Is($"crowded {tall} by {columns}: {there.Count - 1} of {tall * columns} on {lists} lists, seam {seam}, toolbar {toolbar}", there.Count == tall * columns + 1 && lists <= 2 + tall * columns / 100 && seam && toolbar);
        }

        // A dialog drawn in the page: first in the list, and what it covers is gone.
        order = 0;
        var c = Pick(220, N(Kind.Button, "Under", 420, 400, web: true), N(Kind.Button, "Beside", 10, 700, web: true), N(Kind.Pane, "Cookies", 300, 300, 400, 200, web: true, dialog: true), N(Kind.Button, "Accept", 400, 450, web: true));
        Is("dialog: " + Show(c), Show(c) == "1 button Accept | 2 button Beside");

        // States, values, passwords.
        order = 0;
        var d = Pick(220, N(Kind.CheckBox, "News", 10, 10, toggles: true, toggle: 1), N(Kind.Button, "Wifi", 10, 50, aria: "switch", web: true, toggles: true), N(Kind.Edit, "PIN", 10, 90, value: "1234", password: true),
            N(Kind.Edit, "City", 10, 130, value: "Old\r\n town"), N(Kind.TabItem, "One", 10, 170, selects: true, selected: true), N(Kind.TabItem, "Two", 200, 170, selects: true), N(Kind.Edit, "Find", 10, 210, aria: "searchbox", web: true));
        Is("states: " + Show(d), d.Controls is [{ Role: "checkbox", On: true }, { Role: "switch", On: false }, { Role: "password", Value: null }, { Role: "field", Value: "Old town" }, { On: true }, { On: null }, { Role: "search" }]);

        // Names.
        order = 0;
        var e = Pick(220, N(Kind.Button, "\uE711", 10, 10, inside: "Close tab"), N(Kind.Button, "", 10, 50, id: "PlayPauseButton"), N(Kind.ListItem, "Shop.Models.Order", 10, 90, inside: "Order 7"));
        Is("labels: " + Show(e), Show(e) == "1 button Close tab | 2 button play pause button | 3 listitem Order 7");
        order = 0;
        // Chrome and Edge write into the name of a tab how much memory it takes. The next read would not find it again.
        var tabs = Pick(220, N(Kind.TabItem, "Inbox - Memory usage - 212 MB", 10, 10, selects: true, web: true), N(Kind.TabItem, "Dune - Part Two - Trailer", 200, 10, selects: true, web: true), N(Kind.TabItem, "Karte – Speicherauslastung – 22,5 MB", 400, 10, selects: true, web: true));
        Is("tabs: " + Show(tabs), Show(tabs) == "1 tab Inbox | 2 tab Dune - Part Two - Trailer | 3 tab Karte");
        order = 0;
        // "Show password" turns the field into an ordinary one. The number field of a page is a field, the one of another program holds one.
        var shown = Pick(220, N(Kind.Edit, "Password", 10, 10, value: "hunter2", web: true), N(Kind.Edit, "Card number", 10, 50, value: "4111", web: true), N(Kind.Edit, "PIN", 10, 90, value: "1234", web: true), N(Kind.Edit, "Shipping address", 10, 130, value: "Main St 1", web: true),
            N(Kind.Spinner, "Quantity", 10, 170, value: "2", web: true), N(Kind.Spinner, "Copies", 10, 210, value: "2"));
        Is("private values: " + string.Join(" | ", shown.Controls.Select(x => $"{x.Label}={x.Value}")), string.Join("|", shown.Controls.Select(x => $"{x.Label}={x.Value}")) == "Password=|Card number=|PIN=|Shipping address=Main St 1|Quantity=2");
        order = 0;
        var sheet = Pick(220, N(Kind.DataItem, "B4", 10, 10, value: "Total 1,200"), N(Kind.DataItem, "Ann, hello", 10, 50, value: "x", web: true, aria: "row"));
        Is("cells: " + Show(sheet), sheet.Controls is [{ Role: "row", Label: "B4", Value: "Total 1,200" }, { Role: "row", Value: null }]);
        order = 0;
        var blank = Pick(220, N(Kind.Edit, "Full name", 10, 10, web: true), N(Kind.Edit, "Search", 10, 50, aria: "searchbox", web: true), N(Kind.Edit, "Password", 10, 90, web: true), N(Kind.Edit, "Letter", 10, 130, h: 200, web: true));
        Is("empty fields: " + string.Join(" | ", blank.Controls.Select(x => $"{x.Role}={x.Value ?? "null"}")), string.Join(" | ", blank.Controls.Select(x => $"{x.Role}={x.Value ?? "null"}")) == "field= | search= | field=null | textarea=null");
        // A date field is one field, whatever its own value says; two number fields in a frame are two. A drop-down's name does not change with what it shows.
        order = 0;
        var form = Pick(220, N(Kind.Edit, "Start date", 10, 10, 180, 32, value: "22027-12-24", web: true), N(Kind.Spinner, "Month Start date", 14, 14, 26, value: "03", web: true), N(Kind.Spinner, "Day Start date", 50, 14, 26, value: "09", web: true, focused: true),
            N(Kind.Spinner, "Year Start date", 90, 14, 48, value: "2027", web: true), N(Kind.Button, "Show date picker Start date", 150, 14, 26, web: true), N(Kind.Group, "Start time", 10, 60, 150, 36, value: "14:30", invokes: true, web: true), N(Kind.Spinner, "Hours Start time", 14, 64, 26, value: "0", web: true),
            N(Kind.Spinner, "Minutes Start time", 50, 64, 26, value: "0", web: true), N(Kind.Spinner, "AM/PM Start time", 90, 64, 26, value: "0", web: true), N(Kind.Group, "Room", 10, 110, 300, 40, value: "x", web: true), N(Kind.Spinner, "Width", 14, 114, value: "3", web: true), N(Kind.Spinner, "Height", 120, 114, value: "4", web: true),
            N(Kind.ComboBox, "Department Finance", 10, 160, value: "Finance", web: true, expands: true), N(Kind.ComboBox, "Large", 10, 200, value: "Large", web: true, expands: true));
        var shows = string.Join(" | ", form.Controls.Select(x => $"{x.Role} {x.Label}={x.Value}{(x.Focused ? "!" : "")}"));
        Is("form: " + shows, shows == "field Start date=2027-03-09! | field Start time= | field Width=3 | field Height=4 | popup Department=Finance | popup Large=");
        Is("vaults", AppNames.IsSecretPage("chrome.exe", "Password Manager - Google Chrome", null) && AppNames.IsSecretPage("chrome.exe", "Passwords", "chrome://password-manager/passwords") && AppNames.IsSecretPage("msedge.exe", "x", "edge://settings/autofill/passwords")
            && AppNames.IsSecretPage("msedge.exe", "x", "https://vault.bitwarden.com/#/vault") && AppNames.IsSecretAddress("chrome-extension://nngceckbapebfimnlniiiahkandclblb/popup/index.html")
            // An article about them is no secret, and neither is another program.
            && !AppNames.IsSecretPage("chrome.exe", "The best Password Manager of the year - Google Chrome", "https://www.example.com/best") && !AppNames.IsSecretPage("notepad.exe", "Password Manager", null));
        Is("label match", Choose.Names("Save as…", "Save As") && Choose.Names(null, "x") && !Choose.Names("Save", "Cancel") && Choose.Names("Unread messages from Ann", "Unread messages from Ann and two others"));
        Is("clean", Choose.Clean("  a\r\n\tb\u200B  c ", 50) == "a b c" && Choose.Clean(new string('x', 200), 10).Length <= 10 && Choose.Cut("ab😀", 3) == "ab");
        Is("tidy", Choose.Tidy("a\r\n\r\n\r\n    b\rc", 100) == "a\n\n    b\nc");
        Is("join", Choose.Join([("Total", new Box(0, 0, 50, 20)), ("12", new Box(90, 1, 20, 20)), ("Next", new Box(0, 30, 50, 20)), ("••••", new Box(0, 60, 50, 20))], 100) == "Total  12\nNext"
            && Choose.Join([("A paragraph with a", new Box(0, 0, 400, 60)), ("bold", new Box(120, 20, 40, 20)), ("word.", new Box(164, 20, 40, 20))], 100) == "A paragraph with a bold word.");

        // What goes on beyond the edge.
        order = 0;
        Edges? Edge(double at, double view) => Extent.Of(new Part(frame, at, view));
        Is("edges", Edge(0, 40) is { Below: true, Above: false } && Edge(50, 40) is { Below: true, Above: true } && Edge(100, 40) is { Below: false, Above: true }
            // One percent of a hundred screens is a screen, one of two screens a line.
            && Edge(99, 1) is { Below: true } && Edge(99, 50) is { Below: false } && Edge(0, 99) is { Below: false } && Edge(-1, 100) is null && Edge(0, 0) is null && Edge(double.NaN, 40) is null);
        Node[] Cells(int first, int shown, int filled) => [.. Enumerable.Range(0, shown).SelectMany(r => Enumerable.Range(0, 3).Select(c => N(Kind.DataItem, $"{(char)('A' + c)}{first + r}", 100 + c * 80, 740 - 24 * (shown - r), value: r < filled ? "x" : "")).Select(Cell))];
        // An empty cell says that it has a value too.
        static Node Cell(Node n) => new() { Type = n.Type, Name = n.Name, Box = n.Box, Order = n.Order, Values = true, Value = n.Value };
        Is("sheet", Extent.Sheet(Cells(1, 20, 20), frame, 1) is { Below: true, Above: false, At: 0, Sheet: true } && Extent.Sheet(Cells(1, 20, 19), frame, 1) is { Below: true } && Extent.Sheet(Cells(1, 20, 12), frame, 1) is { Below: false }
            && Extent.Sheet(Cells(8, 20, 3), frame, 1) is { Below: false, Above: true, At: > 0 } && Extent.Sheet(many, frame, 1) is null
            // An app that leaves out the empty cells: the last filled row stands far above the edge.
            && Extent.Sheet([.. Cells(1, 20, 20).Where(n => n.Box.Y < 500)], frame, 1) is { Below: false });
        // Columns. An app says of an empty cell that it is empty, or leaves it out.
        Node[] Grid(int first, int shown, int filled, double right = 960, bool blanks = true, int rows = 15) => [.. Enumerable.Range(0, rows).SelectMany(r => Enumerable.Range(0, shown).Where(c => blanks || first + c <= filled)
            .Select(c => N(Kind.DataItem, $"{Letters(first + c)}{r + 1}", right - (shown - c) * 120, 200 + r * 30, 120, value: first + c <= filled ? "x" : "")).Select(Cell))];
        static string Letters(int n) { var s = ""; for (; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s; return s; }
        Is("columns", Extent.Columns(Grid(1, 6, 7), frame, 1) is { Right: true, Left: false } && Extent.Columns(Grid(1, 7, 7), frame, 1) is { Right: true } && Extent.Columns(Grid(1, 8, 7), frame, 1) is { Right: false, Left: false }
            && Extent.Columns(Grid(3, 6, 7), frame, 1) is { Right: false, Left: true } && Extent.Columns(Grid(3, 4, 7), frame, 1) is { Right: true, Left: true }
            // After Z comes AA.
            && Extent.Columns(Grid(25, 4, 30), frame, 1) is { Right: true, Left: true } && Extent.Columns(Grid(25, 4, 27), frame, 1) is { Right: false }
            // One cell in the last column is enough, and an empty heading is none.
            && Extent.Columns([.. Grid(1, 6, 5), .. Grid(6, 1, 6, rows: 1)], frame, 1) is { Right: true }
            // Without the empty cells: at the edge it goes on, and far from it nobody knows.
            && Extent.Columns(Grid(1, 7, 7, blanks: false), frame, 1) is { Right: true } && Extent.Columns(Grid(1, 7, 7, right: 880, blanks: false), frame, 1) is { Right: null }
            // Frozen or hidden columns leave a gap.
            && Extent.Columns([.. Grid(1, 1, 9, right: 300), .. Grid(5, 4, 9)], frame, 1) is { Right: true, Left: null } && Extent.Columns([], frame, 1) is null && Extent.Columns(Grid(1, 1, 1), frame, 1) is null);
        Node[] table = [.. Enumerable.Range(0, 10).Select(i => N(Kind.DataItem, $"Ann {i}, Sales", 100, 200 + i * 40, 1500, 30, web: true))];
        var grid = new Part(new Box(100, 150, 850, 600), 0, 60);
        Is("table to the side", Extent.TableRows(table, frame).Count == 10 && Extent.TableRows(table[..3], frame).Count == 0 && Extent.TableRows([.. Enumerable.Range(0, 9).Select(i => N(Kind.ListItem, "Film " + i, i * 200, 300, web: true))], frame).Count == 0
            && Extent.Across(grid, table, frame) is { Right: true, Left: false } && Extent.Across(grid with { At = 100 }, table, frame) is { Right: false, Left: true } && Extent.Across(grid with { View = 98 }, table, frame) is { Right: false, Left: false }
            && Extent.Across(grid with { At = -1 }, table, frame) is null && Extent.Across(grid with { Box = new Box(100, 150, 200, 60) }, table, frame) is null);
        order = 0;
        var mails = Enumerable.Range(0, 20).Select(i => N(Kind.ListItem, "Mail " + i, 10, 100 + i * 30, 280, 28)).ToList();
        Node[] mail = [.. mails, N(Kind.Button, "Reply", 600, 110), N(Kind.Button, "Forward", 700, 110), N(Kind.TreeItem, "Inbox", 5, 60)];
        var (rows, open, box) = (new Part(new Box(0, 90, 300, 700), 0, 10), new Part(new Box(300, 90, 700, 700), 0, 50), new Part(new Box(600, 100, 200, 100), 0, 50));
        Is("main part", Extent.Main([open, rows, box], mail, frame) == rows && Extent.Main([box], mail, frame) is null && Extent.Main([box, new Part(frame, 0, 20)], mail, frame)?.Box == frame && Extent.Main([rows, open], [], frame) == open);
        Is("samples", Extent.Samples(mail, null, frame) is [var middle] && middle == mails[10] && Extent.Samples([], null, frame).Count == 0);
        Is("all of the text", Extent.Covers(new(frame, true, false), new(frame, true, false, 0)) && !Extent.Covers(new(frame, true, false), new(frame, true, true, 50)) && !Extent.Covers(new(frame, false, true), new(frame, true, false, 0))
            // The page's own text says nothing about a list inside of it that fills while it scrolls.
            && !Extent.Covers(new(frame, true, true), new(new Box(200, 100, 700, 600), true, false, 0)) && !Extent.Covers(null, new(frame, true, false, 0)));

        // The walk once took four hundred of the 420 buttons on a screen, which ended within a row of twelve.
        order = 0;
        Node[] last = [N(Kind.Button, "Compose", 5, 5), .. Enumerable.Range(0, 420).Select(i => N(Kind.Button, "Box " + (781 + i), 10 + i % 12 * 80, 60 + i / 12 * 20, 70, 18))];
        bool Whole(Node[] listed, Node[] now, Box part, double? after = null) => Choose.AllListed(listed, now, part, after, frame, 1);
        Node bar = N(Kind.Button, "Status", 5, 780, 900, 16);
        Is("all listed", Whole(last, last, frame) && !Whole(last[..^20], last, frame) && !Whole(last[..^1], last, frame) && Whole([], [], frame)
            // What stands outside of the part, or was on the list before, does not count. A bar at the bottom proves nothing.
            && Whole(last[1..], last, new Box(0, 50, 1000, 750)) && !Whole(last[121..], last, new Box(0, 50, 1000, 750)) && Whole(last[121..], last, new Box(0, 50, 1000, 750), 260) && !Whole([.. last[..^20], bar], [.. last, bar], frame)
            // Another name at the same place is the same control, and a row can be there as the link in it.
            && Whole([N(Kind.Link, "Ann", 20, 102, 300, 16)], [N(Kind.ListItem, "Ann, 3 new", 10, 100, 700, 20)], frame));
        Is("on the screen", Extent.OnScreen(new Box(20, 20, 1100, 781), new Box(0, 0, 1024, 720)) == new Box(20, 0, 1100, 720) && Extent.OnScreen(new Box(20, 400, 500, 400), new Box(0, 0, 1024, 720)) == new Box(20, 320, 500, 400)
            && Extent.OnScreen(new Box(-8, 0, 1040, 722), new Box(0, 0, 1024, 720)) is null && Extent.OnScreen(new Box(0, -300, 500, 400), new Box(0, -1080, 1920, 1040)) == new Box(0, -440, 500, 400));

        // Page by page: of whatever length, nothing is passed over, and little is shown twice.
        foreach (var (length, view, row) in new[] { (10_000.0, 700.0, 24.0), (3000, 200, 24), (900, 820, 40), (100_000, 400, 90), (1200, 640, 61) })
            foreach (var down in new[] { true, false })
            {
                var pane = new Box(0, 0, 500, view);
                Part At(double top) => new(pane, 100 * top / (length - view), 100 * view / length);
                double top = down ? 0 : length - view, seenTo = down ? view : top;
                var stops = 1;
                var gap = false;
                for (; stops < 2000 && Extent.Of(At(top)) is { } ends && (down ? ends.Below : ends.Above); stops++)
                {
                    top = Extent.Next(At(top), At(top), down, Extent.Overlap(pane, 1)) / 100 * (length - view);
                    // The headings of the page cover the first 50 pixels.
                    gap |= down ? top + 50 > seenTo : top + view < seenTo + 50;
                    seenTo = down ? top + view : top;
                }
                Is($"pages of {view} in {length}, {(down ? "down" : "up")}: {stops} stops, gap {gap}", !gap && Math.Abs((down ? length : 0) - seenTo) <= 0.06 * view && stops <= 2 + length / view * (view < 300 ? 1.6 : 1.2));
            }
        Is("a page that grew", Extent.Moved(new(frame, 50, 10), new(frame, Extent.Next(new(frame, 50, 10), new(frame, 25, 5), true, 0.125), 5)) is > 0.87 and < 0.88);
        Is("cut list", Extent.Overlap(new Box(0, 100, 500, 800), 1, 700) is > 0.37 and < 0.38 && Extent.Overlap(new Box(0, 100, 500, 800), 1, 120) == 0.8 && Extent.Overlap(new Box(0, 100, 500, 800), 1) == 0.125);

        // A sheet with the wheel: the rows on screen, what one notch really moves, and what Windows says that it moves.
        foreach (var (shownRows, each, says, fixedRows, listed) in new[] { (14, 3, 3, 0, 14), (35, 3, 3, 0, 29), (35, 3, 3, 1, 35), (8, 3, 3, 0, 8), (40, 6, 3, 0, 40), (40, 1, 3, 0, 40), (30, 3, -1, 0, 30), (20, 10, 10, 2, 20), (5, 3, 3, 0, 5) })
            foreach (var down in new[] { true, false })
            {
                var top = down ? 0 : 200;
                List<int> On() => [.. Enumerable.Range(1, fixedRows), .. Enumerable.Range(top + fixedRows + 1, shownRows - fixedRows)];
                List<int> Listed() => [.. On().Take(listed)];
                var met = new HashSet<int>(Listed());
                var (most, stops) = (0, 0);
                for (; stops < 200 && (down ? top < 200 : top > 0); stops++)
                {
                    var turns = 0;
                    Extent.PageSheet(Listed(), On(), down, says, n => { turns++; top = Math.Max(0, top + n * each); return On(); }, () => false);
                    most = Math.Max(most, turns);
                    met.UnionWith(Listed());
                }
                var missing = Enumerable.Range(1, 200).Where(r => !met.Contains(r)).ToList();
                Is($"sheet of {shownRows} by {each} ({says}, {fixedRows} fixed, {listed} listed) {(down ? "down" : "up")}: missing {string.Join(",", missing.Take(5))}, {stops} stops, {most} turns", missing.Count == 0 && most <= 5 && stops <= 6 + 200.0 / Math.Max(1, listed - fixedRows - each) * 1.4);
            }
        var filtered = new List<int> { 1, 5, 9, 14, 20, 21 };
        Is("filtered", Extent.Correct(filtered, [21, 30, 44, 50, 51, 52], true, 2) == 0 && Extent.Correct(filtered, [30, 44, 50, 51, 52, 60], true, 2) < 0 && Extent.Skipped([1, 2, 3], [5, 6, 7], true) && !Extent.Skipped([1, 2, 3], [4, 5, 6], true) && Extent.Skipped([5, 6, 7], [1, 2, 3], false));

        // Keys.
        static short Us(char ch) => ch switch { '?' => 0x1BF, '=' => 0xBB, '1' => 0x31, _ => -1 };
        Is("keys", KeyCodes.Find("ctrl", Us) == (0x11, false) && KeyCodes.Find("T", Us) == ('T', false) && KeyCodes.Find("?", Us) == (0xBF, true) && KeyCodes.Find("f11", Us) == (0x7A, false)
            && KeyCodes.Find("pagedown", Us) == (0x22, false) && KeyCodes.Find("nonsense", Us) is null);
        Is("input size", Marshal.SizeOf<InputNative.INPUT>() == (nint.Size == 8 ? 40 : 28));
        foreach (var (x, left, width) in new[] { (0, 0, 1920), (1919, 0, 1920), (-1, -1920, 3840), (3839, -1920, 5760), (1234, 0, 7680) })
            Is($"pixel {x} of {width}", (long)Sender.Absolute(x, 0, left, 0, width, 100).X * width / 65536 == x - left);

        // Motion: a cursor blinks, a page loads, a video plays.
        static Glance Look(params int[] cells) { var all = new uint[Camera.Columns * Camera.Rows]; Array.Fill(all, 17u); for (int i = 0; i < cells.Length; i += 2) all[cells[i]] = (uint)cells[i + 1]; return new Glance(1, "t", 0, all); }
        var blink = new Motion(130);
        Is("blink", !blink.Still(Look(5, 1), 0) && !blink.Still(Look(5, 2), 60) && blink.Still(Look(5, 1), 140));
        var load = new Motion(130);
        load.Still(Look(), 0);
        Is("load", !load.Still(Look([.. Enumerable.Range(0, 200)]), 200) && !load.Still(Look([.. Enumerable.Range(0, 200)]), 300) && load.Still(Look([.. Enumerable.Range(0, 200)]), 340));
        var video = new Motion(130);
        var until = 0;
        for (int t = 0; t < 3000 && until == 0; t += 60) if (video.Still(Look([.. Enumerable.Range(0, 60).SelectMany(i => new[] { i, t + 1 })]), t)) until = t;
        Is($"video ({until})", until is > 400 and < 1200);
        return Task.FromResult((wrong.Count == 0, wrong.Count == 0 ? "all rules hold" : string.Join("; ", wrong)));
    }

    /// <summary>The thread that is kept for small questions: one for many of them, another one while it hangs, and none after its end.</summary>
    public static Task<(bool Ok, string Note)> KeptThread(string outDir) => Task.Run(() =>
    {
        using var helper = new Helper("check helper");
        var threads = Enumerable.Range(0, 200).Select(_ => helper.Run(() => Environment.CurrentManagedThreadId).Result).Distinct().Count();
        using var hang = new ManualResetEventSlim();
        var stuck = helper.Run(() => { hang.Wait(5000); return 1; });
        var beside = helper.Run(() => 2);
        var other = beside.Wait(2000) && beside.Result == 2 && !stuck.IsCompleted;
        hang.Set();
        var on = stuck.Wait(2000) && helper.Run<int>(() => throw new InvalidOperationException()).ContinueWith(t => t.IsFaulted).Result && helper.Run(() => 3).Result == 3;
        return (threads == 1 && other && on, $"200 questions on {threads} threads; beside one that hangs: {other}; goes on after it and after an error: {on}");
    });

    // ---- Notepad ---------------------------------------------------------------------------------------------------

    /// <summary>Notepad is in front and read: its text area, its menu, its place, fast enough.</summary>
    public static Task<(bool Ok, string Note)> ReadNotepad(string outDir) => WithNotepad(outDir, "The first line.\r\nThe second line.", async (hwnd, _) =>
    {
        var state = await Eyes.LookAsync(true, default);
        List<double> times = [];
        for (int i = 0; i < 5; i++) times.Add((await Eyes.LookAsync(false, default)).ReadMs);
        var area = state.Controls.FirstOrDefault(c => c.Role is "textarea" or "field");
        var note = $"{state.App}, {state.Controls.Count} controls, first read {state.ReadMs:0} ms, then {string.Join(", ", times.Select(t => $"{t:0}"))} ms: {Some(state)}";
        var ok = state.Handle == hwnd && state.App == "Notepad" && state.Exe == "notepad.exe" && area is { Box: { W: > 100, H: > 50 }, Focused: true }
            && state.Controls.Any(c => c.Role is "menu" or "menuitem" or "button" && c.Label.StartsWith("File", StringComparison.Ordinal))
            && state.Text?.Contains("The second line.") == true && !state.Blocked && !state.Partial && times.Order().ElementAt(2) < 350;
        return (ok, note + (state.Text is null ? "; no text" : ""));
    });

    /// <summary>Typing into a numbered field, at the cursor, with line breaks and letters from everywhere.</summary>
    public static Task<(bool Ok, string Note)> TypeAndReadBack(string outDir) => WithNotepad(outDir, "", async (hwnd, clock) =>
    {
        var state = await Eyes.LookAsync(false, default);
        var area = state.Controls.First(c => c.Role is "textarea" or "field");
        var first = await Hands.DoAsync(new Step.Type(area.N, "Hello 123 (test) äöß 日本 😀"), state, null, default);
        var ms = clock();
        var second = await Hands.DoAsync(new Step.Type(null, "\nsecond"), state, null, default);
        var got = await TextUntil(hwnd, "Hello 123 (test) äöß 日本 😀\nsecond");
        return (first.Ok && second.Ok && got == "Hello 123 (test) äöß 日本 😀\nsecond", $"{first.Fact}; {second.Fact}; {ms} ms; Notepad has \"{Line(got)}\"");
    });

    /// <summary>The owner still holds the talk key (Ctrl) while Cue types: nothing becomes a shortcut, and no key stays down.</summary>
    public static Task<(bool Ok, string Note)> HeldKeyNeverLeaks(string outDir) => WithNotepad(outDir, "", async (hwnd, _) =>
    {
        var state = await Eyes.LookAsync(false, default);
        StepResult typed, home;
        try
        {
            Fence.Keys(); keybd_event(0xA3, 0x1D, 1, 0);
            typed = await Hands.DoAsync(new Step.Type(null, "a word"), state, null, default);
            // With Shift still down, Home would select the line, and the X would replace it.
            Fence.Keys(); keybd_event(0xA0, 0x2A, 0, 0);
            home = await Hands.DoAsync(new Step.Key(["home"]), state, null, default);
            Fence.Keys(); keybd_event(0xA3, 0x1D, 1, 0);
            await Hands.DoAsync(new Step.Type(null, "X"), state, null, default);
        }
        finally { keybd_event(0xA3, 0x1D, 3, 0); keybd_event(0xA0, 0x2A, 2, 0); }
        var got = await TextUntil(hwnd, "Xa word");
        var down = new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }.Where(vk => (GetAsyncKeyState(vk) & 0x8000) != 0).ToList();
        return (typed.Ok && home.Ok && got == "Xa word" && down.Count == 0, $"Notepad has \"{Line(got)}\", keys left down: {down.Count}");
    });

    /// <summary>Clicking a menu open: its entries come first in the next state, and one of them can be clicked.</summary>
    public static Task<(bool Ok, string Note)> ClickMenu(string outDir) => WithNotepad(outDir, "menu test", async (hwnd, _) =>
    {
        var state = await Eyes.LookAsync(false, default);
        var file = state.Controls.First(c => c.Role is "menu" or "menuitem" or "button" && c.Label.StartsWith("File", StringComparison.Ordinal));
        var clock = Stopwatch.StartNew();
        var clicked = await Hands.DoAsync(new Step.Click(file.N, "File"), state, null, default);
        var clickMs = clock.ElapsedMilliseconds;
        var open = await Eyes.SettleAsync(false, TimeSpan.FromSeconds(2), default);
        var ms = clock.ElapsedMilliseconds;
        var entries = open.Controls.TakeWhile(c => c.Role is "menuitem" or "button").Select(c => c.Label).ToList();
        await Picture(outDir, "menu.jpg", false);
        var wrong = await Hands.DoAsync(new Step.Click(1, "Something else entirely"), open, null, default);
        await Hands.DoAsync(new Step.Key(["escape"]), open, null, default);
        await Hands.DoAsync(new Step.Key(["escape"]), open, null, default);
        var ok = clicked.Ok && open.Handle == hwnd && open.Controls.Count > state.Controls.Count && entries.Any(l => l.StartsWith("Save", StringComparison.Ordinal)) && !wrong.Ok;
        return (ok, $"{clicked.Fact} in {clickMs} ms, settled after {ms} ms, first entries: {string.Join(", ", entries.Take(6))}; wrong label: {wrong.Fact}");
    });

    /// <summary>Long text goes through the clipboard, arrives whole, and the owner's clipboard comes back with all its formats.</summary>
    public static Task<(bool Ok, string Note)> ClipboardComesBack(string outDir) => WithNotepad(outDir, "", async (hwnd, clock) =>
    {
        await Sta(() =>
        {
            var data = new System.Windows.DataObject();
            data.SetText("what the owner copied");
            data.SetData("Cue check format", new MemoryStream([1, 2, 3, 4]));
            System.Windows.Clipboard.SetDataObject(data, true);
            return true;
        });
        var state = await Eyes.LookAsync(false, default);
        var text = string.Join("\n", Enumerable.Range(1, 60).Select(i => $"Line {i} of a longer text, with some words in it."));
        clock();
        var done = await Hands.DoAsync(new Step.Type(null, text), state, null, default);
        var ms = clock();
        var got = await TextUntil(hwnd, text);
        var (back, other) = await Sta(() => (System.Windows.Clipboard.GetText(), System.Windows.Clipboard.GetData("Cue check format") is MemoryStream { Length: >= 4 }));
        return (done.Ok && got == text && back == "what the owner copied" && other, $"{done.Fact} in {ms} ms, arrived whole: {got == text}, clipboard: \"{Line(back)}\", other format: {other}");
    });

    /// <summary>Selected text is read without touching the clipboard, and write replaces exactly that.</summary>
    public static Task<(bool Ok, string Note)> WriteReplacesSelection(string outDir) => WithNotepad(outDir, "one two three", async (hwnd, _) =>
    {
        var state = await Eyes.LookAsync(false, default);
        await Hands.DoAsync(new Step.Key(["ctrl", "home"]), state, null, default);
        for (int i = 0; i < 3; i++) await Hands.DoAsync(new Step.Key(["shift", "right"]), state, null, default);
        var chosen = await Eyes.LookAsync(false, default);
        var words = "A much better beginning that is long enough to be pasted,\nand it has two lines: two";
        var wrote = await Hands.DoAsync(new Step.Write(words + "\n"), chosen, null, default);
        var got = await TextUntil(hwnd, words + " two three");
        return (chosen.Selection == "one" && wrote.Ok && wrote.Fact.StartsWith("replaced", StringComparison.Ordinal) && got == words + " two three",
            $"selection \"{chosen.Selection}\", {wrote.Fact}, Notepad has \"{Line(got)}\"");
    });

    /// <summary>The window list: real windows only, the front one first and marked, minimized ones known.</summary>
    public static Task<(bool Ok, string Note)> ListWindows(string outDir) => WithNotepad(outDir, "list", async (hwnd, _) =>
    {
        var list = (await Eyes.LookAsync(false, default)).Windows;
        ShowWindow(hwnd, 6);
        await Task.Delay(500);
        var later = await Eyes.LookAsync(false, default);
        ShowWindow(hwnd, 9);
        var small = later.Windows.FirstOrDefault(w => w.Handle == hwnd);
        var ok = list.Count > 0 && list[0] is { Front: true, N: 1, App: "Notepad" } && list[0].Handle == hwnd && list.Count(w => w.Front) == 1 && small is { Minimized: true, Front: false } && later.Handle != hwnd
            && list.All(w => w.Title.Length > 0 && w.App != "Program Manager");
        return (ok, string.Join(", ", list.Select(w => $"{w.N} {w.App} {w.Box.W:0}x{w.Box.H:0}{(w.Front ? " front" : "")}")) + $"; after minimizing, front is {later.App}");
    });

    /// <summary>What the mouse pointer rests on: the File menu once it was moved there, nothing after typing, nothing where Cue put it, nothing over the taskbar.</summary>
    public static Task<(bool Ok, string Note)> PointerSaysThis(string outDir) => WithNotepad(outDir, "pointer", async (_, _) =>
    {
        async Task<ScreenState> At(double x, double y) { SetCursorPos((int)x, (int)y); await Task.Delay(80); return await Eyes.LookAsync(false, default); }
        var state = await Eyes.LookAsync(false, default);
        var file = state.Controls.First(c => c.Role is "menu" or "menuitem" or "button" && c.Label.StartsWith("File", StringComparison.Ordinal));
        await At(state.Bounds.MidX, state.Bounds.MidY);
        var there = await At(file.Box.MidX, file.Box.MidY);
        var on = there.Pointer?.N is { } n ? there.Find(n)?.Label : null;
        PointerWatch.Key(0x41);
        var typed = await Eyes.LookAsync(false, default);
        await At(state.Bounds.MidX, state.Bounds.MidY);
        Sender.Glide((int)file.Box.MidX, (int)file.Box.MidY, 0, default);
        var cues = await Eyes.LookAsync(false, default);
        // The lowest row of pixels: the taskbar, or at least not this window.
        var screen = ScreenNative.MonitorOf((nint)state.Handle);
        var below = screen.Bottom - 2 > state.Bounds.Bottom ? await At(screen.MidX, screen.Bottom - 2) : null;
        return (on == file.Label && typed.Pointer is null && cues.Pointer is null && below?.Pointer is null,
            $"on \"{on}\", read in {there.ReadMs:0} ms; after typing: {typed.Pointer is null}; where Cue put it: {cues.Pointer is null}; below the window: {(below is null ? "not tried" : below.Pointer is null)}");
    });

    // ---- a web page in Edge ----------------------------------------------------------------------------------------

    /// <summary>A page read in a browser that nobody woke before: controls, address, text on and below the screen, no password.</summary>
    public static Task<(bool Ok, string Note)> ReadPage(string outDir) => WithEdge(outDir, async (hwnd, waitedMs) =>
    {
        var state = await Eyes.LookAsync(true, default);
        List<double> times = [];
        for (int i = 0; i < 5; i++) times.Add((await Eyes.LookAsync(false, default)).ReadMs);
        bool Has(string role, string label) => state.Controls.Any(c => c.Role == role && c.Label.StartsWith(label, StringComparison.Ordinal));
        var missing = new List<string>();
        foreach (var (role, label) in new[] { ("button", "Press me"), ("field", "Full name"), ("checkbox", "Send news"), ("password", "Secret"), ("textarea", "Comments"), ("popup", "Size"), ("link", "A link") })
            if (!Has(role, label)) missing.Add($"{role} {label}");
        if (state.Controls.FirstOrDefault(c => c.Label.StartsWith("City", StringComparison.Ordinal))?.Value != "Old town") missing.Add("value of City");
        if (state.Controls.FirstOrDefault(c => c.Role == "checkbox")?.On != false) missing.Add("checkbox state");
        if (state.Url?.Contains("cue-check", StringComparison.Ordinal) != true) missing.Add($"address ({state.Url})");
        if (state.Text?.Contains("Paragraph 1 ") != true) missing.Add("text on screen");
        if (state.Text?.Contains("The very last line") != true) missing.Add("text below the screen");
        if ((state.Text + string.Join("", state.Controls.Select(c => c.Value))).Contains("hunter2")) missing.Add("THE PASSWORD WAS READ");
        if (times.Order().ElementAt(2) > 350) missing.Add("speed");
        await File.WriteAllTextAsync(Path.Combine(outDir, "page.txt"), string.Join("\n", state.Controls.Select(c => $"{c.N} {c.Role} \"{c.Label}\" {c.On} {c.Value} {c.Focused} {c.Box}")) + "\n\n" + state.Text);
        return (missing.Count == 0, $"page there after {waitedMs} ms, {state.Controls.Count} controls, reads {string.Join(", ", times.Select(t => $"{t:0}"))} ms, {state.Text?.Length ?? 0} characters{(missing.Count > 0 ? "; missing: " + string.Join(", ", missing) : "")}");
    });

    /// <summary>Clicking and typing on the page: a button, an empty and a filled field, a checkbox, a long text, and no typing without a cursor.</summary>
    public static Task<(bool Ok, string Note)> UsePage(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var notes = new List<string>();
        var ok = true;
        async Task Do(string want, Func<ScreenState, Step> plan)
        {
            var state = await LookAwake(hwnd);
            var clock = Stopwatch.StartNew();
            var result = await Hands.DoAsync(plan(state), state, null, default);
            var ms = clock.ElapsedMilliseconds;
            var title = await TitleUntil(hwnd, want);
            var good = result.Ok && title.Contains(want, StringComparison.Ordinal);
            ok &= good;
            notes.Add($"{(good ? "" : "WRONG ")}{result.Fact} ({ms} ms){(good ? "" : $", title \"{title}\"")}");
        }
        static int At(ScreenState s, string label) => s.Controls.FirstOrDefault(c => c.Label.StartsWith(label, StringComparison.Ordinal))?.N ?? 999;

        await Do("clicked", s => new Step.Click(At(s, "Press me"), "Press me"));
        // The keyboard is on the button now.
        var start = await Eyes.LookAsync(false, default);
        var blind = await Hands.DoAsync(new Step.Type(null, "abc"), start, null, default);
        ok &= !blind.Ok;
        notes.Add($"without a cursor: {blind.Fact}");
        await Do("name=Ada Lovelace.", s => new Step.Type(At(s, "Full name"), "Ada Lovelace"));
        await Do("city=New town.", s => new Step.Type(At(s, "City"), "New town"));
        await Do("check=true", s => new Step.Click(At(s, "Send news"), "Send news"));
        var on = (await Eyes.LookAsync(false, default)).Controls.FirstOrDefault(c => c.Role == "checkbox")?.On;
        ok &= on == true;
        await Do("comments=290.", s => new Step.Type(At(s, "Comments"), "\n" + new string('x', 279)));
        var secret = await Eyes.LookAsync(false, default);
        var refused = await Hands.DoAsync(new Step.Type(At(secret, "Secret"), "abc"), secret, null, default);
        ok &= !refused.Ok;
        notes.Add($"password: {refused.Fact}");
        return (ok, string.Join("; ", notes) + $"; checkbox reads {on}");
    });

    /// <summary>A picture of the window, a place found in the picture, and a click on that place that lands.</summary>
    public static Task<(bool Ok, string Note)> SeeAndPoint(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var state = await Eyes.LookAsync(false, default);
        var clock = Stopwatch.StartNew();
        var picture = await Picture(outDir, "window.jpg", false);
        var ms = clock.ElapsedMilliseconds;
        var whole = await Picture(outDir, "screen.jpg", true);
        if (picture is null || whole is null) return (false, "no picture");
        if (Find(picture) is not { } at) return (false, $"the coloured box is not in the {picture.Width}x{picture.Height} picture");
        var result = await Hands.DoAsync(new Step.Point(at.X, at.Y, "pink box"), state, picture, default);
        var title = await TitleUntil(hwnd, "spot");
        var ok = result.Ok && title.Contains("spot", StringComparison.Ordinal) && Math.Max(picture.Width, picture.Height) <= 1280 && Math.Max(whole.Width, whole.Height) <= 1280 && picture.Jpeg.Length < 600_000;
        return (ok, $"{picture.Width}x{picture.Height}, {picture.Jpeg.Length / 1024} KB in {ms} ms, area {picture.Area}, box at {at.X} {at.Y}, {result.Fact}, title \"{title}\"");
    });

    /// <summary>Settling waits for what comes late, does not wait when nothing happens, and keeps to its limit.</summary>
    public static Task<(bool Ok, string Note)> Settle(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var state = await Eyes.LookAsync(false, default);
        var clock = Stopwatch.StartNew();
        await Eyes.SettleAsync(false, TimeSpan.FromSeconds(3), default);
        var idle = clock.ElapsedMilliseconds;
        var more = state.Controls.First(c => c.Label == "Load more");
        await Hands.DoAsync(new Step.Click(more.N, "Load more"), state, null, default);
        clock.Restart();
        var after = await Eyes.SettleAsync(true, TimeSpan.FromSeconds(4), default);
        var busy = clock.ElapsedMilliseconds;
        var spin = after.Controls.First(c => c.Label == "Never rest");
        await Hands.DoAsync(new Step.Click(spin.N, "Never rest"), after, null, default);
        clock.Restart();
        await Eyes.SettleAsync(false, TimeSpan.FromMilliseconds(1000), default);
        var capped = clock.ElapsedMilliseconds;
        using var cancel = new CancellationTokenSource(80);
        clock.Restart();
        try { await Eyes.SettleAsync(false, TimeSpan.FromSeconds(5), cancel.Token); } catch (OperationCanceledException) { }
        var cancelled = clock.ElapsedMilliseconds;
        var came = after.Text?.Contains("The late words arrived") == true;
        return (came && idle < 1200 && busy < 3500 && capped < 2200 && cancelled < 250, $"nothing happening: {idle} ms; late words ({(came ? "seen" : "MISSED")}): {busy} ms; never still, limit 1000: {capped} ms; cancelled after {cancelled} ms");
    });

    /// <summary>Scrolling a page down, to its end and back up, seen by the page itself.</summary>
    public static Task<(bool Ok, string Note)> ScrollPage(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var state = await Eyes.LookAsync(false, default);
        var down = await Hands.DoAsync(new Step.Scroll(5), state, null, default);
        var some = await TitleUntil(hwnd, "scrolled some");
        var end = await Hands.DoAsync(new Step.Scroll(1, true), state, null, default);
        var bottom = await TitleUntil(hwnd, "scrolled end");
        var again = await Hands.DoAsync(new Step.Scroll(3), state, null, default);
        var top = await Hands.DoAsync(new Step.Scroll(-1, true), state, null, default);
        var back = await TitleUntil(hwnd, "scrolled top");
        var ok = down.Ok && some.Contains("some") && end.Ok && bottom.Contains("end") && top.Ok && back.Contains("top") && again.Fact.Contains("nothing moved");
        return (ok, $"{down.Fact} ({some}); {end.Fact} ({bottom}); {again.Fact}; {top.Fact} ({back})");
    });

    // ---- what goes on beyond the edge ------------------------------------------------------------------------------

    private static string Edge(ScreenState s) => $"above {s.MoreAbove?.ToString() ?? "?"}, below {s.MoreBelow?.ToString() ?? "?"}, at {s.ScrolledTo:0.#}{(s.Text is null ? "" : s.TextWhole ? ", all of the text" : ", some of the text")}";

    /// <summary>A long page says that it goes on: below at the top, both ways in the middle, above at its end. Its text is all there without scrolling.</summary>
    public static Task<(bool Ok, string Note)> LongPageGoesOn(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var top = await LookAwake(hwnd);
        var text = await Eyes.LookAsync(true, default);
        await Hands.DoAsync(new Step.Scroll(5), top, null, default);
        var some = await Eyes.SettleAsync(false, TimeSpan.FromSeconds(2), default);
        await Hands.DoAsync(new Step.Scroll(1, true), some, null, default);
        var end = await Eyes.SettleAsync(true, TimeSpan.FromSeconds(2), default);
        var ok = top is { MoreBelow: true, MoreAbove: false } && text is { MoreBelow: true, TextWhole: true } && some is { MoreBelow: true, MoreAbove: true } && end is { MoreBelow: false, MoreAbove: true };
        return (ok, $"top: {Edge(top)}; with text: {Edge(text)}; some way down: {Edge(some)}; end: {Edge(end)}");
    });

    /// <summary>A page that fits says nothing, although a small box on it scrolls.</summary>
    public static Task<(bool Ok, string Note)> ShortPageGoesNowhere(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var state = await LookAwake(hwnd);
        var text = await Eyes.LookAsync(true, default);
        return (state.MoreBelow != true && state.MoreAbove != true && text.MoreBelow != true, $"{Edge(state)}; with text: {Edge(text)}");
    }, ShortPage);

    /// <summary>A page like a mail program: the page stands still, and the list in it scrolls.</summary>
    public static Task<(bool Ok, string Note)> ListInAPageGoesOn(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var top = await LookAwake(hwnd);
        await Hands.DoAsync(new Step.Scroll(1, true), top, null, default);
        var end = await Eyes.SettleAsync(false, TimeSpan.FromSeconds(2), default);
        return (top is { MoreBelow: true, MoreAbove: false } && end is { MoreBelow: false, MoreAbove: true } && end.Controls.LastOrDefault()?.Label == "Person 80", $"top: {Edge(top)}; end: {Edge(end)}, last: {end.Controls.LastOrDefault()?.Label}; the window is at {end.Bounds.Y:0} to {end.Bounds.Bottom:0} on a screen of {ScreenNative.VirtualDesktop.H:0}");
    }, ListPage);

    /// <summary>A long text in Notepad, too long to be read at once.</summary>
    public static Task<(bool Ok, string Note)> LongTextGoesOn(string outDir) => WithNotepad(outDir, string.Join("\r\n", Enumerable.Range(1, 600).Select(i => $"Line {i} of a text that is much longer than the window.")), async (hwnd, _) =>
    {
        var top = await Eyes.LookAsync(true, default);
        await Hands.DoAsync(new Step.Key(["ctrl", "end"]), top, null, default);
        var end = await Eyes.SettleAsync(false, TimeSpan.FromSeconds(2), default);
        return (top is { MoreBelow: true, MoreAbove: false, TextWhole: false } && end is { MoreBelow: false, MoreAbove: true }, $"top: {Edge(top)}; end: {Edge(end)}");
    });

    /// <summary>Three lines in Notepad: nothing more to see.</summary>
    public static Task<(bool Ok, string Note)> ShortTextGoesNowhere(string outDir) => WithNotepad(outDir, "one\r\ntwo\r\nthree", async (_, _) =>
    {
        var state = await Eyes.LookAsync(true, default);
        return (state.MoreBelow != true && state.MoreAbove != true, Edge(state));
    });

    /// <summary>From the top to the end by "scroll down page", as in a long job: every number that was on some screen, how many screens, and how it ended.</summary>
    private static async Task<(List<int> Missing, int Stops, bool Ended, string Note)> PageThrough(int all, bool text, string word, Func<ScreenState, IEnumerable<int>> numbers, int most = 40)
    {
        var met = new HashSet<int>();
        var facts = new List<string>();
        var screens = new List<string>();
        var state = await Eyes.LookAsync(text, default);
        var seams = 0;
        for (var stops = 1; ; stops++)
        {
            var here = numbers(state).ToHashSet();
            if (stops > 1 && !here.Overlaps(met)) seams++;
            met.UnionWith(here);
            screens.Add(here.Count == 0 ? "none" : $"{here.Min()}-{here.Max()}{(here.Count == here.Max() - here.Min() + 1 ? "" : $" ({here.Count})")} at {state.ScrolledTo:0.###}");
            var more = state.MoreBelow;
            var done = await Hands.DoAsync(new Step.Scroll(1, Page: true), state, null, default);
            facts.Add(done.Fact);
            if (more != true || stops == most || !done.Ok)
            {
                var missing = Enumerable.Range(1, all).Where(n => !met.Contains(n)).ToList();
                var ended = more == false && done.Fact.Contains("this is the end", StringComparison.Ordinal) && state.Bounds.Bottom <= ScreenNative.VirtualDesktop.Bottom + 2;
                return (missing, stops, ended, $"{stops} screens, {all - missing.Count} of {all} seen{(missing.Count > 0 ? $", MISSING {string.Join(",", missing.Take(12))}" : "")}, {seams} without a row that was there before; {string.Join(" / ", facts.Distinct())}; {Edge(state)}; shown: {string.Join(", ", screens)}; window {Where(state.Bounds)}, screen {Where(ScreenNative.VirtualDesktop)}{(missing.Count == 0 ? "" : "; " + await Task.Run(() => WhereAre((nint)state.Handle, word, missing)))}");
            }
            state = await Eyes.SettleAsync(text, TimeSpan.FromSeconds(2), default);
        }
    }

    private static string Where(Box b) => $"{b.Y:0} to {b.Bottom:0}";

    /// <summary>What another client is told about rows that Cue did not list: where they are, and whether the app calls them hidden.</summary>
    private static string WhereAre(nint hwnd, string word, List<int> missing)
    {
        try
        {
            using var uia = new UIA3Automation();
            var root = uia.FromHandle(hwnd);
            return string.Join(", ", new[] { missing[0], missing[^1] }.Distinct().Select(n => root.FindFirstDescendant(c => c.ByName($"{word} {n}")) is { } el
                ? $"{word} {n} is at {el.BoundingRectangle.Top} to {el.BoundingRectangle.Bottom}{(el.IsOffscreen ? ", called hidden" : "")}" : $"{word} {n} is not there"));
        }
        catch (Exception e) { return e.GetType().Name; }
    }

    private static IEnumerable<int> Numbers(IEnumerable<string> lines, string word) =>
        lines.SelectMany(l => System.Text.RegularExpressions.Regex.Matches(l, word + @" (\d+)\b").Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)));
    private static IEnumerable<int> Named(ScreenState s, string word) => Numbers(s.Controls.Select(c => c.Label), word);
    /// <summary>Only what is on screen: the text of a page also has the rest, behind a mark.</summary>
    private static IEnumerable<int> Written(ScreenState s, string word) => Numbers([(s.Text ?? "").Split("[Further")[0]], word);

    /// <summary>A long page, paragraph by paragraph. Its text would have all of it at once; here only what stands on screen counts.</summary>
    public static Task<(bool Ok, string Note)> PagesOfALongPage(string outDir) => WithEdge(outDir, async (_, _) =>
    {
        var (missing, stops, ended, note) = await PageThrough(70, true, "Paragraph", s => Written(s, "Paragraph"));
        return (missing.Count == 0 && ended && stops < 15, note);
    });

    /// <summary>
    /// The list in a page that stands still: every row, and at the end it says so. On a small screen, as on the servers, the window hangs over
    /// the lower edge, and the last rows of the list are below it.
    /// </summary>
    public static Task<(bool Ok, string Note)> PagesOfAListInAPage(string outDir) => WithEdge(outDir, async (_, _) =>
    {
        var (missing, stops, ended, note) = await PageThrough(80, false, "Person", s => Named(s, "Person"));
        return (missing.Count == 0 && ended && stops < 15, note);
    }, ListPage);

    /// <summary>The same in a window so small that nine notches of the wheel would jump over rows. And back up again.</summary>
    [Limit(180)]
    public static Task<(bool Ok, string Note)> PagesInASmallWindow(string outDir) => WithEdge(outDir, async (_, _) =>
    {
        var (missing, stops, ended, note) = await PageThrough(80, false, "Person", s => Named(s, "Person"));
        var met = new HashSet<int>();
        var state = await Eyes.LookAsync(false, default);
        for (var i = 0; i < 40; i++)
        {
            met.UnionWith(Named(state, "Person"));
            if (state.MoreAbove != true) break;
            await Hands.DoAsync(new Step.Scroll(-1, Page: true), state, null, default);
            state = await Eyes.SettleAsync(false, TimeSpan.FromSeconds(2), default);
        }
        var first = await Hands.DoAsync(new Step.Scroll(-1, Page: true), state, null, default);
        return (missing.Count == 0 && ended && stops > 5 && met.Count == 80 && first.Fact.Contains("this is the beginning", StringComparison.Ordinal), $"down: {note}; up: {met.Count} of 80, {first.Fact}");
    }, ListPage, "Press me", "", "--window-size=700,420");

    /// <summary>More buttons on one screen than one list has room for: the next page is the rest of that screen, and only then it is scrolled. Every one is on some list.</summary>
    [Limit(180)]
    public static Task<(bool Ok, string Note)> PagesOfACrowdedPage(string outDir) => WithEdge(outDir, async (_, _) =>
    {
        var first = await Eyes.LookAsync(false, default);
        var (missing, stops, ended, note) = await PageThrough(1200, false, "Box", s => Named(s, "Box"));
        // Back at the top the list begins at the beginning.
        await Hands.DoAsync(new Step.Scroll(-1, true), await Eyes.LookAsync(false, default), null, default);
        var top = await Eyes.SettleAsync(false, TimeSpan.FromSeconds(2), default);
        var again = Named(top, "Box").Order().FirstOrDefault();
        return (first is { Partial: true, MoreBelow: true } && missing.Count == 0 && ended && stops < 25 && note.Contains("the rest of this screen", StringComparison.Ordinal) && again == 1,
            $"the first list {(first.Partial ? "ended early" : "HAD ROOM FOR ALL")}; {note}; at the top again it begins with {again}");
    }, CrowdedPage);

    /// <summary>Six hundred lines in Notepad.</summary>
    [Limit(180)]
    public static Task<(bool Ok, string Note)> PagesOfALongText(string outDir) => WithNotepad(outDir, string.Join("\r\n", Enumerable.Range(1, 600).Select(i => $"Line {i} of a text that is much longer than the window.")), async (_, _) =>
    {
        var (missing, _, ended, note) = await PageThrough(600, true, "Line", s => Written(s, "Line"));
        return (missing.Count == 0 && ended, note);
    });

    /// <summary>
    /// A real sheet, where Excel is installed: sixty people in seven columns with a frozen heading. Every row is on some list, the end is
    /// noticed, and neither the cells nor the chosen cell changed. Excel is started for this alone and nothing is saved.
    /// </summary>
    [Limit(180)]
    public static async Task<(bool Ok, string Note)> PagesOfASheet(string outDir)
    {
        if (Type.GetTypeFromProgID("Excel.Application") is not { } type) return (true, "Excel is not installed here: NOT CHECKED");
        Sink(outDir);
        dynamic excel = Activator.CreateInstance(type)!;
        try
        {
            excel.DisplayAlerts = false;
            dynamic book = excel.Workbooks.Add();
            dynamic sheet = book.ActiveSheet;
            for (var r = 1; r <= 61; r++) sheet.Range[$"A{r}:G{r}"].Value2 = Enumerable.Range(0, 7).Select(c => (object)(r == 1 ? $"Column {c}" : c == 0 ? $"Person {r - 1}" : $"x{r}{c}")).ToArray();
            excel.Visible = true;
            var hwnd = (nint)(int)excel.Hwnd;
            var notes = new List<string>();
            var ok = true;
            foreach (var frozen in new[] { false, true })
            {
                excel.ActiveWindow.ScrollRow = 1;
                excel.ActiveWindow.SplitRow = frozen ? 1 : 0;
                excel.ActiveWindow.FreezePanes = frozen;
                if (!await Front(hwnd)) return (false, "Excel did not come to the front");
                await Eyes.SettleAsync(false, TimeSpan.FromSeconds(3), default);
                // Its rows are called "A2", and what they hold is their value.
                var (missing, _, ended, note) = await PageThrough(60, false, "Person", s => Numbers(s.Controls.Where(c => c.Role == "row").Select(c => c.Value ?? ""), "Person"));
                ok &= missing.Count == 0 && ended;
                notes.Add($"{(frozen ? "frozen heading" : "plain")}: {note}");
            }
            string cell = excel.ActiveCell.Address, held = Convert.ToString(sheet.Range["A61"].Value2);
            double filled = excel.WorksheetFunction.CountA(sheet.Cells);
            return (ok && cell == "$A$1" && held == "Person 60" && filled == 427, $"{string.Join("; ", notes)}; chosen {cell}, {filled} cells hold something");
        }
        catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException) { return (false, $"{e.GetType().Name}: {e.Message}"); }
        finally
        {
            try { foreach (dynamic open in excel.Workbooks) open.Close(false); excel.Quit(); } catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
            Marshal.FinalReleaseComObject((object)excel);
        }
    }

    /// <summary>A table wider than the window says that it goes on to the right, a narrow one does not, and neither changes what is said about below.</summary>
    public static Task<(bool Ok, string Note)> WideTableGoesOn(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var wide = await LookAwake(hwnd);
        var text = await Eyes.LookAsync(true, default);
        var button = wide.Controls.FirstOrDefault(c => c.Label == "Press me");
        if (button is not null) await Hands.DoAsync(new Step.Click(button.N, "Press me"), wide, null, default);
        var narrow = await Eyes.SettleAsync(false, TimeSpan.FromSeconds(2), default);
        string To(ScreenState s) => $"right {s.MoreRight?.ToString() ?? "?"}, left {s.MoreLeft?.ToString() ?? "?"}, {Edge(s)}";
        return (wide is { MoreRight: true, MoreLeft: false, MoreBelow: true } && text.MoreRight == true && narrow is { MoreRight: not true, MoreBelow: true }, $"wide: {To(wide)}; with text: {To(text)}; narrow: {To(narrow)}");
    }, """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>Cue test page</title><style>body{font:18px "Segoe UI",sans-serif} td{min-width:260px;white-space:nowrap} .narrow td{min-width:0} .narrow td:nth-child(n+4){display:none}</style></head>
        <body><p><button onclick="document.getElementById('t').className='narrow'">Press me</button></p><table id="t" role="grid"></table>
        <script>for(let r=1;r<=80;r++){const row=document.getElementById('t').insertRow();for(let c=1;c<=9;c++)row.insertCell().textContent='Cell '+r+'-'+c}</script></body></html>
        """);

    /// <summary>What it costs on a page as big as a mailbox: the questions alone, twenty times. A read gets no longer than that by them.</summary>
    public static Task<(bool Ok, string Note)> GoesOnIsCheap(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var state = await LookAwake(hwnd);
        var (found, times) = await Worker.Run("extent", () =>
        {
            var uia = new Uia();
            var frame = ScreenNative.Bounds(hwnd);
            var nodes = uia.Ask(uia.Root(hwnd)!, false, true) ?? [];
            for (int i = 0; i < nodes.Count; i++) nodes[i].Order = i;
            var page = nodes.Where(n => n.Page).MaxBy(n => Choose.Overlap(n.Box, frame));
            var times = new List<double>();
            Edges? edges = null;
            for (int i = 0; i < 20; i++)
            {
                var clock = Stopwatch.StartNew();
                edges = Extent.Read(uia, nodes, page, frame, 1, () => false);
                times.Add(clock.Elapsed.TotalMilliseconds);
            }
            return (edges, times);
        });
        times.Sort();
        return (state.MoreBelow == true && found is { Below: true } && times[10] < 20, $"{Edge(state)}, read in {state.ReadMs:0} ms; the questions alone {times[0]:0.0} to {times[^1]:0.0} ms, median {times[10]:0.0}");
    }, MailPage, "Compose");

    private const string ShortPage = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>Cue test page</title><style>body{font:18px "Segoe UI",sans-serif;margin:16px} #box{width:220px;height:90px;overflow:auto;border:1px solid #888}</style></head>
        <body><h1>Short</h1><p><button>Press me</button></p><div id="box" tabindex="0">one<br>two<br>three<br>four<br>five<br>six<br>seven<br>eight<br>nine<br>ten</div><p>That is all.</p></body></html>
        """;

    private const string CrowdedPage = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>Cue test page</title><style>body{margin:8px;font:11px "Segoe UI",sans-serif} #all{display:grid;grid-template-columns:repeat(12,1fr);gap:2px} #all button{font-size:10px;height:18px;padding:0}</style></head>
        <body><p><button>Press me</button></p><div id="all"></div>
        <script>for(let i=1;i<=1200;i++){const b=document.createElement('button');b.textContent='Box '+i;document.getElementById('all').append(b)}</script></body></html>
        """;

    private const string ListPage = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>Cue test page</title><style>html,body{height:100%;margin:0;overflow:hidden;font:18px "Segoe UI",sans-serif} header{height:60px} #list{position:absolute;top:60px;left:160px;right:0;bottom:0;overflow:auto} #list button{display:block;margin:6px}</style></head>
        <body><header><button>Press me</button></header><div id="list"></div>
        <script>for(let i=1;i<=80;i++){const b=document.createElement('button');b.textContent='Person '+i;document.getElementById('list').append(b)}</script></body></html>
        """;

    // ---- Cue's own overlay, and an app that hangs --------------------------------------------------------------------

    /// <summary>A window of Cue over the app: never the front app, not in the picture, and a click goes through it.</summary>
    public static Task<(bool Ok, string Note)> OwnOverlay(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var bounds = (await Eyes.LookAsync(false, default)).Bounds;
        System.Windows.Window? overlay = null;
        var thread = new Thread(() =>
        {
            overlay = new System.Windows.Window
            {
                WindowStyle = System.Windows.WindowStyle.None, AllowsTransparency = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, ResizeMode = System.Windows.ResizeMode.NoResize,
                Background = System.Windows.Media.Brushes.Lime, Left = 0, Top = 0, Width = System.Windows.SystemParameters.PrimaryScreenWidth, Height = System.Windows.SystemParameters.PrimaryScreenHeight,
            };
            overlay.Show();
            System.Windows.Threading.Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try
        {
            // It is there when it can be seen. WPF's own word for that comes when nothing else is to do, which on a busy server took up to 10 seconds.
            static bool Lime()
            {
                using var one = new System.Drawing.Bitmap(1, 1);
                using (var g = System.Drawing.Graphics.FromImage(one)) g.CopyFromScreen(300, 300, 0, 0, one.Size);
                return one.GetPixel(0, 0) is { R: 0, G: 255, B: 0 };
            }
            if (!await Rig.UntilAsync(Lime, 20)) return (false, "the window over the app did not come up in 20 seconds");
            await Task.Delay(300);
            var state = await Eyes.LookAsync(false, default);
            var picture = await Picture(outDir, "under-overlay.jpg", false);
            var pink = picture is not null && Find(picture) is not null;
            var button = state.Controls.FirstOrDefault(c => c.Label == "Press me");
            var result = button is null ? StepResult.Miss("no button") : await Hands.DoAsync(new Step.Click(button.N, "Press me"), state, null, default);
            var title = await TitleUntil(hwnd, "clicked");
            return (state.Handle == hwnd && pink && result.Ok && title.Contains("clicked", StringComparison.Ordinal), $"front is {state.App}, the page shows in the picture: {pink}, {result.Fact}, title \"{title}\"");
        }
        finally { overlay?.Dispatcher.InvokeShutdown(); }
    });

    /// <summary>
    /// A window that answers nothing: reading, settling, seeing and clicking all come back in time and say so. The program
    /// sleeps with Thread.Sleep: Start-Sleep lets PowerShell go on answering, which is no hang at all.
    /// </summary>
    public static async Task<(bool Ok, string Note)> HungApp(string outDir)
    {
        const string script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object System.Windows.Forms.Form; $f.Text = 'Cue hung window'; $f.Width = 500; $f.Height = 400; $f.Show(); $f.Activate(); [System.Windows.Forms.Application]::DoEvents(); [System.Threading.Thread]::Sleep(60000)";
        using var process = Process.Start(new ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-WindowStyle", "Hidden", "-Command", script }, UseShellExecute = false })!;
        try
        {
            var hwnd = await Until(() => Windows().FirstOrDefault(w => w.Title == "Cue hung window").Hwnd, 30_000);
            if (hwnd == 0) return (false, "the test window did not open");
            Raise.To(hwnd, default);
            // It shows itself a moment before it stops answering, and an app that stops in the middle of a read is another case.
            await Task.Delay(1000);
            var notes = new List<string>();
            var ok = true;
            // Windows itself calls a window hung after five seconds. Before that Cue has to find out alone, and gives an app
            // that is only busy half a second to answer. From then on it does not wait for it at all; the rest is the list of windows.
            for (int i = 0; i < 2; i++)
            {
                var clock = Stopwatch.StartNew();
                var state = await Eyes.LookAsync(true, default);
                var look = clock.ElapsedMilliseconds;
                clock.Restart();
                var pressed = await Hands.DoAsync(new Step.Key(["enter"]), state, null, default);
                var key = clock.ElapsedMilliseconds;
                clock.Restart();
                await Eyes.SettleAsync(false, TimeSpan.FromSeconds(1.5), default);
                var settle = clock.ElapsedMilliseconds;
                clock.Restart();
                await Eyes.SeeAsync(false, default);
                var see = clock.ElapsedMilliseconds;
                var good = state.Handle == hwnd && state is { Partial: true, Blocked: false } && see < 2700 && key < 1000 && settle < 2700 && (i == 0 ? look < 800 : look < 450 && !pressed.Ok);
                ok &= good;
                notes.Add($"{(good ? "" : "WRONG ")}after {(i == 0 ? "a moment" : "7 s")}: front {(state.Handle == hwnd ? "is it" : $"is {state.App}")}, read {look} ms, key {key} ms ({pressed.Fact}), settle {settle} ms, picture {see} ms");
                if (i == 0) await Task.Delay(6500);
            }
            return (ok, string.Join("; ", notes));
        }
        finally { Kill(process.Id); }
    }

    /// <summary>
    /// A window that is there but takes two seconds until it says anything, answers once and stops again, as the first Explorer window
    /// after a start does: Cue keeps looking and then finds the button. That nobody waits for a window that hung later is a matter of HungApp.
    /// </summary>
    public static async Task<(bool Ok, string Note)> SlowToSayWhatIsInIt(string outDir)
    {
        Sink(outDir);
        var id = "cue-check-" + Guid.NewGuid().ToString("N");
        using var go = new EventWaitHandle(false, EventResetMode.ManualReset, id + "-go");
        using var slept = new EventWaitHandle(false, EventResetMode.ManualReset, id + "-slept");
        var script = $$"""
            Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing -TypeDefinition @'
            using System.Threading; using System.Windows.Forms;
            public class LateButton : Button
            {
                static readonly EventWaitHandle go = EventWaitHandle.OpenExisting("{{id}}-go"), slept = EventWaitHandle.OpenExisting("{{id}}-slept");
                static int naps;
                protected override void WndProc(ref Message m)
                {
                    if (m.Msg == 0x3D && naps < 2 && go.WaitOne(0)) { if (++naps == 2) slept.Set(); Thread.Sleep(naps == 1 ? 2000 : 1000); }
                    base.WndProc(ref m);
                }
            }
            '@
            $f = New-Object System.Windows.Forms.Form; $f.Text = 'Cue slow window'; $f.Width = 500; $f.Height = 400
            $b = New-Object LateButton; $b.Text = 'Save the day'; $b.Width = 200; $b.Height = 60; $b.Left = 100; $b.Top = 100
            $f.Controls.Add($b); [System.Windows.Forms.Application]::Run($f)
            """.ReplaceLineEndings("\r\n");
        using var process = Process.Start(new ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-WindowStyle", "Hidden", "-EncodedCommand", Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script)) }, UseShellExecute = false })!;
        try
        {
            var hwnd = await Until(() => Windows().FirstOrDefault(w => w.Title == "Cue slow window").Hwnd, 40_000);
            if (hwnd == 0 || !await Front(hwnd)) return (false, "the test window did not open");
            await Task.Delay(800);
            go.Set();
            var clock = Stopwatch.StartNew();
            var state = await Eyes.SettleAsync(true, TimeSpan.FromSeconds(3), default);
            var ms = clock.ElapsedMilliseconds;
            var there = state.Controls.Any(c => c is { Role: "button", Label: "Save the day" });
            return (state.Handle == hwnd && slept.WaitOne(0) && there && ms is > 2700 and < 6000, $"{(slept.WaitOne(0) ? "it was busy twice" : "IT WAS NOT BUSY TWICE, so this says nothing")}; after {ms} ms {state.Controls.Count} controls, the button is {(there ? "" : "not ")}there");
        }
        finally { Kill(process.Id); }
    }

    // ---- what a day with real apps brings ---------------------------------------------------------------------------

    /// <summary>
    /// A page as big as a mailbox: 500 rows with a box, a star, a link and buttons each. Everything on screen is read in time,
    /// the short question finds the same controls as the long one, and the note says what each costs.
    /// </summary>
    public static Task<(bool Ok, string Note)> BigPage(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        List<double> times = [];
        ScreenState state = ScreenState.None;
        for (int i = 0; i < 5; i++) { state = await Eyes.LookAsync(false, default); times.Add(state.ReadMs); }
        var text = await Eyes.LookAsync(true, default);
        await File.WriteAllTextAsync(Path.Combine(outDir, "big-page.txt"), string.Join("\n", state.Controls.Select(c => $"{c.N} {c.Role} \"{c.Label}\" {c.On} {c.Value}")) + "\n\n" + text.Text);
        var missing = new List<string>();
        foreach (var (role, label) in new[] { ("button", "Compose"), ("search", "Search mail"), ("button", "Archive"), ("link", "Inbox"), ("row", "Sender 1,"), ("checkbox", "Select 1"), ("button", "Star 1"), ("link", "Subject 1 "), ("row", "Sender 9,"), ("tab", "Promotions") })
            if (!state.Controls.Any(c => c.Role == role && c.Label.StartsWith(label, StringComparison.Ordinal))) missing.Add($"{role} {label}");
        if (state.Controls.Any(c => c.Label.StartsWith("Subject 300 ", StringComparison.Ordinal))) missing.Add("(a row far below was listed)");
        if (text.Text?.Contains("The first words of mail 3 ") != true) missing.Add("text");
        // Both questions on the same window, with as much time as they want.
        var (a, b, longMs, shortMs) = await Worker.Run("compare", () =>
        {
            var uia = new Uia(20_000);
            var root = uia.Root(hwnd)!;
            var frame = ScreenNative.Bounds(hwnd);
            List<string> Names(bool web, out long ms)
            {
                var clock = Stopwatch.StartNew();
                var nodes = uia.Ask(root, false, web) ?? [];
                ms = clock.ElapsedMilliseconds;
                for (int i = 0; i < nodes.Count; i++) nodes[i].Order = i;
                uia.NameTheNameless(nodes, () => false);
                return [.. Choose.Pick(nodes, frame, 1, 2000).Controls.Select(c => $"{c.Role} {c.Label} {c.Value} {c.On} {c.Box.X:0} {c.Box.Y:0}")];
            }
            Names(true, out _);
            var one = Names(false, out var ms1);
            var two = Names(true, out var ms2);
            return (one, two, ms1, ms2);
        });
        var lost = a.Except(b).ToList();
        var more = b.Except(a).ToList();
        var ok = missing.Count == 0 && !state.Partial && times.Order().ElementAt(2) < Eyes.HardMs && a.Count > 50 && lost.Count == 0;
        return (ok, $"{state.Controls.Count} controls{(state.Partial ? ", PARTIAL" : "")}, reads {string.Join(", ", times.Select(t => $"{t:0}"))} ms, with text {text.ReadMs:0} ms ({text.Text?.Length ?? 0} characters); long question {longMs} ms for {a.Count}, short one {shortMs} ms for {b.Count}"
            + (lost.Count > 0 ? "; LOST: " + string.Join(" / ", lost.Take(8)) : "") + (more.Count > 0 ? "; ONLY THE SHORT ONE: " + string.Join(" / ", more.Take(8)) : "") + (missing.Count > 0 ? "; missing: " + string.Join(", ", missing) : ""));
    }, MailPage, "Compose");

    /// <summary>A day of talking is hundreds of reads. The memory they need has to come back.</summary>
    public static Task<(bool Ok, string Note)> ManyReads(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var reads = 0;
        async Task<(double Mb, int Handles, int Waiting, int Reads)> After(int more, int seconds)
        {
            for (var clock = Stopwatch.StartNew(); more > 0 && clock.Elapsed.TotalSeconds < seconds; more--) await Eyes.LookAsync(reads++ % 3 == 0, default);
            await Task.Delay(700);
            int Now() { using var me = Process.GetCurrentProcess(); return me.HandleCount; }
            // A thread that has ended keeps its handle until the collector comes by. Only what is left after that is a leak.
            var before = Now();
            for (var i = 0; i < 2; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
            var left = Now();
            using var me = Process.GetCurrentProcess();
            return (me.PrivateMemorySize64 / 1048576.0, left, before - left, reads);
        }
        var start = await After(30, 15);
        var middle = await After(80, 30);
        var clock = Stopwatch.StartNew();
        var end = await After(80, 30);
        return (end.Mb - middle.Mb < 60 && end.Handles - middle.Handles < 100, $"after {start.Reads}, {middle.Reads} and {end.Reads} reads: {start.Mb:0}, {middle.Mb:0}, {end.Mb:0} MB and {start.Handles}, {middle.Handles}, {end.Handles} handles, besides {start.Waiting}, {middle.Waiting}, {end.Waiting} that waited for the collector; {clock.ElapsedMilliseconds / Math.Max(1, end.Reads - middle.Reads)} ms a read");
    }, MailPage, "Compose");

    /// <summary>The editor of a mail or chat page, where Enter sends: words, emoji, several lines, and a new version of the selection. Nothing is sent, the clipboard comes back.</summary>
    public static Task<(bool Ok, string Note)> RichEditor(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        await Sta(() => { System.Windows.Clipboard.SetText("what the owner copied"); return true; });
        var notes = new List<string>();
        var ok = true;
        async Task Do(string want, Func<ScreenState, Step> plan)
        {
            var state = await LookAwake(hwnd);
            var clock = Stopwatch.StartNew();
            var result = await Hands.DoAsync(plan(state), state, null, default);
            var ms = clock.ElapsedMilliseconds;
            var title = await TitleUntil(hwnd, want);
            var good = result.Ok && title.Contains(want, StringComparison.Ordinal);
            ok &= good;
            notes.Add($"{(good ? "" : "WRONG ")}{result.Fact} ({ms} ms){(good ? "" : $", title \"{title}\"")}");
        }
        static int At(ScreenState s, string label) => s.Controls.FirstOrDefault(c => c.Label.StartsWith(label, StringComparison.Ordinal))?.N ?? 999;

        await Do("body=[Hi Ana 👩‍💻, ok?]", s => new Step.Type(At(s, "Message body"), "Hi Ana 👩‍💻, ok?"));
        await Do("body=[Hi Ana 👩‍💻, ok?|One.|Two.]", s => new Step.Type(At(s, "Message body"), "\nOne.\nTwo."));
        await Do("body=[Hi Ana", s => new Step.Key(["ctrl", "a"]));
        var before = await Eyes.LookAsync(false, default);
        await Do("body=[Dear Ana,|it is done, and here is a line that is long enough to be pasted.]", _ => new Step.Write("Dear Ana,\nit is done, and here is a line that is long enough to be pasted.\n"));
        // Suggestions that come late, one of them clicked.
        await Do("city=Ber.", s => new Step.Type(At(s, "City"), "Ber"));
        var open = await Eyes.SettleAsync(false, TimeSpan.FromSeconds(2), default);
        await Do("city=Berlin.", _ => new Step.Click(At(open, "Berlin"), "Berlin"));
        await Do("city=Rome.", s => new Step.Type(At(s, "City"), "Rome"));
        await Do("quantity=12.", s => new Step.Type(At(s, "Quantity"), "12"));
        await Do("zoom=70.", s => new Step.Type(At(s, "Zoom"), "70"));
        // The list of a drop-down is a window of its own.
        var form = await Eyes.LookAsync(false, default);
        await Hands.DoAsync(new Step.Click(At(form, "Size"), "Size"), form, null, default);
        open = await Eyes.SettleAsync(false, TimeSpan.FromSeconds(2), default);
        await Picture(outDir, "drop-down.jpg", false);
        await Do("size=Large.", _ => new Step.Click(At(open, "Large"), "Large"));
        var clip = await Sta(System.Windows.Clipboard.GetText);
        ok &= clip == "what the owner copied" && before.Selection?.Contains("Two.") == true;
        return (ok, string.Join("; ", notes) + $"; selection \"{Line(before.Selection ?? "none")}\"; clipboard \"{Line(clip)}\"");
    }, EditorPage, "Message body");

    // ---- forms -----------------------------------------------------------------------------------------------------

    /// <summary>Carries out one step after the other in a window that writes into its title what it was told, and says what went wrong.</summary>
    private sealed class Trial(nint hwnd)
    {
        public bool Ok { get; private set; } = true;
        private readonly List<string> notes = [];
        public string Notes => string.Join("; ", notes);

        /// <param name="want">What the title says afterwards. Null: the step has to change nothing.</param>
        public async Task<StepResult> Do(string? want, Func<ScreenState, Step> plan, bool works = true, Func<StepResult, bool>? also = null)
        {
            var state = await LookAwake(hwnd);
            var before = TitleOf(hwnd);
            var lists = Eyes.Front()?.Popups().Count ?? 0;
            // A list that a page draws itself is no window: its entries stand among the controls.
            static int Entries(ScreenState s) => s.Controls.Count(c => c.Role is "listitem" or "menuitem");
            var clock = Stopwatch.StartNew();
            // What the parts say about themselves, for a step that went wrong or took long.
            var (result, log) = await Logged(() => Hands.DoAsync(plan(state), state, null, default));
            var ms = clock.ElapsedMilliseconds;
            var told = $", log: {log}";
            // A step that works has a few hundred milliseconds, a wrong name may cost as long as a page can take to bring its list.
            var quick = ms < (works ? 2500 : 3200);
            if (want is null) await Task.Delay(300);
            var title = want is null ? TitleOf(hwnd) : await TitleUntil(hwnd, want);
            // The list of a browser needs a moment to fade.
            var closed = await Rig.UntilAsync(() => (Eyes.Front()?.Popups().Count ?? 0) <= lists, 3);
            for (var n = 0; n < 5; n++) if (Entries(await LookAwake(hwnd)) <= Entries(state)) break; else if (n == 4) closed = false; else await Task.Delay(200);
            Say(result.Ok == works && closed && quick && (want is null ? title == before : title.Contains(want, StringComparison.Ordinal)) && also?.Invoke(result) != false,
                $"{result.Fact} ({ms} ms){(closed ? "" : ", A LIST IS STILL OPEN")}{(quick ? "" : ", TOO SLOW")}{(ms > 900 ? told : "")}", $"title \"{title}\", wanted {(want is null ? "no change" : $"\"{want}\"")}{(result.Data is { } data ? $", names \"{Line(data)}\"" : "")}{(ms > 900 ? "" : told)}");
            return result;
        }

        /// <summary>What is on the screen, and that one control shows this.</summary>
        public async Task Shows(string label, string value, string role = "popup")
        {
            var (state, log) = await Logged(() => LookAwake(hwnd));
            var control = state.Controls.FirstOrDefault(c => c.Label == label);
            // A window that has only just come up can be so slow on the test machines that a look runs out of time before it asks what is chosen.
            var looks = 1;
            for (; looks < 4 && control is not null && string.IsNullOrEmpty(control.Value); looks++)
            {
                await Task.Delay(500);
                (state, log) = await Logged(() => LookAwake(hwnd));
                control = state.Controls.FirstOrDefault(c => c.Label == label);
            }
            Say(control?.Role == role && control.Value == value, $"{label} shows {value}{(looks > 1 ? $" at look {looks}" : "")}", $"{(control is null ? "not there" : $"{control.Role} = {control.Value ?? "nothing"}")}; all: {string.Join(", ", state.Controls.Select(c => $"{c.Role} \"{c.Label}\" = {c.Value}"))}; log: {log}");
        }

        private static async Task<(T Result, string Log)> Logged<T>(Func<Task<T>> work)
        {
            var lines = new System.Collections.Concurrent.ConcurrentQueue<string>();
            var sink = Log.Sink;
            Log.Sink = line => { sink?.Invoke(line); lines.Enqueue(line.Length > 13 ? line[13..] : line); };
            try { return (await work(), string.Join(" / ", lines.Take(14))); }
            finally { Log.Sink = sink; }
        }

        public void Say(bool good, string what, string wrong)
        {
            Ok &= good;
            notes.Add(good ? what : $"WRONG {what} [{wrong}]");
        }
    }

    private static int Nr(ScreenState s, string label) => s.Controls.FirstOrDefault(c => c.Label == label)?.N ?? 999;
    private static Func<ScreenState, Step> Pick(string label, string option) => s => new Step.Pick(Nr(s, label), option);
    private static Func<ScreenState, Step> Tick(string label, bool on = true) => s => new Step.Check(Nr(s, label), label, on);
    private static Func<ScreenState, Step> Into(string label, string text) => s => new Step.Type(Nr(s, label), text);

    /// <summary>The browser's own drop-downs: a short one, one of 250 in groups, one that is filled only after another was chosen, names that are not there.</summary>
    public static Task<(bool Ok, string Note)> PickInSelects(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var t = new Trial(hwnd);
        await t.Do("country=Canada.", Pick("Country", "Canada"), also: r => r.Fact == "chose \"Canada\" in \"Country\"");
        // It gets its entries half a second after the country was chosen.
        await t.Do("state=Quebec.", Pick("State", "quebec"));
        await t.Do(null, Pick("Country", "canada"), also: r => r.Fact == "\"Country\" is already \"Canada\"");
        await t.Do(null, Pick("Country", "USA"), works: false, also: r => r.Data == "Choose...\nCanada\nChile\nCôte d’Ivoire\nUnited Kingdom\nUnited States");
        await t.Do(null, Pick("Country", "United"), works: false, also: r => r.Fact.Contains("is not in", StringComparison.Ordinal) && r.Data?.Contains("United States", StringComparison.Ordinal) == true);
        await t.Do(null, Pick("Country", "Atlantis"), works: false, also: r => r.Fact.Contains("greyed out", StringComparison.Ordinal));
        await t.Do("country=United States.", Pick("Country", "United States"));
        await t.Do("country=Côte d’Ivoire.", Pick("Country", "Cote d'Ivoire"));
        // A page that puts its old choice back: something changed, and it is not what was asked for.
        await t.Do(null, Pick("Plan", "Premium"), works: false);
        await t.Do("town=Town 203.", Pick("Town", "Town 203"));
        await t.Do("town=Town 4.", Pick("Town", "Town 4"));
        await t.Do(null, Pick("Town", "Paris"), works: false, also: r => r.Data?.Contains("more)", StringComparison.Ordinal) == true);
        var now = await Eyes.LookAsync(false, default);
        t.Say(now.Controls.FirstOrDefault(c => c.Label == "Town") is { Role: "popup", Value: "Town 4" }, "the list shows Town 4", Some(now));
        await Picture(outDir, "selects.jpg", false);
        return (t.Ok, t.Notes);
    }, PickPage, "Country");

    /// <summary>
    /// Drop-downs that a page draws itself: entries that listen to the press, only to the letting go, or to the click; a list that arrives
    /// late; a button that opens one; and a field with suggestions.
    /// </summary>
    public static Task<(bool Ok, string Note)> PickInDrawnLists(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var t = new Trial(hwnd);
        var first = await Eyes.LookAsync(false, default);
        t.Say(first.Controls.FirstOrDefault(c => c.Label == "Department") is { Role: "popup", Value: "Select..." }, "Department shows Select...", Some(first));
        await t.Do("department=Finance.", Pick("Department", "Finance"));
        // Its name ends with what it shows, so it has another name now.
        await t.Do("department=Legal.", Pick("Department", "Legal"));
        await t.Do("office=Berlin.", Pick("Office", "Berlin"));
        await t.Do(null, Pick("Team", "Blue"), works: false, also: r => r.Data == "Blue team\nRed team");
        await t.Do("team=Blue team.", Pick("Team", "Blue team"));
        // A button does not show what was chosen at it, and then the hands do not claim it.
        await t.Do("floor=Third.", Pick("Floor", "Third"), also: r => r.Fact.StartsWith("pressed", StringComparison.Ordinal) && r.Moved);
        await Task.Delay(300);
        t.Say(TitleOf(hwnd).Contains("floor=Third. press 1 ", StringComparison.Ordinal), "one press", TitleOf(hwnd));
        // The entry of a menu does something, and the menu takes its time to go: one press, not two.
        await t.Do("copies=1.", Pick("Project", "Duplicate"), also: r => r.Moved);
        await Task.Delay(900);
        t.Say(TitleOf(hwnd).Contains("copies=1.", StringComparison.Ordinal), "one copy", TitleOf(hwnd));
        await t.Do(null, Pick("Department", "Magic"), works: false, also: r => r.Data == "Engineering\nFinance\nLegal");
        await t.Do("city=Ber.", Pick("City", "Ber"), works: false, also: r => r.Data == "Berlin\nBergen\nBern");
        // The page answers twice, for "Berl" and for "Berlin", and the second answer draws the list again after the choice.
        await t.Do("city=Berlin.", Pick("City", "Berlin"), also: r => r.Fact.StartsWith("chose", StringComparison.Ordinal));
        await t.Do("city=Zzz.", Pick("City", "Zzz"), also: r => r.Fact.Contains("no suggestions", StringComparison.Ordinal));
        await t.Do(null, Pick("Do nothing", "Finance"), works: false);
        // Last, because the question stays.
        await t.Do("asks.", Pick("Project", "Archive"), also: r => r.Moved);
        await Picture(outDir, "drawn-lists.jpg", false);
        return (t.Ok, t.Notes);
    }, PickPage, "Country");

    /// <summary>Boxes, some ticked already, a switch, radio buttons and a list where several can be chosen get the state that was asked for, once and again.</summary>
    public static Task<(bool Ok, string Note)> TickBoxes(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var t = new Trial(hwnd);
        await t.Do("boxes=Laptop+Phone+Lunch.", Tick("Phone"));
        await t.Do(null, Tick("Laptop"), also: r => r.Fact.Contains("already on", StringComparison.Ordinal));
        await t.Do(null, Tick("Monitor", false), also: r => r.Fact.Contains("already off", StringComparison.Ordinal));
        await t.Do("boxes=Laptop+Phone.", Tick("Lunch", false));
        await t.Do("alerts=true.", Tick("Alerts"));
        await t.Do("alerts=false.", Tick("Alerts", false));
        await t.Do("contract=Part-time.", Tick("Part-time"));
        await t.Do(null, Tick("Part-time", false), works: false);
        await t.Do("languages=French.", Tick("French"));
        await t.Do("languages=French+Spanish.", Tick("Spanish"));
        await t.Do("languages=Spanish.", Tick("French", false));
        await t.Do(null, Tick("Done here"), works: false);
        // A switch that waits for its server: pressed once, and not reported as done before it is.
        await t.Do("sync=true 1.", Tick("Sync"), works: false, also: r => r.Fact.Contains("not changed yet", StringComparison.Ordinal));
        await Task.Delay(600);
        await t.Do(null, Tick("Sync"), also: r => r.Fact.Contains("already on", StringComparison.Ordinal));
        // The list Claude saw is old: somebody ticked it since. It must not be undone.
        var old = await Eyes.LookAsync(false, default);
        await Hands.DoAsync(new Step.Click(Nr(old, "Monitor"), "Monitor"), old, null, default);
        await TitleUntil(hwnd, "Monitor");
        var stale = await Hands.DoAsync(new Step.Check(Nr(old, "Monitor"), "Monitor"), old, null, default);
        await Task.Delay(200);
        t.Say(stale.Ok && TitleOf(hwnd).Contains("boxes=Laptop+Phone+Monitor.", StringComparison.Ordinal), stale.Fact, TitleOf(hwnd));
        // Last, because the question stays.
        await t.Do("asks.", Tick("Everything"), also: r => r.Moved);
        return (t.Ok, t.Notes);
    }, BoxPage, "Laptop");

    /// <summary>Date and time fields take a date however it is written, show it as one field, and say so when they did not understand.</summary>
    public static Task<(bool Ok, string Note)> FillDates(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var t = new Trial(hwnd);
        var empty = await Eyes.LookAsync(false, default);
        t.Say(empty.Controls.Count(c => c.Label.Contains("Start date", StringComparison.Ordinal)) == 1 && empty.Controls.FirstOrDefault(c => c.Label == "Start date") is { Role: "field", Value: null }, "one empty field", string.Join(", ", empty.Controls.Select(c => $"{c.Role} \"{c.Label}\"")));
        await t.Do("start=2027-03-09.", Into("Start date", "2027-03-09"));
        await t.Do("start=2026-12-24.", Into("Start date", "Dec 24, 2026"));
        // The field shows the month first here, as on the owner's PC.
        await t.Do("start=2027-03-04.", Into("Start date", "03/04/2027"));
        await t.Do(null, Into("Start date", "03/04/27"), works: false, also: r => r.Fact.Contains("2026-12-24", StringComparison.Ordinal));
        await t.Do("start=2026-12-24.", Into("Start date", "12/24/2026"));
        await t.Do("time=14:45.", Into("Start time", "14:45"));
        await t.Do("time=00:05.", Into("Start time", "12:05 am"));
        await t.Do("exact=14:30:45.", Into("Exact time", "14:30:45"));
        await t.Do(null, Into("Start time", "14:30:45"), works: false, also: r => r.Fact.Contains("no seconds", StringComparison.Ordinal));
        await t.Do("when=2027-03-09T14:45.", Into("Meeting", "2027-03-09 14:45"));
        var full = await Eyes.LookAsync(false, default);
        string Of(string label) => full.Controls.FirstOrDefault(c => c.Label == label)?.Value ?? "nothing";
        t.Say(Of("Start date") == "2026-12-24" && Of("Start time") == "00:05" && Of("Meeting") == "2027-03-09 14:45", $"shown as {Of("Start date")}, {Of("Start time")}, {Of("Meeting")}", "not what was typed");
        await t.Do("start=.", Into("Start date", ""));
        await t.Do("seats=12.", Into("Seats", "12"));
        await t.Do("seats=.", Into("Seats", "many"), works: false);
        await t.Do("name=Ann.", Into("Name", "Ann"));
        await Picture(outDir, "dates.jpg", false);
        return (t.Ok, t.Notes);
    }, BoxPage, "Laptop");

    /// <summary>Drop-downs, a box and a list of a WPF program, whose long lists only hold the entries that show.</summary>
    public static Task<(bool Ok, string Note)> PickInWpf(string outDir) => WithScript(outDir, "Cue wpf window", """
        Add-Type -AssemblyName PresentationFramework
        $w = [Windows.Markup.XamlReader]::Parse('<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Title="Cue wpf window" Width="520" Height="520"><StackPanel Margin="20">
          <ComboBox Name="fruit" AutomationProperties.Name="Fruit" Margin="6" MaxDropDownHeight="220"><ComboBox.ItemsPanel><ItemsPanelTemplate><VirtualizingStackPanel/></ItemsPanelTemplate></ComboBox.ItemsPanel></ComboBox>
          <ComboBox Name="colour" AutomationProperties.Name="Colour" IsEditable="True" Margin="6"><ComboBoxItem>Red</ComboBoxItem><ComboBoxItem>Green</ComboBoxItem></ComboBox>
          <CheckBox Name="later" IsThreeState="True" Margin="6">Later</CheckBox>
          <ListBox Name="days" SelectionMode="Multiple" Margin="6"><ListBoxItem>Monday</ListBoxItem><ListBoxItem>Tuesday</ListBoxItem><ListBoxItem>Friday</ListBoxItem></ListBox></StackPanel></Window>')
        $fruit = $w.FindName('fruit'); $colour = $w.FindName('colour'); $later = $w.FindName('later'); $days = $w.FindName('days')
        1..200 | ForEach-Object { [void]$fruit.Items.Add("Item $_") }
        $fruit.SelectedIndex = 0
        $fruit.Add_SelectionChanged({ $w.Title = "Cue wpf window: fruit=$($fruit.SelectedItem)." })
        $says = { $w.Title = "Cue wpf window: colour=$($colour.SelectedItem.Content). text=$($colour.Text)." }
        $colour.Add_SelectionChanged($says)
        $colour.AddHandler([System.Windows.Controls.Primitives.TextBoxBase]::TextChangedEvent, [System.Windows.Controls.TextChangedEventHandler]$says)
        $tell = { $w.Title = "Cue wpf window: later=$($later.IsChecked)." }
        $later.Add_Checked($tell); $later.Add_Unchecked($tell); $later.Add_Indeterminate($tell)
        $days.Add_SelectionChanged({ $w.Title = "Cue wpf window: days=$(@($days.SelectedItems | ForEach-Object { $_.Content }) -join '+')." })
        [void]$w.ShowDialog()
        """, async hwnd =>
    {
        var t = new Trial(hwnd);
        await t.Shows("Fruit", "Item 1");
        await t.Do("fruit=Item 3.", Pick("Fruit", "Item 3"));
        await t.Do("fruit=Item 150.", Pick("Fruit", "Item 150"));
        await t.Do("fruit=Item 77.", Pick("Fruit", "item 77"));
        await t.Do(null, Pick("Fruit", "Pear"), works: false, also: r => r.Data?.Contains("Item 12", StringComparison.Ordinal) == true);
        await t.Do("colour=Green.", Pick("Colour", "Green"));
        // It takes any text, so it is a field, and what is typed there is no choice from its list.
        await t.Shows("Colour", "Green", "field");
        await t.Do("text=Purple.", Into("Colour", "Purple"));
        await t.Do("later=True.", Tick("Later"));
        // On, then neither, then off.
        await t.Do("later=False.", Tick("Later", false));
        await t.Do("days=Monday.", Tick("Monday"));
        await t.Do("days=Monday+Friday.", Tick("Friday"));
        await t.Do("days=Friday.", Tick("Monday", false));
        await t.Shows("Fruit", "Item 77");
        return (t.Ok, t.Notes);
    });

    /// <summary>The same with the old controls of Windows, whose list is a window of its own.</summary>
    public static Task<(bool Ok, string Note)> PickInWinForms(string outDir) => WithScript(outDir, "Cue forms window", """
        Add-Type -AssemblyName System.Windows.Forms, System.Drawing
        $f = New-Object System.Windows.Forms.Form; $f.Text = 'Cue forms window'; $f.Width = 520; $f.Height = 420
        $fruit = New-Object System.Windows.Forms.ComboBox; $fruit.DropDownStyle = 'DropDownList'; $fruit.AccessibleName = 'Fruit'; $fruit.Left = 30; $fruit.Top = 30; $fruit.Width = 220
        1..60 | ForEach-Object { [void]$fruit.Items.Add("Item $_") }
        $fruit.SelectedIndex = 0
        $colour = New-Object System.Windows.Forms.ComboBox; $colour.AccessibleName = 'Colour'; $colour.Left = 30; $colour.Top = 90; $colour.Width = 220; [void]$colour.Items.AddRange(@('Red', 'Green', 'Blue'))
        $news = New-Object System.Windows.Forms.CheckBox; $news.Text = 'News'; $news.Left = 30; $news.Top = 150; $news.Checked = $true
        $fruit.Add_SelectedIndexChanged({ $f.Text = "Cue forms window: fruit=$($fruit.SelectedItem)." })
        $says = { $f.Text = "Cue forms window: colour=$($colour.SelectedItem). text=$($colour.Text)." }
        $colour.Add_SelectedIndexChanged($says); $colour.Add_TextChanged($says)
        $news.Add_CheckedChanged({ $f.Text = "Cue forms window: news=$($news.Checked)." })
        $note = New-Object System.Windows.Forms.TextBox; $note.AccessibleName = 'Note'; $note.Text = 'old words'; $note.Left = 30; $note.Top = 210; $note.Width = 220
        $note.Add_TextChanged({ $f.Text = "Cue forms window: note=$($note.Text)." })
        $f.Controls.AddRange(@($fruit, $colour, $news, $note)); [System.Windows.Forms.Application]::Run($f)
        """, async hwnd =>
    {
        var t = new Trial(hwnd);
        await t.Shows("Fruit", "Item 1");
        await t.Do("fruit=Item 3.", Pick("Fruit", "Item 3"));
        await t.Do("fruit=Item 55.", Pick("Fruit", "Item 55"));
        await t.Do(null, Pick("Fruit", "Pear"), works: false, also: r => r.Data?.Contains("Item 12", StringComparison.Ordinal) == true);
        await t.Shows("Fruit", "Item 55");
        await t.Do("colour=Green.", Pick("Colour", "green"), also: r => r.Took == "Green");
        await t.Shows("Colour", "Green", "field");
        await t.Do("text=Purple.", Into("Colour", "Purple"));
        await t.Shows("Colour", "Purple", "field");
        await t.Do("colour=Red.", Pick("Colour", "Red"));
        await t.Do("text=.", Into("Colour", ""));
        await t.Do("note=new ones.", Into("Note", "new ones"));
        await t.Do(null, Pick("Fruit", "item 55"), also: r => r.Fact.Contains("already", StringComparison.Ordinal));
        await t.Do(null, Tick("News"));
        await t.Do("news=False.", Tick("News", false));
        return (t.Ok, t.Notes);
    });

    /// <summary>A window made by PowerShell, in a process of its own: Cue does not touch windows of its own process.</summary>
    internal static async Task<(bool Ok, string Note)> WithScript(string outDir, string title, string script, Func<nint, Task<(bool Ok, string Note)>> check)
    {
        Sink(outDir);
        using var process = Process.Start(new ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-STA", "-WindowStyle", "Hidden", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script.ReplaceLineEndings("\r\n"))) }, UseShellExecute = false })!;
        try
        {
            var hwnd = await Until(() => Windows().FirstOrDefault(w => w.Title.StartsWith(title, StringComparison.Ordinal) && (!Fence.On || Fence.Started(PidOf(w.Hwnd)))).Hwnd, 40_000);
            if (hwnd == 0 || !await Front(hwnd)) return (false, "the test window did not open");
            await Eyes.SettleAsync(false, TimeSpan.FromSeconds(3), default);
            return await check(hwnd);
        }
        catch (Exception e) when (e is not OperationCanceledException) { return (false, $"{e.GetType().Name}: {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("ScreenInputChecks"))?.Trim()}"); }
        finally { Kill(process.Id); }
    }

    /// <summary>A page that draws itself, like Google Docs: without a selection Cue says so, with one it reads the words, and the clipboard comes back.</summary>
    public static Task<(bool Ok, string Note)> DrawnPage(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        await Sta(() => { System.Windows.Clipboard.SetText("what the owner copied"); return true; });
        var state = await Eyes.LookAsync(false, default);
        var editor = state.Controls.FirstOrDefault(c => c.Label == "Document content");
        if (editor is null) return (false, "no editor: " + Some(state));
        await Hands.DoAsync(new Step.Click(editor.N, "Document content"), state, null, default);
        var none = await Eyes.LookAsync(true, default);
        await Hands.DoAsync(new Step.Key(["ctrl", "a"]), none, null, default);
        await Task.Delay(200);
        var all = await Eyes.LookAsync(true, default);
        var clip = await Sta(System.Windows.Clipboard.GetText);
        var ok = none.Selection is null && none.Text?.StartsWith("[This page is drawn", StringComparison.Ordinal) == true && all.Selection == "Words that only the picture shows.\nAnd a second line." && clip == "what the owner copied";
        return (ok, $"nothing selected: \"{Line(none.Selection ?? "none")}\", text \"{Line(none.Text ?? "none")}\" in {none.ReadMs:0} ms; selected: \"{Line(all.Selection ?? "none")}\" in {all.ReadMs:0} ms; clipboard \"{Line(clip)}\"");
    }, DrawnPageHtml, "Document content", "docs.google.com/document");

    /// <summary>
    /// A page that is nothing but a picture: its words are recognised on this PC, a click lands on the line, a line that has moved on is not
    /// clicked, and what a password field shows in the clear is not among the words. The times are in the note.
    /// </summary>
    public static Task<(bool Ok, string Note)> WordsInAPicture(string outDir) => WithEdge(outDir, (hwnd, _) => Recognised(outDir, hwnd, "words.jpg"), CanvasPageHtml, "Password");
    /// <summary>The same at 150 percent.</summary>
    public static Task<(bool Ok, string Note)> WordsInALargerPicture(string outDir) => WithEdge(outDir, (hwnd, _) => Recognised(outDir, hwnd, "words-150.jpg"), CanvasPageHtml, "Password", options: "--force-device-scale-factor=1.5");

    private static async Task<(bool Ok, string Note)> Recognised(string outDir, nint hwnd, string picture)
    {
        await Picture(outDir, picture, false);
        if (!Recogniser.There) return (true, "NOT CHECKED: Windows has no text recognition for the languages of this machine");
        var t = new List<string>();
        var ok = true;
        void Say(bool good, string what) { ok &= good; t.Add((good ? "" : "WRONG ") + what); }
        string All(ScreenState s) => string.Join(" | ", s.Drawn.Select(c => $"{c.N} {c.Label}"));

        // The very first one loads the recognition, and may come too late for its read. The next has it.
        var first = await Eyes.LookAsync(false, default);
        await Task.Delay(1500);
        var state = await Eyes.LookAsync(false, default);
        Say(state.Drawn.Any(c => c.Label == "Quarterly plan") && state.Drawn.Any(c => c.Label == "Insert"), $"first read {first.ReadMs:0} ms with {first.Drawn.Count} lines, second {state.ReadMs:0} ms: {All(state)}");
        Say(state.Drawn.Count > 0 && state.Drawn[0].N == state.Controls.Count + 1 && state.Drawn.All(c => state.Find(c.N) == c), "numbered on from the controls");
        Say(!All(state).Contains("hunter", StringComparison.OrdinalIgnoreCase), "nothing of the password");
        // Another picture each time, so none of these is remembered.
        var times = new List<double>();
        for (int i = 0; i < 4; i++) { await Hands.DoAsync(new Step.Key(["f8"]), state, null, default); await Task.Delay(300); state = await Eyes.LookAsync(false, default); times.Add(state.ReadMs); Say(state.Drawn.Count > 0, $"read {i + 1}: {state.Drawn.Count} lines"); }
        Say(times.Max() < 800, "reads with new pictures: " + string.Join(", ", times.Select(m => $"{m:0} ms")));

        if (state.Drawn.FirstOrDefault(c => c.Label == "Insert") is not { } insert) return (false, string.Join("; ", t));
        var clock = Stopwatch.StartNew();
        var clicked = await Hands.DoAsync(new Step.Click(insert.N, "Insert"), state, null, default);
        var ms = clock.ElapsedMilliseconds;
        var title = await TitleUntil(hwnd, "hit=insert");
        Say(clicked.Ok && title.Contains("hit=insert", StringComparison.Ordinal), $"{clicked.Fact} in {ms} ms, title \"{title}\"");
        // F9 moves everything down by 90, as a page that has scrolled.
        await Hands.DoAsync(new Step.Key(["f9"]), state, null, default);
        await Task.Delay(300);
        var gone = await Hands.DoAsync(new Step.Click(insert.N, "Insert"), state, null, default);
        Say(!gone.Ok, $"after scrolling: {gone.Fact}");
        return (ok, string.Join("; ", t));
    }

    /// <summary>A page that describes itself, and Notepad with nothing in it: no picture is recognised for them.</summary>
    public static Task<(bool Ok, string Note)> NoWordsWhereNoneAreNeeded(string outDir) => WithEdge(outDir, async (_, _) =>
    {
        var state = await Eyes.LookAsync(true, default);
        return (state.Drawn.Count == 0, $"{state.Drawn.Count} lines, {state.ReadMs:0} ms: {string.Join(" | ", state.Drawn.Select(c => c.Label))}");
    });

    /// <summary>At 150 percent, as on the owner's laptop: what is read, clicked, typed and pointed at is still in the right place.</summary>
    public static Task<(bool Ok, string Note)> LargerPage(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var state = await LookAwake(hwnd);
        var button = state.Controls.First(c => c.Label == "Press me");
        var clicked = await Hands.DoAsync(new Step.Click(button.N, "Press me"), state, null, default);
        var one = await TitleUntil(hwnd, "clicked");
        var typed = await Hands.DoAsync(new Step.Type(state.Controls.First(c => c.Label == "Full name").N, "Ada"), state, null, default);
        var two = await TitleUntil(hwnd, "name=Ada.");
        var picture = await Picture(outDir, "window-150.jpg", false);
        var at = picture is null ? null : Find(picture);
        var result = at is { } p ? await Hands.DoAsync(new Step.Point(p.X, p.Y, "pink box"), state, picture, default) : StepResult.Miss("no pink box");
        var three = await TitleUntil(hwnd, "spot");
        return (one.Contains("clicked") && two.Contains("name=Ada.") && three.Contains("spot"), $"button {button.Box.W:0}x{button.Box.H:0}, {clicked.Fact}, {typed.Fact}, {result.Fact}, title \"{three}\"");
    }, options: "--force-device-scale-factor=1.5");

    /// <summary>
    /// Browsers stop describing their pages after half a minute without a question, as soon as the owner types. The next read
    /// still has to bring the page.
    /// </summary>
    public static Task<(bool Ok, string Note)> PageAfterAPause(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        await Task.Delay(33_000);
        for (int i = 0; i < 6; i++) { Fence.Keys(); keybd_event(0x27, 0, 1, 0); keybd_event(0x27, 0, 3, 0); await Task.Delay(120); }
        await Task.Delay(1500);
        var first = await Eyes.LookAsync(false, default);
        var second = await Eyes.LookAsync(false, default);
        static bool Has(ScreenState s) => s.Controls.Any(c => c.Label == "Press me");
        return (Has(first), $"first read {first.ReadMs:0} ms, {first.Controls.Count} controls, page {(Has(first) ? "there" : "MISSING")}; second read {second.ReadMs:0} ms, {second.Controls.Count} controls, page {(Has(second) ? "there" : "MISSING")}");
    });

    /// <summary>A folder window: its files are rows with their names, and a double-click opens one.</summary>
    public static async Task<(bool Ok, string Note)> Folder(string outDir)
    {
        Sink(outDir);
        var name = "Cue folder " + Guid.NewGuid().ToString("N")[..6];
        var folder = Path.Combine(Path.GetTempPath(), name);
        Directory.CreateDirectory(Path.Combine(folder, "Holiday pictures"));
        await File.WriteAllTextAsync(Path.Combine(folder, "Tax letter.txt"), "x");
        using (Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder }, UseShellExecute = false })) { }
        nint hwnd = 0;
        try
        {
            hwnd = await Until(() => Windows().FirstOrDefault(w => w.Title.StartsWith(name, StringComparison.OrdinalIgnoreCase)).Hwnd, 20_000);
            if (hwnd == 0 || !await Front(hwnd)) return (false, "the folder did not open");
            // The first folder window after a start of Windows can stand still for longer than anybody should wait for one look: the test
            // machines took more than five seconds. SlowToSayWhatIsInIt says how long Cue waits; this is about what it sees and does then.
            var looks = 1;
            var state = await Eyes.SettleAsync(true, TimeSpan.FromSeconds(3), default);
            for (; looks < 8 && !state.Controls.Any(c => c.Label.StartsWith("Tax letter", StringComparison.Ordinal)); looks++) state = await Eyes.SettleAsync(true, TimeSpan.FromSeconds(3), default);
            var row = state.Controls.FirstOrDefault(c => c.Role is "listitem" or "row" && c.Label.StartsWith("Holiday pictures", StringComparison.Ordinal));
            var file = state.Controls.Any(c => c.Role is "listitem" or "row" && c.Label.StartsWith("Tax letter", StringComparison.Ordinal));
            var opened = row is null ? StepResult.Miss("no row") : await Hands.DoAsync(new Step.Click(row.N, "Holiday pictures", ClickKind.Double), state, null, default);
            var title = await TitleUntil(hwnd, "Holiday pictures");
            return (state.App == "File Explorer" && file && opened.Ok && title.Contains("Holiday pictures"), $"{state.Controls.Count} controls in {state.ReadMs:0} ms{(looks > 1 ? $" at look {looks}" : "")}, {opened.Fact}, title \"{title}\"; {string.Join(", ", state.Controls.Where(c => c.Role is not "button").Take(14).Select(c => $"{c.Role} \"{c.Label}\""))}");
        }
        finally
        {
            if (hwnd != 0) PostMessageW(hwnd, 0x10, 0, 0);
            await Task.Delay(400);
            try { Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The window every program shows for saving: read as a window of its own, the name goes into its field, Escape closes it.</summary>
    public static Task<(bool Ok, string Note)> SaveWindow(string outDir) => WithNotepad(outDir, "save me", async (hwnd, _) =>
    {
        var state = await Eyes.LookAsync(false, default);
        await Hands.DoAsync(new Step.Key(["ctrl", "shift", "s"]), state, null, default);
        var dialog = await Eyes.SettleAsync(false, TimeSpan.FromSeconds(4), default);
        // Notepad stands still while Windows loads the first window of this kind.
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < 25 && (dialog.Handle == hwnd || !dialog.Controls.Any(c => c.IsField)); await Task.Delay(150)) dialog = await Eyes.LookAsync(false, default);
        await Picture(outDir, "save.jpg", false);
        var field = dialog.Controls.FirstOrDefault(c => c.IsField && c.Label.StartsWith("File name", StringComparison.Ordinal));
        var typed = field is null ? StepResult.Miss("no field for the name") : await Hands.DoAsync(new Step.Type(field.N, "another name"), dialog, null, default);
        var after = await Eyes.LookAsync(false, default);
        var value = after.Controls.FirstOrDefault(c => c.IsField && c.Label.StartsWith("File name", StringComparison.Ordinal))?.Value;
        var closed = false;
        // The first one may only close the list of names under the field.
        for (int i = 0; i < 2 && !closed; i++)
        {
            await Hands.DoAsync(new Step.Key(["escape"]), after, null, default);
            await Task.Delay(400);
            closed = (await Eyes.LookAsync(false, default)).Handle == hwnd;
        }
        var ok = dialog.Handle != hwnd && dialog.App == "Notepad" && typed.Ok && value == "another name" && dialog.Controls.Any(c => c.Role == "button" && c.Label == "Save") && closed;
        return (ok, $"{dialog.App} \"{Line(dialog.Title)}\", {dialog.Controls.Count} controls in {dialog.ReadMs:0} ms, {typed.Fact}, the field has \"{value}\", closed: {closed}");
    });

    // ---- helpers ---------------------------------------------------------------------------------------------------

    internal static async Task<(bool Ok, string Note)> WithNotepad(string outDir, string text, Func<nint, Func<long>, Task<(bool Ok, string Note)>> check)
    {
        Sink(outDir);
        var name = $"cue-check-{Guid.NewGuid().ToString("N")[..8]}";
        var file = Path.Combine(Path.GetTempPath(), name + ".txt");
        // Notepad has one process for all its windows. One that somebody writes in would get the check's keys, and end with it.
        if (Fence.On && Process.GetProcessesByName("Notepad").Length > 0) return (false, "NOT CHECKED: Notepad is open here already, and it is left alone");
        await File.WriteAllTextAsync(file, text, new UTF8Encoding(true));
        using var process = Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { file }, UseShellExecute = false })!;
        nint hwnd = 0;
        try
        {
            hwnd = await Until(() => Windows().FirstOrDefault(w => w.Title.Contains(name, StringComparison.OrdinalIgnoreCase)).Hwnd, 20_000);
            if (hwnd == 0) return (false, "Notepad did not open");
            Fence.Opened(hwnd);
            if (!await Front(hwnd)) return (false, "Notepad did not come to the front");
            await Eyes.SettleAsync(false, TimeSpan.FromSeconds(3), default);
            var clock = Stopwatch.StartNew();
            return await check(hwnd, () => { var ms = clock.ElapsedMilliseconds; clock.Restart(); return ms; });
        }
        catch (Exception e) when (e is not OperationCanceledException) { return (false, $"{e.GetType().Name}: {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("ScreenInputChecks"))?.Trim()}"); }
        finally
        {
            if (hwnd != 0) Kill(PidOf(hwnd));
            Kill(process.Id);
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    private const string Page = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>Cue test page</title><style>
        body{font:18px "Segoe UI",sans-serif;margin:16px;background:#fff;color:#111} p{margin:10px 0} #spot{width:170px;height:90px;background:#ff00ff} #spin{width:300px;height:300px;position:fixed;right:20px;top:20px;display:none}
        </style></head><body><h1>Cue check</h1>
        <p><button onclick="log('clicked')">Press me</button> <button onclick="setTimeout(()=>{document.getElementById('late').textContent='The late words arrived.';document.getElementById('late').style.height='200px'},350)">Load more</button>
        <button onclick="spin()">Never rest</button></p>
        <p><label>Full name <input oninput="log('name='+this.value+'.')"></label> <label>City <input value="Old town" oninput="log('city='+this.value+'.')"></label></p>
        <p><label><input type="checkbox" onchange="log('check='+this.checked)"> Send news</label> <label>Secret <input type="password" value="hunter2"></label></p>
        <p><textarea aria-label="Comments" rows="3" cols="40" oninput="log('comments='+this.value.length+'.')">first line</textarea>
        <select aria-label="Size"><option>Small</option><option>Large</option></select> <a href="#end">A link to the end</a></p>
        <div id="spot" onclick="log('spot')"></div><p id="late"></p><p id="log">nothing yet</p><div id="spin"></div>
        <div id="long"></div><p id="end">The very last line of the page.</p>
        <script>
        function log(s){document.title='Cue: '+s;document.getElementById('log').textContent=s}
        function spin(){const d=document.getElementById('spin');d.style.display='block';setInterval(()=>{d.style.background='hsl('+(Math.random()*360)+' 90% 50%)';d.style.width=(200+Math.random()*700)+'px';d.style.height=(200+Math.random()*500)+'px'},50)}
        for(let i=1;i<=70;i++){const p=document.createElement('p');p.textContent='Paragraph '+i+' of the long text, which has enough words to be worth reading.';document.getElementById('long').append(p)}
        addEventListener('scroll',()=>{const y=scrollY,m=document.documentElement.scrollHeight-innerHeight;log(y<2?'scrolled top':y>m-3?'scrolled end':'scrolled some')});
        </script></body></html>
        """;

    /// <summary>As much as a mailbox: about 9000 elements, of which some hundred are on screen.</summary>
    private const string MailPage = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>Cue test page</title><style>
        body{font:14px "Segoe UI",sans-serif;margin:0;display:flex;height:100vh;overflow:hidden} nav{width:180px;padding:8px} nav a,nav button{display:block;margin:3px 0} main{flex:1;display:flex;flex-direction:column;overflow:hidden}
        #rows{flex:1;overflow:auto} [role=row]{display:flex;height:30px;align-items:center;border-bottom:1px solid #ddd;cursor:pointer} [role=gridcell]{padding:0 5px;white-space:nowrap;overflow:hidden} .i{width:16px;height:16px;display:inline-block;background:#ccc}
        </style></head><body><nav><button>Compose</button><div id="folders"></div></nav><main>
        <div><input type="search" aria-label="Search mail"></div><div role="toolbar" id="tools"></div>
        <div role="tablist"><div role="tab" tabindex="0" aria-selected="true">Primary</div><div role="tab" tabindex="0" aria-selected="false">Promotions</div></div>
        <div id="rows"><div role="grid" id="grid"></div></div></main><script>
        const el=(p,h)=>{const t=document.createElement('template');t.innerHTML=h;p.append(t.content)};
        el(folders,['Inbox','Starred','Sent','Drafts','Spam','Trash',...Array.from({length:20},(_,i)=>'Label '+(i+1))].map(n=>`<a href="#${n}"><span class="i"></span><span>${n}</span></a>`).join(''));
        el(tools,['Select all','Refresh','Archive','Report','Delete','Mark as read','Snooze','Move to','Labels','More'].map(n=>`<div role="button" tabindex="0" aria-label="${n}"><div><div class="i"></div></div></div>`).join(' '));
        let h='';for(let i=1;i<=500;i++)h+=`<div role="row" tabindex="-1" aria-label="Sender ${i}, Subject ${i} of the mails"><div role="gridcell"><div role="checkbox" aria-checked="false" tabindex="-1" aria-label="Select ${i}"><div class="i"></div></div></div>
        <div role="gridcell"><span role="button" tabindex="0" aria-label="Star ${i}"><span class="i"></span></span></div><div role="gridcell"><span><span>Sender ${i}</span></span></div>
        <div role="gridcell"><div role="link" tabindex="-1"><div><span><span>Subject ${i} of the mails</span></span></div><span> - <span>The first words of mail ${i} and then some more of them</span></span></div></div><div role="gridcell"><span title="date"><span>Dec ${i%30+1}</span></span></div></div>`;
        el(grid,h);</script></body></html>
        """;

    private const string EditorPage = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>Cue test page</title><style>body{font:18px "Segoe UI",sans-serif;margin:16px} #body{border:1px solid #888;min-height:120px;padding:6px} [role=listbox]{border:1px solid #888;width:200px} [role=option]{padding:4px}</style></head><body>
        <div id="body" contenteditable="true" role="textbox" aria-multiline="true" aria-label="Message body"></div>
        <p><label>City <input id="city" role="combobox" aria-autocomplete="list" aria-expanded="false" aria-controls="list" autocomplete="off"></label></p><div id="list"></div>
        <p><label>Quantity <input type="number" value="1" oninput="log('quantity='+this.value+'.')"></label> <select aria-label="Size" onchange="log('size='+this.value+'.')"><option>Small</option><option>Medium</option><option>Large</option></select>
        <input type="range" min="0" max="100" value="20" aria-label="Zoom" oninput="log('zoom='+this.value+'.')"></p>
        <script>const log=s=>document.title='Cue: '+s;
        body.addEventListener('input',()=>log('body=['+body.innerText.replace(/\u00a0/g,' ').replace(/\n+$/,'').replace(/\n+/g,'|')+']'));
        body.addEventListener('keydown',e=>{if(e.key==='Enter'&&!e.shiftKey){e.preventDefault();log('SENT TOO EARLY');body.textContent=''}});
        city.addEventListener('input',()=>{log('city='+city.value+'.');setTimeout(()=>{list.innerHTML=city.value==='Ber'?'<div role="listbox">'+['Berlin','Bergen','Bern'].map(n=>`<div role="option" aria-selected="false">${n}</div>`).join('')+'</div>':'';
        for(const o of list.querySelectorAll('[role=option]'))o.onmousedown=e=>{e.preventDefault();city.value=o.textContent;log('city='+city.value+'.');list.innerHTML=''}},120)});</script></body></html>
        """;

    /// <summary>
    /// Every kind of list a form can have. The title says what the page was told last, with a number, so that a second time shows as well.
    /// Department opens and chooses at the press of the button, Office chooses only when it is let go, Team gets its list late.
    /// </summary>
    private const string PickPage = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>Cue test page</title><style>body{font:16px "Segoe UI",sans-serif;margin:12px} p{margin:10px 0} label{margin-right:18px} .d{display:inline-block;border:1px solid #888;padding:4px 10px;min-width:120px;cursor:pointer}
        [role=listbox]{position:absolute;background:#fff;border:1px solid #888;width:200px;z-index:9} [role=option]{padding:4px}</style></head><body>
        <p><label>Country <select id="country"><option>Choose...</option><option>Canada</option><option>Chile</option><option disabled>Atlantis</option><option>Côte d’Ivoire</option><option>United Kingdom</option><option>United States</option><option>Canada</option></select></label>
        <label>State <select id="state"><option>Choose...</option></select></label></p>
        <p><label>Town <select id="town"></select></label> <label>Plan <select id="plan"><option>Loading</option><option>Basic</option><option>Premium</option></select></label> <button>Do nothing</button>
        <button id="project" aria-haspopup="menu" aria-expanded="false">Project</button></p>
        <p id="drops"></p>
        <p><label>City <input id="city" role="combobox" aria-autocomplete="list" aria-expanded="false" aria-controls="cities" autocomplete="off"></label></p><div id="cities"></div>
        <script>let n=0;const log=s=>document.title='Cue: '+s+' #'+(++n);
        for(let g=0;g<5;g++){const o=document.createElement('optgroup');o.label='Group '+(g+1);for(let i=1;i<=50;i++){const e=document.createElement('option');e.textContent='Town '+(g*50+i);if(g*50+i===77)e.disabled=true;o.append(e)}town.append(o)}
        plan.onchange=()=>{plan.selectedIndex=1};let copies=0;
        project.onclick=()=>{if(project.menu)return;const m=project.menu=document.createElement('div');m.setAttribute('role','menu');m.style.cssText='position:absolute;background:#fff;border:1px solid #888;z-index:9';const r=project.getBoundingClientRect();m.style.left=r.left+'px';m.style.top=r.bottom+'px';
          const close=()=>{m.remove();project.menu=null;project.setAttribute('aria-expanded','false')};
          for(const [t,f] of [['Duplicate',()=>{log('copies='+(++copies)+'.');setTimeout(close,700)}],['Archive',()=>{close();ask()}]]){const o=document.createElement('div');o.setAttribute('role','menuitem');o.tabIndex=-1;o.textContent=t;o.style.padding='4px';o.onclick=f;m.append(o)}
          document.body.append(m);project.setAttribute('aria-expanded','true')};
        project.onkeydown=e=>{if(e.key==='Escape'&&project.menu){project.menu.remove();project.menu=null;project.setAttribute('aria-expanded','false')}};
        function ask(){const d=document.createElement('div');d.setAttribute('role','dialog');d.setAttribute('aria-modal','true');d.setAttribute('aria-label','Delete everything?');d.style.cssText='position:fixed;left:200px;top:200px;padding:30px;background:#fff;border:1px solid #888;z-index:20';d.innerHTML='<p>This cannot be undone.</p><button>Delete everything</button> <button>Cancel</button>';document.body.append(d);d.querySelector('button').focus();log('asks.')}
        for(const s of [state,town])s.onchange=()=>log(s.id+'='+s.value+'.');
        country.onchange=()=>{log('country='+country.value+'.');state.innerHTML='<option>Choose...</option>';if(country.value==='Canada')setTimeout(()=>{for(const p of ['Alberta','Ontario','Quebec'])state.append(new Option(p))},500)};
        function drop(name,options,opens,takes,late,button){
          const p=document.createElement('span'),id=name.toLowerCase();p.style.marginRight='14px';
          p.innerHTML=button?`<button id="${id}" aria-haspopup="listbox" aria-expanded="false">${name}</button>`:`<span id="${id}l">${name}</span> <div class="d" id="${id}" role="combobox" tabindex="0" aria-haspopup="listbox" aria-expanded="false" aria-labelledby="${id}l ${id}v"><span id="${id}v">Select...</span></div>`;
          drops.append(p);const box=p.querySelector('#'+id);let list=null,presses=0;
          const close=()=>{list?.remove();list=null;box.setAttribute('aria-expanded','false')};
          const fill=()=>{if(!list)return;list.innerHTML='';for(const t of options){const o=document.createElement('div');o.setAttribute('role','option');o.setAttribute('aria-selected','false');o.tabIndex=-1;o.textContent=t;o.addEventListener(takes,e=>{e.preventDefault();e.stopPropagation();if(!button)document.getElementById(id+'v').textContent=t;close();log(id+'='+t+'. press '+(++presses))});list.append(o)}};
          box.addEventListener(opens,e=>{if(list){close();return}list=document.createElement('div');list.setAttribute('role','listbox');const r=box.getBoundingClientRect();list.style.left=r.left+'px';list.style.top=(r.bottom+scrollY+2)+'px';document.body.append(list);box.setAttribute('aria-expanded','true');late?setTimeout(fill,late):fill()});
          box.addEventListener('keydown',e=>{if(e.key==='Escape')close()})}
        drop('Department',['Engineering','Finance','Legal'],'mousedown','mousedown');drop('Office',['Austin','Berlin','Boston'],'click','pointerup');drop('Team',['Blue team','Red team'],'click','click',600);drop('Floor',['First','Second','Third'],'click','click',0,true);
        city.addEventListener('keydown',e=>{if(e.key==='Escape')cities.innerHTML=''});
        city.addEventListener('input',()=>{log('city='+city.value+'.');setTimeout(()=>{cities.innerHTML=city.value.startsWith('Ber')?'<div role="listbox">'+['Berlin','Bergen','Bern'].filter(c=>c.startsWith(city.value)).map(c=>`<div role="option" aria-selected="false">${c}</div>`).join('')+'</div>':'';
        for(const o of cities.querySelectorAll('[role=option]'))o.onmousedown=e=>{e.preventDefault();city.value=o.textContent;log('city='+city.value+'.');cities.innerHTML=''}},200)});</script></body></html>
        """;

    private const string BoxPage = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>Cue test page</title><style>body{font:16px "Segoe UI",sans-serif;margin:12px} p{margin:10px 0} label{margin-right:18px}</style></head><body>
        <p id="boxes"><label><input type="checkbox" checked> Laptop</label><label><input type="checkbox"> Phone</label><label><input type="checkbox"> Monitor</label><label><input type="checkbox" checked> Lunch</label></p>
        <p><button id="alerts" role="switch" aria-checked="false">Alerts</button> <button id="sync" role="switch" aria-checked="false">Sync</button> <label id="all"><input type="checkbox"> Everything</label> <button>Done here</button></p>
        <p id="contract"><label><input type="radio" name="c" value="Full-time" checked> Full-time</label><label><input type="radio" name="c" value="Part-time"> Part-time</label></p>
        <p><select id="languages" multiple size="4" aria-label="Languages"><option>Dutch</option><option>French</option><option>German</option><option>Spanish</option></select></p>
        <p><label>Start date <input id="start" type="date"></label><label>Start time <input id="time" type="time"></label><label>Exact time <input id="exact" type="time" step="1"></label></p><p><label>Meeting <input id="when" type="datetime-local"></label></p>
        <p><label>Seats <input id="seats" type="number"></label><label>Name <input id="name" oninput="log('name='+this.value+'.')"></label></p>
        <script>let n=0;const log=s=>document.title='Cue: '+s+' #'+(++n);const $=i=>document.getElementById(i);
        $('boxes').onchange=()=>log('boxes='+[...$('boxes').querySelectorAll('label')].filter(l=>l.firstChild.checked).map(l=>l.textContent.trim()).join('+')+'.');
        $('contract').onchange=e=>log('contract='+e.target.value+'.');
        $('alerts').onclick=()=>{const on=$('alerts').getAttribute('aria-checked')!=='true';$('alerts').setAttribute('aria-checked',on);log('alerts='+on+'.')};
        let presses=0;$('sync').onclick=()=>{const on=$('sync').getAttribute('aria-checked')!=='true',mine=++presses;setTimeout(()=>{$('sync').setAttribute('aria-checked',on);log('sync='+on+' '+mine+'.')},1400)};
        $('all').onchange=()=>{const d=document.createElement('div');d.setAttribute('role','dialog');d.setAttribute('aria-label','Delete everything?');d.style.cssText='position:fixed;left:200px;top:200px;padding:30px;background:#fff;border:1px solid #888';d.innerHTML='<button>Delete everything</button> <button>Cancel</button>';document.body.append(d);d.querySelector('button').focus();log('asks.')};
        $('languages').onchange=()=>log('languages='+[...$('languages').selectedOptions].map(o=>o.value).join('+')+'.');
        for(const i of ['start','time','exact','when','seats'])$(i).oninput=()=>log(i+'='+$(i).value+'.');</script></body></html>
        """;

    private const string CanvasPageHtml = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>Cue test page</title><style>body{margin:0}</style></head><body>
        <input aria-label="Password" value="hunter2" style="position:absolute;left:600px;top:20px;font-size:22px;width:200px"><canvas id="c" width="1060" height="640"></canvas>
        <script>const g=c.getContext('2d');let down=0,n=0;const spots=[['title','Quarterly plan',40,60],['text','The launch moves to Thursday in the harbour hall.',40,120],['insert','Insert',40,240],['delete','Delete',300,240],['last','Slide 2 of 9',40,420]];
        const draw=()=>{g.fillStyle='#fff';g.fillRect(0,0,1060,640);g.fillStyle='#222';g.font='20px Segoe UI';for(const [,t,x,y] of spots)g.fillText(t,x,y+down);g.fillStyle='#08c';g.fillRect(900,500,4+n*9,8)};draw();
        c.onclick=e=>{const s=spots.find(([,t,x,y])=>e.offsetX>=x&&e.offsetX<=x+g.measureText(t).width&&Math.abs(e.offsetY-(y+down-7))<14);document.title='Cue: hit='+(s?s[0]:'nothing')};
        addEventListener('keydown',e=>{if(e.key==='F8'){n++;draw();e.preventDefault()}if(e.key==='F9'){down+=90;draw();e.preventDefault()}});</script></body></html>
        """;

    private const string DrawnPageHtml = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>Cue test page</title><style>body{margin:16px} #keys{position:absolute;left:20px;top:20px;width:300px;height:60px;opacity:.01}</style></head><body>
        <canvas id="c" width="700" height="300"></canvas><div id="keys" contenteditable="true" role="textbox" aria-label="Document content">&nbsp;</div>
        <script>const g=c.getContext('2d');g.font='24px Segoe UI';g.fillText('Words that only the picture shows.',20,40);g.fillText('And a second line.',20,80);let all=false;
        keys.addEventListener('keydown',e=>{if(e.ctrlKey&&e.key.toLowerCase()==='a')all=true});
        document.addEventListener('copy',e=>{e.preventDefault();if(all)e.clipboardData.setData('text/plain','Words that only the picture shows.\nAnd a second line.')});</script></body></html>
        """;

    /// <param name="ready">A control that is there when the page is.</param>
    /// <param name="inside">Folders for the page, for an address that Cue knows.</param>
    internal static async Task<(bool Ok, string Note)> WithEdge(string outDir, Func<nint, long, Task<(bool Ok, string Note)>> check, string? page = null, string ready = "Press me", string inside = "", params string[] options)
    {
        Sink(outDir);
        var folder = Path.Combine(Path.GetTempPath(), "cue-check-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(folder, inside));
        var file = Path.Combine(folder, inside, "cue-check.html");
        // The page itself says when all of it is there and runs: on a machine that is short of memory half a page was seen for seconds, and
        // a whole one stood still for five while its window answered. It runs when for a second no beat was late. Hidden ones beat slowly.
        const string says = "<script>addEventListener('load',()=>{let calm=0,last=performance.now();const beat=setInterval(()=>{const now=performance.now();"
            + "calm=now-last<150?calm+1:0;last=now;if(calm>=20||document.hidden){clearInterval(beat);document.title+=', all of it'}},50)})</script></body>";
        await File.WriteAllTextAsync(file, (page ?? Page).Replace("</body>", says, StringComparison.Ordinal));
        var edge = new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }
            .Select(f => Path.Combine(Environment.GetFolderPath(f), "Microsoft", "Edge", "Application", "msedge.exe")).FirstOrDefault(File.Exists);
        if (edge is null) return (false, "Edge is not installed here");
        // A profile of its own: no first-run pages, and nobody's open browser is touched.
        var start = new ProcessStartInfo(edge)
        {
            ArgumentList = { "--user-data-dir=" + Path.Combine(folder, "profile"), "--no-first-run", "--no-default-browser-check", "--disable-sync", "--disable-features=msEdgeSidebarV2", "--window-size=1100,850", "--window-position=20,20" },
            UseShellExecute = false,
        };
        foreach (var option in options) start.ArgumentList.Add(option);
        start.ArgumentList.Add("--new-window");
        start.ArgumentList.Add(new Uri(file).AbsoluteUri);
        using var process = Process.Start(start)!;
        nint hwnd = 0;
        try
        {
            hwnd = await Until(() => Windows().FirstOrDefault(w => w.Title.Contains("Cue test page", StringComparison.Ordinal) && (!Fence.On || Fence.Started(PidOf(w.Hwnd)))).Hwnd, 40_000);
            if (hwnd == 0) return (false, "Edge did not open the page");
            await Until(() => TitleOf(hwnd).Contains("all of it", StringComparison.Ordinal) ? 1 : 0, 20_000);
            if (!await Front(hwnd)) return (false, "Edge did not come to the front");
            // Only Cue's own way of asking: a fresh browser shows no page to UI Automation at first.
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 15_000 && !(await Eyes.LookAsync(false, default)).Controls.Any(c => c.Label == ready)) await Task.Delay(100);
            var waited = clock.ElapsedMilliseconds;
            await Eyes.SettleAsync(false, TimeSpan.FromSeconds(2), default);
            await Awake(hwnd);
            return await check(hwnd, waited);
        }
        catch (Exception e) when (e is not OperationCanceledException) { return (false, $"{e.GetType().Name}: {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("ScreenInputChecks"))?.Trim()}"); }
        finally
        {
            if (hwnd != 0) Kill(PidOf(hwnd));
            Kill(process.Id);
            await Task.Delay(300);
            try { Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Errors and times from the parts themselves, beside the results, unless the runner keeps a log already.</summary>
    private static void Sink(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var file = Path.Combine(outDir, "screen-input.log");
        Log.Sink ??= line => { lock (HandsOnce) try { File.AppendAllText(file, line + "\n"); } catch (IOException) { } };
    }

    private static async Task<Picture?> Picture(string outDir, string name, bool whole)
    {
        var picture = await Eyes.SeeAsync(whole, default);
        if (picture is not null) await File.WriteAllBytesAsync(Path.Combine(outDir, name), picture.Jpeg);
        return picture;
    }

    /// <summary>The middle of the pink box in a picture, in picture pixels.</summary>
    private static (int X, int Y)? Find(Picture picture)
    {
        using var bitmap = new System.Drawing.Bitmap(new MemoryStream(picture.Jpeg));
        long x = 0, y = 0, n = 0;
        for (int v = 0; v < bitmap.Height; v += 2)
            for (int u = 0; u < bitmap.Width; u += 2)
                if (bitmap.GetPixel(u, v) is { R: > 220, G: < 60, B: > 220 }) { x += u; y += v; n++; }
        return n < 200 ? null : ((int)(x / n), (int)(y / n));
    }

    private static string Some(ScreenState s) => string.Join(", ", s.Controls.Take(12).Select(c => $"{c.N} {c.Role} \"{c.Label}\""));
    private static string Line(string s) => Choose.Clean(s, 90);

    internal static async Task<bool> Front(nint hwnd)
    {
        for (int i = 0; i < 20; i++)
        {
            if (GetForegroundWindow() == hwnd) return true;
            await Task.Run(() => Raise.To(hwnd, default));
            await Task.Delay(150);
        }
        return GetForegroundWindow() == hwnd;
    }

    private static async Task<nint> Until(Func<nint> found, int ms)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < ms) { if (found() is not 0 and var h) return h; await Task.Delay(100); }
        return 0;
    }

    private static async Task<string> TitleUntil(nint hwnd, string want)
    {
        // Five seconds in which the program answers. One that Windows itself calls hung has not had its chance yet.
        var clock = Stopwatch.StartNew();
        for (var answered = 0; answered < 5000 && clock.ElapsedMilliseconds < 40_000 && !TitleOf(hwnd).Contains(want, StringComparison.Ordinal); await Task.Delay(40))
            if (!PcNative.IsHungAppWindow(hwnd)) answered += 40;
        return TitleOf(hwnd);
    }

    /// <summary>
    /// Waits while the program stands still. A browser on a busy server does that for seconds at a time. What Cue makes of a program
    /// that hangs has a check of its own (<see cref="HungApp"/>); the others are about programs that work. Asked the way Cue asks:
    /// Windows calls a program hung after five seconds, Cue reads nothing from it after half a second.
    /// </summary>
    private static async Task Awake(nint hwnd)
    {
        var clock = Stopwatch.StartNew();
        for (var calm = 0; calm < 5 && clock.ElapsedMilliseconds < 30_000; await Task.Delay(50))
            calm = await Task.Run(() => ScreenNative.Answers(hwnd, 100)) ? calm + 1 : 0;
    }

    /// <summary>What is on the screen of a program that works. When it stood still just then, and only then, Cue looks again.</summary>
    private static async Task<ScreenState> LookAwake(nint hwnd)
    {
        for (var looks = 1; ; looks++)
        {
            await Awake(hwnd);
            var state = await Eyes.LookAsync(false, default);
            if (looks == 4 || state is not { Partial: true, Controls.Count: 0 }) return state;
        }
    }

    /// <summary>The editor's text through a second UI Automation client, read again until it matches or two seconds pass.</summary>
    private static async Task<string> TextUntil(nint hwnd, string want)
    {
        var clock = Stopwatch.StartNew();
        string text;
        do { text = await Task.Run(() => TextOf(hwnd)); if (text == want) break; await Task.Delay(60); } while (clock.ElapsedMilliseconds < 2500);
        return text;
    }

    internal static string TextOf(nint hwnd)
    {
        try
        {
            using var uia = new UIA3Automation();
            var el = uia.FromHandle(hwnd).FindFirstDescendant(cf => cf.ByControlType(ControlType.Document).Or(cf.ByControlType(ControlType.Edit)));
            if (el is null) return "<no editor>";
            var text = el.Patterns.Text.TryGetPattern(out var t) ? t.DocumentRange.GetText(-1) : el.Patterns.Value.TryGetPattern(out var v) ? v.Value.ValueOrDefault : "<no text>";
            return (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');
        }
        catch (Exception e) { return $"<{e.GetType().Name}>"; }
    }

    private static Task<T> Sta<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>();
        var thread = new Thread(() =>
        {
            for (int i = 0; ; i++)
                try { done.SetResult(work()); return; }
                catch (COMException) when (i < 20) { Thread.Sleep(50); }
                catch (Exception e) { done.SetException(e); return; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static List<(nint Hwnd, string Title)> Windows()
    {
        var list = new List<(nint, string)>();
        EnumWindows((h, _) => { if (IsWindowVisible(h) && TitleOf(h) is { Length: > 0 } t) list.Add((h, t)); return true; }, 0);
        return list;
    }
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);

    internal static string TitleOf(nint hwnd) { var sb = new StringBuilder(512); _ = GetWindowTextW(hwnd, sb, sb.Capacity); return sb.ToString(); }
    private static int PidOf(nint hwnd) { GetWindowThreadProcessId(hwnd, out var pid); return pid; }

    private static void Kill(int pid)
    {
        // Never a process that no check has started, whatever window it was thought to belong to.
        if (pid == 0 || Fence.On && !Fence.Started(pid)) return;
        try { using var p = Process.GetProcessById(pid); p.Kill(entireProcessTree: true); p.WaitForExit(3000); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
    }

    private delegate bool EnumProc(nint hwnd, nint lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, nint lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, nuint extra);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
}
