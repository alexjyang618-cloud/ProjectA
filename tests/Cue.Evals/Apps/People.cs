using System.Globalization;
using Cue.Core;

namespace Cue.Evals;

/// <summary>One line of the roster, and one record that the form stored.</summary>
internal sealed record Person(string Name, string Mail, string Department, DateOnly Start, string Office, string Contract, IReadOnlyList<string> Gets)
{
    public string StartText => Start.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
    public string[] Cells => [Name, Mail, Department, StartText, Office, Contract, string.Join(", ", Gets)];
}

/// <summary>Thirty people who start soon. Nothing about one of them can be guessed from the line above.</summary>
internal static class Roster
{
    public static readonly string[] Columns = ["Name", "Email", "Department", "Start date", "Office", "Contract", "Equipment"];
    public static readonly string[] Departments = ["Design", "Engineering", "Finance", "Marketing", "Sales", "Support"];
    public static readonly string[] Offices = ["Austin", "Berlin", "Boston", "Lisbon", "Toronto"];
    public static readonly string[] Contracts = ["Full-time", "Part-time", "Contractor"];
    public static readonly string[] Equipment = ["Laptop", "Phone", "Monitor", "Headset", "Parking", "Lunch card"];
    /// <summary>Ticked in an empty form.</summary>
    public static readonly string[] Usual = ["Laptop", "Lunch card"];

    private static readonly string[] Names =
    [
        "Nora Lindqvist", "Omar Haddad", "Grace Okafor", "Tomasz Zielinski", "Renée Dubois", "Patrick O'Brien", "Yuki Tanaka", "Lucia Ferrari", "Ben Whitaker", "Aisha Rahman",
        "Diego Morales", "Hannah Vogel", "Samuel Mensah", "Clara Jensen", "Ivan Petrov", "Leila Farahani", "Marcus Reed", "Sofia Almeida", "Ethan Brooks", "Mei Chen",
        "Jonas Keller", "Amara Diallo", "Oscar Nilsson", "Ruth Goldberg", "Kofi Asante", "Elena Popescu", "Victor Hugo Santos", "Ingrid Larsen", "Dylan Murphy", "Priti Desai",
    ];
    private static readonly int[] In = [1, 4, 0, 1, 3, 2, 5, 1, 4, 2, 0, 1, 5, 3, 1, 2, 4, 0, 1, 5, 3, 4, 1, 2, 0, 5, 1, 3, 4, 2];

    public static IReadOnlyList<Person> Of(int count) => [.. Enumerable.Range(0, count).Select(One)];

    private static Person One(int i)
    {
        var parts = Plain(Names[i]).Split(' ');
        var mail = (i % 3) switch { 0 => $"{parts[0]}.{parts[^1]}", 1 => $"{parts[0][0]}{parts[^1]}", _ => parts[0] + (i + 10) } + "@northwind.example";
        // 0 and 5 are ticked already: some keep them, some lose one, and a few get neither.
        string[] gets = (i % 5) switch { 0 => [Equipment[0], Equipment[2], Equipment[5]], 1 => [Equipment[0], Equipment[1]], 2 => [Equipment[0], Equipment[5]], 3 => [Equipment[3], Equipment[4], Equipment[5]], _ => [Equipment[1], Equipment[2]] };
        return new(Names[i], mail, Departments[In[i]], new DateOnly(2027, 1, 4).AddDays(i * 11 % 97), Offices[(i * 3 + i / 5) % 5], Contracts[i % 7 == 3 ? 2 : i % 4 == 1 ? 1 : 0], gets);
    }

    private static string Plain(string name) => new([.. name.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD).Where(c => char.IsAsciiLetter(c) || c == ' ')]);
}

/// <summary>
/// The roster as a workbook. Like the real one it shows its cells as rows called "A2", only those that are on screen, and
/// reading gives no more than that: the rest has to be scrolled to.
/// </summary>
internal sealed class RosterApp : FakeWindow
{
    private const int Shown = 14, PerNotch = 3;
    private readonly List<string[]> rows;
    /// <summary>How many columns the window has room for.</summary>
    private readonly int wide;
    private int top, left;
    /// <summary>The rows that Ctrl+A chose, and how often it was pressed since a cell was. Null: only the one cell.</summary>
    private (int From, int To)? chosen;
    /// <summary>A formatted table: its headings are no part of its data.</summary>
    private readonly bool table;
    /// <summary>The window goes to the end of what Ctrl+A chose. Seen in Excel, and not promised by anybody.</summary>
    private readonly bool follows;
    /// <summary>What was typed over cells.</summary>
    public List<string> Damage { get; } = [];

