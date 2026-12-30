namespace Cue.Core.Session;

/// <summary>
/// Paused: nothing is wrong, only the most that one request may take is reached, or Claude cannot be asked for now. It can go on later.
/// Quiet: it is over and there is nothing to say, so the stage just goes dark.
/// </summary>
internal enum EndKind { Done, Failed, Declined, Stopped, Paused, Quiet }

/// <summary>How a request ended. Line is the last thing the owner reads.</summary>
internal sealed record RunEnd(EndKind Kind, string Line)
{
    public static RunEnd Fail(string line) => new(EndKind.Failed, line);
    public static RunEnd Pause(string line) => new(EndKind.Paused, line);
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
    private volatile IReadOnlyList<ScreenState> pages = [];
    private volatile Rounds rounds = new();
    private volatile ScreenState screen = ScreenState.None;
    private int recorded;

    public int Id { get; } = id;
    /// <summary>What the owner wants. After "keep going" it is the request that had stopped.</summary>
    public string Request { get => request; private set => request = value; }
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
    /// <summary>Cue has clicked, typed or moved something, so the owner's own click or key in that window now means "stop".</summary>
    public bool Acting { get; set; }
    /// <summary>The request before worked in this window, and this one goes on there, whatever the owner has in front by now. 0: wherever they are.</summary>
    public long GoesOnIn { get; private set; }
    /// <summary>It keeps to one window, and to what it opens from there.</summary>
    public bool Stays { get; set; }
    /// <summary>The owner is shown where to click, so they have the PC and not Cue. From the first ring on, until Cue does something itself.</summary>
    public bool Walk { get; set; }
    /// <summary>Who does the clicking. Known when it begins, from the owner's words and the walk before.</summary>
    public Way Way { get; set; }
    /// <summary>A ring was up. Then "next" goes on with that, whatever the words were at first.</summary>
    public bool Rang { get; set; }
    public Way Left => Rang ? Way.Theirs : Way;

    /// <summary>The owner's own words: the request and the answers to Cue's questions. The only text safety rules trust.</summary>
    public string OwnersWords => Named(answers.Count == 0 ? Request : Request + "\n" + string.Join('\n', answers.Select(a => a.Answer)));
    private string Named(string words) => Routine.Length == 0 && !Scheduled ? words : RoutineWords.NoYes(words);
    /// <summary>"Focus time, 2 of 3" when this is a step of a routine: the words are the owner's, but they were said when it was made. Else empty.</summary>
    public string Routine { get; init; } = "";
    /// <summary>Cue has begun it by itself, at the time the owner had set. The words are as old as those of a routine, and perhaps nobody is there.</summary>
    public bool Scheduled { get; init; }
    /// <summary>With <see cref="Scheduled"/>: a question of it was left without an answer.</summary>
    public bool Abandoned { get; set; }
    /// <summary>
    /// The owner was asked about all of this request and said yes (<see cref="Kinds.Rest"/>). It stays with the request: when words are added,
    /// when it goes on after a stop, and through the steps of a routine.
    /// </summary>
    public bool GoAhead { get => goAhead; set => goAhead = value; }
    private volatile bool goAhead;

    public void Did(string what) => trail = [.. trail.TakeLast(39), what];
    /// <summary>A note is Claude's own memory of the job, such as the whole list it copies. Everything else is one step.</summary>
    public const string NoteMark = "note: ";
    public const int MostNote = 4_000;
    public void Know(string fact) => facts = [.. facts, Words.Cut(fact, fact.StartsWith(NoteMark, StringComparison.Ordinal) ? MostNote + NoteMark.Length : 700)];
    /// <summary>A fact about this conversation, not about the PC: later requests have no use for it.</summary>
    public void Hint(string fact) { Know(fact); hints = [.. hints, facts[^1]]; }
    public void Answered(string question, string answer) { answers = [.. answers, (question, answer)]; since += "\n" + answer; }
    /// <summary>Cue's questions and what the owner answered. A new conversation has to hear all of it.</summary>
    public IReadOnlyList<(string Question, string Answer)> Answers => answers;
    /// <summary>What the owner said since a job goes on: "but skip Texas", and answers. In any other request all of it is from now.</summary>
    public string SinceThen => From is null ? OwnersWords : since;
    private volatile string since = "";
    /// <summary>A question of Cue's was open for minutes and nobody came. That is no "no".</summary>
    public bool Unanswered { get; set; }

