using System.Globalization;

namespace Cue.Core.Voice;

/// <summary>
/// Which programs Cue turned down, from which volume, so that it can always be undone. Windows keeps a program's volume for
/// good, so this is on disk before anything gets quieter: a Cue that ended in the middle puts it right the next time.
/// No Windows calls. One thread at a time.
/// </summary>
public sealed class Lowered
{
    /// <summary>
    /// By 23 dB: a video as loud as the owner is then below what <see cref="DoubleGate"/> takes for the owner. (By 80 percent,
    /// as Windows does for calls, was not enough: measured, a talk show still kept a tapped request from ending.)
    /// </summary>
    public const float WhileListening = 0.07f;
    /// <summary>By 10 dB: Cue is understood over music, and a call can still be followed.</summary>
    public const float WhileSpeaking = 0.3f;
    private const float Same = 0.004f, Silent = 0.02f;
    private const int Most = 60;

    private sealed record Entry(string Id, float Was, float Now);
    private readonly List<Entry> entries = [];

    public bool Any => entries.Count > 0;

    /// <summary>A program plays now. Gives the volume to set, after <see cref="Text"/> has been saved, or null to leave it alone.</summary>
    public float? Lower(string id, float volume, float share = WhileListening)
    {
        // Silent anyway, or still low from before.
        if (volume < Silent || Find(id, volume) is not null) return null;
        var now = volume * share;
        entries.Add(new Entry(id, volume, now));
        if (entries.Count > Most) entries.RemoveAt(0);
        return now;
    }

    /// <summary>The volume to give back, or null when Cue did not lower this program or the owner has changed it since.</summary>
    public float? Raise(string id, float volume) => Find(id, volume)?.Was;

    /// <summary>These programs were looked at and need nothing more. The others are not running now: their turn comes later.</summary>
    public void Settled(IReadOnlySet<string> ids) => entries.RemoveAll(e => ids.Contains(e.Id));

    private Entry? Find(string id, float volume) => entries.LastOrDefault(e => e.Id == id && Math.Abs(e.Now - volume) < Same);

    public string Text => string.Join('\n', entries.Select(e => string.Create(CultureInfo.InvariantCulture, $"{e.Was:0.####} {e.Now:0.####} {e.Id}")));

    public static Lowered Read(string text)
    {
        var made = new Lowered();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(Most))
            if (line.Split(' ', 3) is [var was, var now, { Length: > 0 } id] && Volume(was) is { } a && Volume(now) is { } b) made.entries.Add(new Entry(id, a, b));
        return made;
    }

    private static float? Volume(string s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v is >= 0 and <= 1 ? v : null;
}