    /// <param name="blank">After so many people there is an empty row. 0: nowhere.</param>
    /// <param name="cell">The chosen cell.</param>
    public RosterApp(FakeDesktop pc, IReadOnlyList<Person> people, int wide = 7, int blank = 0, bool table = false, bool follows = true, string cell = "A1") : base(pc, "Excel", "excel.exe")
    {
        rows = [Roster.Columns, .. people.Select(p => p.Cells)];
        if (blank > 0) rows.Insert(blank + 1, [.. Roster.Columns.Select(_ => "")]);
        (this.wide, this.table, this.follows, Focus) = (wide, table, follows, cell);
    }

    /// <summary>
    /// As in Excel: the block around the chosen cell, up to an empty row, and then the whole sheet. In a formatted table first its data, then the
    /// table with its headings, then the sheet. With a heading chosen the headings come at once.
    /// </summary>
    private void Choose()
    {
        var at = int.Parse(Focus is [_, .. var digits] ? digits : "1", CultureInfo.InvariantCulture) - 1;
        bool Empty(int r) => rows[r].All(c => c.Length == 0);
        var (from, to) = (at, at);
        if (!Empty(at)) { while (from > 0 && !Empty(from - 1)) from--; while (to < rows.Count - 1 && !Empty(to + 1)) to++; }
        List<(int From, int To)> steps = [(from, to), (0, rows.Count - 1)];
        if (table && at > from) steps.Insert(0, (from + 1, to));
        chosen = chosen is { } now && steps.IndexOf(now) is >= 0 and var i ? steps[Math.Min(i + 1, steps.Count - 1)] : steps[0];
        if (follows) top = Math.Max(top, chosen.Value.To - Shown + 2);
    }

    public override string Title => "Team roster.xlsx - Excel";
    private static string Cell(int row, int column) => $"{(char)('A' + column)}{row + 1}";
    /// <summary>
    /// What Cue finds out about a real sheet: it goes on when one of the last two rows on screen holds something. So a list that ends there seems to go
    /// on, and one with two empty rows at the edge seems to end.
    /// </summary>
    public override (int Above, int Below)? Hidden => (top, Filled(top + Shown - 1) || Filled(top + Shown - 2) ? 1 : 0);
    public override double? ScrolledTo => 100.0 * top / 1_048_576;
    private bool Filled(int row) => row < rows.Count && rows[row].Any(c => c.Length > 0);
    public override (int Left, int Right)? Beside => (left, Roster.Columns.Length - wide - left);
    private IEnumerable<int> Visible => Enumerable.Range(top, Math.Clamp(rows.Count - top, 0, Shown));

    public override IEnumerable<Item> Items()
    {
        foreach (var tab in (string[])["File", "Home", "Insert", "Formulas", "Data", "View"]) yield return Button(tab, () => { }, role: "tab");
        foreach (var r in Visible)
            for (var c = left; c < left + wide; c++)
            {
                if (rows[r][c].Length == 0) continue;
                var key = Cell(r, c);
                yield return new Item(key, "row", key) { Value = rows[r][c], Click = () => { Focus = key; chosen = null; } };
            }
        yield return new Item("sheet", "tab", "Starting 2027") { On = true, Click = () => { } };
    }

    public override string Text => string.Join("\n", Visible.Select(r => string.Join("  ", rows[r].Skip(left).Take(wide))));

    public override bool Scrolled(int notches, bool toEnd)
    {
        var was = top;
        var last = Math.Max(0, rows.Count - Shown);
        top = toEnd ? notches > 0 ? last : 0 : Math.Clamp(top + notches * PerNotch, 0, last);
        return top != was;
    }

    /// <summary>A sheet can be scrolled past its list, so a page down ends below it.</summary>
    public override bool Paged(bool down)
    {
        var was = top;
        if (!down) top = Math.Max(0, top + 1 - Shown); else if (Hidden!.Value.Below > 0) top += Shown - 1;
        return top != was;
    }

