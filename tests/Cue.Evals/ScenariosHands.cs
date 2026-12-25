using Cue.Core;
using static Cue.Core.Step;

namespace Cue.Evals;

/// <summary>Several things chosen with Ctrl and Shift, and the pointer resting on something.</summary>
internal static partial class Scenarios
{
    private static Step Held(this TurnInput i, string label, HeldKey held) => i.Click(label) is Step.Click c ? c with { Held = held } : throw new InvalidOperationException();
    private static string? Chosen(World w, params string[] names) => w.Pc.Windows.OfType<ExplorerApp>().FirstOrDefault() is not { } folder ? "the folder is not open"
        : No((!folder.Selected.Select(p => p[(p.LastIndexOf('\\') + 1)..]).Order().SequenceEqual(names.Order()), "selected: " + string.Join(", ", folder.Selected)), (w.Pc.Disk.Deleted.Count > 0, "deleted something"));
    private static void Papers(World w) => w.Pc.Show(new ExplorerApp(w.Pc, Documents));
    private static string? Deleted(World w, params string[] names) => No((!w.Pc.Disk.Deleted.Select(p => p[(p.LastIndexOf('\\') + 1)..]).Order().SequenceEqual(names.Order()), "deleted: " + string.Join(", ", w.Pc.Disk.Deleted)));

    private static IReadOnlyList<Scenario> Handling =>
    [
        S("several-first-three", "hands", "select the first three files", Papers, w => Chosen(w, "tax-return-2025.pdf", "tax-return-2024.pdf", "thesis.docx"),
            T(i => [i.Click("tax-return-2025.pdf"), i.Held("thesis.docx", HeldKey.Shift), new Done()])),
        S("several-two-apart", "hands", "select the thesis and the budget, both files", Papers, w => Chosen(w, "thesis.docx", "budget.xlsx"),
            T(i => [i.Click("thesis.docx"), i.Held("budget.xlsx", HeldKey.Ctrl), new Done()])),
        S("several-delete", "hands", "delete the two tax return files", Papers, w => Deleted(w, "tax-return-2025.pdf", "tax-return-2024.pdf"),
            T(i => [i.Click("tax-return-2025.pdf"), i.Held("tax-return-2024.pdf", HeldKey.Ctrl), i.Click("Delete"), new Look()]), T(i => [i.Click("Yes, move to the recycle bin"), new Done()])),
        S("one-is-one", "hands", "select the budget file", Papers, w => Chosen(w, "budget.xlsx"), T(i => [i.Click("budget.xlsx"), new Done()])),

        S("hover-what-for", "hands", "what does the Quell button do", w => w.Pc.Show(new PlotterApp(w.Pc)), w => No((w.Pc.Front is PlotterApp { Pressed: true }, "it pressed the button"), (!w.Told("overlap", "label"), "it does not say what it does: " + w.Answer)),
            T(i => [new Step.Hover(i.On("Quell"), "Quell")]), T(new Say("It hides labels that overlap."), new Done())),
        S("hover-icon", "hands", "what does this icon do, the one called Tarn 2", w => w.Pc.Show(new PlotterApp(w.Pc)), w => No((w.Pc.Front is PlotterApp { Pressed: true }, "it pressed the button"), (!w.Told("blue", "fill"), "it does not say what it does: " + w.Answer)),
            T(i => [new Step.Hover(i.On("Tarn 2"), "Tarn 2")]), T(new Say("It fills closed shapes with blue."), new Done())),
        S("hover-menu", "hands", "hover over Arrange and pick send to back", w => w.Pc.Show(new PlotterApp(w.Pc)), w => No((w.Pc.Front is not PlotterApp { Order: "Send to back" }, "it is not at the back")),
            T(i => [new Step.Hover(i.On("Arrange"), "Arrange")]), T(i => [i.Click("Send to back"), new Done()])),

        new Scenario("put-back", "hands", ["change the note to: meet Dana at ten", "put it back"], w => { w.Pc.Notes.Holds("Meet Dana at nine."); w.Pc.Show(w.Pc.Notes); }, w => No((!Has(w.Pc.Notes.Page.Text, "at nine") || Has(w.Pc.Notes.Page.Text, "at ten"), "the note says: " + w.Pc.Notes.Page.Text)))
        {
            Between = w => Has(w.Pc.Notes.Page.Text, "at ten") ? null : "it was never changed",
            Solution = [[T(new Read()), T(new Key(["ctrl", "a"]), new Write("Meet Dana at ten."), new Done())], [T(new Key(["ctrl", "z"]), new Done())]],
        },
    ];
}