    // ---- a head start ----

    private readonly object early = new();
    private List<Action>? waiting;

    /// <summary>
    /// The owner has paused and may still go on talking, so nobody knows yet whether this is their request. It may read the screen and ask
    /// Claude. Whatever could be seen, heard or felt waits at <see cref="Gate"/>. See Conductor.Ahead.cs.
    /// </summary>
    public bool Ahead => Volatile.Read(ref waiting) is not null;
    /// <summary>So long before the owner's last word was certain it had begun, in milliseconds.</summary>
    public double By { get; private set; }

    /// <summary>Before it runs: from here on it is a head start.</summary>
    public void BeginAhead() { waiting = []; Gate.Pause(); }

    /// <summary>During a head start: does this once it is confirmed, and never otherwise. False: it is none, so whoever asks does it now.</summary>
    public bool Later(Action act)
    {
        lock (early)
        {
            waiting?.Add(act);
            return waiting is not null;
        }
    }

    /// <summary>These were the owner's last words, so from here on it is a request like any other. The gate is the conductor's to open.</summary>
    public void Confirm(double by)
    {
        List<Action> acts;
        lock (early) (acts, waiting, By) = (waiting ?? [], null, by);
        foreach (var act in acts)
            try { act(); }
            catch (Exception e) { Log.Error("run", e); }
    }

    // ---- what a later request may want to know ----

    /// <summary>Claude was asked, so this was a job and not a plain command.</summary>
    public bool Claude { get; set; }
    /// <summary>How often the owner had said "forget what you did" when it began.</summary>
    public int Era { get; init; }
    /// <summary>The jobs before this one that it may go on from. Null until Claude is asked.</summary>
    public IReadOnlyList<Work>? Works { get; set; }
    /// <summary>The job that had stopped and that this one finishes.</summary>
    public Work? From { get; private set; }
    /// <summary>"Keep going" was said, and this job had stopped. Whether it is the one is decided once the screen is known.</summary>
    public Work? Maybe { get; private set; }
    private string more = "";
    /// <summary>A step of this request worked, whatever it was. To look something up does not count.</summary>
    public bool DidSomething { get; private set; }

    /// <param name="words">What was said on top of "keep going", or empty.</param>
    public void MayGoOn(Work left, string words) => (Maybe, more) = (left, words);
    /// <summary>The same request with a name put right that was misheard.</summary>
    public void Means(string words) => Request = words;
    /// <summary>The words meant something else, such as the button "Continue".</summary>
    public void IsNew() => Maybe = null;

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

    /// <summary>A step worked. What was typed and clicked is in <see cref="Rounds"/>; this is the rest: opened, found, run.</summary>
    public void Worked(Step step, string fact)
    {
        if (step is not (Step.Find or Step.Search or Step.Weather or Step.Clipboard or Step.Calc)) DidSomething = true;
        if (step is not (Step.Type or Step.Write or Step.Pick or Step.Check or Step.Click or Step.Point or Step.Drag or Step.Key or Step.Scroll or Step.Focus)) other = [.. other.TakeLast(5), Words.Cut(fact, 100)];
    }

    /// <summary>What is kept of it once it is over. The runner may still be letting go, so everything here is read from lists that do not change.</summary>
    public Work Kept(int id, DateTime at, Ending ending, string why)
    {
        var (all, asides, cut) = (facts, hints, under);
        List<string> real = [.. all.Where(f => !asides.Contains(f))];
        if (cut.Length > 0) real.Add(Halfway(cut));
        bool Note(string f) => f.StartsWith(NoteMark, StringComparison.Ordinal);
        // The first note may be the list that is worked through, the newest say where it stands.
        static IEnumerable<string> Few(IReadOnlyList<string> notes) => notes.Count > 8 ? [notes[0], .. notes.TakeLast(7)] : notes;
        var entered = Entered;
        // Masked before it is cut: half a card number does not look like one any more.
        static string M(string text, int most) => Words.Cut(Language.AddressRules.Masked(text), most);
        return new(id, at, M(Request, 4_000), ending, M(why, 300))
        {
            Answers = [.. answers.TakeLast(6).Select(a => (M(a.Question, 300), M(a.Answer, 300)))], Places = places, Other = [.. other.Select(o => M(o, 100))],
            After = [.. (Works ?? []).Where(w => w.Id != From?.Id).Select(w => w.Id)],
            Put = [.. entered.Fields.Select(f => (f.Field, f.Values, f.Count))], Clicked = [.. entered.Clicks.Select(c => (c.Label, c.Count))], Lines = entered.Lines, Rounds = new(rounds),
            Missed = [.. real.Where(f => Trouble.Any(t => f.StartsWith(t, StringComparison.Ordinal))).TakeLast(5).Select(f => M(f, 120))], Notes = [.. Few([.. real.Where(Note)]).Select(f => M(f, 300))],
            Said = M(Card.Length > 0 ? Card : Said, 2_000), Data = results is [.., var last] ? (M(last.What, 200), M(last.Text, 2_000)) : null,
            Facts = [.. Few([.. real.SkipLast(25).Where(Note)]).Concat(real.TakeLast(25)).Select(f => M(f, 4_100))], Tier = Tier ?? default, Way = Left, GoAhead = GoAhead,
        };
    }

