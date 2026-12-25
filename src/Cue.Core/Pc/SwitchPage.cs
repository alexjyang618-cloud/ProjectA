namespace Cue.Core.Pc;

/// <summary>A switch or button as Windows Settings shows it.</summary>
/// <param name="On">The state of a switch. Null: a button.</param>
public sealed record SeenSwitch(string Name, string Id, bool? On, bool Enabled);

/// <summary>
/// Switches for which Windows has no documented way: where they stand in Settings, and which of the things on that page is the one. The
/// neighbours have nearly the same name ("Schedule night light", "Turn on do not disturb automatically"), so only the exact one counts.
/// </summary>
public static class SwitchPage
{
    /// <summary>The pages to look at, in this order.</summary>
    public static IReadOnlyList<string> Pages(SystemKind kind) => kind switch
    {
        SystemKind.Airplane => ["ms-settings:network-airplanemode"],
        // The switch itself is on the display page. Its own page has a button instead, "Turn on now", and the switch for the schedule.
        SystemKind.NightLight => ["ms-settings:display", "ms-settings:nightlight"],
        SystemKind.DoNotDisturb => ["ms-settings:notifications"],
        _ => [],
    };

    private static string[] Names(SystemKind kind) => kind switch
    {
        SystemKind.Airplane => ["airplane mode", "aeroplane mode", "flight mode", "flugzeugmodus", "mode avion", "modo avion", "modalita aereo", "modo de avion", "vliegtuigstand", "vliegtuigmodus"],
        SystemKind.NightLight => ["night light", "nachtmodus", "eclairage nocturne", "luz nocturna", "luce notturna", "luz noturna", "nachtlamp"],
        SystemKind.DoNotDisturb => ["do not disturb", "nicht storen", "ne pas deranger", "no molestar", "non disturbare", "nao incomodar", "nao perturbe", "niet storen"],
        _ => [],
    };

    private static readonly string[] Others = ["schedule", "scheduled", "automatically", "automatic", "during", "when", "settings", "zeitplan", "automatisch"];

    /// <summary>What to press and how it stands now. Null: it is not there, or nobody can tell which one it is.</summary>
    public static (int At, bool On, bool Enabled)? Pick(SystemKind kind, IReadOnlyList<SeenSwitch> seen)
    {
        var names = Names(kind);
        var hits = new List<(int At, bool On, bool Enabled, bool Exact)>();
        for (var i = 0; i < seen.Count; i++)
        {
            var words = Words.Split(seen[i].Name);
            var name = string.Join(' ', words);
            if (seen[i].On is { } on)
            {
                if (names.Contains(name)) hits.Add((i, on, seen[i].Enabled, true));
                // Its description may be read out with it: "Night light, use warmer colours to help block blue light".
                else if (names.Any(n => name.StartsWith(n + " ", StringComparison.Ordinal)) && !words.Any(Others.Contains)) hits.Add((i, on, seen[i].Enabled, false));
            }
            // The button says what it would do, so the light is the other way round.
            else if (kind == SystemKind.NightLight && name is "turn on now" or "turn off now") hits.Add((i, name == "turn off now", seen[i].Enabled, false));
        }
        var exact = hits.Where(h => h.Exact).ToList();
        return (exact.Count > 0 ? exact : hits) is [var one] ? (one.At, one.On, one.Enabled) : null;
    }
}
