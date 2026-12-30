using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Cue.Core;
using Cue.Core.Language;

namespace Cue.App.Screen;

/// <summary>
/// Turns everything UI Automation found into the short numbered list Claude sees: what a person would notice first, in
/// reading order, without repeats. No Windows calls in here.
/// </summary>
internal static partial class Choose
{
    public const int Most = 220, LabelMax = 100, ValueMax = 80;

    /// <param name="Rest">What was left out because there were too many. Null: nothing that matters.</param>
    public sealed record Picked(IReadOnlyList<Control> Controls, IReadOnlyList<Node> Nodes, bool Cut, Rest? Rest = null);

    /// <summary>Controls that did not fit on the list, in the part that scrolls. The lowest rows of a list go first.</summary>
    /// <param name="From">The height of the first of them.</param>
    /// <param name="Next">Where the next list has to begin: with the last row that this one shows whole.</param>
    public sealed record Rest(double From, double Next, IReadOnlyList<string> Labels);

    private sealed class Candidate(Node node, string role, string label, IReadOnlyList<Node>? parts = null)
    {
        /// <summary>The parts of a date or time field.</summary>
        public readonly IReadOnlyList<Node>? Parts = parts;
        public bool Focused => Node.Focused || Parts?.Any(p => p.Focused) == true;
        public readonly Node Node = node;
        public readonly string Role = role;
        public readonly string Label = label;
        public readonly bool Loose = parts is null && node.Type is Kind.Group or Kind.Text or Kind.Custom or Kind.Pane or Kind.Image;
        public bool Front = node.Popup;
        public bool Dropped;
        public double Score;
    }

    // ---- roles -----------------------------------------------------------------------------------------------------

