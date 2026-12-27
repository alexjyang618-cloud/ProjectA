namespace Cue.Core.Scenes;

/// <summary>What a look at the desktop says about the scene that is open.</summary>
internal enum Whose
{
    /// <summary>The scene's own windows, perhaps with a few new ones: the scene follows.</summary>
    Scene,
    /// <summary>Its windows are there, but most of what is open was never part of it: its parts are kept up to date, and nothing joins or leaves.</summary>
    Crowded,
    /// <summary>The first windows are gone, and what joined them is still most of the desktop. Neither the scene's end nor a reason to throw its first parts away.</summary>
    Moved,
    /// <summary>Its windows are all minimised, and the owner works on something else.</summary>
    Parked,
    /// <summary>None of its windows is left.</summary>
    Gone,
}

/// <summary>
/// Keeps an open scene from turning into something else. A scene is known by the windows it was opened with, not by what has
/// joined it since: otherwise it could change into other work one window at a time.
/// </summary>
internal static class SceneBounds
{
    /// <summary>So many new windows are growth, also beside a single one of the scene's own.</summary>
    private const int Few = 2;

    /// <param name="first">The parts the scene had when it was opened or saved.</param>
    /// <param name="own">The windows that were seen to show these parts, whatever they show now.</param>
    /// <param name="now">The parts it has by now.</param>
    public static Whose Judge(IReadOnlyList<SceneItem> first, IReadOnlySet<long> own, IReadOnlyList<SceneItem> now, IReadOnlyList<SceneItem> seen)
    {
        // An empty scene has no window that could go.
        if (first.Count == 0) return Whose.Moved;
        var real = seen.Where(s => !SceneItems.IsNoise(s)).ToList();
        var mine = Of(first, own, real);
        var up = real.Where(s => !s.Minimized).ToList();
        var mineUp = up.Count(mine.Contains);
        // Everything minimised, such as with Win+D: the scene is there, only out of sight.
        if (up.Count == 0) return mine.Count > 0 ? Whose.Scene : Whose.Gone;
        if (mineUp > 0) return up.Count - mineUp <= Math.Max(mineUp, Few) ? Whose.Scene : Whose.Crowded;
        var joined = Of(now, own, up).Count;
        return joined * 2 >= up.Count ? Whose.Moved : mine.Count > 0 ? Whose.Parked : Whose.Gone;
    }

    /// <summary>Those of the windows that belong to these parts.</summary>
    public static HashSet<SceneItem> Of(IReadOnlyList<SceneItem> parts, IReadOnlySet<long> own, IReadOnlyList<SceneItem> seen)
    {
        var missing = parts.Where(p => !seen.Any(s => SceneItems.Same(p, s))).ToList();
        return new(seen.Where(s => s.Window != 0 && own.Contains(s.Window) || Shows(parts, missing, s)), ReferenceEqualityComparer.Instance);
    }

    /// <summary>The window shows one of these parts now, by what it is and not by which window it is.</summary>
    /// <param name="missing">Parts that no window shows for sure.</param>
    public static bool Shows(IReadOnlyList<SceneItem> parts, IReadOnlyList<SceneItem> missing, SceneItem s) =>
        parts.Any(p => SceneItems.Same(p, s)) || SceneItems.Behind(s, parts) is not null || SceneItems.Unread(s, missing) is not null;

    /// <summary>The same parts, wherever their windows are.</summary>
    public static bool SameParts(Scene a, Scene b)
    {
        static HashSet<string> Keys(Scene s) => [.. s.Items.SelectMany(i => i.Tabs.Select(t => "tab " + Addresses.Bare(t)).Prepend(SceneItems.Key(i)))];
        return Keys(a).SetEquals(Keys(b));
    }
}
