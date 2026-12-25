namespace Cue.Core.Scenes;

/// <summary>One thing that a mood changed: how it was before, and what the mood made of it.</summary>
internal readonly record struct Kept<T>(T Was, T Made) where T : struct;

/// <summary>What the mood of the open scene has changed on this PC.</summary>
internal sealed record MoodKept
{
    public string Output { get; init; } = "";
    public Kept<int>? Volume { get; init; }
    public Kept<bool>? Muted { get; init; }
    public Kept<bool>? AppsDark { get; init; }
    public Kept<bool>? WindowsDark { get; init; }

    internal bool Nothing => Volume is null && Muted is null && AppsDark is null && WindowsDark is null;
    internal bool Sound => Volume is not null || Muted is not null;
}

/// <summary>
/// Works out what to change when a scene comes or goes. What the last mood made of a thing goes back to how it was before that
/// mood, and what the owner has changed since is theirs and stays. From one scene to the next each thing moves only once, so
/// the screen does not turn light for a moment between two dark scenes.
/// </summary>
internal static class MoodChange
{
    /// <summary>What to set now, and what to remember from now on.</summary>
    public static (MoodNow Put, MoodKept Keep) To(SceneMood next, MoodKept kept, MoodNow now)
    {
        bool? silent = next.Volume is { } level ? level <= 0 ? true : null : null;
        var volume = One(next.Volume, kept.Volume, now.Volume, Near);
        var muted = One(silent, kept.Muted, now.Muted, Equal);
        var apps = One(next.Dark, kept.AppsDark, now.AppsDark, Equal);
        var windows = One(next.Dark, kept.WindowsDark, now.WindowsDark, Equal);
        return (new() { Output = now.Output, Volume = volume.Put, Muted = muted.Put, AppsDark = apps.Put, WindowsDark = windows.Put },
            new() { Output = now.Output, Volume = volume.Keep, Muted = muted.Keep, AppsDark = apps.Keep, WindowsDark = windows.Keep });
    }

    // Sound hardware has steps of its own: 15 may come back as 14.
    private static bool Near(int a, int b) => Math.Abs(a - b) <= 1;
    private static bool Equal(bool a, bool b) => a == b;

    private static (T? Put, Kept<T>? Keep) One<T>(T? wanted, Kept<T>? kept, T? now, Func<T, T, bool> same) where T : struct
    {
        // It cannot be read just now. What is not known cannot be put back later, so nothing is touched, and what was kept waits.
        if (now is not { } n) return (null, kept);
        // Still as the mood left it, so underneath it is as it was before. Anything else is the owner's own doing.
        var under = kept is { } k && same(n, k.Made) ? k.Was : n;
        if (wanted is not { } w) return (same(n, under) ? null : under, null);
        return (same(n, w) ? null : w, same(under, w) ? null : new Kept<T>(under, w));
    }
}
