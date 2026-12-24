using Cue.Core;

namespace Cue.Evals;

/// <summary>A small business program: a list of vendors, and a form for one of them.</summary>
internal sealed class VendorApp(FakeDesktop pc) : FakeWindow(pc, "Vendor Desk", "vendordesk.exe")
{
    private readonly Field name = new(), state = new(), terms = new();
    private string status = "Pending";
    private int open = -1;
    private bool editing, choosing;
    public List<Vendor> All { get; } = [];
    /// <summary>Told how many there are after each save.</summary>
    public Action<int>? Saved { get; set; }

    public override string Title => (editing ? open < 0 ? "New vendor" : "Edit vendor" : "Vendors") + " - Vendor Desk";

    private void Edit(int i)
    {
        open = i; editing = true; choosing = false;
        var v = i < 0 ? new("", "", "") : All[i];
        name.Set(v.Name); state.Set(v.State); terms.Set(v.Terms); status = v.Status;
        Focus = "field:Vendor name";
    }

    private void Save()
    {
        if (name.Text.Length == 0) return;
        var v = new Vendor(name.Text, state.Text, terms.Text, status);
        if (open < 0) All.Add(v); else All[open] = v;
        editing = false;
        Saved?.Invoke(All.Count);
    }

    public override IEnumerable<Item> Items()
    {
        if (!editing)
        {
            yield return Button("New vendor", () => Edit(-1));
            for (var i = 0; i < All.Count; i++) { var n = i; yield return new Item("vendor:" + i, "row", $"{All[i].Name}, {All[i].State}, {All[i].Terms}, {All[i].Status}") { Click = () => Edit(n) }; }
            yield break;
        }
        yield return Input("Vendor name", name); yield return Input("State", state); yield return Input("Payment terms", terms);
        yield return new Item("status", "combobox", "Status") { Value = status, Click = () => choosing = !choosing };
        if (choosing) foreach (var s in (string[])["Pending", "Active", "Closed"]) { var one = s; yield return new Item("status:" + s, "listitem", s) { On = s == status, Click = () => { status = one; choosing = false; } }; }
        yield return Button("Save vendor", Save); yield return Button("Back", () => editing = false);
    }
}

/// <summary>A form for the members of a club, with boxes: new members are active unless somebody unticks it.</summary>
internal sealed class MembersApp(FakeDesktop pc) : FakeWindow(pc, "Club Desk", "clubdesk.exe")
{
    private readonly Field name = new();
    private bool laptop, active = true;
    public List<(string Name, bool Laptop, bool Active)> All { get; } = [];
    public override string Title => "New member - Club Desk";
    public override IEnumerable<Item> Items()
    {
        yield return Input("Name", name);
        yield return new Item("laptop", "checkbox", "Laptop") { On = laptop, Click = () => laptop = !laptop };
        yield return new Item("active", "checkbox", "Active") { On = active, Click = () => active = !active };
        yield return Button("Save", () => { if (name.Text.Length == 0) return; All.Add((name.Text, laptop, active)); name.Set(""); (laptop, active) = (false, true); });
    }
}

internal sealed record Vendor(string Name, string State, string Terms, string Status = "Pending");

/// <summary>A workbook with two sheets of vendors.</summary>
internal sealed class VendorBook(FakeDesktop pc, params IReadOnlyList<Vendor>[] sheets) : FakeWindow(pc, "Excel", "excel.exe")
{
    private int sheet;
    public override string Title => "vendors.xlsx - Excel";
    private IEnumerable<(string Cell, string Text)> Cells => ((string[][])[["Name", "State", "Terms"], .. sheets[sheet].Select(v => (string[])[v.Name, v.State, v.Terms])])
        .SelectMany((row, r) => row.Select((text, c) => ($"{(char)('A' + c)}{r + 1}", text)));
    public override IEnumerable<Item> Items()
    {
        foreach (var (cell, text) in Cells) yield return new Item("cell:" + cell, "cell", cell) { Value = text };
        for (var i = 0; i < sheets.Length; i++) { var n = i; yield return new Item("sheet:" + i, "tab", "Sheet" + (i + 1)) { On = i == sheet, Click = () => sheet = n }; }
    }
    public override string Text => $"Sheet{sheet + 1}\n" + string.Join("\n", Cells.Chunk(3).Select(row => string.Join("\t", row.Select(c => c.Text))));
}
