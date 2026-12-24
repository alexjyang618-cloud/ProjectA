using System.Text.RegularExpressions;
using Cue.Core.Language;

namespace Cue.Core.Session;

/// <summary>
/// What a job typed or chose, field by field, and what it clicked, for later requests: "add one more", "how many did you enter". It never
/// changes: each step makes a new one, because the conductor reads it while the runner is still at work.
/// </summary>
internal sealed partial record Tally
{
    public const int MostFields = 12, MostClicks = 20, First = 5, Last = 25;
    /// <summary>Stands for a card number, a code or a key: those are never kept.</summary>
    public const string Masked = "(filled in)";
    private const int Long = 60, Only = 600;

    /// <summary>An empty name: at the cursor, where no field was known.</summary>
    public IReadOnlyList<(string Into, IReadOnlyList<string> Values, int Count)> Put { get; init; } = [];
    public IReadOnlyList<(string What, int Count)> Clicked { get; init; } = [];
    /// <summary>The drop-down that was opened last: what is chosen next belongs to it.</summary>
    private string Popup { get; init; } = "";

    /// <summary>A step that worked.</summary>
    /// <param name="target">The control it went to, when it named one.</param>
    /// <param name="on">The screen it was done on.</param>
    public Tally With(Step step, Control? target, ScreenState on)
    {
        switch (step)
        {
            case Step.Type t: return Typed(target ?? on.Controls.FirstOrDefault(c => c.Focused), t.Text);
            case Step.Write w: return Typed(on.Controls.FirstOrDefault(c => c.Focused), w.Text);
            case Step.Click when target is { Role: "listitem" or "menuitem" or "treeitem" } && Popup.Length > 0: return Filled(Popup, target.Label) with { Popup = "" };
            // A click into a field only brings the cursor there.
            case Step.Click when target is { IsField: false, Label.Length: > 0 }: return Click(target.Label) with { Popup = target.Role is "popup" or "combobox" ? target.Label : "" };
            case Step.Pick p: return Typed(target, p.Option) with { Popup = "" };
            // With the state it has now: "Laptop off (3 times)" says what a count of clicks cannot.
            case Step.Check c when (target?.Label ?? c.Label) is { Length: > 0 } box: return Click(box + (c.On ? " on" : " off"));
            // Whether a message went out or a row was finished: "typed into Message Sam" alone sounds as if it was not sent.
            case Step.Key { Keys: ["enter"] or ["ctrl", "enter"] or ["ctrl", "s"] } k: return Click(Words.Keys(k.Keys) + " key") with { Popup = "" };
            default: return this;
        }
    }

    private Tally Typed(Control? into, string text)
    {
        if (text.Trim().Length == 0) return this;
        if (into is not null && (Surface.Password(into) || Surface.Sensitive(into)) || AddressRules.SecretLike(text)) text = Masked;
        // In a sheet every cell is a field of its own. What counts there is the column and the order.
        return into is { Label: { Length: > 0 } label } ? Cell().Match(label) is { Success: true } cell ? Filled("column " + cell.Groups[1].Value, $"{label}: {text.Trim()}") : Filled(label, text) : Filled("", text);
    }

    private Tally Filled(string name, string value)
    {
        value = value.Trim();
        var old = Put.FirstOrDefault(p => p.Into == name);
        if (old.Into is null) return Put.Count == MostFields ? this : this with { Put = [.. Put, (name, [Words.Cut(value, Only)], 1)] };
        List<string> values = [.. old.Count == 1 ? [Words.Cut(old.Values[0], Long)] : old.Values, Words.Cut(value, Long)];
        if (values.Count > First + Last) values.RemoveAt(First);
        return this with { Put = [.. Put.Select(p => p.Into == name ? (name, values, old.Count + 1) : p)] };
    }

    private Tally Click(string label)
    {
        label = Words.Cut(label.ReplaceLineEndings(" ").Trim(), Long);
        if (Clicked.Any(c => c.What == label)) return this with { Clicked = [.. Clicked.Select(c => c.What == label ? (label, c.Count + 1) : c)] };
        if (Clicked.Count < MostClicks) return this with { Clicked = [.. Clicked, (label, 1)] };
        // The buttons of a job are clicked for every item, its rows once.
        return Clicked.FirstOrDefault(c => c.Count == 1) is { What: { } once } ? this with { Clicked = [.. Clicked.Where(c => c.What != once), (label, 1)] } : this;
    }

    [GeneratedRegex(@"^([A-Z]{1,3})\d{1,7}$")] private static partial Regex Cell();
}
