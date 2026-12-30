using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>
/// Ties everything together: keys, listening, the running request, questions, timers and what the overlay shows. One request
/// runs at a time. Everything that changes state goes through one mailbox, so events from the keyboard hook, the microphone and
/// the runner never get in each other's way, and nothing here ever waits.
/// </summary>
public sealed partial class Conductor : IRunHost, IDisposable
{
    internal const string TookOverLine = "You took over, so I stopped.";
    internal const string NoEars = "I cannot hear you yet. Type it instead.";
    /// <summary>A key that was never seen going up (a locked screen, an elevated window) must not listen forever.</summary>
    private static readonly TimeSpan LongestHold = TimeSpan.FromMinutes(2), LongestTap = TimeSpan.FromMinutes(2), NoWordsYet = TimeSpan.FromSeconds(20), NoReply = TimeSpan.FromSeconds(7);
    /// <summary>The key is down again: this long the words from before may still come. Longer, and the owner talks to a microphone that is off.</summary>
    private static readonly TimeSpan NearlyThere = TimeSpan.FromMilliseconds(600);
    /// <summary>A long dictated job and one thing on top of it are still one request. Prompt shows 4,000 characters.</summary>
    private const int LongestJoined = 3_000;
    private static readonly TimeSpan LastWords = TimeSpan.FromSeconds(10), LongestQuestion = TimeSpan.FromMinutes(10);

    private readonly IKeys keys; private readonly IEars ears; private readonly IEyes eyes; private readonly IBrain brain; private readonly ITierPolicy policy;
    private readonly IVoiceOut voice; private readonly IStage stage; private readonly IAsker asker; private readonly IClock clock; private readonly Func<Settings> settings;
    private readonly TimeProvider time;
    private readonly Runner runner;
    private readonly Dictation dictation;

    private readonly OldText old;

    private readonly Mailbox box = new("conductor");
    private readonly Lane mic = new("ears"), mouth = new("voice");
    private readonly object acting = new();

    // Only touched from inside the mailbox.
    private Listen? listen;
    private Active? active;
    private Glance? typed;
    /// <summary>The end of a request that finished while the owner was talking.</summary>
    private Show? staging;          // how far the scene is that the request sets up
    private Show? parked;
    /// <summary>How the newest request ended.</summary>
    private Show? newest;
    /// <summary>The answer that is on the stage now, with its time running.</summary>
    private Show? resting;
    private ITimer? hide, fade;
    private bool visible, closed;
    /// <summary>Cue asked something aloud: once it is silent, listen for what the owner says to that.</summary>
    private bool reply;
    /// <summary>The newest line can be heard. A silence before that is only the end of an older line.</summary>
    private bool heard;
    /// <summary>A line was given to the voice, and it is not over yet.</summary>
    private bool saying;
    /// <summary>When the answer on the stage goes, by <see cref="time"/>.</summary>
    private long until;
    /// <summary>The answer after which the microphone opens for a follow-up, once Cue is silent. See Conductor.Open.cs.</summary>
    private Show? follow;
    private ITimer? margin;
    /// <summary>The typing box is open.</summary>
    private bool typing;
    private int count;
    /// <summary>The newest request, also when it was given up: two never act at the same time.</summary>
    private Task work = Task.CompletedTask;

    private sealed class Listen(bool handsFree, Glance glance)
    {
        public bool HandsFree = handsFree;
        public readonly Glance Glance = glance;
        /// <summary>The key is up and the last words are on their way.</summary>
        public bool Finishing;
        /// <summary>The talk key went down once more while hands-free.</summary>
        public bool Again;
        /// <summary>The key is held again already: once these words have come, listen on.</summary>
        public bool Next;
        /// <summary>Cue opened the microphone, after a question, and not the owner.</summary>
        public bool ByCue;
        /// <summary>Opened after an answer, for a follow-up without a key (Conductor.Open.cs). The talk key makes it an ordinary one.</summary>
        public bool Open;
        /// <summary>Open: the owner has begun to talk.</summary>
        public bool Voiced;
        /// <summary>Open: the stage shows it.</summary>
        public bool Shown;
        /// <summary>The dictation key began it: the words are written at the cursor (Conductor.Dictate.cs).</summary>
        public bool Dictates;
        /// <summary>With <see cref="Next"/>: it is the dictation key that is down again.</summary>
        public bool NextDictates;
        /// <summary>The owner used the mouse or keyboard meanwhile.</summary>
        public bool Touched;
        /// <summary>Something rang while the owner talked, or was ringing already: an "okay" was for that, also when it is silent by now.</summary>
        public bool Rang;
        public string Heard = "";
        public string About = "";
        public ITimer? Cap;
        public Task Guess = Task.CompletedTask;
        /// <summary>The question that was open when the owner began to talk.</summary>
        public Question? Asked;
        public readonly HashSet<Tier> Warmed = [];
        /// <summary>A process that can search is on its way.</summary>
        public bool Searcher;
        /// <summary>How many head starts this take had, and the newest of them (Conductor.Ahead.cs).</summary>
        public int Starts;
        public Run? Tried;
    }

    private sealed class Question(string what, string detail, bool yesNo)
    {
        public string What { get; } = what;
        public string Detail { get; } = detail;
        public bool YesNo { get; } = yesNo;
        public TaskCompletionSource<string?> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <param name="stop">A head start has one already.</param>
    private sealed class Active(Run run, CancellationTokenSource? stop = null)
    {
        public Run Run { get; } = run;
        /// <summary>When it began.</summary>
        public DateTime At;
        public CancellationTokenSource Stop { get; } = stop ?? new();
        public Question? Question;
        /// <summary>The owner is being shown where to click, and has the PC.</summary>
        public volatile Guide? Guide;
        public bool Over;
        /// <summary>The owner said it, with a key or without, and did not type it.</summary>
        public bool Spoken;
        /// <summary>The first step of a routine: whoever waits for it waits for all of them.</summary>
        public bool Long;
        public readonly TaskCompletionSource Finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public Conductor(IKeys keys, IEars ears, IEyes eyes, IHands hands, IShell shell, IBrain brain, IPrompt prompt, IStepReader reader, ISafety safety,
        ITierPolicy policy, ISceneRunner? scenes, IVoiceOut voice, IStage stage, IAsker asker, IClock clock, Func<Settings> settings, DataFolders folders)
        : this(keys, ears, eyes, hands, shell, brain, prompt, reader, safety, policy, scenes, voice, stage, asker, clock, settings, folders, TimeProvider.System) { }

