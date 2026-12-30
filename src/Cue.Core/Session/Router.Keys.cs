using System.Text.RegularExpressions;
using Cue.Core.Language;

namespace Cue.Core.Session;

/// <summary>"Press control C", "press F5", "hit page down": one key, or one combination, by the names people say.</summary>
public sealed partial class Router
{
    /// <summary>Keys that are always meant when they are named. The value is the name <see cref="KeyNames"/> has for it.</summary>
    private static readonly Dictionary<string, string> KeyWords = new()
    {
        ["enter"] = "enter", ["return"] = "enter", ["escape"] = "esc", ["esc"] = "esc", ["tab"] = "tab", ["space"] = "space", ["spacebar"] = "space", ["backspace"] = "backspace", ["delete"] = "delete", ["del"] = "delete",
        ["insert"] = "insert", ["home"] = "home", ["end"] = "end", ["pageup"] = "pageup", ["pagedown"] = "pagedown", ["printscreen"] = "printscreen",
        ["arrowup"] = "up", ["arrowdown"] = "down", ["arrowleft"] = "left", ["arrowright"] = "right",
    };
    /// <summary>Only together with Ctrl, Alt or the Windows key: "press minus" is a button of the calculator.</summary>
    private static readonly Dictionary<string, string> WithHeld = new()
    {
        ["up"] = "up", ["down"] = "down", ["left"] = "left", ["right"] = "right", ["plus"] = "plus", ["minus"] = "-", ["period"] = ".", ["dot"] = ".", ["comma"] = ",", ["slash"] = "/", ["zero"] = "0",
    };
    private static readonly Dictionary<string, string> HeldKeys = new() { ["control"] = "ctrl", ["ctrl"] = "ctrl", ["alt"] = "alt", ["shift"] = "shift", ["windows"] = "win", ["win"] = "win" };

    private void Keys() => When("(press|hit) (?<k>.+)", (m, now) =>
    {
        var said = m.Groups["k"].Value;
        if (Chord(said) is not { } keys || TheSpace().IsMatch(said)) return null;
        // "Press delete" beside a button called Delete: the owner may mean either, and one of them deletes a letter and the other a file.
        if (keys.Count == 1 && !said.EndsWith(" key", StringComparison.Ordinal) && (now.Screen is not { } s || s.Controls.Concat(s.Drawn).Any(c => Fold(c.Label) == Spoken.Compact(said)))) return null;
        // Windows takes this one from nobody but the keyboard.
        return keys is ["win", "l"] ? new Step.System("lock") : new Step.Key(keys);
    });

    /// <summary>The keys in canonical order. Null: it is not the name of one key or one combination. A letter is never guessed from a word ("control see").</summary>
    internal static IReadOnlyList<string>? Chord(string said)
    {
        var s = " " + said.ToLowerInvariant().Replace("+", " + ") + " ";
        s = Halves().Replace(TheKey().Replace(s, " "), "$1").Replace(" windows key ", " windows ");
        s = ArrowKey().Replace(s, " arrow${w} ");
        s = Function().Replace(s, m => Spoken.Whole(m.Groups["n"].Value) is >= 1 and <= 24 and var n ? $" f{n:0} " : m.Value);
        var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        // "Control plus C", "control and C": the word joins two keys. At the end it is the key itself: "control plus".
        for (var i = words.Count - 2; i > 0; i--) if (words[i] is "+" or "plus" or "and" && HeldKeys.ContainsKey(words[i - 1])) words.RemoveAt(i);
        if (words.Count is 0 or > 4) return null;
        if (words is ["windows"]) return ["win"];
        var held = words[..^1].Select(w => HeldKeys.GetValueOrDefault(w)).ToList();
        if (held.Contains(null)) return null;
        var last = words[^1] == "+" ? "plus" : words[^1];
        var strong = held.Any(h => h is "ctrl" or "alt" or "win");
        var key = KeyWords.GetValueOrDefault(last) ?? (AFunction().IsMatch(last) ? last : strong ? WithHeld.GetValueOrDefault(last) ?? (last.Length == 1 && char.IsAsciiLetterOrDigit(last[0]) ? last : null) : null);
        return key is null ? null : KeyNames.Combine([.. held.OfType<string>(), key]);
    }

    /// <summary>With "the" and without "key" these are things: "hit the space", "press the home".</summary>
    [GeneratedRegex(@"^the (space|home|end|return|tab|insert|delete)$")] private static partial Regex TheSpace();
    [GeneratedRegex(@"^ the | keys? $")] private static partial Regex TheKey();
    [GeneratedRegex(@" (arrow (?<w>up|down|left|right)|(?<w>up|down|left|right) arrow) ", RegexOptions.ExplicitCapture)] private static partial Regex ArrowKey();
    [GeneratedRegex(@" f (?<n>\d{1,2}|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve) (?=$)", RegexOptions.ExplicitCapture)] private static partial Regex Function();
    /// <summary>One key whose name is two words.</summary>
    [GeneratedRegex(@"\b(page|print|space|back) (?=(?:up|down|screen|bar|space) )")] private static partial Regex Halves();
    [GeneratedRegex(@"^f([1-9]|1\d|2[0-4])$")] private static partial Regex AFunction();
}
