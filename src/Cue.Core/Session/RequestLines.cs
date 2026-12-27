namespace Cue.Core.Session;

/// <summary>
/// What the typing box starts with: the words Cue has just heard, so that one wrong word can be put right, and behind the up arrow the
/// requests before. In memory only. Only what began a request gets here, so an answer to a question of Cue's never does. From any thread.
/// </summary>
public sealed class RequestLines(TimeProvider time)
{
    public const int Most = 20;
    /// <summary>A request that is over can be corrected for this long. While it runs, it always can.</summary>
    internal static readonly TimeSpan Near = TimeSpan.FromMinutes(2);

    /// <summary>Words that were heard and began something.</summary>
    /// <param name="Run">The request that carries them out, or 0 when it is none of its own, as "volume 20" beside a long job.</param>
    /// <param name="Before">The request they were added to while it ran, or empty.</param>
    internal sealed record Heard(string Words, int Run, string Before);

    /// <summary>What was sent from the box.</summary>
    /// <param name="Offered">The heard words that could be corrected in it, or null.</param>
    /// <param name="Fixes">It is those words, put right, and not something else.</param>
    internal readonly record struct Line(Heard? Offered, bool Fixes);

    private readonly object gate = new();
    private readonly List<string> past = [];        // newest first
    private Heard? heard, offered;                  // the newest that was heard; the one the open box can correct
    private long? over;                             // when the request of the heard words ended
    private string draft = "";
    private Heard? draftOf;                         // the heard words that the draft corrects
    private bool newer;                             // something was heard after the draft was put away

    // ---- what the conductor tells ----

    /// <summary>A request begins with these words.</summary>
    internal void Began(string words, bool spoken, int run, string before = "")
    {
        lock (gate)
        {
            heard = spoken ? new(words, run, before) : null;
            over = run == 0 ? time.GetTimestamp() : null;
            // Half of a correction is of no use once there is another request.
            if (draftOf is not null) (draft, draftOf) = ("", null);
            newer = spoken;
            // A line with a password in it does not come up again by a key.
            if (Language.AddressRules.Masked(words) != words) return;
            past.Remove(words);
            past.Insert(0, words);
            if (past.Count > Most) past.RemoveAt(Most);
        }
    }

    /// <summary>That request is over, however it ended.</summary>
    internal void Ended(int run) { lock (gate) if (heard?.Run == run) over ??= time.GetTimestamp(); }

    /// <summary>A line was sent. Words that did not come from an open box, such as a scene from the menu, correct nothing.</summary>
    internal Line Sent(string words)
    {
        lock (gate)
        {
            var was = offered;
            offered = null;
            if (was is null) return default;
            (draft, draftOf) = ("", null);
            return new(was, Alike(was.Words, words));
        }
    }

    /// <summary>"Forget what you did."</summary>
    public void Clear() { lock (gate) { past.Clear(); (heard, offered, over, draft, draftOf, newer) = (null, null, null, "", null, false); } }

    // ---- what the box asks ----

    /// <summary>Something was heard that can be corrected now.</summary>
    public bool Any { get { lock (gate) return Now() is not null; } }

    /// <summary>The box opens. With the heard words, or with a line that was put away unsent when that is newer.</summary>
    public (string Text, PastLines Past) Open()
    {
        lock (gate)
        {
            offered = Now();
            var text = offered is not null && (draft.Length == 0 || newer) ? offered.Words : draft;
            return (text, new PastLines(past.Where(p => p != text)));
        }
    }

    /// <summary>The box was put away without sending. What was typed is there the next time.</summary>
    public void Close(string text)
    {
        lock (gate)
        {
            var was = offered;
            offered = null;
            // Only looked at: nothing was typed.
            if (text == was?.Words) return;
            (draft, draftOf, newer) = (text, was, false);
            if (text.Trim().Length > 0) return;
            // Emptied by the owner: they do not want those words back.
            (draft, draftOf) = ("", null);
            if (heard == was) heard = null;
        }
    }

    /// <summary>The line was sent, and the box can be opened again before the conductor has it.</summary>
    public void Done() { lock (gate) (draft, draftOf) = ("", null); }

    private Heard? Now() => heard is not null && (over is not { } at || time.GetElapsedTime(at) < Near) ? heard : null;

    /// <summary>
    /// Whether a line is the heard one with something put right in it. Whoever empties the box and types "and open my calendar" means
    /// something else, and that must not stop what runs.
    /// </summary>
    internal static bool Alike(string heard, string sent)
    {
        string[] a = Spoken.Tokens(heard), b = Spoken.Tokens(sent);
        if (a.Length == 0 || b.Length == 0) return a.Length == b.Length;
        var both = a.Intersect(b).Count();
        // "Also ..." and "no, ..." say themselves how they are meant, unless that was the one word that was wrong.
        if (a[0] != b[0] && b[0] is "and" or "also" or "then" or "plus" or "no" or "actually" && both + 1 < Math.Max(a.Length, b.Length)) return false;
        if (2 * both >= Math.Min(a.Distinct().Count(), b.Distinct().Count())) return true;
        // "Open spot if I" and "open Spotify", "call Tom" and "calm down": then the letters decide.
        string x = string.Concat(a), y = string.Concat(b);
        x = x[..Math.Min(x.Length, 400)]; y = y[..Math.Min(y.Length, 400)];
        return 2 * Scenes.SceneNames.Distance(x, y) <= Math.Max(x.Length, y.Length);
    }
}

/// <summary>Goes through earlier lines with the up and down arrows, as a shell does: what was changed in one is still there on the way back.</summary>
public sealed class PastLines
{
    private readonly string[] lines;                // 0: what the box began with; then newest first
    private int at;

    public PastLines(IEnumerable<string> newestFirst) => lines = ["", .. newestFirst];

    /// <summary>An earlier line is in the box, so there is a way down.</summary>
    public bool Back => at > 0;

    /// <summary>One line back, or forward again.</summary>
    /// <param name="now">What the box holds.</param>
    /// <returns>What it holds next, or null at either end.</returns>
    public string? Step(bool back, string now)
    {
        var to = at + (back ? 1 : -1);
        if (to < 0 || to >= lines.Length) return null;
        lines[at] = now;
        return lines[at = to];
    }
}