    internal Conductor(IKeys keys, IEars ears, IEyes eyes, IHands hands, IShell shell, IBrain brain, IPrompt prompt, IStepReader reader, ISafety safety,
        ITierPolicy policy, ISceneRunner? scenes, IVoiceOut voice, IStage stage, IAsker asker, IClock clock, Func<Settings> settings, DataFolders folders, TimeProvider time)
    {
        this.keys = keys; this.ears = ears; this.eyes = eyes; this.brain = brain; this.policy = policy; this.voice = voice; this.stage = stage;
        this.shell = shell; this.asker = asker; this.clock = clock; this.settings = settings; this.time = time;
        Recent = new RecentTalk(clock);
        Lines = new RequestLines(time);
        Recent.Cleared += Lines.Clear;
        Facts = new FactBook(folders, clock);
        Timers = new Timers(folders, clock, time);
        Schedules = new Timers(folders, clock, time, "schedules.json", Timers.Rings);
        Names = new NameBook(folders, clock);
        router = new Router(() => shell.Apps, scenes, Recent, clock, Names, () => (shell as IKnowsBrowser)?.Browser) { ForgotAt = () => Facts.Forgot, Routines = Routines = new RoutineBook(folders, clock), Timers = Timers, Schedules = Schedules, Old = old = new OldText(time) };
        if (safety is Language.Safety asks) asks.Known = () => Facts.All.Count;
        runner = new Runner(new Tools(eyes, hands, shell, brain, prompt, reader, safety, policy, scenes, clock, settings, router, Timers, Facts, Recent, time, Names) { Old = old }, this);
        dictation = new Dictation(hands, shell, time);
        Recent.Cleared += dictation.Last.Clear;

        keys.TalkDown += OnTalkDown; keys.TalkUp += OnTalkUp; keys.TalkTapped += OnTapped; keys.TalkAborted += OnAborted;
        keys.TypeBox += OnTypeBox; keys.Escape += OnEscape; keys.TookOver += OnTookOver;
        keys.DictateDown += OnDictateDown; keys.DictateUp += OnDictateUp; keys.DictateTapped += OnDictateTapped; keys.DictateAborted += OnDictateAborted;
        ears.Partial += OnPartial; ears.Level += OnLevel; ears.Finished += OnFinished;
        if (ears is IOpenEars open) open.Voiced += OnVoiced;
        if (ears is IKeyEars key) key.Broke += OnBroke;
        if (ears is IEarlyEars early) early.Settled += OnSettled;
        WakeUp();
        Timers.Rang += OnRang; Timers.Rings.Changed += OnRings; Timers.Rings.Chime += OnChime; keys.Escape += OnRingEscape;
        if (voice is ISpeaks speaks) speaks.Speaking += OnSpeaking;
        Schedules.Rang += OnDue; Routines.Moved += OnRoutineMoved;
        // Late timers ring once the windows are up.
        Timers.Start(TimeSpan.FromSeconds(3));
        Schedules.Start(TimeSpan.FromSeconds(5));
    }

    private readonly IShell shell;

    /// <summary>For the settings window: running timers and what Cue was asked to remember.</summary>
    public Timers Timers { get; }
    public FactBook Facts { get; }
    /// <summary>Misheard app names that the owner has put right.</summary>
    public NameBook Names { get; }
    public RecentTalk Recent { get; }
    public RoutineBook Routines { get; }

    /// <summary>What shows the owner where to click. Without it Claude is told that it cannot show anything.</summary>
    public IRing? Ring { get; set; }
    /// <summary>Shows where Cue acts. It is up during a request at the most.</summary>
    public IPointer? Pointer { get; set; }

    /// <summary>A request is running. From any thread.</summary>
    public bool Busy => Volatile.Read(ref active) is not null || Volatile.Read(ref going) is not null;
    /// <summary>The owner is talking, so the stage belongs to their words. From any thread.</summary>
    public bool Listening => Volatile.Read(ref listen) is not null;

    /// <summary>The type key was pressed and the screen behind it is being read: show the typing box now. Raised on the thread the key came on.</summary>
    public event Action? TypeBoxWanted;

    /// <summary>A request starts; these are its words. On a worker thread.</summary>
    public event Action<string>? Began;

    /// <summary>Starts listening without a key, hands-free: for the menu.</summary>
    public void Talk() => box.Post(() =>
    {
        if (listen is null or { Open: true, Voiced: false }) StartListening();
        // The last tap may have ended what was going on: then there is nothing to make hands-free.
        if (listen is { HandsFree: false, Finishing: false } l) HandsFree(l);
    });

    /// <summary>Opens the typing box without a key: for the menu, and for a second start of Cue.</summary>
    public void Type() => OnTypeBox();

    /// <summary>What the typing box calls with the owner's text. It ends when the request has ended; the box need not wait for that.</summary>
    public Task SubmitAsync(string text)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        box.Post(() =>
        {
            if (listen is not null) DropListening();
            var glance = typed; typed = null;
            // The box has put the words on the stage already: also "thanks" and "?!" must leave it again.
            typing = reply = false; visible = true;
            Hush();
            if (Submitted(text.Trim(), glance) is { } a) a.Finished.Task.ContinueWith(_ => done.TrySetResult(), TaskScheduler.Default);
            else done.TrySetResult();
        });
        return done.Task;
    }

    /// <summary>
    /// The typing box was opened, or put away without sending. A request that runs holds still meanwhile: its next click would take
    /// the focus from the box, and the rest of the words would land in the app.
    /// </summary>
    public void Typing(bool on) => box.Post(() =>
    {
        typing = on;
        if (on) DropAhead();
        if (on) active?.Run.Gate.Pause(); else if (listen is null) active?.Run.Gate.Resume();
        if (!on) NextStep();
    });

