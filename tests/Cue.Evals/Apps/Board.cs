using Cue.Core;

namespace Cue.Evals;

/// <summary>A task list in which every row has the same buttons, under a toolbar of icons that nobody gave a name.</summary>
internal sealed class Board(FakeDesktop pc) : FakeWindow(pc, "Taskboard", "taskboard.exe")
{
    public List<string> Tasks { get; } = ["Order new chairs", "Call the plumber", "Book the ferry", "Send the invoice", "Water the plants"];
    public List<string> Deleted { get; } = [];
    public List<string> Starred { get; } = [];
    /// <summary>The toolbar buttons that were clicked, from 0.</summary>
    public List<int> Icons { get; } = [];
    public override string Title => "This month - Taskboard";
    public override string Text => string.Join('\n', Tasks);
    public override IEnumerable<Item> Items()
    {
        for (var i = 0; i < 5; i++) { var n = i; yield return Button("", () => Icons.Add(n), "icon:" + n); }
        yield return Button("New task", () => { });
        foreach (var task in Tasks.ToList())
        {
            yield return new Item("task:" + task, "row", task) { Click = () => { } };
            yield return Button("Star", () => Starred.Add(task), "star:" + task);
            yield return Button("Delete", () => { Deleted.Add(task); Tasks.Remove(task); }, "delete:" + task);
        }
    }
}

/// <summary>A contract: headings to click and paragraphs that are only text.</summary>
internal sealed class Contract(FakeDesktop pc) : FakeWindow(pc, "Reader", "reader.exe")
{
    public const string Force = "Neither party is liable under force majeure.", Escrow = "The deposit is held in escrow until the keys are handed over.", Pro = "Rent for the first month is due pro rata.";
    public override string Title => "Lease agreement - Reader";
    public override string Text => $"Lease agreement\n1. Rent\n{Pro}\n2. Deposit\n{Escrow}\n3. Other\n{Force}";
    public override IEnumerable<Item> Items() => ((string[])["Lease agreement", "Search", "Print", "Zoom in", "Zoom out"]).Select(b => Button(b, () => { }));
}
