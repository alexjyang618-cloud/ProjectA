using System.Globalization;

namespace Cue.Core.Scenes;

/// <summary>What a scene does to sound and colours, in words, and how the owner changes that.</summary>
public static class MoodWords
{
    /// <summary>What really happens when the scene opens: nothing while it is switched off. The colour of the title card stays.</summary>
    public static SceneMood InForce(SceneMood m) => m.Off ? new() { Accent = m.Accent, Off = true } : m;

    /// <summary>There is something to switch off or on.</summary>
    public static bool Any(SceneMood m) => m.Volume is not null || m.Dark is not null || m.Music.Length > 0;

    /// <summary>One line for the list of scenes, or "" for a scene that changes nothing.</summary>
    public static string Line(SceneMood m) => !Any(m) ? "" : m.Off ? $"Switched off: {Parts(m, "set")}." : $"{Upper(Parts(m, "sets"))}{Back(m)}.";

    /// <summary>The answer to "what does wind down change?".</summary>
    public static string Tell(string name, SceneMood m)
    {
        name = Titles.Short(name, 40);
        if (!Any(m)) return $"{name} only opens its windows. It changes neither the volume nor dark mode.";
        return m.Off ? $"{name} would {Parts(m, "set")}, but that is switched off." : $"{name} {Parts(m, "sets")}{Back(m)}.";
    }

    private static string Parts(SceneMood m, string set)
    {
        var s = set == "sets" ? "s" : "";
        var parts = new List<string>();
        if (m.Volume is { } v) parts.Add(v <= 0 ? $"mute{s} the sound" : $"set{s} the volume to {v}%");
        if (m.Dark is { } d) parts.Add($"turn{s} {(d ? "on" : "off")} dark mode");
        if (m.Music.Length > 0) parts.Add($"play{s} music");
        return SceneItems.List(parts, 4);
    }

    private static string Back(SceneMood m) => (m.Volume is not null, m.Dark is not null) switch
    {
        (true, true) => ". Both go back when you leave the scene",
        (false, false) => "",
        _ => ". That goes back when you leave the scene",
    };

    private static string Upper(string s) => char.ToUpper(s[0], CultureInfo.CurrentCulture) + s[1..];

    /// <summary>The mood after a change, or null when the words are none: "volume 30", "volume off", "dark on", "dark off" (light), "dark leave", "music off", "off", "on".</summary>
    public static SceneMood? Changed(SceneMood m, string part)
    {
        var words = part.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words switch
        {
            ["off"] => m with { Off = true },
            ["on"] => m with { Off = false },
            ["volume", "off"] => m with { Volume = null },
            ["volume", var n] when int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out var level) && level <= 100 => m with { Volume = level, Off = false },
            ["dark", "on"] => m with { Dark = true, Off = false },
            ["dark", "off"] => m with { Dark = false, Off = false },
            ["dark", "leave"] => m with { Dark = null },
            ["music", "off"] => m with { Music = "" },
            _ => null,
        };
    }
}
