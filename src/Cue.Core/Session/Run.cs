namespace Cue.Core.Session;

internal enum EndKind { Done, Failed, Declined, Stopped }

/// <summary>How a request ended. Line is the last thing the owner reads.</summary>
internal sealed record RunEnd(EndKind Kind, string Line)
{
    public static RunEnd Fail(string line) => new(EndKind.Failed, line);
}

/// <summary>
/// One request, from the owner's words to its end: what is shown of it and what was done. The runner writes it; the conductor
/// reads it from other threads, so its lists are replaced and never changed.
/// </summary>
internal sealed class Run(int id, string request, bool aloud, bool handsFree = false)
{
    private volatile IReadOnlyList<string> trail = [];
    private volatile IReadOnlyList<string> facts = [], hints = [];
    private volatile string line = "", card = "", said = "", answers = "", under = "";
    private volatile ScreenState screen = ScreenState.None;
    private int recorded;

    public int Id { get; } = id;
    public string Request { get; } = request;
    /// <summary>Answers of this request are spoken.</summary>
    public bool Aloud { get; } = aloud;
    /// <summary>The owner tapped and talked, so their hands may be busy: a question of Cue's opens the microphone by itself.</summary>
    public bool HandsFree { get; } = handsFree;
    public Gate Gate { get; } = new();

    public Mode Mode { get; set; } = Mode.Thinking;
    public Tier? Tier { get; set; }
    /// <summary>What kind of thing <see cref="Line"/> says.</summary>
    public Doing Doing { get; set; }
    public string Line { get => line; set => line = value; }
    public string Card { get => card; set => card = value; }
    /// <summary>The last thing Claude said, or empty.</summary>
    public string Said { get => said; set => said = value; }
    /// <summary>Where the request works now, for the history.</summary>
    public ScreenState Screen { get => screen; set => screen = value; }
    /// <summary>The step that is being carried out now ("Opening Word"), or empty.</summary>
    public string Under { get => under; set => under = value; }
    /// <summary>The jobs before this one that it may go on from. Null until Claude is asked.</summary>
    public IReadOnlyList<Work>? Works { get; set; }
    /// <summary>In plain words, for the owner.</summary>
    public IReadOnlyList<string> Trail => trail;
    /// <summary>In plain words, for Claude: everything done, missed and noted.</summary>
    public IReadOnlyList<string> Facts => facts;
    /// <summary>Cue has clicked, typed or moved something, so the owner's own mouse and keyboard now mean "stop".</summary>
    public bool Acting { get; set; }

    /// <summary>The owner's own words: the request and the answers to Cue's questions. The only text safety rules trust.</summary>
    public string OwnersWords => answers.Length == 0 ? Request : Request + "\n" + answers;

    public void Did(string what) => trail = [.. trail.TakeLast(39), what];
    public void Know(string fact) => facts = [.. facts, Words.Cut(fact, 700)];
    /// <summary>A fact about this conversation, not about the PC: later requests have no use for it.</summary>
    public void Hint(string fact) { Know(fact); hints = [.. hints, facts[^1]]; }
    public void Answered(string answer) => answers = answers.Length == 0 ? answer : answers + "\n" + answer;

    /// <summary>All is done that Claude had to do; only its last word is missing.</summary>
    public bool Settled { get; set; }

    /// <summary>Takes over what an unfinished request has done, so that this one can finish both.</summary>
    public void Continue(Run before)
    {
        trail = before.trail;
        facts = before.facts; hints = before.hints;
        answers = before.answers;
        screen = before.screen;
        // Chosen by its first words. "And open my calendar" on top of them is no follow-up to an older job.
        Works = before.Works;
        if (before.under is { Length: > 0 } cut) Know($"stopped in the middle of: {cut}, so that may be half done");
    }

    public Show Show() => new() { Mode = Mode, Heard = Request, Line = Line, Card = Card, Trail = Trail, Tier = Tier, Doing = Doing };

    /// <summary>True for the first caller only: a request is written into the history once.</summary>
    public bool Record() => Interlocked.Exchange(ref recorded, 1) == 0;

    /// <summary>One line for later requests: what was done, what was said, how it ended.</summary>
    public string Outcome(string ending)
    {
        var parts = facts.Where(f => !f.StartsWith("note:", StringComparison.Ordinal) && !hints.Contains(f)).TakeLast(5).ToList();
        if (Said.Length > 0) parts.Add("said: " + (Said.Length > 140 && Said.EndsWith('?') ? "…" + Said[^139..] : Words.Cut(Said, 140)));
        else if (Card.Length > 0) parts.Add("wrote an answer: " + Words.Cut(Card.ReplaceLineEndings(" "), 140));
        if (ending.Length > 0) parts.Add(ending);
        return parts.Count == 0 ? "nothing was done" : string.Join("; ", parts.Select(p => Words.Cut(p, 150)));
    }
}

/// <summary>What the runner needs from the conductor.</summary>
internal interface IRunHost
{
    /// <summary>Something that is shown has changed.</summary>
    void Changed(Run run);
    /// <param name="sending">Cue is sending input right now, so what the keyboard hook sees is not the owner's.</param>
    /// <param name="owns">Cue is using the desktop, so the owner's own mouse or keyboard means "let me".</param>
    void Acting(Run run, bool sending, bool owns);
    void Speak(Run run, string text);
    /// <summary>Shows a question and waits for a click, typed words or the owner's voice. "yes" or "no" when yesNo; null: dismissed.</summary>
    Task<string?> AskAsync(Run run, string what, string? detail, bool yesNo, CancellationToken ct);
}