    /// <summary>How far a scene is, from the part that sets it up. While the owner talks or is asked something, the stage is theirs.</summary>
    public void Progress(Show show) => box.Post(() =>
    {
        if (active is not { } a) return;
        if (show.Progress is not null) staging = show;
        if (listen is null && a.Question is null) Render(show);
    });

    /// <summary>The stage went dark by itself. When nothing new came for minutes, what runs is given up: nobody can see it any more.</summary>
    public void WentDark() { if (Busy) Cancel(); else box.Post(() => { resting = follow = null; Darkened(); }); }

    /// <summary>Stops listening, talking and whatever runs, as Esc does. For the tray menu and for a locked screen.</summary>
    public void Cancel() => OnEscape();

    /// <summary>The PC was asleep. Timers may not have counted that, but the hour for which jobs are kept is one by the clock on the wall.</summary>
    public void Woke() => box.Post(Fade);

    /// <summary>Ends once everything that was going on inside is finished. For tests.</summary>
    internal Task SettledAsync() { var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); box.Post(done.SetResult); return done.Task; }

    public void Dispose()
    {
        keys.TalkDown -= OnTalkDown; keys.TalkUp -= OnTalkUp; keys.TalkTapped -= OnTapped; keys.TalkAborted -= OnAborted;
        keys.TypeBox -= OnTypeBox; keys.Escape -= OnEscape; keys.TookOver -= OnTookOver;
        keys.DictateDown -= OnDictateDown; keys.DictateUp -= OnDictateUp; keys.DictateTapped -= OnDictateTapped; keys.DictateAborted -= OnDictateAborted;
        ears.Partial -= OnPartial; ears.Level -= OnLevel; ears.Finished -= OnFinished;
        if (ears is IOpenEars open) open.Voiced -= OnVoiced;
        if (ears is IKeyEars key) key.Broke -= OnBroke;
        if (ears is IEarlyEars early) early.Settled -= OnSettled;
        WakeDown();
        Timers.Rang -= OnRang; Timers.Rings.Changed -= OnRings; Timers.Rings.Chime -= OnChime; keys.Escape -= OnRingEscape;
        if (voice is ISpeaks speaks) speaks.Speaking -= OnSpeaking;
        Schedules.Rang -= OnDue; Routines.Moved -= OnRoutineMoved;
        box.Post(() =>
        {
            closed = true;
            StopWriting();
            EndReading();
            EndNumbers("Cue was closed");
            if (listen is not null) DropListening();
            if (active is { } a) Close(a, "Cue was closed");
            EndRoutine();
            hide?.Dispose(); margin?.Dispose(); looks?.Dispose(); grace?.Dispose();
            Recent.Clear();
            Fade();
        });
        Schedules.Dispose();
        Timers.Dispose();
    }

    // ---- keys ------------------------------------------------------------------------------------------------------

    private void OnTalkDown() => box.Post(() =>
    {
        if (TalkEndsDictation()) return;
        // The microphone was open by itself. Now the owner says that they mean Cue: from here it is a take like any other.
        if (listen is { Open: true, Finishing: false } open)
        {
            if (!open.Voiced) { StartListening(); return; }
            open.Open = false;
        }
        // While hands-free: a tap will mean "cancel", a hold "I am done when I let go". Which one is not known yet.
        if (listen is { HandsFree: true, Finishing: false } l) { l.Again = true; Cap(l, LongestHold); Held(true); return; }
        // What was said just now is nearly understood. It must not depend on a tenth of a second whether it is lost.
        if (listen is { Finishing: true, Next: false } last)
        {
            last.Next = true;
            if (ears is IKeyEars key) mic.Run(key.Hurry);
            last.Cap = time.CreateTimer(_ => box.Post(() => { if (listen == last && last.Next) StartListening(); }), null, NearlyThere, Timeout.InfiniteTimeSpan);
            return;
        }
        StartListening();
    });

    private void OnTalkUp() => box.Post(() =>
    {
        if (listen is { Finishing: true } over) { over.Next = false; return; }
        if (listen is { } l && (!l.HandsFree || l.Again)) FinishListening(l);
    });

    private void OnTapped() => box.Post(() =>
    {
        if (listen is { Finishing: true } over) { over.Next = false; return; }
        if (listen is not { } l) return;
        if (l.HandsFree || l.Again)
        {
            if (!l.Again) return;
            // The owner taps to answer, as always, and Cue was a moment faster: that is no "cancel".
            if (l is { ByCue: true, Heard.Length: 0 } or { Voiced: true }) { l.ByCue = l.Again = l.Voiced = false; Held(false); Cap(l, l.Heard.Length > 0 ? LongestTap : NoWordsYet); return; }
            DropListening();
            Back(l.Touched);
            return;
        }
        HandsFree(l);
    });

    /// <summary>A hands-free take, and the key is down: while it is held, a pause of the owner's does not end the take. Or it was not held after all.</summary>
    private void Held(bool down) { if (ears is IKeyEars key) mic.Run(() => key.Held(down)); }

    private void HandsFree(Listen l, TimeSpan? noWords = null)
    {
        l.HandsFree = true;
        Cap(l, noWords ?? NoWordsYet);
        mic.Run(() => ears.Start(true), _ => box.Post(() => Deaf(l)));
    }

    /// <summary>
    /// "Sam Miller or Sam Ortiz?" was said aloud to an owner who tapped the key and talked. Then they can just answer. Never for a
    /// yes or no before something risky, and never while Cue's own voice can still be heard.
    /// </summary>
    private void OnSpeaking(bool on) => box.Post(() =>
    {
        if (on) { heard = true; return; }
        if (!heard) return;
        saying = false; ringLine = "";
        if (NextStep()) return;
        if (!reply) { OpenSoon(RoomIsQuiet); ReadOn(); return; }
        reply = false;
        // Whoever is typing the answer keeps the box.
        if (closed || typing || listen is not null || !ears.Ready || active is not null && active.Question is not { YesNo: false }) return;
        var shown = active is null ? newest : null;
        StartListening(shown?.Line);
        if (listen is not { } l) return;
        parked = shown;
        l.ByCue = true;
        HandsFree(l, NoReply);
    });

