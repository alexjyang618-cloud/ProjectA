// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>
/// The names a key step may use. "delete" is the Delete key and "backspace" is Backspace. A parsed combination always has its
/// modifiers first, in the order of <see cref="Modifiers"/>, then one other key; "win" and "alt" may also stand alone.
/// </summary>
public static partial class KeyNames
{
    public static IReadOnlyList<string> Modifiers { get; } = ["ctrl", "alt", "shift", "win"];

    private static readonly HashSet<string> Named = Build();
    /// <summary>Every canonical name: a to z, 0 to 9, f1 to f24, = - [ ] ' ; , / . \ ` and the words in Build.</summary>
    public static IReadOnlySet<string> All => Named;

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["return"] = "enter", ["escape"] = "esc", ["del"] = "delete", ["bksp"] = "backspace", ["back"] = "backspace", ["ins"] = "insert",
        ["pgup"] = "pageup", ["pgdn"] = "pagedown", ["pgdown"] = "pagedown", ["spacebar"] = "space",
        ["arrowup"] = "up", ["arrowdown"] = "down", ["arrowleft"] = "left", ["arrowright"] = "right",
        ["uparrow"] = "up", ["downarrow"] = "down", ["leftarrow"] = "left", ["rightarrow"] = "right",
        ["prtsc"] = "printscreen", ["prtscn"] = "printscreen", ["printscrn"] = "printscreen", ["menu"] = "apps", ["contextmenu"] = "apps",
        // Mac habits mean their Windows twin, so a model that writes cmd+s still saves.
        ["cmd"] = "ctrl", ["command"] = "ctrl", ["control"] = "ctrl", ["ctl"] = "ctrl", ["option"] = "alt", ["opt"] = "alt",
        ["windows"] = "win", ["windowskey"] = "win", ["winkey"] = "win", ["super"] = "win", ["meta"] = "win", ["start"] = "win",
        ["comma"] = ",", ["period"] = ".", ["dot"] = ".", ["slash"] = "/", ["backslash"] = "\\", ["semicolon"] = ";", ["quote"] = "'",
        ["apostrophe"] = "'", ["backtick"] = "`", ["grave"] = "`", ["minus"] = "-", ["hyphen"] = "-", ["dash"] = "-", ["equals"] = "=", ["equal"] = "=",
        ["plus"] = "=", ["+"] = "=",
    };

    /// <summary>A sign on its own means the sign, as on a calculator, never the key it shares.</summary>
    private static readonly Dictionary<string, string[]> Signs = new(StringComparer.Ordinal)
    {
        ["+"] = ["shift", "="], ["plus"] = ["shift", "="], ["*"] = ["shift", "8"], ["asterisk"] = ["shift", "8"], ["?"] = ["shift", "/"],
    };

    private static HashSet<string> Build()
    {
        var set = new HashSet<string>(StringComparer.Ordinal)
        {
            "enter", "tab", "space", "backspace", "delete", "insert", "esc", "home", "end", "pageup", "pagedown",
            "left", "right", "up", "down", "printscreen", "apps", "ctrl", "alt", "shift", "win",
        };
        foreach (var c in "abcdefghijklmnopqrstuvwxyz0123456789=-[]';,/.\\`") set.Add(c.ToString());
        for (var i = 1; i <= 24; i++) set.Add("f" + i);
        return set;
    }

    public static bool IsModifier(string key) => Modifiers.Contains(key);

    /// <summary>The canonical name for one key, or null when it is not a key.</summary>
    public static string? Canonical(string name)
    {
        var key = name.Trim().ToLowerInvariant();
        if (Aliases.TryGetValue(key, out var alias)) key = alias;
        return Named.Contains(key) ? key : null;
    }

    /// <summary>"Ctrl + Shift + T" to ["ctrl", "shift", "t"]. Null when any part is unknown or it is not one combination.</summary>
    public static IReadOnlyList<string>? Parse(string combo)
    {
        var text = combo.Trim().ToLowerInvariant();
        if (text.Length is 0 or > 60) return null;
        if (Signs.TryGetValue(text, out var sign)) return sign;
        text = TwoWords().Replace(text, "$1$2");
        text = ArrowFirst().Replace(text, "$1");
        // "ctrl-s" is a combination too, but only when nothing in it says otherwise.
        if (!text.Contains('+') && Dashed().IsMatch(text)) text = text.Replace('-', '+');

        var parts = new List<string>();
        for (var i = 0; i < text.Length;)
        {
            if (text[i] == ' ') { i++; continue; }
            // A plus right after another plus, or first, is the key itself: "ctrl++".
            if (text[i] == '+')
            {
                if (parts.Count > 0 && !(i > 0 && LastWasJoin(text, i))) { i++; continue; }
                parts.Add("+"); i++; continue;
            }
            var end = i;
            while (end < text.Length && text[end] is not (' ' or '+')) end++;
            parts.Add(text[i..end]);
            i = end;
        }
        return Combine(parts);
    }

    /// <summary>Puts any list of names into canonical form. Null when it is not a valid combination.</summary>
    public static IReadOnlyList<string>? Combine(IReadOnlyList<string> names)
    {
        if (names.Count is 0 or > 5) return null;
        var keys = new List<string>();
        foreach (var name in names)
        {
            if (Canonical(name) is not { } key || keys.Contains(key)) return null;
            keys.Add(key);
        }
        var main = keys.Where(k => !IsModifier(k)).ToList();
        if (main.Count > 1) return null;
        if (main.Count == 0) return keys is ["win"] or ["alt"] ? keys : null;
        return [.. Modifiers.Where(keys.Contains), main[0]];
    }

    private static bool LastWasJoin(string text, int at)
    {
        for (var i = at - 1; i >= 0; i--) if (text[i] != ' ') return text[i] == '+';
        return true;
    }

    [GeneratedRegex(@"\b(page|print|windows|arrow|caps) (up|down|screen|key|left|right)\b")] private static partial Regex TwoWords();
    [GeneratedRegex(@"\b(up|down|left|right) arrow\b")] private static partial Regex ArrowFirst();
    [GeneratedRegex(@"^((ctrl|control|alt|shift|win|cmd)-)+[a-z0-9]+$")] private static partial Regex Dashed();
}
