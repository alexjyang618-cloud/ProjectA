using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>
/// The last pieces that were dictated, for a few minutes, so that "scratch that" takes one back. They live here and nowhere else: not on
/// the disk, not in the log, not in the history that Claude reads. Whether a piece still stands where it was written, the hands find out.
/// </summary>
internal sealed partial class LastDictated(TimeProvider time)
{
    internal static readonly TimeSpan Kept = TimeSpan.FromMinutes(5);
    private const int Most = 5;

    private sealed record Entry(Written What, long At) { public override string ToString() => "Entry"; }

    private readonly Lock gate = new();
    private readonly List<Entry> pieces = [];
    /// <summary>When something was dictated last, also where Cue cannot see what became of it.</summary>
    private long? last;
    private ITimer? gone;

    /// <summary>The whole take is "scratch that". A text that only ends with it is text.</summary>
    internal static bool Asked(string words) => Taking().IsMatch(words.Trim());
    /// <summary>"Never mind" is also a quick reply to somebody. It means Cue only when there is something it can mean.</summary>
    internal static bool Unsure(string words) => words.StartsWith("never", StringComparison.OrdinalIgnoreCase);

    /// <summary>A dictation is over. Null: it stands somewhere where Cue cannot see it, or nowhere. Then the piece before it is not the last one any more.</summary>
    internal void Add(Written? what)
    {
        lock (gate)
        {
            last = time.GetTimestamp();
            if (what is null) pieces.Clear(); else pieces.Add(new(what, last.Value));
            if (pieces.Count > Most) pieces.RemoveAt(0);
            gone?.Dispose();
            gone = time.CreateTimer(_ => Fade(), null, Kept, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Something was dictated in the last minutes.</summary>
    internal bool Any { get { lock (gate) return last is { } at && time.GetElapsedTime(at) < Kept; } }

    /// <summary>With the talk key, where nobody just has dictated in mind. "Delete that" may be a file there, and "never mind" is for Cue.</summary>
    internal static bool Undone(string words) => Asked(words) && !Unsure(words) && !words.Contains("delete", StringComparison.OrdinalIgnoreCase);

    /// <summary>Something was dictated so lately.</summary>
    internal bool Within(TimeSpan age) { lock (gate) return last is { } at && time.GetElapsedTime(at) < age; }

    /// <summary>The newest piece that is still there to be taken back.</summary>
    internal Written? Newest { get { Fade(); lock (gate) return pieces.Count > 0 ? pieces[^1].What : null; } }

    /// <summary>It is gone, and the one before it is the last one now.</summary>
    internal void Taken(Written what) { lock (gate) pieces.RemoveAll(p => ReferenceEquals(p.What, what)); }

    /// <summary>"Forget what you did."</summary>
    internal void Clear() { lock (gate) { pieces.Clear(); last = null; gone?.Dispose(); gone = null; } }

    private void Fade() { lock (gate) pieces.RemoveAll(p => time.GetElapsedTime(p.At) >= Kept); }

    [GeneratedRegex(@"^(?:(?:(?:no|oh|wait),? )?(?:please )?(?:scratch|delete|undo) that|(?:(?:no|oh|wait),? )?(?:please )?take that back|never ?mind)(?:,? please)?[\s.,!…]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Taking();
}