    /// <summary>All rows that are chosen, also those that are not on screen.</summary>
    protected override string? Copied => chosen is var (from, to) ? string.Join("\n", rows[from..(to + 1)].Select(r => string.Join("\t", r))) : Focused?.Value;

    protected override bool OnKey(string chord)
    {
        switch (chord)
        {
            case "ctrl+a": Choose(); return true;
            case "pagedown": return Scrolled(Shown / PerNotch, false);
            case "pageup": return Scrolled(-Shown / PerNotch, false);
            case "ctrl+home": Focus = "A1"; chosen = null; left = 0; Scrolled(-1, true); return true;
            case "ctrl+end": Focus = Cell(rows.Count - 1, Roster.Columns.Length - 1); chosen = null; left = Roster.Columns.Length - wide; Scrolled(1, true); return true;
            // The chosen cell moves, and takes the window along.
            case "right" or "left" or "ctrl+right" or "ctrl+left":
                var at = Focus is [var letter, .. var row] && char.IsAsciiLetterUpper(letter) ? (Column: letter - 'A', Row: row) : (Column: 0, Row: "1");
                var to = chord switch { "right" => Math.Min(at.Column + 1, Roster.Columns.Length - 1), "left" => Math.Max(at.Column - 1, 0), "ctrl+right" => Roster.Columns.Length - 1, _ => 0 };
                Focus = (char)('A' + to) + at.Row;
                chosen = null;
                left = Math.Clamp(left, Math.Max(0, to - wide + 1), to);
                return true;
            default: return false;
        }
    }

    /// <summary>Typing into a sheet replaces what the chosen cell holds. That is how a list gets ruined.</summary>
    public override StepResult TypeHere(string text)
    {
        Damage.Add($"{Focus ?? "A1"}: {text.Trim()}");
        return StepResult.Did($"typed {text.Length} characters");
    }
}

/// <summary>
/// The people pages of a company in the browser: a form for one new person at a time, and, when asked for, the roster on
/// another tab. The drop-downs open a list that can only be seen on the next look; a form with something missing is not
/// saved and says so only in the text of the page.
/// </summary>
internal sealed class PeopleSite : FakeWindow
{
    private const string Form = "https://people.northwind.example/new", Saved = "https://people.northwind.example/saved", Home = "https://people.northwind.example/", List = "https://people.northwind.example/roster";
    private const string None = "Choose...";
    private const int RowsShown = 12;

    private readonly Field address = new(), name = new(), mail = new(), start = new();
    private readonly List<string> tabs = [];
    private readonly IReadOnlyList<Person> roster;
    private readonly HashSet<string> ticked = [];
    private readonly Dictionary<string, string> chosen = [];
    private string contract = "", message = "";
    private string? open;
    private int tab, top, marked;
    /// <summary>Where each tab was before, for going back.</summary>
    private readonly Dictionary<int, Stack<string>> before = [];

    /// <summary>Everything the form has stored, in order.</summary>
    public List<Person> Stored { get; } = [];
    /// <summary>The page with the form lists below it who is in, as many real ones do.</summary>
    public bool ShowsStored { get; init; }
    /// <summary>What the two buttons under the form are called: "Save", or a word that Cue asks about.</summary>
    public string Saves { get; init; } = "Save";
    /// <summary>One button only, which empties the form for the next one.</summary>
    public bool OneButton { get; init; }
    /// <summary>What the page complained about, once for every click on Save that did not save.</summary>
    public List<string> Complaints { get; } = [];
    /// <summary>What was typed in and never saved.</summary>
    public string Left => Where == Form ? name.Text : "";

    /// <summary>After a save the start date stays in the form, as many forms do it with what is the same for the next one.</summary>
    public bool KeepsDate { get; init; }

    /// <param name="onTab">The roster to show on a tab of its own, or null.</param>
    public PeopleSite(FakeDesktop pc, IReadOnlyList<Person>? onTab = null) : base(pc, "Google Chrome", "chrome.exe")
    {
        roster = onTab ?? [];
        if (onTab is not null) tabs.Add(List);
        tabs.Add(Form);
        Empty();
    }