    private void OnAborted() => box.Post(() =>
    {
        if (listen is { Finishing: true } over) { over.Next = false; return; }
        if (listen is not { } l) return;
        if (l.HandsFree)
        {
            if (l.Again) { Held(false); Cap(l, l.Heard.Length > 0 ? LongestTap : l.ByCue ? NoReply : NoWordsYet); }
            l.Again = false;
            return;
        }
        // The talk key was part of a shortcut. In the window that a request is clicking and typing in, that is the owner taking over, and the
        // keys have said so before this. In any other window it is the owner at their own work.
        DropListening();
        Back(l.Touched);
    });

    private void OnTypeBox()
    {
        box.Post(() =>
        {
            if (listen is not null) { DropListening(); Back(false); }
            // Read the app in front now, before the box covers it.
            typed?.Dispose();
            typed = new Glance(eyes, time);
            typed.Start(again: false);
            _ = Task.Run(() => brain.Warm(FirstTier()));
        });
        TypeBoxWanted?.Invoke();
    }

    private void OnEscape() => box.Post(() =>
    {
        if (listen is not null) DropListening();
        StopWriting();
        EndNumbers("Esc");
        parked = null; reply = false;
        Hush();
        // Also what a locked screen and sleep call.
        Fade();
        var kept = shell.CallOff();
        EndReading();
        if (active is { } a) { Close(a, "the owner stopped it"); Rest(new Show { Mode = Mode.Answer, Heard = a.Run.Request, Line = "Stopped.", Trail = a.Run.Trail }); }
        else if (EndRoutine() is { } r) Rest(new Show { Mode = Mode.Answer, Heard = r.Routine.Name, Line = "Stopped." });
        else if (CallOff() is { } off) Rest(off);
        else if (kept is not null) Rest(new Show { Mode = Mode.Answer, Line = kept });
        else Hide();
    });

    private void OnTookOver() => box.Post(() =>
    {
        // While the owner talks, their words decide. Without words, this counts.
        if (listen is not null) { listen.Touched = true; return; }
        if (active is { Question: null } a && a.Run.Acting) TakeOver(a);
    });

    private void TakeOver(Active a)
    {
        Close(a, "the owner took over with mouse or keyboard, so it stopped there");
        Rest(new Show { Mode = Mode.Answer, Heard = a.Run.Request, Line = TookOverLine, Trail = a.Run.Trail });
    }

    // ---- listening -------------------------------------------------------------------------------------------------

    private Tier FirstTier() => settings().Power == "best" ? Tier.Smart : Tier.Quick;

    /// <param name="about">What Cue asked, when it is the one who starts listening.</param>
    /// <param name="dictates">For the dictation key: nobody asks Claude, so neither the screen is read nor a process loaded.</param>
    private void StartListening(string? about = null, bool dictates = false)
    {
        if (closed) return;
        if (listen is not null) DropListening();
        if (dictates) EndNumbers("the owner dictates");
        parked = null; reply = false;
        Hush();
        if (!ears.Ready)
        {
            var why = ears.Problem ?? NoEars;
            if (active is null) Rest(new Show { Mode = Mode.Error, Line = why }); else stage.Toast("Cue", why);
            return;
        }
        // A number that was said right before chooses the field that is dictated into, so its press does not wait for the words.
        if (!dictates || active?.Run.Press is null) active?.Run.Gate.Pause();
        // Right Ctrl may only have been a part of Ctrl+C: then the answer that was being read comes back.
        if (active is null) parked = resting;
        var l = listen = new Listen(false, new Glance(eyes, time)) { Asked = active?.Question, About = about ?? "", Dictates = dictates, Rang = Timers.Rings.Loud };
        hide?.Dispose();
        ShowListening(l);
        mic.Run(() => ears.Start(false), _ => box.Post(() => Deaf(l)));
        if (dictates) { Cap(l, LongestHold); return; }
        l.Glance.Start(again: true);
        _ = Task.Run(() => Warm(l, FirstTier()));
        Cap(l, LongestHold);
    }

    private void Warm(Listen l, Tier tier)
    {
        lock (l.Warmed) if (!l.Warmed.Add(tier)) return;
        try { brain.Warm(tier); }
        catch (Exception e) { Log.Error("warm", e); }
    }

    private void Cap(Listen l, TimeSpan after)
    {
        l.Cap?.Dispose();
        l.Cap = time.CreateTimer(_ => box.Post(() => { if (listen == l && !l.Finishing) FinishListening(l); }), null, after, Timeout.InfiniteTimeSpan);
    }

    /// <summary>The microphone did not start.</summary>
    private void Deaf(Listen l)
    {
        if (listen != l) return;
        // Nobody asked for it, so nobody has to hear that it did not work.
        if (l.Open) { Shut(l); return; }
        DropListening();
        var why = ears.Problem ?? "The microphone did not start. Check it in Windows sound settings, or type instead.";
        if (active is { } a) { a.Run.Gate.Resume(); stage.Toast("Cue", why); Render(Current(a)); }
        else Rest(new Show { Mode = Mode.Error, Line = why });
    }

    /// <summary>The key is still held, but the microphone has given up. The owner hears it now, and not when they have said everything.</summary>
    private void OnBroke() => box.Post(() => { if (listen is { Finishing: false } l) Deaf(l); });

    private void DropListening()
    {
        if (listen is not { } l) return;
        listen = null;
        DropAhead();
        l.Cap?.Dispose(); l.Glance.Dispose();
        mic.Run(ears.Cancel);
    }

    /// <summary>After listening ended without words: go on with what was there before.</summary>
    private void Back(bool touched)
    {
        if (active is { } a)
        {
            if (touched && a.Run.Acting && a.Question is null) { TakeOver(a); return; }
            Render(Current(a));
            a.Run.Gate.Resume();
        }
        else if (NextStep()) { }
        else if (announced is { } soon) Render(Announced(soon));
        else if (parked is { } p) Rest(p, answer: true);
        else Hide();
        parked = null;
    }