    private static readonly HashSet<string> WindowButtonIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "Minimize", "Maximize", "Restore", "Close", "MinimizeButton", "MaximizeButton", "RestoreButton", "CloseButton", "Minimize-Restore", "Maximize-Restore",
    };
    private static readonly HashSet<string> WindowButtonNames = new(StringComparer.OrdinalIgnoreCase) { "Minimize", "Maximize", "Restore", "Restore Down", "Close" };
    /// <summary>Ids that app frameworks give their own search boxes. A label never makes a field a search field.</summary>
    private static readonly HashSet<string> SearchIds = new(StringComparer.OrdinalIgnoreCase) { "SearchEditBox", "SearchTextBox", "SearchBox", "SearchBoxEdit" };

    /// <summary>The role from the contract, or null for something that is not a control of its own.</summary>
    public static string? Role(Node n, Box frame, double scale)
    {
        switch (n.Type)
        {
            case Kind.Button or Kind.SplitButton:
                if (n.Aria == "switch" || n.Class == "ToggleSwitch") return "switch";
                return IsWindowButton(n, frame, scale) ? "window button" : "button";
            case Kind.CheckBox: return n.Aria == "switch" ? "switch" : "checkbox";
            case Kind.Radio: return "radio";
            case Kind.Link: return "link";
            case Kind.ComboBox: return n.Password ? "password" : !n.Editable ? "popup" : Search(n) ? "search" : "field";
            // The small icon at the left of an old title bar opens Move, Size and Close. Nobody asks for it.
            case Kind.MenuItem when !n.Popup && n.Name == "System" && n.Box.Y < frame.Y + 40 * scale && n.Box.X < frame.X + 40 * scale: return null;
            case Kind.MenuItem: return !n.Popup && !n.Web && n.Expands ? "menu" : "menuitem";
            case Kind.Edit:
                if (n.Password) return "password";
                // The columns of a file list are read-only text that calls itself a field.
                if (n.Id.StartsWith("System.", StringComparison.Ordinal) || !n.Editable && !n.Focused) return null;
                return Search(n) ? "search" : Lines(n, scale) ? "textarea" : "field";
            case Kind.Document:
                if (n.Password) return "password";
                if (n.Page) return n.Focused && n.Editable ? "textarea" : null;
                return n.Editable ? "textarea" : null;
            case Kind.TabItem: return "tab";
            // A bullet on a web page is a list item too, and only text.
            case Kind.ListItem: return n.Web && !(n.Selects || n.Invokes || n.Toggles || n.Aria is "option") ? null : "listitem";
            case Kind.TreeItem: return "treeitem";
            case Kind.DataItem:
                if (n.Aria is "cell" or "gridcell" or "columnheader" or "rowheader") return n.Focused || n.Name.Length > 0 && (n.Invokes || n.Toggles) ? "row" : null;
                if (n.Web) return n.Selects || n.Invokes || n.Name.Length > 0 ? "row" : null;
                // The empty cells of a spreadsheet would fill the list.
                return n.Values && n.Value.Length == 0 && !n.Focused ? null : "row";
            case Kind.Slider: return "slider";
            // The number fields of a web page. In other programs a real field sits inside of it.
            case Kind.Spinner: return n.Editable ? "field" : null;
            case Kind.Image: return n.Name.Length > 0 && (n.Invokes || n.Toggles) ? "image" : null;
            case Kind.HeaderItem: return n.Invokes && n.Name.Length > 0 ? "button" : null;
            case Kind.Group or Kind.Text or Kind.Custom or Kind.Pane:
                if (n.Editable && n.Type != Kind.Text) return n.Password ? "password" : "textarea";
                if (n.Toggles) return "checkbox";
                if (n.Invokes) return "button";
                return n.Selects && n.Type != Kind.Text ? "listitem" : null;
            default: return null;
        }
    }

    private static bool Search(Node n) => n.Aria == "searchbox" || SearchIds.Contains(n.Id);

    private static bool Lines(Node n, double scale) => n.AriaProps.Contains("multiline=true", StringComparison.OrdinalIgnoreCase) || n.Box.H > 64 * scale;

    private static bool IsWindowButton(Node n, Box frame, double scale) => !n.Popup
        && n.Box.Y < frame.Y + 48 * scale && n.Box.X > frame.Right - 260 * scale
        && (WindowButtonIds.Contains(n.Id) || WindowButtonNames.Contains(n.Name.Trim()));

    /// <summary>On or off where the control has such a state. Tabs and rows only say when they are the chosen one.</summary>
    public static bool? State(Node n, string role)
    {
        if (n.Toggles) return n.Toggle switch { 0 => false, 1 => true, _ => null };
        if (role == "radio") return n.Selects ? n.Selected : null;
        return role is "tab" or "listitem" or "row" or "treeitem" or "menuitem" && n.Selects && n.Selected ? true : null;
    }

    /// <summary>With "show password" pressed it is an ordinary text field, but its name still tells.</summary>
    [GeneratedRegex(@"password|passcode|passphrase|passwort|kennwort|mot de passe|contraseña|\bclave\b|\bsenha\b|wachtwoord|\bpin\b|\bcvv\b|\bcvc\b|security code|card number|seed phrase|recovery (?:phrase|key)|secret key|api key", RegexOptions.IgnoreCase)]
    private static partial Regex PrivateName();

    /// <summary>A field that holds a password, a PIN or a card number, also when it shows it in the clear.</summary>
    public static bool Private(Node n) => n.Password || n.Type is Kind.Edit or Kind.Document or Kind.ComboBox or Kind.Spinner && !n.Page && (PrivateName().IsMatch(n.Name) || PrivateName().IsMatch(n.Help));

    public static string? ValueOf(Node n, string role)
    {
        if (n.Password || role == "password" || role is "field" or "textarea" && (PrivateName().IsMatch(n.Name) || PrivateName().IsMatch(n.Help))) return null;
        if (role == "slider") return n.Ranges ? n.Range.ToString("0.##", CultureInfo.InvariantCulture) : null;
        // A cell of a spreadsheet is called "B4", and what it holds is its value.
        if (role is not ("field" or "textarea" or "search" or "popup") && !(role == "row" && !n.Web && n.Values)) return null;
        var value = Clean(n.Value, ValueMax);
        // An empty field says so. Without that nobody could tell a form that was emptied after Save from one that cannot be read. Not for a
        // big text area: some editors have text and still give an empty value.
        if (value.Length == 0 && n.Values && role is "field" or "search" && n.Value.Length == 0) return "";
        // Some drop-downs repeat their choice as their name.
        return value.Length == 0 || value == Clean(n.Name, ValueMax) ? null : value;
    }

    // ---- labels ----------------------------------------------------------------------------------------------------

    /// <summary>What Chrome and Edge add to the name of a tab: "Inbox - Memory usage - 212 MB". It changes all the time, and a name that changes is not found again.</summary>
    [GeneratedRegex(@" [-–] [^-–]{3,40} [-–] [\d.,\s]+[KMGT]?[Bo]$")] private static partial Regex TabMemory();

    public static string Label(Node n, string role, int most = LabelMax)
    {
        var name = Clean(role == "tab" ? TabMemory().Replace(n.Name, "") : role == "popup" ? WithoutValue(n) : n.Name, most);
        // Some apps name a row after the program class behind it ("Shop.Models.Order"); the text inside is what shows.
        if (name.Length > 0 && !(n.Inside.Length > 0 && !name.Contains(' ') && name.Count(c => c == '.') >= 2 && role is "listitem" or "row" or "treeitem" && LooksLikeType(name))) return name;
        if (n.Help.Length > 0 && Clean(n.Help, most) is { Length: > 0 } help) return help;
        // Never what is written in a field.
        if (role is "field" or "textarea" or "search" or "password") return FromId(n);
        if (Clean(n.Inside, most) is { Length: > 0 } inside) return inside;
        return name.Length > 0 ? name : FromId(n);
    }

    /// <summary>
    /// Many drop-downs of web pages put what they show behind their name: "Department Select...", then "Department Finance". A name that
    /// changes is not found again, and the value stands beside it in the list anyway.
    /// </summary>
    private static string WithoutValue(Node n)
    {
        string name = n.Name.TrimEnd(), value = n.Value.Trim();
        if (value.Length == 0 || name.Length <= value.Length || !name.EndsWith(value, StringComparison.Ordinal)) return n.Name;
        var rest = name[..^value.Length];
        return char.IsLetterOrDigit(rest[^1]) || rest.TrimEnd(' ', ',', ':', '-', '–', '\n', '\t', '\u00A0') is not { Length: > 0 } label ? n.Name : label;
    }

    /// <summary>Whether the question for controls alone would have brought this one: the same tests as in <see cref="Uia"/>.</summary>
    public static bool Asked(Node n) => n.Dialog || n.Focused || n.Type switch
    {
        Kind.Button or Kind.Link or Kind.Edit or Kind.ListItem or Kind.MenuItem or Kind.CheckBox or Kind.TabItem or Kind.ComboBox or Kind.Radio or Kind.DataItem
            or Kind.TreeItem or Kind.Document or Kind.SplitButton or Kind.Slider or Kind.Menu or Kind.Spinner => true,
        Kind.Group or Kind.Text or Kind.Custom or Kind.Pane or Kind.Image or Kind.HeaderItem => n.Invokes || n.Toggles || n.Focusable && n.Values && !n.ReadOnly,
        _ => false,
    };

    /// <summary>Its label may be the text inside of it (<see cref="Label"/>), or what it is depends on whether there is something inside.</summary>
    public static bool NeedsInside(Node n) => n.Type switch
    {
        Kind.Document => true,
        Kind.Edit or Kind.Window => false,
        _ when Clean(n.Name, LabelMax) is { Length: > 0 } name => name.Count(c => c == '.') >= 2 && !name.Contains(' ') && LooksLikeType(name),
        _ => Clean(n.Help, LabelMax).Length == 0,
    };

    private static bool LooksLikeType(string name) => name.All(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '+' or '`') && !char.IsDigit(name[0]);

    /// <summary>A last resort for a nameless control: the id its programmer gave it, when that is made of words ("PlayPauseButton").</summary>
    private static string FromId(Node n)
    {
        if (n.Web || n.Id.Length is < 4 or > 40 || !n.Id.All(char.IsAsciiLetter) || !char.IsUpper(n.Id[0]) || n.Id.Count(char.IsUpper) > n.Id.Length / 2) return "";
        var words = new StringBuilder();
        foreach (var c in n.Id)
        {
            if (char.IsUpper(c) && words.Length > 0) words.Append(' ');
            words.Append(char.ToLowerInvariant(c));
        }
        return words.ToString();
    }

    /// <summary>One line without icon-font glyphs, control characters and doubled spaces, never longer than the limit and never cut inside a character.</summary>
    public static string Clean(string? text, int most)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(Math.Min(text.Length, most + 2));
        var gap = false;
        foreach (var c in text)
        {
            if (c is >= '\uE000' and <= '\uF8FF' or '\uFFFC' or '\uFFFD' or (>= '\u200B' and <= '\u200F') or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\uFEFF') continue;
            if (char.IsWhiteSpace(c) || char.IsControl(c)) { gap = sb.Length > 0; continue; }
            if (gap) { sb.Append(' '); gap = false; }
            sb.Append(c);
            if (sb.Length > most) break;
        }
        return sb.Length <= most ? sb.ToString() : Cut(sb.ToString(), most - 1).TrimEnd() + "…";
    }

    /// <summary>The first characters, never half of a pair.</summary>
    public static string Cut(string text, int most)
    {
        if (text.Length <= most) return text;
        var end = Math.Max(0, most);
        if (end > 0 && char.IsHighSurrogate(text[end - 1])) end--;
        return text[..end];
    }

    /// <summary>
    /// The label Claude wrote in a step names this control. Labels reach Claude shortened and come back a little changed,
    /// so a shared start or one inside the other is enough. A label that says something else means the numbers slipped.
    /// </summary>
    public static bool Names(string? said, string label)
    {
        var a = Plain(said);
        var b = Plain(label);
        if (a.Length == 0 || b.Length == 0) return true;
        if (a == b || a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal)) return true;
        var shared = a.Zip(b).TakeWhile(p => p.First == p.Second).Count();
        return shared >= 12 && shared >= Math.Min(a.Length, b.Length) * 0.6;
    }

    private static string Plain(string? s)
    {
        if (s is null) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    // ---- the list --------------------------------------------------------------------------------------------------

    /// <param name="frame">The front window. Only what shows inside it counts, apart from menus.</param>
    /// <param name="part">The part that scrolls. What lies under another window, such as the taskbar, counts like everything else: a row that was left
    /// out for that would be missing, and nobody would know. A click on it says what covers it.</param>
    /// <param name="after">The list begins at this height, because the one before showed what is above.</param>
    public static Picked Pick(IReadOnlyList<Node> nodes, Box frame, double scale, int most = Most, Box? part = null, double? after = null)
    {
        bool InPart(Candidate c) => !c.Front && (part is not { } p || c.Node.Box.MidX > p.X && c.Node.Box.MidX < p.Right && c.Node.Box.MidY > p.Y);
        var all = new List<Candidate>();
        var (dates, inside) = Dates(nodes);
        foreach (var n in nodes)
        {
            var box = n.Box;
            if (inside.Contains(n)) continue;
            if (!n.Enabled || box.W <= 2 || box.H <= 2) continue;
            if (!n.Popup && !box.Hits(frame)) continue;
            var parts = dates.GetValueOrDefault(n);
            if ((parts is null ? Role(n, frame, scale) : "field") is not { } role) continue;
            var c1 = new Candidate(n, role, Label(n, role), parts);
            // A clickable background is not a button.
            if (c1.Loose && role != "textarea" && (c1.Label.Length == 0 || Area(box) > 0.25 * Area(frame))) continue;
            all.Add(c1);
        }
        Layers(nodes, all, frame);
        Repeats(all);
        all.RemoveAll(c => c.Dropped);
        // The rest of a crowded screen: what the list before showed makes room.
        if (after is { } begin) all.RemoveAll(c => InPart(c) && !c.Focused && c.Node.Box.Y < begin);

        Score(all, scale);
        var cut = all.Count > most;
        var kept = cut ? all.OrderByDescending(c => c.Score).ThenBy(c => c.Node.Order).Take(most).ToList() : all;
        var ordered = Reading(kept.Where(c => c.Front).ToList(), scale).Concat(Reading(kept.Where(c => !c.Front).ToList(), scale)).ToList();
        var controls = new List<Control>(ordered.Count);
        foreach (var c in ordered)
            controls.Add(new Control(controls.Count + 1, c.Role, c.Label, c.Node.Box, State(c.Node, c.Role), c.Parts is null ? ValueOf(c.Node, c.Role) : When(c.Parts), c.Focused));
        // What has no name or is tiny is left out anywhere, and is no loss.
        var lost = cut ? all.Except(kept).Where(c => InPart(c) && c.Label.Length > 0 && Math.Min(c.Node.Box.W, c.Node.Box.H) >= 8 * scale).ToList() : [];
        Rest? rest = null;
        if (lost.Count > 0)
        {
            var from = lost.Min(c => c.Node.Box.Y);
            var whole = kept.Where(c => InPart(c) && c.Node.Box.Y < from).Select(c => c.Node.Box.Y).DefaultIfEmpty(from).Max();
            // The controls of one row do not all begin at the same height.
            rest = new(from, whole - 8 * scale, [.. lost.Select(c => c.Label)]);
        }
        return new Picked(controls, ordered.Select(c => c.Node).ToList(), cut, rest);
    }

    /// <summary>
    /// Everything with a name in the part that scrolls stands on the list. The end of a page is only the end when it does, however the list
    /// came to be short: a slow app, a limit, or a window that hangs over the screen. Compared by place, because a row can stand on the list
    /// as the link in it, and names change.
    /// </summary>
    /// <param name="listed">What the list was made of; now: everything that is in the window.</param>
    /// <param name="after">The list began at this height, because the one before showed what is above.</param>
    public static bool AllListed(IReadOnlyList<Node> listed, IReadOnlyList<Node> now, Box part, double? after, Box frame, double scale)
    {
        bool Counts(Node n) => !n.Popup && !n.Page && n.Box.MidX > part.X && n.Box.MidX < part.Right && n.Box.MidY > part.Y && n.Box.Y >= (after ?? double.MinValue)
            && Clean(n.Name, LabelMax).Length > 0 && Math.Min(n.Box.W, n.Box.H) >= 8 * scale;
        // A list or a pane around the rows covers them all and says nothing about them.
        return Pick(now, frame, scale, int.MaxValue).Nodes.Where(Counts).All(n => listed.Any(l => Math.Abs(l.Box.MidY - n.Box.MidY) < Math.Max(l.Box.H, n.Box.H) / 2 && Overlap(l.Box, n.Box) > 0.3 * Math.Min(Area(l.Box), Area(n.Box))));
    }

    /// <summary>
    /// The date and time fields of a web page: a field with one number field each for month, day and year inside, and a button for a
    /// calendar. Claude sees one field, and <see cref="Input.Hands"/> fill in its parts.
    /// </summary>
    private static (Dictionary<Node, List<Node>> Dates, HashSet<Node> Inside) Dates(IReadOnlyList<Node> nodes)
    {
        var dates = new Dictionary<Node, List<Node>>();
        var inside = new HashSet<Node>();
        var numbers = nodes.Where(n => n is { Type: Kind.Spinner, Web: true }).ToList();
        if (numbers.Count < 2) return (dates, inside);
        foreach (var field in nodes.Where(n => n is { Web: true, Values: true, Texts: false } && n.Type is Kind.Edit or Kind.Group))
        {
            // The browser names each part after the whole: "Month Start date".
            var parts = numbers.Where(p => p.Order > field.Order && Inside(p.Box, field.Box) && p.Name.Contains(field.Name, StringComparison.Ordinal)).OrderBy(p => p.Order).ToList();
            if (parts.Count < 2 || WhenText.Kinds([.. parts.Select(p => (p.Name, 0.0))]) is null && !(field.Type == Kind.Edit && parts.Count > 2)) continue;
            dates[field] = parts;
            inside.UnionWith(parts);
            inside.UnionWith(nodes.Where(b => b.Type == Kind.Button && b.Web && b.Order > field.Order && Inside(b.Box, field.Box)));
        }
        return (dates, inside);
    }

    private static string? When(IReadOnlyList<Node> parts) => WhenText.Shown([.. parts.Select(p => (p.Name, p.Value))]) is { Length: > 0 } value ? value : null;

    /// <summary>A dialog or menu drawn inside the window: its controls come first, and what it covers cannot be clicked, so it goes.</summary>
    private static void Layers(IReadOnlyList<Node> nodes, List<Candidate> all, Box frame)
    {
        foreach (var layer in nodes.Where(n => (n.Dialog || n.Type == Kind.Menu) && !n.Popup && Area(n.Box) > 800 && Area(n.Box) < 0.85 * Area(frame)).Take(6))
        {
            var under = all.Where(c => !c.Front && c.Node.Order < layer.Order && !Inside(layer.Box, c.Node.Box) && Holds(layer.Box, c.Node.Box)).ToList();
            foreach (var c in under) c.Dropped = true;
            // A menu that covers nothing is part of the page, such as a navigation bar.
            if (!layer.Dialog && under.Count == 0) continue;
            foreach (var c in all) if (c.Node.Order > layer.Order && Holds(layer.Box, c.Node.Box)) c.Front = true;
        }
    }

    private static void Repeats(List<Candidate> all)
    {
        // Close neighbours only: a control and its repeat sit on the same spot.
        var byTop = all.Where(c => !c.Dropped).OrderBy(c => c.Node.Box.Y).ToList();
        for (int i = 0; i < byTop.Count; i++)
        {
            var a = byTop[i];
            if (a.Dropped) continue;
            for (int k = i + 1; k < byTop.Count && byTop[k].Node.Box.Y < a.Node.Box.Bottom; k++)
            {
                var b = byTop[k];
                if (b.Dropped || a.Node.Popup != b.Node.Popup) continue;
                var both = Overlap(a.Node.Box, b.Node.Box);
                if (both <= 0) continue;
                var share = both / Math.Max(1, Math.Min(Area(a.Node.Box), Area(b.Node.Box)));
                if (share < 0.75) continue;
                var weak = Weaker(a, b, both);
                if (weak is null) continue;
                weak.Dropped = true;
                if (weak == a) break;
            }
        }
    }

    /// <summary>Which of two controls on the same spot says nothing new, or null when both do.</summary>
    private static Candidate? Weaker(Candidate a, Candidate b, double both)
    {
        if (a.Node.Focused != b.Node.Focused) { var other = a.Node.Focused ? b : a; return other.Loose ? other : null; }
        var same = a.Label == b.Label || a.Label.Length == 0 || b.Label.Length == 0;
        // Text or a picture inside a real control belongs to it.
        if (a.Loose != b.Loose)
        {
            var loose = a.Loose ? a : b;
            var firm = a.Loose ? b : a;
            if (loose.Role == "textarea") return null;
            if (Area(loose.Node.Box) <= Area(firm.Node.Box) * 1.1) return loose;
            return same || loose.Label.Contains(firm.Label, StringComparison.Ordinal) && both > 0.5 * Area(loose.Node.Box) ? loose : null;
        }
        if (!same) return a.Loose && b.Loose && both > 0.9 * Math.Max(Area(a.Node.Box), Area(b.Node.Box)) ? b : null;
        if (a.Role == b.Role) return a.Label.Length == 0 ? a : b.Label.Length == 0 ? b : both > 0.7 * Math.Max(Area(a.Node.Box), Area(b.Node.Box)) ? b : null;
        // A row that only repeats the link or button inside it.
        if (Listy(a.Role) != Listy(b.Role) && a.Label == b.Label && a.Label.Length > 0) return Listy(a.Role) ? a : b;
        return null;
    }

    private static bool Listy(string role) => role is "listitem" or "row" or "treeitem";

    /// <summary>
    /// What stays when there is too much: fields and buttons before links, links before rows, and each kind worth a little
    /// less the more of it came before. So ten thousand rows never push out the toolbar, and the first rows still beat the
    /// hundredth link.
    /// </summary>
    private static void Score(List<Candidate> all, double scale)
    {
        var seen = new Dictionary<string, int>();
        foreach (var c in all.OrderBy(c => c.Node.Order))
        {
            var kind = Listy(c.Role) ? "row" : c.Role;
            var index = seen.TryGetValue(kind, out var n) ? n : 0;
            seen[kind] = index + 1;
            var (worth, fade) = c.Role switch
            {
                "field" or "textarea" or "search" or "password" => (100, 0.2),
                "checkbox" or "radio" or "switch" or "slider" or "popup" => (94, 0.25),
                "button" => (90, 0.2),
                "menu" or "tab" => (88, 0.4),
                "menuitem" => (86, 0.2),
                "link" => (80, 0.25),
                "window button" => (62, 0),
                "image" => (55, 0.4),
                _ => (72, 0.5),
            };
            c.Score = worth - fade * index;
            if (c.Label.Length == 0) c.Score -= 45;
            if (Math.Min(c.Node.Box.W, c.Node.Box.H) < 8 * scale) c.Score -= 25;
            if (c.Node.Selected && c.Node.Selects) c.Score += 25;
            if (c.Front) c.Score += 500;
            if (c.Focused) c.Score += 1000;
        }
    }

    /// <summary>Top to bottom, and left to right on one line. Tall things count by their top line.</summary>
    private static List<Candidate> Reading(List<Candidate> items, double scale)
    {
        double Line(Candidate c) => c.Node.Box.Y + Math.Min(c.Node.Box.H / 2, 18 * scale);
        var output = new List<Candidate>(items.Count);
        var line = new List<Candidate>();
        double start = 0;
        foreach (var c in items.OrderBy(Line).ThenBy(c => c.Node.Order))
        {
            if (line.Count > 0 && Line(c) - start > 10 * scale) { output.AddRange(line.OrderBy(x => x.Node.Box.X).ThenBy(x => x.Node.Order)); line.Clear(); }
            if (line.Count == 0) start = Line(c);
            line.Add(c);
        }
        output.AddRange(line.OrderBy(x => x.Node.Box.X).ThenBy(x => x.Node.Order));
        return output;
    }

    // ---- text ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Pieces of text to lines: what sits side by side goes on one line, and nothing is said twice in a row. Rows of
    /// bullets are hidden passwords and stay out.
    /// </summary>
    public static string Join(IEnumerable<(string Text, Box Box)> pieces, int most)
    {
        var sb = new StringBuilder();
        Box last = default;
        var before = "";
        foreach (var (raw, box) in pieces)
        {
            var text = Clean(raw, 4000);
            if (text.Length == 0 || text == before || text.All(c => c is '•' or '●' or '*' or '·')) continue;
            if (sb.Length > 0)
            {
                var side = box.X >= last.Right - 4 && Math.Min(box.Bottom, last.Bottom) - Math.Max(box.Y, last.Y) > 0.5 * Math.Min(box.H, last.H);
                // A bold word or a link in the middle of a paragraph starts inside the paragraph's place.
                var inside = !side && last.H > box.H * 1.4 && box.Y > last.Y + 4 && box.Y < last.Bottom - 4 && box.X >= last.X && box.X < last.Right;
                sb.Append(inside || side && box.X - last.Right < 14 ? " " : side ? "  " : "\n");
            }
            sb.Append(text);
            before = text;
            last = box;
            if (sb.Length >= most) break;
        }
        return Cut(sb.ToString(), most);
    }

    /// <summary>Text as an app gave it, with ordinary line breaks and no long runs of blank lines or spaces.</summary>
    public static string Tidy(string? text, int most)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(Math.Min(text.Length, most));
        int breaks = 0, spaces = 0;
        var before = '\0';
        foreach (var c in text)
        {
            var pair = c == '\n' && before == '\r';
            before = c;
            if (pair) continue;
            var ch = c is '\r' or '\v' or '\f' or '\u2028' or '\u2029' ? '\n' : c == '\u00A0' ? ' ' : c;
            if (ch == '\n') { breaks++; spaces = 0; continue; }
            if (ch != '\t' && char.IsControl(ch) || ch is '\uFFFC' or '\uFEFF' or '\u200B') continue;
            if (ch is ' ' or '\t') { spaces++; continue; }
            if (breaks > 0 && sb.Length > 0) sb.Append('\n', Math.Min(breaks, 2)).Append(' ', Math.Min(spaces, 8));
            else if (spaces > 0 && sb.Length > 0) sb.Append(' ', Math.Min(spaces, 2));
            breaks = spaces = 0;
            sb.Append(ch);
            if (sb.Length >= most) break;
        }
        return Cut(sb.ToString(), most);
    }

    // ---- places ----------------------------------------------------------------------------------------------------

    public static double Area(Box b) => b.Empty ? 0 : b.W * b.H;

    public static double Overlap(Box a, Box b)
    {
        var w = Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X);
        var h = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y);
        return w <= 0 || h <= 0 ? 0 : w * h;
    }

    public static Box Meet(Box a, Box b)
    {
        var x = Math.Max(a.X, b.X);
        var y = Math.Max(a.Y, b.Y);
        return new Box(x, y, Math.Max(0, Math.Min(a.Right, b.Right) - x), Math.Max(0, Math.Min(a.Bottom, b.Bottom) - y));
    }

    /// <summary><paramref name="a"/> lies completely in <paramref name="b"/>.</summary>
    public static bool Inside(Box a, Box b) => a.X >= b.X - 1 && a.Y >= b.Y - 1 && a.Right <= b.Right + 1 && a.Bottom <= b.Bottom + 1;

    /// <summary>The middle of <paramref name="b"/> lies in <paramref name="a"/>.</summary>
    public static bool Holds(Box a, Box b) => b.MidX >= a.X && b.MidX < a.Right && b.MidY >= a.Y && b.MidY < a.Bottom;
}
