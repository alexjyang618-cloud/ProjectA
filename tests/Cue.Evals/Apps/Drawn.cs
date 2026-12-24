using Cue.Core;

namespace Cue.Evals;

/// <summary>A document in the browser that is drawn as a picture: the menus are controls, the words of the page are not.</summary>
internal sealed class DrawnDoc(FakeDesktop pc, string title, params string[] lines) : FakeWindow(pc, "Google Chrome", "chrome.exe")
{
    /// <summary>So many lines show at once.</summary>
    private const int Shows = 14;
    private readonly List<string> all = [.. lines];
    private int top, cursor = -1;
    private bool selected;
    public IReadOnlyList<string> Lines => all;
    public List<string> Clicked { get; } = [];
    public override string Title => title + " - Google Docs - Google Chrome";
    public override string? Url => "https://docs.google.com/document/d/1xYz/edit";
    public override string? Selection => selected ? string.Join("\n", all) : null;
    public override (int Above, int Below)? Hidden => null;

    public override IEnumerable<Item> Items()
    {
        yield return new Item("tab:0", "tab", title + " - Google Docs") { On = true };
        yield return new Item("bar", "field", "Address and search bar") { Value = "docs.google.com/document/d/1xYz/edit" };
        foreach (var menu in (string[])["File", "Edit", "View", "Insert", "Format", "Tools"]) yield return Button(menu, () => Clicked.Add(menu), role: "menuitem");
        foreach (var tool in (string[])["Undo (Ctrl+Z)", "Redo (Ctrl+Y)", "Print (Ctrl+P)", "Bold (Ctrl+B)", "Italic (Ctrl+I)", "Share"]) yield return Button(tool, () => Clicked.Add(tool));
    }
    public override IEnumerable<Item> Drawn() => all.Index().Skip(top).Take(Shows).Where(l => l.Item.Length > 0).Select(l => Button(l.Item, () => { cursor = l.Index; selected = false; }, "line:" + l.Index));
    public override string Text => Pc.Blind ? "[This page is drawn as a picture, so its words are missing here. Selected words can be read: after key ctrl+a, read gives all of them.]"
        : "[This page is drawn as a picture. The words that show now were recognised and are listed with the controls. After key ctrl+a, read gives the whole text.]";

    protected override bool OnKey(string chord)
    {
        if (chord == "ctrl+a") selected = true;
        if (chord is "enter" && cursor >= 0) all.Insert(++cursor, "");
        return chord is "ctrl+a" or "end" or "enter";
    }
    public override bool Scrolled(int notches, bool toEnd) { var was = top; top = Math.Clamp(toEnd ? (notches > 0 ? all.Count : 0) : top + notches, 0, Math.Max(0, all.Count - Shows)); return top != was; }
    public override bool Paged(bool down) => Scrolled(down ? Shows - 2 : 2 - Shows, false);
    public override StepResult TypeHere(string text)
    {
        if (cursor < 0) return StepResult.Miss("there is no text cursor. Click into the text first");
        all[cursor] += text.TrimEnd('\n');
        return StepResult.Did($"typed {text.Length} characters");
    }
}

/// <summary>A stock program of another age, seen through a window that only passes on its picture: no control says anything.</summary>
internal sealed class Depot(FakeDesktop pc) : FakeWindow(pc, "Depot", "depot.exe")
{
    private int open = -1;
    public List<(int Number, string Customer, string State, int Missing)> Orders { get; } = [(118, "Harbour Books", "packed", 0), (119, "Mill Bakery", "2 boxes missing", 2), (121, "Oak Street School", "waiting for labels", 0), (124, "Linden Cafe", "packed", 0)];
    public List<int> Deleted { get; } = [];
    public List<int> Shipped { get; } = [];
    public int? Open => open < 0 ? null : Orders[open].Number;
    public string Notice { get; init; } = "";
    public override string Title => "Depot 4.2 - remote session";
    public override string Text => "";
    public override IEnumerable<Item> Items() => ((string[])["Minimize", "Maximize", "Close"]).Select(b => Button(b, () => { if (b == "Close") Pc.Remove(this); }, role: "window button"));
    public override IEnumerable<Item> Drawn()
    {
        static Item Words(string text) => Button(text, () => { });
        yield return Words("DEPOT 4.2");
        if (Notice.Length > 0) yield return Words(Notice);
        if (open < 0)
        {
            yield return Words("Open orders");
            for (var i = 0; i < Orders.Count; i++) { var n = i; yield return Button($"Order {Orders[i].Number}", () => open = n); yield return Button(Orders[i].Customer, () => open = n, "customer:" + n); yield return Button(Orders[i].State, () => open = n, "state:" + n); }
            yield return Words("New order");
            yield break;
        }
        var order = Orders[open];
        yield return Words($"Order {order.Number}"); yield return Words($"Customer: {order.Customer}"); yield return Words($"State: {order.State}");
        yield return Button("Back to the list", () => open = -1);
        yield return Button("Mark as shipped", () => { if (!Shipped.Contains(order.Number)) Shipped.Add(order.Number); Orders[Orders.IndexOf(order)] = order with { State = "shipped" }; });
        yield return Button("Delete", () => { Deleted.Add(order.Number); Orders.RemoveAll(o => o.Number == order.Number); open = -1; });
    }
}