    private void OnPartial(string words) => box.Post(() =>
    {
        if (listen is not { } l || words == l.Heard) return;
        GoesOn(words);
        if (l.HandsFree && l.Heard.Length == 0 && words.Length > 0) Cap(l, LongestTap);
        l.Heard = words;
        ShowListening(l);
        if (l.Dictates) return;
        if (!l.Searcher && brain is IWebSearch web && LooksUp().IsMatch(words)) { l.Searcher = true; _ = Task.Run(web.WarmSearch); }
        // An involved request can start its stronger model while the owner still talks, and "delete" says so in its first word. A wrong guess
        // only loads a process for nothing.
        var way = Language.ShowMe.Of(words, Recent.Way) != Way.None;
        if (l.Guess.IsCompleted && words.Length > 0)
            l.Guess = Task.Run(() =>
            {
                try { Warm(l, policy.Start(words, l.Glance.Latest ?? ScreenState.None, way)); }
                catch (Exception e) { Log.Error("warm", e); }
            });
    });

    /// <summary>Questions whose answer changes from day to day. A wrong guess only loads a process for nothing.</summary>
    [GeneratedRegex(@"\b(scores?|won|win|latest|news|prices? of|cost of|how much (is|are|does|do)|stocks?|open (now|today|until|on)|opening hours|come[s]? out|released?|look up|look it up|search the web|who is the (current )?(president|ceo|prime minister|king|chancellor))\b", RegexOptions.IgnoreCase)]
    private static partial Regex LooksUp();

    private void OnLevel(double level) { if (Volatile.Read(ref listen) is { Finishing: false }) stage.Level(level); }

    private void FinishListening(Listen l)
    {
        l.Finishing = true;
        l.Cap?.Dispose();
        ShowListening(l);
        Task<string>? words = null;
        // Started in line with the other calls to the microphone, but waited for outside of it.
        var begun = mic.Run(() => words = ears.StopAsync());
        _ = Task.Run(async () =>
        {
            string final;
            try { await begun.WaitAsync(LastWords, time).ConfigureAwait(false); final = words is null ? l.Heard : await words.WaitAsync(LastWords, time).ConfigureAwait(false); }
            catch (Exception e)
            {
                // The words shown so far are better than none.
                Log.Error("ears", e);
                final = l.Heard;
                _ = mic.Run(ears.Cancel);
            }
            box.Post(() => GotWords(l, final));
        });
    }

    private void OnFinished(string words) => box.Post(() =>
    {
        if (listen is not { HandsFree: true, Finishing: false } l) return;
        // The silence was over just when the owner pressed the key to go on.
        l.Next = l.Again;
        GotWords(l, words);
    });

    private void GotWords(Listen l, string words)
    {
        if (listen != l) return;
        Take(l, words);
        // Not what was begun in the pause, or no request at all.
        DropAhead();
        // The key is down again: what the owner says now is added. A tap adds nothing.
        if (!l.Next || listen is not null) return;
        if (l.NextDictates) StartDictating(); else StartListening();
        if (listen is { } more) more.Again = true;
    }

    private void Take(Listen l, string words)
    {
        if (l.Dictates) { WriteDown(l, words.Trim()); return; }
        // Nobody pressed a key: a word that says nothing is nothing, and there is no message about it.
        if (l.Open && IsNothing(words) && !(Timers.Rings.Loud && TimerWords.ToRing(words) is not null)) { Shut(l); return; }
        listen = null;
        l.Cap?.Dispose();
        // Not a word because the microphone is muted: saying so is better than going away as if nothing had been said.
        if (!words.Any(char.IsLetterOrDigit) && ears.Problem is { } why)
        {
            if (active is null) { l.Glance.Dispose(); Rest(new Show { Mode = Mode.Error, Line = why }); return; }
            stage.Toast("Cue", why);
        }
        Heard(words.Trim(), l.HandsFree, l.Glance, l.Touched, l);
    }

    // ---- what the words mean ---------------------------------------------------------------------------------------

