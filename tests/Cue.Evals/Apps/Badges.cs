using Cue.Core;

namespace Cue.Evals;

/// <summary>A second form that the same people go into: the roster on the first tab of the browser, badges on the second.</summary>
internal sealed class BadgeSite : FakeWindow
{
    private readonly PeopleSite list;
    private readonly Field name = new(), department = new();
    private bool form;
    public List<(string Name, string Department)> Stored { get; } = [];
    public BadgeSite(FakeDesktop pc, IReadOnlyList<Person> people) : base(pc, "Google Chrome", "chrome.exe") => list = new(pc, people);
    public override string Title => (form ? "Badge form - Northwind Badges" : "Team roster - Northwind People") + " - Google Chrome";
    public override string? Url => form ? "https://badges.northwind.example/new" : list.Url;
    protected override bool OnKey(string chord) { if (chord is not ("ctrl+tab" or "ctrl+shift+tab" or "ctrl+pagedown" or "ctrl+pageup")) return false; form = !form; Focus = null; return true; }
    public override IEnumerable<Item> Items()
    {
        yield return new Item("tab:0", "tab", "Team roster - Northwind People") { On = !form, Click = () => form = false };
        yield return new Item("tab:1", "tab", "Badge form - Northwind Badges") { On = form, Click = () => form = true };
        if (!form) yield break;
        yield return Input("Full name", name); yield return Input("Department", department);
        yield return Button("Print badge and add another", () => { if (name.Text.Length == 0) return; Stored.Add((name.Text.Trim(), department.Text.Trim())); name.Set(""); department.Set(""); });
    }
    public override string Text => form ? "Badge form\nFull name\nDepartment" : list.Text;
}

/// <summary>A program with one form. The first field can keep its text after a save, as a date often does.</summary>
internal sealed class FormApp(FakeDesktop pc, string app, string title, string url, bool keepsFirst, params string[] fields) : FakeWindow(pc, app, url.Length > 0 ? "chrome.exe" : "hours.exe")
{
    private readonly Field[] values = [.. fields.Select(_ => new Field())];
    public List<string[]> Stored { get; } = [];
    public override string Title => title;
    public override string? Url => url.Length > 0 ? url : null;
    public FormApp Holds(string first) { values[0].Set(first); return this; }
    public override IEnumerable<Item> Items()
    {
        for (var i = 0; i < fields.Length; i++) yield return Input(fields[i], values[i]);
        yield return Button("Save", () =>
        {
            if (values[1].Text.Length == 0) return;
            Stored.Add([.. values.Select(v => v.Text.Trim())]);
            foreach (var v in keepsFirst ? values.Skip(1) : values) v.Set("");
        });
    }
}
