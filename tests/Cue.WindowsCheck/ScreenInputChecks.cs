using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Cue.App.Input;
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
public static class ScreenInputChecks
{
    private static readonly Lazy<Eyes> EyesOnce = new(() => new Eyes());
    private static Eyes Eyes => EyesOnce.Value;
    private static readonly Lazy<Hands> HandsOnce = new(() => new Hands(Eyes));
    private static Hands Hands => HandsOnce.Value;

    // ---- rules, no window needed -----------------------------------------------------------------------------------

    /// <summary>The rules that choose, order and name controls, and the key names. Runs on any system.</summary>
    public static Task<(bool Ok, string Note)> Rules(string outDir)
    {
        var wrong = new List<string>();
        void Is(string what, bool ok) { if (!ok) wrong.Add(what); }
        var frame = new Box(0, 0, 1000, 800);
        var order = 0;
        Node N(int type, string name, double x, double y, double w = 80, double h = 24, bool invokes = false, string aria = "", bool web = false, bool dialog = false, bool popup = false, string value = "",
            bool toggles = false, int toggle = 0, bool selects = false, bool selected = false, bool password = false, bool focused = false, string inside = "", string id = "", bool texts = false, bool focusable = false) =>
            new()
            {
                Type = type, Name = name, Box = new Box(x, y, w, h), Order = order++, Invokes = invokes, Aria = aria, Framework = web ? "Chrome" : "Win32", Dialog = dialog, Popup = popup,
                Value = value, Values = value.Length > 0 || type == Kind.Edit, Toggles = toggles, Toggle = toggle, Selects = selects, Selected = selected, Password = password,
                Focused = focused, Inside = inside, Id = id, Texts = texts, Focusable = focusable, HasKids = type == Kind.Document,
            };
        Choose.Picked Pick(int most, params Node[] nodes) => Choose.Pick(nodes, frame, [], 1, most);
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
        Is("label match", Choose.Names("Save as…", "Save As") && Choose.Names(null, "x") && !Choose.Names("Save", "Cancel") && Choose.Names("Unread messages from Ann", "Unread messages from Ann and two others"));
        Is("clean", Choose.Clean("  a\r\n\tb\u200B  c ", 50) == "a b c" && Choose.Clean(new string('x', 200), 10).Length <= 10 && Choose.Cut("ab😀", 3) == "ab");
        Is("tidy", Choose.Tidy("a\r\n\r\n\r\n    b\rc", 100) == "a\n\n    b\nc");
        Is("join", Choose.Join([("Total", new Box(0, 0, 50, 20)), ("12", new Box(90, 1, 20, 20)), ("Next", new Box(0, 30, 50, 20)), ("••••", new Box(0, 60, 50, 20))], 100) == "Total  12\nNext"
            && Choose.Join([("A paragraph with a", new Box(0, 0, 400, 60)), ("bold", new Box(120, 20, 40, 20)), ("word.", new Box(164, 20, 40, 20))], 100) == "A paragraph with a bold word.");

        // Keys.
        static short Us(char ch) => ch switch { '?' => 0x1BF, '=' => 0xBB, '1' => 0x31, _ => -1 };
        Is("keys", KeyCodes.Find("ctrl", Us) == (0x11, false) && KeyCodes.Find("T", Us) == ('T', false) && KeyCodes.Find("?", Us) == (0xBF, true) && KeyCodes.Find("f11", Us) == (0x7A, false)
            && KeyCodes.Find("pagedown", Us) == (0x22, false) && KeyCodes.Find("nonsense", Us) is null);
        Is("input size", Marshal.SizeOf<InputNative.INPUT>() == (nint.Size == 8 ? 40 : 28));
        foreach (var (x, left, width) in new[] { (0, 0, 1920), (1919, 0, 1920), (-1, -1920, 3840), (3839, -1920, 5760), (1234, 0, 7680) })
            Is($"pixel {x} of {width}", (long)Sender.Absolute(x, 0, left, 0, width, 100).X * width / 65536 == x - left);

        // Motion: a cursor blinks, a page loads, a video plays.
        static Glance Look(params int[] cells) { var all = new uint[Camera.Columns * Camera.Rows]; for (int i = 0; i < cells.Length; i += 2) all[cells[i]] = (uint)cells[i + 1]; return new Glance(1, "t", 0, all); }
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
            keybd_event(0xA3, 0x1D, 1, 0);
            typed = await Hands.DoAsync(new Step.Type(null, "a word"), state, null, default);
            // With Shift still down, Home would select the line, and the X would replace it.
            keybd_event(0xA0, 0x2A, 0, 0);
            home = await Hands.DoAsync(new Step.Key(["home"]), state, null, default);
            keybd_event(0xA3, 0x1D, 1, 0);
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
            var state = await Eyes.LookAsync(false, default);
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

    // ---- Cue's own overlay, and an app that hangs --------------------------------------------------------------------

    /// <summary>A window of Cue over the app: never the front app, not in the picture, and a click goes through it.</summary>
    public static Task<(bool Ok, string Note)> OwnOverlay(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var bounds = (await Eyes.LookAsync(false, default)).Bounds;
        System.Windows.Window? overlay = null;
        var shown = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            overlay = new System.Windows.Window
            {
                WindowStyle = System.Windows.WindowStyle.None, AllowsTransparency = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, ResizeMode = System.Windows.ResizeMode.NoResize,
                Background = System.Windows.Media.Brushes.Lime, Left = 0, Top = 0, Width = 5000, Height = 5000,
            };
            overlay.ContentRendered += (_, _) => shown.TrySetResult();
            overlay.Show();
            System.Windows.Threading.Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try
        {
            await shown.Task.WaitAsync(TimeSpan.FromSeconds(10));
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

    /// <summary>A window that answers nothing: reading, settling, seeing and clicking all come back in time and say so.</summary>
    public static async Task<(bool Ok, string Note)> HungApp(string outDir)
    {
        const string script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object System.Windows.Forms.Form; $f.Text = 'Cue hung window'; $f.Width = 500; $f.Height = 400; $f.Show(); $f.Activate(); [System.Windows.Forms.Application]::DoEvents(); Start-Sleep 60";
        using var process = Process.Start(new ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-WindowStyle", "Hidden", "-Command", script }, UseShellExecute = false })!;
        try
        {
            var hwnd = await Until(() => Windows().FirstOrDefault(w => w.Title == "Cue hung window").Hwnd, 30_000);
            if (hwnd == 0) return (false, "the test window did not open");
            Raise.To(hwnd, default);
            // Windows itself calls a window hung after five seconds. Before that Cue has to find out alone.
            var notes = new List<string>();
            var ok = true;
            for (int i = 0; i < 2; i++)
            {
                var clock = Stopwatch.StartNew();
                var state = await Eyes.LookAsync(true, default);
                var look = clock.ElapsedMilliseconds;
                clock.Restart();
                var clicked = await Hands.DoAsync(new Step.Key(["enter"]), state, null, default);
                var key = clock.ElapsedMilliseconds;
                clock.Restart();
                await Eyes.SeeAsync(false, default);
                var see = clock.ElapsedMilliseconds;
                ok &= state.Handle == hwnd && look < 1100 && see < 2700 && key < 3000 && state.Partial;
                notes.Add($"read {look} ms, key {key} ms ({clicked.Fact}), picture {see} ms");
                if (i == 0) await Task.Delay(6500);
            }
            return (ok, string.Join("; ", notes));
        }
        finally { Kill(process.Id); }
    }

    // ---- helpers ---------------------------------------------------------------------------------------------------

    private static async Task<(bool Ok, string Note)> WithNotepad(string outDir, string text, Func<nint, Func<long>, Task<(bool Ok, string Note)>> check)
    {
        Sink(outDir);
        var name = $"cue-check-{Guid.NewGuid().ToString("N")[..8]}";
        var file = Path.Combine(Path.GetTempPath(), name + ".txt");
        await File.WriteAllTextAsync(file, text, new UTF8Encoding(true));
        using var process = Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { file }, UseShellExecute = false })!;
        nint hwnd = 0;
        try
        {
            hwnd = await Until(() => Windows().FirstOrDefault(w => w.Title.Contains(name, StringComparison.OrdinalIgnoreCase)).Hwnd, 20_000);
            if (hwnd == 0) return (false, "Notepad did not open");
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

    private static async Task<(bool Ok, string Note)> WithEdge(string outDir, Func<nint, long, Task<(bool Ok, string Note)>> check)
    {
        Sink(outDir);
        var folder = Path.Combine(Path.GetTempPath(), "cue-check-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "cue-check.html");
        await File.WriteAllTextAsync(file, Page);
        var edge = new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }
            .Select(f => Path.Combine(Environment.GetFolderPath(f), "Microsoft", "Edge", "Application", "msedge.exe")).FirstOrDefault(File.Exists);
        if (edge is null) return (false, "Edge is not installed here");
        // A profile of its own: no first-run pages, and nobody's open browser is touched.
        using var process = Process.Start(new ProcessStartInfo(edge)
        {
            ArgumentList = { "--user-data-dir=" + Path.Combine(folder, "profile"), "--no-first-run", "--no-default-browser-check", "--disable-sync", "--disable-features=msEdgeSidebarV2", "--window-size=1100,850", "--window-position=20,20", "--new-window", new Uri(file).AbsoluteUri },
            UseShellExecute = false,
        })!;
        nint hwnd = 0;
        try
        {
            hwnd = await Until(() => Windows().FirstOrDefault(w => w.Title.Contains("Cue test page", StringComparison.Ordinal)).Hwnd, 40_000);
            if (hwnd == 0) return (false, "Edge did not open the page");
            if (!await Front(hwnd)) return (false, "Edge did not come to the front");
            // Only Cue's own way of asking: a fresh browser shows no page to UI Automation at first.
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 15_000 && !(await Eyes.LookAsync(false, default)).Controls.Any(c => c.Label == "Press me")) await Task.Delay(100);
            var waited = clock.ElapsedMilliseconds;
            await Eyes.SettleAsync(false, TimeSpan.FromSeconds(2), default);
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

    private static async Task<bool> Front(nint hwnd)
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
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 2500 && !TitleOf(hwnd).Contains(want, StringComparison.Ordinal)) await Task.Delay(40);
        return TitleOf(hwnd);
    }

    /// <summary>The editor's text through a second UI Automation client, read again until it matches or two seconds pass.</summary>
    private static async Task<string> TextUntil(nint hwnd, string want)
    {
        var clock = Stopwatch.StartNew();
        string text;
        do { text = await Task.Run(() => TextOf(hwnd)); if (text == want) break; await Task.Delay(60); } while (clock.ElapsedMilliseconds < 2500);
        return text;
    }

    private static string TextOf(nint hwnd)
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

    private static string TitleOf(nint hwnd) { var sb = new StringBuilder(512); _ = GetWindowTextW(hwnd, sb, sb.Capacity); return sb.ToString(); }
    private static int PidOf(nint hwnd) { GetWindowThreadProcessId(hwnd, out var pid); return pid; }

    private static void Kill(int pid)
    {
        if (pid == 0) return;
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
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, nuint extra);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
}