    /// <summary>The new request, when the words start one.</summary>
    private Active? Heard(string words, bool handsFree, Glance? glance, bool touched, Listen? spoken = null)
    {
        if (closed || words.Length == 0 || !words.Any(char.IsLetterOrDigit)) { glance?.Dispose(); Back(touched); return null; }
        // A shutdown that waits for its last seconds hears "stop" and "wait" first, whatever rings, is being read or was just set.
        var kept = Router.IsStop(words, busy: true) ? shell.CallOff() : null;
        if (kept is not null && active is null && going is null)
        {
            glance?.Dispose();
            if (Router.IsStop(words)) { EndRings(Timers.Rings.Up); EndReading(); }
            parked = null;
            Hush();
            Rest(new Show { Mode = Mode.Answer, Heard = words, Line = kept });
            return null;
        }
        if (kept is not null) stage.Toast("Cue", kept);
        if (ToSchedule(words)) { glance?.Dispose(); return null; }
        if (StopsScheduled(words)) words = "stop";
        if (ToRing(words)) { glance?.Dispose(); return null; }
        // It fell silent while the owner said "okay" to it. That is no yes to what else is asked.
        if (spoken is { Rang: true } && Router.IsNod(words) && (active?.Question is not null || Recent.JustAsked)) { glance?.Dispose(); Back(false); return null; }
        if (ByNumber(words, handsFree, glance, spoken is not null, out var pressed)) return pressed;
        if (TakesBack(words)) { glance?.Dispose(); Write(words, (_, stop) => dictation.TakeBackAsync(stop)); return null; }
        if (active is null && going is null && runner.Undo(words) is { } undo) words = undo;
        parked = null;
        if (active is { } a)
        {
            // It came up while the owner was already talking: a yes to something they had not seen is none, so it stays open.
            var unseen = spoken is not null && spoken.Asked != a.Question;
            // "Go on with that job?" "Go on" is a yes, and nowhere else.
            if (a.Question is { } q && (q.YesNo && a.Run.Maybe is not null && FollowUp.GoOn(words) ? "yes" : AnswerTo(q, words)) is { } answer && (q.YesNo || !unseen))
            {
                glance?.Dispose();
                if (unseen) { Render(Current(a)); a.Run.Gate.Resume(); return null; }
                q.Answer.TrySetResult(answer);
                a.Question = null;
                Render(a.Run.Show() with { Mode = Mode.Thinking });
                a.Run.Gate.Resume();
                return null;
            }
            // While the ring waits, "done" and "what's next" say that it was done.
            if (a.Guide is { Over: false } guide && Language.ShowMe.Next(words)) { glance?.Dispose(); Back(false); guide.Said(); return null; }
            // "Okay", "thanks" and "keep going" while Cue works are no new request, and no reason to give this one up.
            // A question before something risky stays open: "great" is no clear yes, and "volume 20" has nothing to do with it.
            var open = a.Question is null or { YesNo: true };
            if (open && (Router.IsNod(words) || FollowUp.GoOn(words))) { glance?.Dispose(); Back(false); return null; }
            if (Router.IsStop(words, busy: true))
            {
                glance?.Dispose();
                if (Router.IsStop(words)) EndReading();
                Close(a, "the owner stopped it");
                Rest(new Show { Mode = Mode.Answer, Heard = a.Run.Request, Line = "Stopped.", Trail = a.Run.Trail });
                return null;
            }
            if (MeansRoutine(a, words, open)) { glance?.Dispose(); Back(false); return null; }
            if (open && !Router.Replaces(words) && runner.Beside(words, a.At) is { } beside) { Lines.Began(words, spoken is not null, 0); glance?.Dispose(); Back(false); _ = Task.Run(() => BesideAsync(beside)); return null; }
            // "Tell Mia I'm on my way" and, while that is being typed, "and open my calendar": nobody took the first one back. And "no,
            // tell Sam instead" only makes sense together with it. Claude gets both, with what is done already.
            // While the ring waits only what is said about it belongs to it: "I don't see it". Anything else is new, and ends it.
            if (a.Question is null && (!a.Run.Settled || a.Guide is { Over: false } && Language.ShowMe.About(words)) && a.Run.Request.Length < LongestJoined && !(Router.Replaces(words) && (runner.Plain(words, a.Run.Screen) || Named(words) is not null)))
            {
                Close(a, null);
                Lines.Began(words, spoken is not null, count + 1, a.Run.Request);
                var both = Begin(Run.Joined(a.Run.Request, words), handsFree, glance, a.Run, words, routine: a.Run.Routine);
                both.Spoken = spoken is not null;
                if (going is { } g && g.Now == a) g.Now = both;
                return both;
            }
            if (going is { } cut) LeftOff(cut);
            Close(a, a.Question is { } left ? $"was asked \"{Words.Cut(left.What, 80)}\" and said something new instead" : a.Run.Settled ? "" : "the owner said something new, so it stopped there", taken: Router.Replaces(words));
        }
        else if (going is not null && BetweenSteps(words)) { glance?.Dispose(); return null; }
        else if (Steer(words)) { glance?.Dispose(); return null; }
        // After "Shall I open Paint instead?" an "okay" is an answer, and Claude has to hear it.
        else if (Router.IsStop(words) || Router.IsNod(words) && !Recent.JustAsked) { glance?.Dispose(); Hush(); Hide(); return null; }
        Lines.Began(words, spoken is not null, count + 1);
        if (Named(words) is { } routine) return StartRoutine(routine, words, handsFree, glance, spoken is not null);
        var begun = Begin(words, handsFree, glance, left: FollowUp.GoOn(words, out var more) ? Left(words) : null, more: more.Length > 0 ? words : "");
        begun.Spoken = spoken is not null;
        return begun;
    }

    /// <summary>The job that "keep going" means, or null when the words mean something else this time.</summary>
    private Work? Left(string words)
    {
        if (Recent.Unfinished() is not { } left) return null;
        // "Shall I go on with the second sheet?" "Go on": that is an answer to the newest request.
        if (Recent.JustAsked && Recent.All[^1].Id != left.Id) return null;
        // "Put the first five in", and when that is done "do the rest": the rest of that list, not of what was stopped before it.
        if (words.Contains("rest", StringComparison.OrdinalIgnoreCase) && Recent.Last() is { Unfinished: false, Big: true }) return null;
        // Right after "scroll down" the router knows what "keep going" is.
        return runner.Plain(words, ScreenState.None) ? null : left;
    }