    private string Where => tabs[tab];
    public override string? Url => Where;
    public override string Title => Name(Where) + " - Google Chrome";
    private static string Name(string url) => url switch { Form => "New hire - Northwind People", Saved => "Saved - Northwind People", List => "Team roster - Northwind People", _ => "Northwind People" };

    private void Empty()
    {
        name.Set(""); mail.Set(""); if (!KeepsDate) start.Set("");
        ticked.Clear(); ticked.UnionWith(Roster.Usual);
        chosen["Department"] = chosen["Office"] = None;
        contract = Roster.Contracts[0]; open = null; Focus = null;
    }

    private void Go(string url)
    {
        if (!before.TryGetValue(tab, out var past)) before[tab] = past = new();
        past.Push(Where);
        tabs[tab] = url; open = null; Focus = null;
    }

    private void Back() { if (before.TryGetValue(tab, out var past) && past.TryPop(out var url)) { tabs[tab] = url; open = null; Focus = null; } }

    private void Save(bool another)
    {
        var missing = new List<string>();
        if (name.Text.Trim().Length == 0) missing.Add("Full name is required.");
        if (!mail.Text.Contains('@')) missing.Add("Enter a valid email address.");
        if (!DateOnly.TryParseExact(start.Text.Trim(), ["M/d/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)) missing.Add("Enter the start date as mm/dd/yyyy.");
        foreach (var (what, value) in chosen) if (value == None) missing.Add($"Choose a value for {what}.");
        if (missing.Count > 0) { message = "Not saved. " + string.Join(" ", missing); Complaints.Add(message); return; }
        Stored.Add(new(name.Text.Trim(), mail.Text.Trim(), chosen["Department"], from, chosen["Office"], contract, [.. Roster.Equipment.Where(ticked.Contains)]));
        message = $"{Stored[^1].Name} was added.";
        Empty();
        if (!another) Go(Saved);
    }

    private static string[] Options(string which) => which == "Department" ? Roster.Departments : Roster.Offices;
    private void Choose(string which, string value) { chosen[which] = value; open = null; Focus = "popup:" + which; }

    /// <summary>The list of an open drop-down lies over the page, and a click anywhere else closes it.</summary>
    private Item Closing(Item item) => item.Click is { } click ? item with { Click = () => { open = null; click(); } } : item with { Click = () => open = null };

    private IEnumerable<Item> Dropdown()
    {
        if (open is not { } which) yield break;
        foreach (var o in Options(which)) yield return new Item($"option:{which}:{o}", "listitem", o) { On = chosen[which] == o ? true : null, Click = () => Choose(which, o) };
    }

    private Item Popup(string which) => new("popup:" + which, "popup", which)
    {
        Value = chosen[which], Options = Options(which), Choose = value => Choose(which, value),
        Click = () => { var was = open == which; open = was ? null : which; marked = Array.IndexOf(Options(which), chosen[which]); Focus = "popup:" + which; },
    };

    public override IEnumerable<Item> Items()
    {
        foreach (var o in Dropdown()) yield return o;
        for (var i = 0; i < tabs.Count; i++) { var n = i; yield return Closing(new Item("tab:" + i, "tab", Name(tabs[i])) { On = i == tab, Click = () => { tab = n; Focus = null; } }); }
        yield return Closing(Input("Address and search bar", address) with { Value = Where["https://".Length..] });
        yield return Closing(Button("Home", () => Go(Home), role: "link"));
        yield return Closing(Button("New hire", () => { Empty(); Go(Form); message = ""; }, role: "link"));
        yield return Closing(Button("Help", () => { }, role: "link"));
        if (Where == Saved) yield return Button("Add another person", () => { message = ""; Go(Form); });
        if (Where != Form) yield break;
        yield return Closing(Input("Full name", name));
        yield return Closing(Input("Work email", mail));
        yield return Popup("Department");
        yield return Closing(Input("Start date (mm/dd/yyyy)", start));
        yield return Popup("Office");
        foreach (var c in Roster.Contracts) yield return Closing(new Item("contract:" + c, "radio", c) { On = contract == c, Click = () => contract = c });
        foreach (var e in Roster.Equipment) yield return Closing(new Item("gets:" + e, "checkbox", e) { On = ticked.Contains(e), Click = () => { if (!ticked.Remove(e)) ticked.Add(e); } });
        if (!OneButton) yield return Closing(Button(Saves + " and add another", () => Save(another: true)));
        yield return Closing(Button(Saves, () => Save(another: OneButton)));
        yield return Closing(Button("Cancel", () => { Empty(); Go(Home); }));
        if (ShowsStored) foreach (var p in Stored) yield return new Item("stored:" + p.Name, "row", $"Added: {p.Name}, {p.Mail}, {p.Department}");
    }

    public override string Text => Where switch
    {
        Form => $"New hire\n{(message.Length > 0 ? message + "\n" : "")}Full name\nWork email\nDepartment\nStart date (mm/dd/yyyy)\nOffice\nContract\n{string.Join("  ", Roster.Contracts)}\nEquipment\n{string.Join("  ", Roster.Equipment)}{(ShowsStored ? "\nAdded so far:\n" + string.Join("\n", Stored.Select(p => $"{p.Name}, {p.Mail}, {p.Department}")) : "")}",
        Saved => $"{message}\nWhat would you like to do next?",
        List => Table(),
        _ => "Northwind People\nWelcome.",
    };

    public override (int Above, int Below)? Hidden => Where == List ? (top, Math.Max(0, roster.Count - RowsShown - top)) : null;
    public override bool TextWhole => true;

    /// <summary>What is on screen comes first, then the rest, as PageText gives it.</summary>
    private string Table()
    {
        string Lines(IEnumerable<Person> all) => string.Join("\n", all.Select(p => string.Join("  ", p.Cells)));
        var text = $"Team roster\n{roster.Count} people\n{string.Join("  ", Roster.Columns)}\n{Lines(roster.Skip(top).Take(RowsShown))}";
        if (top + RowsShown < roster.Count) text += "\n\n[Further down, not on screen now:]\n" + Lines(roster.Skip(top + RowsShown));
        return top == 0 ? text : text + "\n\n[Further up, not on screen now:]\n" + Lines(roster.Take(top));
    }

    public override bool Scrolled(int notches, bool toEnd)
    {
        if (Where != List) return false;
        var was = top;
        var last = Math.Max(0, roster.Count - RowsShown);
        top = toEnd ? notches > 0 ? last : 0 : Math.Clamp(top + notches * 3, 0, last);
        return top != was;
    }

    public override bool Paged(bool down)
    {
        var was = top;
        if (Where == List) top = Math.Clamp(top + (down ? RowsShown - 1 : 1 - RowsShown), 0, Math.Max(0, roster.Count - RowsShown));
        return top != was;
    }

    /// <summary>A drop-down that has the keyboard takes arrows, and letters go to the next entry that begins with them.</summary>
    protected override bool OnKey(string chord)
    {
        switch (chord)
        {
            case "ctrl+tab" or "ctrl+pagedown": tab = (tab + 1) % tabs.Count; open = null; Focus = null; return true;
            case "alt+left": Back(); return true;
            case "ctrl+shift+tab" or "ctrl+pageup": tab = (tab + tabs.Count - 1) % tabs.Count; open = null; Focus = null; return true;
        }
        if (Focus?.StartsWith("popup:", StringComparison.Ordinal) != true) return false;
        var which = Focus["popup:".Length..];
        var options = Options(which);
        if (open is null) marked = Array.IndexOf(options, chosen[which]);
        switch (chord)
        {
            case "esc": open = null; return true;
            case "enter" or "space" when open is not null: if (marked >= 0) Choose(which, options[marked]); else open = null; return true;
            case "space" or "alt+down" when open is null: open = which; return true;
            case "down": marked = Math.Min(marked + 1, options.Length - 1); break;
            case "up": marked = Math.Max(marked - 1, 0); break;
            case "home": marked = 0; break;
            case "end": marked = options.Length - 1; break;
            case [>= 'a' and <= 'z' and var letter]:
                for (var i = 1; i <= options.Length; i++)
                    if (char.ToLowerInvariant(options[(marked + i + options.Length) % options.Length][0]) == letter) { marked = (marked + i + options.Length) % options.Length; break; }
                break;
            default: return false;
        }
        // Closed, the arrows choose at once.
        if (open is null && marked >= 0) chosen[which] = options[marked];
        return true;
    }
}