    private static readonly string[] Trouble = ["did not work", "not allowed", "the owner said no", "stopped in the middle"];
    private static string Halfway(string step) => $"stopped in the middle of: {step}, so that may be half done";

    /// <summary>How far the request got, item by item. Only the runner writes it.</summary>
    public Rounds Rounds => rounds;
    /// <summary>What was entered and clicked so far, as it is now: a copy that never changes, for any thread.</summary>
    public Entered Entered => rounds.Entered;
    /// <summary>The pages that were read, the oldest first: most often the list and the form.</summary>
    public IReadOnlyList<ScreenState> Pages => pages;

    /// <summary>
    /// Characters of one page and of all that are kept. A new conversation gets them all: 40,000 are about 13,000 tokens, a fifth of what
    /// it may hold before the next one, and a list of 400 people with an address each fits.
    /// </summary>
    internal const int MostPage = 30_000, MostPages = 40_000;
    private const int PagesKept = 6;

    /// <summary>
    /// Claude was shown this. A page with its text is kept, and so are the rows of a list or a sheet, which Claude often copies
    /// without reading the text. A text is worth more than the rows of the same window.
    /// </summary>
    /// <returns>True: this showed more of a list than was known, so whoever reads it is getting on.</returns>
    public bool Read(ScreenState page)
    {
        var before = pages.FirstOrDefault(p => Same(p, page));
        var grew = false;
        // The next part of a list. Without its first part a new conversation would have to go back for it.
        // The same part once more, for example for the model that takes over. What was read around it stays known.
        if (before is not null && (page.MoreAbove == true || page.MoreBelow == true) && TextOf(page) is { Length: > 0 } again && again.Length < TextOf(before).Length && Parts.Holds(TextOf(before), again))
        {
            pages = [.. pages.Where(p => !ReferenceEquals(p, before)), before];
            return false;
        }
        // A slow app does not always say in time where it is scrolled to; its rows are put together all the same.
        if (before is not null && (before.ScrolledTo is not null || page.ScrolledTo is not null) && before.ScrolledTo != page.ScrolledTo && TextOf(page) is { Length: > 0 } more)
        {
            var whole = Parts.Join(TextOf(before), more, page.MoreAbove == false, page.ScrolledTo < before.ScrolledTo);
            grew = whole.Length > TextOf(before).Length && TextOf(before).Length < MostPage;
            page = page with
            {
                Text = whole.Length > MostPage ? whole[..MostPage] : whole,
                ScrolledTo = page.ScrolledTo ?? before.ScrolledTo,
                MoreAbove = before.MoreAbove != false && page.MoreAbove != false && (before.MoreAbove ?? page.MoreAbove) == true,
                MoreBelow = whole.Length > MostPage || before.MoreBelow != false && page.MoreBelow != false && (before.MoreBelow ?? page.MoreBelow) == true,
            };
        }
        else if (page.Text is not { Length: > 0 } && (Rows(page).Length == 0 || before?.Text is { Length: > 0 })) return false;
        else if (TextOf(page) is { Length: > MostPage } large) page = page with { Text = large[..MostPage], MoreBelow = true, TextWhole = false };
        List<ScreenState> others = [.. pages.Where(p => !Same(p, page))];
        // A form may have a new address for every item, and must not push out the list it is filled in from.
        while (others.Count >= PagesKept || others.Count > 0 && others.Sum(p => TextOf(p).Length) + TextOf(page).Length > MostPages)
            others.Remove(others.SkipLast(1).Where(Form).FirstOrDefault() ?? others.SkipLast(1).MinBy(p => TextOf(p).Length) ?? others[0]);
        pages = [.. others, page];
        return grew;
    }

