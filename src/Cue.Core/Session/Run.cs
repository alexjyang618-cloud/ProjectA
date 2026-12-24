namespace Cue.Core.Session;

internal enum EndKind { Done, Failed, Declined, Stopped, Paused }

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
    private volatile IReadOnlyList<string> facts = [], hints = [], other = [];
    private volatile IReadOnlyList<(string Question, string Answer)> answers = [];
    private volatile IReadOnlyList<(string App, string Title, string Url, long Handle)> places = [];
    private volatile IReadOnlyList<(string What, string Text)> results = [];
    private volatile string line = "", card = "", said = "", under = "";
    private volatile ScreenState screen = ScreenState.None;
    private volatile Tally tally = new();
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
    /// <summary>In plain words, for the owner.</summary>
    public IReadOnlyList<string> Trail => trail;
    /// <summary>In plain words, for Claude: everything done, missed and noted.</summary>
    public IReadOnlyList<string> Facts => facts;
    /// <summary>Cue has clicked, typed or moved something, so the owner's own mouse and keyboard now mean "stop".</summary>
    public bool Acting { get; set; }

    /// <summary>The owner's own words: the request and the answers to Cue's questions. The only text safety rules trust.</summary>
    public string OwnersWords => answers.Count == 0 ? Request : Request + "\n" + string.Join('\n', answers.Select(a => a.Answer));

    public void Did(string what) => trail = [.. trail.TakeLast(39), what];
    public void Know(string fact) => facts = [.. facts, Words.Cut(fact, 700)];
    /// <summary>A fact about this conversation, not about the PC: later requests have no use for it.</summary>
    public void Hint(string fact) { Know(fact); hints = [.. hints, facts[^1]]; }
    public void Answered(string question, string answer) => answers = [.. answers, (question, answer)];
    /// <summary>A question of Cue's was open for minutes and nobody came. That is no "no".</summary>
    public bool Unanswered { get; set; }

    // ---- what a later request may want to know ----

    /// <summary>Claude was asked, so this was a job and not a plain command.</summary>
    public bool Claude { get; set; }
    /// <summary>How often the owner had said "forget what you did" when it began.</summary>
    public int Era { get; init; }
    /// <summary>The jobs before this one that it may go on from. Null until Claude is asked.</summary>
    public IReadOnlyList<Work>? Works { get; set; }
    /// <summary>The job that had stopped and that this one finishes.</summary>
    public Work? From { get; private set; }
    /// <summary>What the steps found: files, command output, the clipboard.</summary>
    public IReadOnlyList<(string What, string Text)> Results => results;

    public void Got(string what, string text) => results = [.. results.TakeLast(7), (what, text)];

    /// <summary>Claude was shown this window.</summary>
    public void At(ScreenState s)
    {
        if (s.Handle == 0) return;
        (string App, string Title, string Url, long Handle) here = (s.App, Words.Cut(s.Title, 200), Words.Cut(s.Url, 500), s.Handle);
        places = [.. places.Where(p => p.Handle != here.Handle || p.Url != here.Url).TakeLast(5), here];
    }

    /// <summary>A step worked. The fact counts for what is neither typed nor clicked: opened, found, run.</summary>
    public void Worked(Step step, Control? target, ScreenState on, string fact)
    {
        tally = tally.With(step, target, on);
        if (step is not (Step.Type or Step.Write or Step.Pick or Step.Check or Step.Click or Step.Point or Step.Drag or Step.Key or Step.Scroll or Step.Focus)) other = [.. other.TakeLast(5), Words.Cut(fact, 100)];
    }

    /// <summary>What is kept of it once it is over. The runner may still be letting go, so everything here is read from lists that do not change.</summary>
    public Work Kept(int id, DateTime at, Ending ending, string why)
    {
        var (all, asides, cut) = (facts, hints, under);
        List<string> real = [.. all.Where(f => !asides.Contains(f))];
        if (cut.Length > 0) real.Add(Halfway(cut));
        bool Note(string f) => f.StartsWith("note: ", StringComparison.Ordinal);
        return new(id, at, Words.Cut(Request, 4_000), ending, Words.Cut(why, 300))
        {
            Answers = [.. answers.TakeLast(6).Select(a => (Words.Cut(a.Question, 300), Words.Cut(a.Answer, 300)))], Places = places, Other = other, Put = tally.Put, Clicked = tally.Clicked,
            Missed = [.. real.Where(f => Trouble.Any(t => f.StartsWith(t, StringComparison.Ordinal))).TakeLast(5).Select(f => Words.Cut(f, 120))], Notes = [.. real.Where(Note).TakeLast(8).Select(f => Words.Cut(f, 300))],
            Said = Words.Cut(Card.Length > 0 ? Card : Said, 2_000), Data = results is [.., var last] && !Language.AddressRules.SecretLike(last.Text) ? (last.What, Words.Cut(last.Text, 2_000)) : null,
            // All notes, because the first may be the list that is worked through.
            Facts = [.. real.SkipLast(25).Where(Note).TakeLast(8), .. real.TakeLast(25)], Tier = Tier ?? default,
        };
    }

    private static readonly string[] Trouble = ["did not work", "not allowed", "the owner said no", "stopped in the middle"];
    private static string Halfway(string step) => $"stopped in the middle of: {step}, so that may be half done";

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
        (tally, other, places, results, Claude, From) = (before.tally, before.other, before.places, before.results, before.Claude, before.From);
        if (before.under is { Length: > 0 } cut) Know(Halfway(cut));
    }

    /// <summary>"Keep going": the owner wants the rest of a job that had stopped. Turns, steps and time start over, what is done does not.</summary>
    public void Continue(Work before)
    {
        From = before;
        Works = [before];
        (facts, answers, places, other) = (before.Facts, before.Answers, before.Places, before.Other);
        tally = new() { Put = before.Put, Clicked = before.Clicked };
        if (before.Data is { } data) results = [data];
        Hint($"this job had stopped ({Words.Cut(before.Why, 160)}) and the owner says: keep going. What is done is listed above. See where it stands, then do only what is left");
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