    /// <summary>A plain command next to the request that runs. What it did is told in a small message, because the overlay belongs to the request.</summary>
    private async Task BesideAsync(Func<IRunHost, CancellationToken, Task<RunEnd?>> beside)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20), time);
        try { if (await beside(new Quiet(this), limit.Token).ConfigureAwait(false) is { Line.Length: > 0 } end) stage.Toast("Cue", end.Line); }
        catch (Exception e) { Log.Error("beside", e); }
    }

    /// <summary>It shows nothing and never counts as Cue using the desktop. What it says is heard.</summary>
    private sealed class Quiet(Conductor conductor) : IRunHost
    {
        public void Changed(Run run) { }
        public void Acting(Run run, bool sending, bool owns) { }
        public void Speak(Run run, string text) => conductor.box.Post(() => { if (conductor.listen is null && !conductor.closed && conductor.settings().Speak != "never") { conductor.heard = false; conductor.saying = true; conductor.mouth.Run(() => conductor.voice.Say(text)); } });
        public Task<string?> AskAsync(Run run, string what, string? detail, bool yesNo, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    /// <summary>What the words say to a question, or null when they are something else.</summary>
    private static string? AnswerTo(Question q, string words)
    {
        if (q.YesNo) return Router.YesOrNo(words) switch { true => "yes", false => "no", null => null };
        return Router.IsStop(words) ? null : words;
    }

    // ---- requests --------------------------------------------------------------------------------------------------

    private Active Begin(string words, bool handsFree, Glance? glance, Run? unfinished = null, string added = "", Work? left = null, string more = "", string routine = "", bool goAhead = false, NumberPress? press = null, bool scheduled = false)
    {
        EndNumbers(press is null ? "a new request" : "one was said");
        if (unfinished is null && left is null && more.Length + routine.Length == 0 && !goAhead && !scheduled && press is null && Adopt(words, handsFree, glance) is { } begun) return begun;
        DropAhead();
        var run = new Run(++count, words, Speaks(handsFree || scheduled), handsFree) { Era = unfinished?.Era ?? Recent.Era, Routine = routine, GoAhead = goAhead, Press = press, Scheduled = scheduled };
        run.Way = press is not null ? Way.None : unfinished is null ? Language.ShowMe.Of(words, Recent.Way) : Language.ShowMe.Of(added, unfinished.Left, goesOn: true);
        if (unfinished is not null) run.Continue(unfinished, added);
        if (left is not null) run.MayGoOn(left, more);
        var a = active = new Active(run) { At = clock.Now, Long = routine.Length > 0 && unfinished is null };
        if (glance is null) { glance = new Glance(eyes, time); glance.Start(again: false); }
        Shown(a, words);
        var last = work;
        work = Task.Run(() => WorkAsync(a, glance, DoAsync(run, glance, last, a.Stop.Token)));
        return a;
    }

    /// <summary>These answers are spoken.</summary>
    private bool Speaks(bool handsFree) => settings().Speak is var speak && (speak == "always" || (speak == "tapped" && handsFree));

    /// <summary>The stage and Cue's pointer are the new request's.</summary>
    private void Shown(Active a, string words)
    {
        Pointer?.Begin();
        staging = null;
        Render(a.Run.Show());
        if (Began is { } began) _ = Task.Run(() => began(words));
    }

    private async Task<RunEnd> DoAsync(Run run, Glance glance, Task before, CancellationToken stop)
    {
        try
        {
            // The request before this one was told to stop. It gets a moment to let go of the mouse and keyboard.
            if (!before.IsCompleted) await Task.WhenAny(before, Task.Delay(TimeSpan.FromSeconds(1.5), time, stop)).ConfigureAwait(false);
            return await runner.RunAsync(run, glance, stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return new(EndKind.Stopped, ""); }
        catch (Exception e) { Log.Error("run", e); return RunEnd.Fail(Runner.TookWrong); }
    }

    private async Task WorkAsync(Active a, Glance glance, Task<RunEnd> doing)
    {
        var end = await doing.ConfigureAwait(false);
        glance.Dispose();
        box.Post(() => Ended(a, end));
        // For whoever waits, a routine is one request: it is finished with its last step.
        if (!a.Long) a.Finished.TrySetResult();
    }

    private void Ended(Active a, RunEnd end)
    {
        if (active != a) return;
        LetGo(a);
        Pointer?.End();
        var (ending, why) = end.Kind switch
        {
            EndKind.Failed => (Ending.Failed, "failed: " + end.Line), EndKind.Paused => (Ending.Paused, "paused: " + end.Line),
            EndKind.Declined => (Ending.Declined, "the owner said no"), EndKind.Stopped => (Ending.Stopped, "stopped"), _ => (Ending.Done, ""),
        };
        Record(a.Run, ending, why);
        NobodyThere(a.Run);
        if (a.Run.Press is not null) NumbersAgain(a.Run, end);
        if (going is { } g && g.Now == a) { StepOver(g, a, end); return; }
        if (end.Kind == EndKind.Quiet) { if (listen is null) { newest = null; Hide(); } return; }
        var failed = end.Kind == EndKind.Failed;
        var last = a.Run.Show() with { Mode = failed ? Mode.Error : Mode.Answer, Line = end.Line };
        // The owner is talking: what they say comes first. If it was nothing, this is still shown.
        if (listen is not null) { parked = last; return; }
        // Nothing is wrong with a job that paused, so it does not look like a mistake. But the owner has to hear that it waits for them.
        var paused = end.Kind == EndKind.Paused;
        if (failed || paused) Speak(a.Run, end.Line);
        newest = last;
        reply = !failed && !paused && a.Run is { HandsFree: true, Aloud: true } && a.Run.Said.EndsWith('?');
        Rest(last, answer: paused || a.Run.Said.Length > 0, waits: paused);
        if (MayFollow(a, end)) { follow = last; if (!saying) OpenSoon(ChimeIsOver); }
    }

    /// <summary>Ends a request before it is done. It is told to stop at once; nothing here waits for it.</summary>
    /// <param name="why">How it ended, for the history. Null: it goes on as a part of the next one.</param>
    /// <param name="taken">The owner's new words took it back: "no, volume 30". Then "continue" does not mean it any more.</param>
    private void Close(Active a, string? why, bool taken = false)
    {
        LetGo(a);
        if (why is not null) EndRoutine();
        Pointer?.Hide();
        Hush();
        // Settled: only the last word was missing.
        if (why is not null) Record(a.Run, a.Run.Settled ? Ending.Done : taken ? Ending.Declined : Ending.Stopped, why);
        _ = a.Stop.CancelAsync();
        a.Run.Gate.Resume();
    }

    private void LetGo(Active a)
    {
        active = null; reply = false;
        Lines.Ended(a.Run.Id);
        lock (acting) { a.Over = true; a.Run.Acting = false; keys.Acting = false; eyes.Stay(0); }
    }

    private void Record(Run run, Ending ending, string why)
    {
        if (!run.Record()) return;
        Recent.Since(run.Era, () =>
        {
            var e = Recent.Add(Language.AddressRules.Masked(run.Request), Language.AddressRules.Masked(run.Outcome(why)), run.Screen.App, run.Screen.Title, run.Card.Length > 0 ? run.Card : run.Said, run.Claude ? run.Left : Recent.Way);
            if (run.Claude) Recent.Keep(run.Kept(e.Id, e.At, ending, why), run.From?.Id);
        });
        Fade();
    }

    /// <summary>What is older than an hour goes, also when nobody says anything any more.</summary>
    private void Fade()
    {
        fade?.Dispose();
        if (Recent.All.Count == 0 && active is null) newest = null;
        fade = Recent.Fade() is { } next && !closed ? time.CreateTimer(_ => box.Post(Fade), null, next + TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan) : null;
    }

    // ---- what the runner asks for ----------------------------------------------------------------------------------

    void IRunHost.Changed(Run run) => box.Post(() =>
    {
        if (active is { Question: null } a && a.Run == run && listen is null) Render(Current(a));
    });

    void IRunHost.Acting(Run run, bool sending, bool owns)
    {
        lock (acting)
        {
            if (Volatile.Read(ref active) is not { Over: false } a || a.Run != run) return;
            run.Acting = owns;
            keys.Acting = sending || owns;
        }
    }

    void IRunHost.Stay(Run run, long window)
    {
        // A request that has been stopped may still be letting go. It has no say in where the next one works.
        lock (acting) if (Volatile.Read(ref active) is { Over: false } a && a.Run == run) eyes.Stay(window);
    }

    void IRunHost.Speak(Run run, string text) => Speak(run, text);

    Guide? IRunHost.Guide(Run run, Mark mark, Action<bool> sight)
    {
        lock (acting)
        {
            if (Ring is not { } ring || Volatile.Read(ref active) is not { Over: false } a || a.Run != run) return null;
            return a.Guide = new Guide(keys, ring, mark, time, () => Volatile.Read(ref listen) is not null || Volatile.Read(ref typing), sight);
        }
    }

    private void Speak(Run run, string text)
    {
        // Not while the owner talks: the microphone would hear it.
        if (run.Aloud && text.Length > 0) box.Post(() => { if (listen is null && !closed && (active is null || active.Run == run)) { heard = false; saying = true; mouth.Run(() => voice.Say(text)); } });
    }

    async Task<string?> IRunHost.AskAsync(Run run, string what, string? detail, bool yesNo, CancellationToken ct)
    {
        var q = new Question(what, detail ?? "", yesNo);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = stop.Token;
        box.Post(() =>
        {
            if (active is not { } a || a.Run != run) { q.Answer.TrySetResult(null); return; }
            a.Question = q;
            reply = !yesNo && run is { HandsFree: true, Aloud: true };
            if (listen is null) Render(Current(a));
            _ = Task.Run(() => OnStage(run, q, token));
        });
        Speak(run, what);
        try { return await q.Answer.Task.WaitAsync(run.Scheduled ? LongestAlone : LongestQuestion, time, ct).ConfigureAwait(false); }
        catch (TimeoutException) { run.Unanswered = run.Abandoned = true; return null; }
        finally
        {
            // Closes the question on screen when it was answered by voice.
            stop.Cancel();
            box.Post(() =>
            {
                if (active is { } a && a.Question == q) a.Question = null;
                // Answered on the stage while the microphone was open for it: nobody is going to say it as well.
                if (listen is { HandsFree: true, Finishing: false } l && l.Asked == q && (l.ByCue || l.Heard.Length == 0)) { DropListening(); Back(false); }
            });
        }
    }

    private async Task OnStage(Run run, Question q, CancellationToken ct)
    {
        try
        {
            // It came up by itself. The Enter of somebody who types is no yes to it, and no answer is no "no".
            if (q.YesNo && run.Scheduled && asker is IAsksAlone alone)
            {
                if (await alone.ConfirmAloneAsync(q.What, q.Detail.Length > 0 ? q.Detail : null, LongestAlone, ct).ConfigureAwait(false) is { } said) q.Answer.TrySetResult(said ? "yes" : "no");
                else { run.Unanswered = run.Abandoned = true; q.Answer.TrySetResult(null); }
                return;
            }
            q.Answer.TrySetResult(q.YesNo
                ? await asker.ConfirmAsync(q.What, q.Detail.Length > 0 ? q.Detail : null, ct).ConfigureAwait(false) ? "yes" : "no"
                : await asker.AskAsync(q.What, ct).ConfigureAwait(false) is { } words && words.Trim().Length > 0 ? words.Trim() : null);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error("ask", e); q.Answer.TrySetResult(null); }
    }

    // ---- showing ---------------------------------------------------------------------------------------------------

    private Show Current(Active a) => a.Question is { } q
        ? a.Run.Show() with { Mode = Mode.Asking, Line = q.What, Detail = q.Detail, YesNo = q.YesNo, Alone = q.YesNo && a.Run.Scheduled }
        : Staged(a.Run.Show() with { More = true });

    /// <summary>
    /// While a scene is set up, two sides report: the run says what Claude asks for, the scene how far it is. Together they are one
    /// picture, or the line and the ring would go back and forth.
    /// </summary>
    private Show Staged(Show show) => staging is not { } s || show.Doing is not Doing.Scene || show.Mode is not Mode.Acting ? show
        : show with { Line = show.Line.StartsWith("Setting up", StringComparison.Ordinal) ? s.Line : show.Line, Progress = s.Progress, Trail = s.Trail };

    /// <summary>Once words were heard they are what the owner sees, also in the moment before they are final.</summary>
    private void ShowListening(Listen l) => Render(new Show { Open = l.Open, Mode = l.Finishing ? Mode.Thinking : Mode.Listening, Heard = l.Heard, Line = l.Heard.Length > 0 ? "" : active?.Question?.What ?? l.About });

    private void Render(Show show)
    {
        hide?.Dispose(); hide = null; resting = null;
        visible = show.Mode != Mode.Hidden;
        onStage = show;
        stage.Render(show);
    }

    /// <summary>Shows the end of something and hides it after a time that is long enough to read it.</summary>
    /// <param name="waits">It asks for something, and the owner may have looked away long ago.</param>
    private void Rest(Show show, bool answer = false, bool waits = false)
    {
        if (closed) return;
        var reading = TimeSpan.FromMilliseconds(show.Line.Length * 75);
        var stay = show.Card.Length > 0 || waits ? TimeSpan.FromMinutes(3)
            : show.Mode == Mode.Error ? TimeSpan.FromSeconds(8) + reading
            : answer ? TimeSpan.FromSeconds(3) + reading
            : TimeSpan.FromMilliseconds(1200) + reading / 2;
        Rest(show, stay, answer);
    }

    private void Rest(Show show, TimeSpan stay, bool answer)
    {
        Render(show with { Stay = stay });
        until = time.GetTimestamp() + (long)(stay.TotalSeconds * time.TimestampFrequency);
        if (answer || show.Card.Length > 0) resting = show;
        ITimer? mine = null;
        mine = hide = time.CreateTimer(_ => box.Post(() => { if (hide is not null && hide == mine) Hide(); }), null, stay, Timeout.InfiniteTimeSpan);
    }

    private void Hide() { if (GoesOnReading() || GoesOnNumbers()) return; if (visible) Render(new Show { Mode = Mode.Hidden }); }

    /// <summary>Whatever silences Cue also means that the owner does something else now: the microphone does not open after that.</summary>
    private void Hush() { reading?.Hold(); follow = null; saying = false; ringLine = ""; mouth.Run(voice.Stop); }
}