    /// <summary>What the spreadsheets of this job showed, and what was copied from them. Only the runner uses it.</summary>
    public Sheets Sheets { get; private set; } = new();

    /// <summary>
    /// A table that was copied from this window is the whole list, so it is kept like a page that was read, but beside what the window shows: the
    /// rows that are seen there later are only a part of it, and must not be put together with it. False: that is known already.
    /// </summary>
    public bool Copied(ScreenState from, string table)
    {
        var (text, cut) = Language.Tables.Fit(table, MostPage);
        var page = new ScreenState { App = from.App, Exe = from.Exe, Title = from.Title, Url = from.Url, Handle = Copy(from), Text = text, TextWhole = cut is null, MoreBelow = cut is not null };
        if (pages.Any(p => p.Handle == page.Handle && p.Text == text)) return false;
        // The rest of a long one, which was copied in parts.
        if (pages.FirstOrDefault(p => p.Handle == page.Handle && Address(p) == Address(page)) is { MoreBelow: true, Text: { } first } && !text.StartsWith(first[..Math.Min(first.Length, 200)], StringComparison.Ordinal))
            (page, text) = (page with { Text = Parts.Join(first, text) is var both && both.Length <= MostPages ? both : first, MoreBelow = cut is not null || both.Length > MostPages, TextWhole = cut is null && both.Length <= MostPages }, both);
        // The second block of a sheet, below an empty row. With only that one kept, a new conversation would not know the first.
        if (pages.FirstOrDefault(p => p.Handle == page.Handle && Address(p) == Address(page)) is { MoreBelow: not true, Text: { } block } && page.TextWhole)
        {
            string[] old = block.Split('\n'), fresh = text.Split('\n');
            if (fresh.Count(old.Contains) * 2 < fresh.Length && old.Count(fresh.Contains) * 2 < old.Length && block.Length + text.Length < MostPage) page = page with { Text = block + "\n\n" + text };
        }
        pages = [.. pages.Where(p => !(p.Handle == page.Handle && Address(p) == Address(page))), page];
        while (pages.Count > 1 && pages.Sum(p => TextOf(p).Length) > MostPages) pages = [.. pages.Where(p => !ReferenceEquals(p, pages.SkipLast(1).MinBy(x => TextOf(x).Length)))];
        return true;
    }

    /// <summary>No window has this number, so nothing that is read later takes the place of a copy.</summary>
    private static long Copy(ScreenState from) => -1 - Math.Abs(from.Handle);
    /// <summary>This result is kept as a page already.</summary>
    public bool Keeps(string result) => pages.Any(p => p.Handle < 0 && p.Text is { Length: > 0 } text && (result.StartsWith(text, StringComparison.Ordinal) || result.Length > 0 && text.Contains(result, StringComparison.Ordinal)));

    /// <summary>The tabs of a browser are one window. Page two of a list is another page, but the same form for the next item is not.</summary>
    private static bool Same(ScreenState a, ScreenState b) => a.Handle == b.Handle && (Address(a) == Address(b) || Form(a) && Form(b) && Address(a).Split('?')[0] == Address(b).Split('?')[0]);
    private static string Address(ScreenState s) => (s.Url ?? "").Split('#')[0];
    /// <summary>Something to fill in, and no list with a box to search it.</summary>
    private static bool Form(ScreenState s) => Rows(s).Length == 0 && s.Controls.Any(c => c.Role is "field" or "textarea" or "password" && !Language.Surface.Bar(c));

    /// <summary>The words of a page that was kept.</summary>
    public static string TextOf(ScreenState page) => page.Text is { Length: > 0 } text ? text : Rows(page);

    /// <summary>A few entries may be a menu, and beside a drop-down they are its choices: neither is a list to work through.</summary>
    private static string Rows(ScreenState page)
    {
        var rows = page.Controls.Where(c => c.Role is "row" or "listitem" or "treeitem" && c.Label.Length > 0).ToList();
        return rows.Count < 4 || page.Controls.Any(c => c.Role == "popup") ? "" : string.Join('\n', rows.Select(c => c.Value is { Length: > 0 } value && value != c.Label ? $"{c.Label}: {value}" : c.Label));
    }

