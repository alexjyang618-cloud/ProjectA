using Cue.Core;

namespace Cue.Evals;

/// <summary>A drawing program with buttons whose names tell nobody what they do: only the tip says it. One menu opens when the pointer rests on it.</summary>
internal sealed class PlotterApp(FakeDesktop pc) : FakeWindow(pc, "Plotter", "plotter.exe")
{
    private bool arranging;
    public bool Pressed { get; private set; }
    public string Order { get; private set; } = "";
    public override string Title => "harbour map - Plotter";
    public override IEnumerable<Item> Items()
    {
        foreach (var (name, tip) in new[] { ("Quell", "Hides every label that overlaps another one"), ("Tarn 2", "Fills closed shapes with water blue"), ("Undo", "Undo (Ctrl+Z)") }) yield return new Item("button:" + name, "button", name) { Click = () => Pressed = true, Tip = tip };
        // A click on it only gives it the keyboard.
        yield return new Item("menu:Arrange", "menuitem", "Arrange") { Rest = () => arranging = true };
        if (arranging) foreach (var m in (string[])["Bring to front", "Send to back", "Align left"]) yield return Button(m, () => { Order = m; arranging = false; }, role: "menuitem");
    }
    public override string Text => "harbour map";
}
