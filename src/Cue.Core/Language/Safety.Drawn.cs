using Cue.Core.Sight;

namespace Cue.Core.Language;

/// <summary>
/// Words that were recognised in a picture of the window (<see cref="ScreenState.Drawn"/>). Nobody knows what such a line is, so a click on
/// it is judged as a button of that name and as a place in a picture of that name, and the stricter answer holds. No earlier yes covers it.
/// </summary>
public sealed partial class Safety
{
    /// <summary>The words of the last window with such lines, so that one read stays one text.</summary>
    private (IReadOnlyList<Control> Of, string? Text, ScreenState Whole)? read;

    /// <summary>What the lines say counts like the text of the page: "Your card will be charged" is as true in a picture.</summary>
    private ScreenState WithDrawn(ScreenState seen)
    {
        if (seen.Drawn.Count == 0) return seen;
        if (read is { } r && ReferenceEquals(r.Of, seen.Drawn) && r.Text == seen.Text && ReferenceEquals(r.Whole.Controls, seen.Controls)) return r.Whole;
        var whole = seen with { Text = string.Join('\n', seen.Drawn.Select(c => c.Label).Prepend(seen.Text ?? "").Where(l => l.Length > 0)) };
        read = (seen.Drawn, seen.Text, whole);
        return whole;
    }

    private Verdict ClickDrawn(Control line, string? said, ClickKind kind, ScreenState seen)
    {
        if (Surface.Vault(seen) && Wants(Kinds.Secure, $"Click “{Shown(line.Label)}” in {Name(seen)}?") is { } vault) return vault;
        if (kind == ClickKind.Right) return Verdict.Allow;
        // A question that looks the same, and buttons beside it, prove nothing here: a yes to the last one is no yes to this one.
        var before = asked;
        asked = null;
        try
        {
            // The other lines may be its "Cancel": beside a way out, the words around a button say what it does.
            var page = seen with { Controls = [.. seen.Controls, .. seen.Drawn.Select(c => c with { Role = "button" })] };
            List<string> names = [.. new[] { line.Label, said ?? "", AfterCancel(line.Label), RiskyWords.MeantBy(line.Label) ?? "" }.Where(n => n.Trim().Length > 0).Distinct(StringComparer.Ordinal)];
            foreach (var name in names)
            {
                if (OpenRules.Program(name) && Wants(Kinds.Run, $"Open “{Shown(name)}”? It is a program.", Title(seen)) is { } starts) return starts;
                if (Click(line with { Role = "button", Label = name }, null, kind, page) is { Ruling: not Ruling.Allow } button) return button;
            }
            foreach (var name in names)
                if (Spot(line.Box.MidX, line.Box.MidY, name, kind, seen) is { Ruling: not Ruling.Allow } place) return place;
            return Verdict.Allow;
        }
        finally { asked = before; }
    }

    /// <summary>"Cancel  Pay now": two buttons that recognition took for one line, and nobody knows which of them the middle is.</summary>
    private static string AfterCancel(string label) => label.IndexOf(' ') is > 0 and var end && RiskyWords.Fold(label[..end]) is "cancel" or "back" or "skip" or "no" or "close" ? label[(end + 1)..] : "";

    /// <summary>What was recognised where Claude points: the picture is the same, but this name was not chosen by Claude.</summary>
    private Verdict? DrawnAt(double x, double y, ClickKind kind, ScreenState seen) =>
        seen.Drawn.FirstOrDefault(c => x >= c.Box.X && x <= c.Box.Right && y >= c.Box.Y && y <= c.Box.Bottom) is { } line && ClickDrawn(line, null, kind, seen) is { Ruling: not Ruling.Allow } v ? v : null;

    /// <summary>
    /// After a click on such a line nobody knows which field has the keyboard. When the picture shows one for a password, it may be that one.
    /// </summary>
    private static bool PasswordShown(ScreenState seen) => seen.Controls.Any(Surface.Password) || seen.Drawn.Any(c => Recognised.NamesSecret(c.Label));
}