    /// <summary>The owner said one of the numbers on the screen, and this request is that press. Set before it begins.</summary>
    public NumberPress? Press { get; init; }

    /// <summary>All is done that Claude had to do; only its last word is missing.</summary>
    public bool Settled { get; set; }

    /// <summary>Takes over what an unfinished request has done, so that this one can finish both.</summary>
    /// <param name="words">What the owner added.</param>
    public void Continue(Run before, string words = "")
    {
        since = before.since + "\n" + words;
        if (before.Maybe is { } left) MayGoOn(left, Request);
        GoAhead = before.GoAhead;
        DidSomething = before.DidSomething;
        trail = before.trail;
        facts = before.facts; hints = before.hints;
        answers = before.answers;
        screen = before.screen;
        GoesOnIn = before.Stays ? before.screen.Handle : before.GoesOnIn;
        // Chosen by its first words. "And open my calendar" on top of them is no follow-up to an older job.
        Works = before.Works;
        (other, places, results, Claude, From) = (before.other, before.places, before.results, before.Claude, before.From);
        pages = before.pages;
        Sheets = new(before.Sheets);
        rounds = new(before.rounds);
        if (before.under is { Length: > 0 } cut) Know(Halfway(cut));
    }

    /// <summary>"Keep going": the owner wants the rest of a job that had stopped. Turns, steps and time start over, what is done does not.</summary>
    /// <param name="parents">The jobs that it went on from itself.</param>
    public void GoOn(IReadOnlyList<Work> parents)
    {
        if (Maybe is not { } before) return;
        (From, Maybe) = (before, null);
        GoAhead = before.GoAhead;
        since = more + since;
        Request = more.Length > 0 ? Joined(before.Request, more) : before.Request;
        Way = Language.ShowMe.Of(more, before.Way, goesOn: true);
        // The ledger, the answers, and the facts with every note are told on their own. Once is enough.
        Works = [.. parents, before with { Lines = [], Put = before.Lines.Count > 1 ? [] : before.Put, Clicked = before.Lines.Count > 1 ? [] : before.Clicked, Notes = [], Missed = [], Answers = [] }];
        (facts, answers, places, other) = (before.Facts, before.Answers, before.Places, before.Other);
        rounds = before.Rounds is { } had ? new(had) : new(before);
        if (before.Data is { } data) results = [data];
        Hint($"this job had stopped ({Words.Cut(before.Why, 160)}) and the owner says: keep going. What is done is listed above. See where it stands, then do only what is left");
    }

    /// <summary>Claude is shown 4,000 characters of a request. The newest words must be among them, so the old ones give way.</summary>
    public static string Joined(string request, string words) => $"{Words.Cut(request, Math.Max(200, 3_900 - words.Length)).TrimEnd(' ', '.', ',')}. {Spoken.Upper(words)}";

    public Show Show() => new() { Mode = Mode, Heard = Routine.Length > 0 ? $"{Routine}: {Request}" : Request, Line = Line, Card = Card, Trail = Trail, Tier = Tier, Doing = Doing, Yours = Walk };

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
    /// <param name="owns">Cue is using the desktop, so a click or a key of the owner's in the window it works in means "let me".</param>
    void Acting(Run run, bool sending, bool owns);
    /// <summary>The request keeps to this window from now on. 0: it goes where the owner goes.</summary>
    void Stay(Run run, long window) { }
    void Speak(Run run, string text);
    /// <summary>Puts up the ring and waits with it for the owner. It goes when this is disposed of. Null: it cannot be shown here, or the request is over.</summary>
    /// <param name="sight">The ring can be seen, or not any more.</param>
    Guide? Guide(Run run, Mark mark, Action<bool> sight) => null;
    /// <summary>Puts a number on everything in this window that can be pressed, once the request is over. False: numbers cannot be shown here.</summary>
    bool Numbers(Run run, ScreenState on) => false;
    /// <summary>Begins to read this aloud once the request is over. False: there is no voice for it here.</summary>
    bool ReadAloud(Run run, Voice.ReadingText text) => false;
    /// <summary>Shows a question and waits for a click, typed words or the owner's voice. "yes" or "no" when yesNo; null: dismissed.</summary>
    Task<string?> AskAsync(Run run, string what, string? detail, bool yesNo, CancellationToken ct);
}
