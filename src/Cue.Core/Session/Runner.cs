using System.Diagnostics;
using System.Text.RegularExpressions;
using Cue.Core.Language;

namespace Cue.Core.Session;

/// <summary>What a runner works with. The conductor makes one and keeps it.</summary>
internal sealed record Tools(IEyes Eyes, IHands Hands, IShell Shell, IBrain Brain, IPrompt Prompt, IStepReader Reader, ISafety Safety, ITierPolicy Policy,
    ISceneRunner? Scenes, IClock Clock, Func<Settings> Settings, Router Router, Timers Timers, FactBook Book, RecentTalk Recent, TimeProvider Time, NameBook? Names = null)
{
    /// <summary>What Cue wrote over last, for "put it back". Null: nobody keeps it.</summary>
    public OldText? Old { get; init; }
}

/// <summary>
/// Carries out one request: at once when the router knows it, otherwise turn by turn with Claude. Steps run while Claude is
/// still writing. Everything has a limit, and whatever goes wrong becomes a fact for Claude or one plain sentence for the owner.
/// </summary>
internal sealed partial class Runner(Tools tools, IRunHost host)
{
    /// <summary>What a step says that was given up on, and not one that found nothing to click.</summary>
    [GeneratedRegex("did not react|went wrong|did not finish|did not work")] private static partial Regex Unanswered();
    [GeneratedRegex(@"\(https?://[^\s)]+\)|https?://[^\s)\]>""']+", RegexOptions.IgnoreCase)] private static partial Regex CardLink();

    internal const string TooLong = "That took more than six minutes, so I stopped.";
    internal const string SlowLine = "Claude is slow to answer. Still waiting";
    internal const string TryingLine = "Claude is not answering. Trying again";
    private const string TooSlow = "Claude is taking too long to answer. Try again in a moment.";
    internal const string TookWrong = "Something went wrong on my side. Try that again.";

    public async Task<RunEnd> RunAsync(Run run, Glance glance, CancellationToken ct)
    {
        var job = new Job(tools, host, run, glance, ct);
        return await job.GoAsync().ConfigureAwait(false);
    }

    /// <summary>The router knows these words by themselves.</summary>
    public bool Plain(string words, ScreenState screen) => tools.Router.Match(words, screen) is not null;

    /// <summary>"Cancel that", right after a timer was set or a note taken: the words that say so. Null: it means what it always does.</summary>
    public string? Undo(string words) => tools.Router.UndoTimer(words) ?? tools.Router.UndoNote(words);

    /// <summary>
    /// "Turn it down" or "what time is it" while a longer request runs: plain commands that touch no window can be done beside it.
    /// Null: it is not one of those.
    /// </summary>
    /// <param name="began">When the running request began. Null: none runs just now.</param>
    public Func<IRunHost, CancellationToken, Task<RunEnd?>>? Beside(string words, DateTime? began = null)
    {
        if (tools.Router.Match(words, null) is not { Act: not (InstantAct.ReadAloud or InstantAct.Weather) } instant || instant.Act is InstantAct.Routine or InstantAct.Schedule || instant.Steps.Any(s => s is not (Step.Volume or Step.Media or Step.Brightness or Step.Timer or Step.Remind or Step.Say or Step.System { What: Pc.SystemWord.CallOffShutdown }))) return null;
        if (began is { } since && tools.Router.Loose(instant, words, since)) return null;
        return async (quiet, ct) =>
        {
            var before = tools.Timers.Touched;
            using var glance = new Glance(tools.Eyes, tools.Time);
            // With rules of its own: they start over at other words, and would forget what the long request must not give away.
            var end = await new Job(tools with { Safety = new Language.Safety { Hours24 = () => tools.Clock.Hours24 } }, quiet, new Run(0, words, true), glance, ct).BesideAsync(instant).ConfigureAwait(false);
            if (began is not null && tools.Timers.Touched is { } now && now != before) tools.Router.Aside = now.At;
            return end;
        };
    }

    private enum Flow { Next, Again, End }

    private sealed partial class Job(Tools t, IRunHost host, Run run, Glance glance, CancellationToken owner)
    {
        private readonly Budget budget = new(Limits.Time, Limits.AllTime, t.Time, owner);
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private CancellationToken Token => budget.Token;

        // The conversation.
        private IBrainTalk? talk, sawPicture;
        private Feed? feed;
        private Tier tier;
        private bool capped;
        private int told;
        private readonly List<(string What, string Data, bool Trusted)> results = [], given = [];
        /// <summary>The screen of the last turn of this conversation.</summary>
        private ScreenState? shown;
        /// <summary>What was done on which screen, and how often, since the last item was finished.</summary>
        private readonly Dictionary<string, int> seen = [];
        /// <summary>The text of the next screen is there because of a circle. It must not make the circle look like something new.</summary>
        private bool textForCircle;
        private int turns, steps, pictures, refusals, allRefusals, troubles, halfway;
        private double firstStep = -1;

        // The screen. Claude's numbers belong to 'planned'; 'now' is the newest read.
        private ScreenState planned = ScreenState.None, now = ScreenState.None;
        // changed: a step may have altered the window since 'now'. fresh: 'now' is a read made after the last step.
        private bool changed, fresh = true;
        private (Step Step, ScreenState Before)? arrival;
        private Picture? picture;
        private bool pictureOld, pointed;
        /// <summary>The control the last type step went into, as long as nothing else was clicked or pressed.</summary>
        private Control? lastField;

        // What the next turn should bring, and how this one went.
        private bool wantText, wantLook, wantWhole, wantPicture;
        private bool unseenWords, shownWords;       // a click on words in a picture that Claude has not seen the outcome of; and told of it once
        private int wantWait;
        private bool missed, stale, moved, waited, finished, looked;
        /// <summary>The window was scrolled in this turn, and Claude has not seen it since.</summary>
        private bool scrolled;
        /// <summary>Names that were not in a list, with the list, once Claude has been told what is in it.</summary>
        private readonly HashSet<string> offered = [];
        /// <summary>This turn clicked, typed or opened something.</summary>
        private bool opened;
        private int strikes;
        private string lastMiss = "";
        /// <summary>What a switch, the battery or the sound output came to, as a sentence for the owner.</summary>
        private string outcome = "";
        private readonly List<string> turnSteps = [];
        private Step? lastStep, lastDone;
        /// <summary>This request has clicked, typed or opened something.</summary>
        private bool acted;
        /// <summary>The windows Claude was shown.</summary>
        private readonly HashSet<long> visited = [];
        /// <summary>For <see cref="Aim.Looks"/>.</summary>
        private readonly Dictionary<(long, string), double> places = [];

        private bool staging, spoke, instantly;
        /// <summary>The last yes of the owner that has not been used up: what it was for, and the screen it was given on.</summary>
        private (string What, ScreenState On)? approved;
        private RunEnd? end;

        public async Task<RunEnd> GoAsync()
        {
            var lane = "instant";
            t.Safety.Begin();
            try
            {
                if (run.Press is { } press) return end = await PressAsync(press).ConfigureAwait(false);
                if (run.Maybe is not null && await GoOnAsync().ConfigureAwait(false) is { } no) return end = no;
                Carry();
                var (instant, latest) = run.Ahead ? await PlainAheadAsync().ConfigureAwait(false) : await PlainAsync(false).ConfigureAwait(false);
                if (Alone && (instant is null || !Still(instant))) return end = NothingToDo();
                if (instant is null && run.From is null && await MisheardAsync(latest).ConfigureAwait(false) is { } put)
                {
                    if (put.End is { } left) return end = left;
                    (instant, latest) = (put.Instant, put.Screen);
                }
                if (instant is not null && await InstantAsync(instant, latest).ConfigureAwait(false) is { } quick) return end = quick;
                if (Alone) return end = lastMiss.Length > 0 ? RunEnd.Fail(lastMiss) : NothingToDo();
                lane = "claude"; instantly = false; run.Claude = true;
                // "And open my calendar", while the owner is in another window by now: the job goes on where it was.
                Stay(run.GoesOnIn);
                now = instant is null && !asked && !run.Stays ? await ScreenAsync().ConfigureAwait(false) : await ReadAsync(() => t.Eyes.LookAsync(false, Token), TimeSpan.FromSeconds(4)).ConfigureAwait(false);
                planned = run.Screen = now;
                Stay(now.Handle);
                changed = false;
                counted = run.Rounds.Count;
                Point();
                Recall();
                return end = await PlanAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!owner.IsCancellationRequested && budget.Over) { return end = OutOfTime(); }
            catch (OperationCanceledException) when (!owner.IsCancellationRequested) { return end = RunEnd.Fail(TookWrong); }
            finally
            {
                if (staging) Quietly(() => t.Scenes?.Abandon());
                Retire();
                // Nobody asked for it after all. The real request may come at once, and has to find the process back in its place, or it loads another one.
                if (run.Ahead) await Task.WhenAny(gaveBack, Task.Delay(TimeSpan.FromMilliseconds(200), t.Time)).ConfigureAwait(false);
                budget.Dispose();
                if (!run.Ahead) Log.Info("run", $"{end?.Kind.ToString() ?? "Stopped"} in {clock.ElapsedMilliseconds} ms; {lane}; {(lane == "claude" ? tier + "; " : "")}{turns} turns; {rounds} rounds; {steps} steps; first after {(int)firstStep} ms; {pictures} pictures{(run.By > 0 ? $"; ahead by {run.By:0} ms" : "")}");
            }
        }

        /// <summary>What the router makes of the words, on the newest read of the screen, or on the first one when there is none yet.</summary>
        private async Task<(Instant? Instant, ScreenState? Latest)> PlainAsync(bool ahead)
        {
            var latest = glance.Latest;
            // What Claude had begun is no plain command, also when its first words sound like one.
            var instant = run.From is null ? t.Router.Match(run.Request, latest, ahead) : null;
            if (instant is null && latest is null && run.From is null) { latest = await ScreenAsync().ConfigureAwait(false); instant = t.Router.Match(run.Request, latest, ahead); }
            return (instant, latest);
        }

        /// <summary>
        /// From here on the request works in this window, and the owner can go to any other one. Not while they are shown the way: then Cue goes
        /// where they go.
        /// </summary>
        private void Stay(long window)
        {
            if (run.Stays || Theirs || run.Walk || window == 0) return;
            if (run.Later(() => Stay(window))) return;
            run.Stays = true;
            host.Stay(run, window);
        }

        // ---- without Claude ----------------------------------------------------------------------------------------

        public async Task<RunEnd?> BesideAsync(Instant instant)
        {
            try { return await InstantAsync(instant, ScreenState.None).ConfigureAwait(false) ?? RunEnd.Fail(lastMiss); }
            catch (OperationCanceledException) { return null; }
            finally { budget.Dispose(); }
        }

        /// <summary>Null: it did not work, and Claude should take it from here.</summary>
        private async Task<RunEnd?> InstantAsync(Instant instant, ScreenState? latest)
        {
            switch (instant.Act)
            {
                case InstantAct.ForgetJobs: t.Recent.Clear(); return Say("Okay, I forgot what we did. What you told me to remember stays.");
                case InstantAct.UndoForget: return Say(t.Book.Restore() switch { 0 => "There is nothing to bring back.", 1 => "Okay, I know that again.", var n => $"Okay, I know all {n} things again." });
                case InstantAct.ForgetName when instant.Pair is { } pair: t.Names?.Remove(pair); return Say($"Okay. When I hear “{pair.Heard}”, I no longer take it for {pair.Meant}.");
                case InstantAct.Note or InstantAct.ReadNotes or InstantAct.UndoNote: return await NotesAsync(instant.Act).ConfigureAwait(false);
                case InstantAct.Routine: return await RoutineAsync(instant.Routine!).ConfigureAwait(false);
                case InstantAct.Schedule: return await ScheduleAsync(instant.Schedule!).ConfigureAwait(false);
                case InstantAct.CancelTimers: return Say(t.Timers.Desk.Cancel(instant.Timers ?? new TimerPick("timer", "", false)));
                case InstantAct.Timers: return instant.Ask is { } ask && t.Timers.Desk.Do(ask) is { } told ? Say(told) : null;
                case InstantAct.TimersLeft when instant.Timers is { } which: return Say(t.Timers.Desk.LeftOf(which));
                // "How much time is left?" with no timer running may be about the film, the battery or the meeting.
                case InstantAct.TimersLeft when t.Timers.All.Count == 0 && !AboutTimers().IsMatch(run.Request): return null;
                case InstantAct.Weather: return await WeatherAsync(instant.Weather).ConfigureAwait(false);
                case InstantAct.ReadAloud: return await ReadAloudAsync(instant.Read!).ConfigureAwait(false);
                case InstantAct.Numbers: return await NumbersAsync().ConfigureAwait(false);
                case InstantAct.TimersLeft: return Say(t.Timers.All.Count == 0 ? "No timer is running." : t.Timers.Desk.Left(t.Timers.All));
            }
            // Only steps in the front window need to know the screen. The rest does not wait for it.
            var touches = instant.Steps.Any(s => s is Step.PutBack or Step.Click or Step.Check or Step.Key or Step.Scroll or Step.Focus or Step.Close or Step.Snap or Step.Minimize || s is Step.System { What: var ends } && Pc.SystemWord.Parse(ends) is { Ends: true });
            planned = now = run.Screen = touches && !asked ? await glance.TakeAsync(Token).ConfigureAwait(false) : latest ?? ScreenState.None;
            if (instant.Steps is [Step.Click or Step.Check] && !ReferenceEquals(latest, now))
            {
                // A control is found by its name, and on this newer screen the name may be gone or stand twice. So the words are read again.
                if (t.Router.Match(run.Request, now) is not { Steps: [Step.Click or Step.Check] } again) return null;
                (instant, latest) = (again, now);
            }
            instantly = true;
            if (touches) Stay(now.Handle);
            foreach (var step in instant.Steps)
            {
                // The numbers come from the read the router saw. If a newer one came in between, find the same window there.
                var flow = await StepAsync(latest is null ? step : Renumbered(step, latest, now)).ConfigureAwait(false);
                if (flow == Flow.End) return end;
                if (step is Step.System system && Pc.SystemWord.Parse(system.What) is { } word)
                {
                    if (!missed && word.Tells) return Say(Spoken.Upper(outcome) + ".");
                    if (missed && word.Settles) return RunEnd.Fail(lastMiss);
                }
                if (flow == Flow.Again) return null;
            }
            return Finished();
        }

        private static Step Renumbered(Step step, ScreenState then, ScreenState now)
        {
            if (ReferenceEquals(then, now)) return step;
            int N(int n) => then.Windows.FirstOrDefault(w => w.N == n) is { } was && now.Windows.FirstOrDefault(w => w.Handle == was.Handle) is { } still ? still.N : -1;
            return step switch
            {
                Step.Focus f => f with { Window = N(f.Window) }, Step.Close c => c with { Window = N(c.Window) },
                Step.Snap s => s with { Window = N(s.Window) }, Step.Minimize { Window: { } n } m => m with { Window = N(n) }, _ => step,
            };
        }

        private RunEnd Say(string text) { run.Said = run.Line = text; run.Mode = Mode.Answer; host.Changed(run); host.Speak(run, text); return new(EndKind.Done, text); }

        // ---- with Claude -------------------------------------------------------------------------------------------

        private async Task<RunEnd> PlanAsync()
        {
            tier = home = Began(t.Policy.Start(run.Request, planned, run.Way != Way.None));
            // Too dear to be thrown away.
            if (tier == Tier.Deep) await SureAsync().ConfigureAwait(false);
            while (true)
            {
                if (Spent() is { } spent) return spent;
                await RenewAsync().ConfigureAwait(false);
                turns++;
                missed = stale = moved = waited = finished = looked = spoke = opened = roundNow = scrolled = showed = unseenWords = false; turnSteps.Clear();
                wantText = wantLook = wantWhole = wantPicture = false; wantWait = 0;
                Flow flow;
                try
                {
                    var last = feed = Send();
                    flow = await TurnAsync(last).ConfigureAwait(false);
                    // Read from the turn itself: handing over to a stronger model has let go of 'feed'.
                    if (last.Broken is { } line) run.Hint($"this line is not a step, so it was skipped: {Words.Cut(line, 120)}");
                }
                catch (Exception e) when (e is not OperationCanceledException || !Halted)
                {
                    // What was done so far is known, so a new conversation can go on from here.
                    feed?.Cancel(); Retire();
                    // Whether it is asked again, or told, depends on whether it was a request.
                    await SureAsync().ConfigureAwait(false);
                    if ((run.Rounds.Count >= Limits.Job ? await PatientAsync(e).ConfigureAwait(false) : Recover(e)) is { } failed) return failed;
                    await LookAgainAsync().ConfigureAwait(false);
                    continue;
                }
                if (flow == Flow.End)
                {
                    if (end is null && turns - progressTurn < Limits.Turns && (await QuestionLeftAsync(feed).ConfigureAwait(false) || await LastOneAsync(feed).ConfigureAwait(false) || await UnsentAsync(feed).ConfigureAwait(false) || await HalfwayAsync(feed).ConfigureAwait(false))) continue;
                    return end ?? await CloseSceneAsync().ConfigureAwait(false) ?? Finished();
                }
                await SavedAsync().ConfigureAwait(false);
                if (Stuck() is { } stuck) return stuck;
                // Claude's answer has to be read to its end before the next turn; the screen settles meanwhile.
                var finishing = talk is null ? null : feed.FinishAsync(TimeSpan.FromSeconds(4));
                await LookAgainAsync().ConfigureAwait(false);
                if (finishing is not null && !await finishing.WaitAsync(Token).ConfigureAwait(false)) Retire();
            }
        }

        private IBrainTalk Begin()
        {
            var made = t.Brain.Begin(tier);
            if (run.Ahead && made is IEarlyTalk early)
            {
                early.Ahead = true;
                if (!run.Later(() => early.Ahead = false)) early.Ahead = false;
            }
            if (made is IBrainActivity busy) busy.Activity += what =>
            {
                // Only while nothing else is shown: a search can take five seconds, and silence looks like a fault.
                var words = what switch { BrainActivity.Searching => "Searching the web", BrainActivity.ReadingPage => "Reading a page", BrainActivity.Retrying => "Claude is busy. Trying again", _ => "" };
                if (words.Length == 0 || !ReferenceEquals(talk, made) || run.Mode != Mode.Thinking) return;
                run.Line = words;
                run.Doing = what switch { BrainActivity.Searching => Core.Doing.Searching, BrainActivity.ReadingPage => Core.Doing.Reading, _ => Core.Doing.Slow };
                host.Changed(run);
            };
            return made;
        }

        private Feed Send()
        {
            var first = talk is null;
            if (talk is null) { feed = null; talk = Begin(); told = size = characters = talkTurns = 0; toldLong = false; }
            // A picture costs as much as a long page of text, so each conversation gets it once.
            var show = picture is not null && !pictureOld && !ReferenceEquals(sawPicture, talk) ? picture : null;
            if (show is not null) sawPicture = talk;
            // A new conversation has not seen what the last one was given, such as the files that were found.
            if (first) { results.InsertRange(0, given.Where(g => !g.Trusted && !run.Keeps(g.Data)).TakeLast(3)); results.RemoveAll(r => r.Trusted); given.Clear(); shown = null; }
            // The list of controls and the text of a page are long. The same read is sent once; the hands still get the read itself.
            var screen = planned.Text is not null && ReferenceEquals(planned, shown) ? planned with { Text = null } : planned;
            var same = shown is not null && Aim.Same(shown, planned);
            shown = planned;
            if (t.Safety.Showing(planned) is { } secret)
            {
                screen = screen with { Controls = [], Drawn = [], Text = null, Selection = null };
                if (!run.Facts.Contains(secret)) run.Know(secret);
            }
            else { run.At(planned); run.Sheets.Saw(planned); if (run.Read(planned)) GotOn(); }
            visited.Add(planned.Handle);
            LeftOn();
            WhichForm(first);
            var facts = run.Facts;
            List<string> done = [.. facts.Skip(told)];
            if (first)
            {
                // The prompt knows these words: without them a stronger model may hand over once more. Also when the policy began with it.
                done.RemoveAll(f => f == TookOver);
                if (tier != Tier.Quick) done.Add(TookOver);
            }
            // Whoever wrote a long note still has it.
            else done = [.. done.Select(f => f.Length > 300 && f.StartsWith(Run.NoteMark, StringComparison.Ordinal) ? "your note is kept" : f)];
            var input = new TurnInput
            {
                Request = run.Request, Way = run.Way, First = first, Screen = screen, SameScreen = same, Copy = run.Sheets.Note(planned), Done = done, Pages = first ? PagesRead() : [], Results = [.. results], Entered = first ? run.Rounds.Ledger : [], Answers = first ? run.Answers : [],
                Recent = first ? t.Recent.Now() : [], Works = first ? [.. (run.Works ?? []).Where(w => !bare.Contains(w.Id))] : [], Repeats = first ? repeated : [], Facts = first ? Known() : [], SceneNames = first ? t.Scenes?.Names ?? [] : [], CurrentScene = t.Scenes?.Current,
                Pointer = PointerFor(first, show), Picture = show, Now = t.Clock.Now, FromUtc = TimeZoneInfo.Local.GetUtcOffset(t.Clock.Now),
            };
            told = facts.Count;
            foreach (var fact in input.Facts) t.Safety.Gave(fact, facts: true);
            given.AddRange(results);
            results.Clear();
            var text = t.Prompt.Turn(input);
            characters += text.Length;
            talkTurns++;
            run.Tier = tier; run.Mode = Mode.Thinking; run.Doing = Core.Doing.Nothing;
            if (turns == 1) run.Line = "";
            host.Changed(run);
            var conversation = talk;
            return new Feed(t.Reader, ct => conversation.SendAsync(new BrainTurn(text, show), ct), t.Time, Token);
        }

        /// <summary>The owner's facts and what is set to ring: "make it fifteen" does not say that it means the timer.</summary>
        private List<string> Known() =>
            [.. t.Book.Texts, .. t.Timers.Desk.Known()];

        private TimeSpan Patience => tier switch { Tier.Quick => TimeSpan.FromSeconds(30), Tier.Smart => TimeSpan.FromSeconds(60), _ => TimeSpan.FromSeconds(120) };

        private async Task<Flow> TurnAsync(Feed feed)
        {
            var any = false;
            // Silence looks like a fault. Normally the first step is there after half a second.
            using var slow = t.Time.CreateTimer(_ =>
            {
                if (any || !ReferenceEquals(this.feed, feed) || run.Mode != Mode.Thinking || run.Line.Length > 0) return;
                run.Line = SlowLine;
                run.Doing = Core.Doing.Slow;
                host.Changed(run);
            }, null, tier == Tier.Quick ? TimeSpan.FromSeconds(4) : TimeSpan.FromSeconds(9), Timeout.InfiniteTimeSpan);
            while (await feed.NextAsync(Patience, Token).ConfigureAwait(false) is { } step)
            {
                // "Fill in the title and the date, then save." or "It is renamed now.": prose in the middle of doing something is
                // a remark and not an answer, unless it says that something cannot be done.
                if (turnSteps.Count == 0 && step is Step.Say { Text: var said } && acted && !run.Walk && feed.Prose(said) && !Refusal().IsMatch(said)) continue;
                any = true;
                if (run.Line is SlowLine or TryingLine) (run.Line, run.Doing) = ("", Core.Doing.Nothing);
                if (firstStep < 0) firstStep = clock.Elapsed.TotalMilliseconds;
                turnSteps.Add(step.ToString());
                // "look" and then done: the look was what it wanted.
                if (step is Step.Done && looked && turnSteps.Count == 2) break;
                lastStep = step;
                sought |= step is Step.Look or Step.Read or Step.See or Step.Find or Step.Search or Step.Clipboard or Step.Weather or Step.Calc or Step.Ask;
                var flow = await StepAsync(step).ConfigureAwait(false);
                if (flow != Flow.Next) return flow;
            }
            // Without a step nothing has waited yet.
            await SureAsync().ConfigureAwait(false);
            if (any && looked && lastStep is Step.Look)
            {
                wantLook = wantText = true;
                if (planned.Text is not null) run.Hint("nothing has changed, and you have seen all there is: go on without looking");
                return Flow.Again;
            }
            // What the owner has done since brings the next thing to show.
            if (any && showed) return Flow.Again;
            if (any) return Flow.End;
            // Words but no step, or nothing at all. The conversation knows the rules; it only needs to be told.
            return Miss(feed.Dropped > 0
                ? "your last answer had no line that is a step, so nothing happened. Write only steps; an answer for the owner is say \"...\""
                : "your last answer was empty", "I did not get an answer I could use. Try saying it another way.");
        }

        /// <summary>Decides what a broken turn means: the sentence for the owner, or null to go on in a new conversation.</summary>
        private RunEnd? Recover(Exception e)
        {
            switch (e)
            {
                // One model can be used up while a cheaper one still works.
                case BrainException { State: BrainState.LimitReached } when tier != Tier.Quick: tier = Tier.Quick; capped = limited = true; return null;
                case BrainException { State: not (BrainState.Broken or BrainState.Starting) } b: return RunEnd.Fail(b.Message);
                // Overloaded, or a model that the plan does not have: the quick one does what it can.
                case BrainException when turnSteps.Count == 0 && tier != Tier.Quick: tier = Tier.Quick; capped = true; return null;
                // Not a line came, and the brain has tried a second process by itself: trying twice more would keep the owner waiting for half a minute.
                case BrainException b when turnSteps.Count == 0: return RunEnd.Fail(b.Message);
            }
            if (e is not (BrainException or TimeoutException)) Log.Error("run", e);
            run.Hint("your last answer broke off");
            if (++troubles <= 1) return null;
            return RunEnd.Fail(e switch { BrainException b => b.Message, TimeoutException => TooSlow, _ => TookWrong });
        }

        /// <summary>After misses or a circle: a stronger model, and in the end a plain stop.</summary>
        private RunEnd? Stuck()
        {
            var circle = 0;
            var job = run.Rounds.Count >= Limits.Job;
            // In a job, a turn that finished an item is none, also when the next item has the same data.
            if (turnSteps.Count > 0 && !(job && roundNow))
            {
                var key = string.Join('\n', turnSteps) + "@" + Aim.Looks(textForCircle ? planned with { Text = null } : planned, places);
                circle = seen[key] = seen.GetValueOrDefault(key) + 1;
            }
            textForCircle = false;
            // Waiting for a download looks the same every time, and is right.
            if (waited && !missed) { if (circle > 8) return RunEnd.Fail(Stopped("I waited, but nothing changed, so I stopped.")); return null; }
            if (circle >= 4) return Stopped();
            if (circle >= 2 && !job)
            {
                run.Hint("the same steps on the same screen changed nothing: find another way");
                return Stronger("Trying another way") || circle < 3 ? null : Stopped();
            }
            // An empty form looks the same for every item, so once is no proof. Its text may say what is wrong, or that all is well.
            if (circle == 2 && !missed)
            {
                run.Hint("you did the same steps on this same screen before: if this is a new item go on, else find another way");
                textForCircle = !wantText;
                wantText = true;
                return null;
            }
            if (circle == 3)
            {
                run.Hint("the same steps on the same screen changed nothing: find another way");
                // Without a stronger model there is one more try, unless the steps fail: a job that is well gets on with it.
                return Stronger("Trying another way") || !missed ? null : Stopped();
            }
            // A screen that changed on the way is no failure, as long as something got done.
            if (stale && !moved) missed = true;
            if (!missed) { if (moved) strikes = 0; return null; }
            // One field that would not take its text in an item that went in after all: that is no reason to change the model.
            if (roundNow) return null;
            strikes++;
            if (strikes == 1) { if (!capped && t.Policy.Escalate(tier) is { } next) Quietly(() => t.Brain.Warm(next)); return null; }
            if (Stronger("Trying another way")) { strikes = 0; return null; }
            return strikes >= 3 ? Stopped() : null;
        }

        /// <param name="needed">Claude asked for it: this is where the job belongs, and not only until it is out of a circle.</param>
        private bool Stronger(string line, bool needed = false)
        {
            if (capped || t.Policy.Escalate(tier) is not { } next || next == tier) return false;
            tier = next;
            if (needed) (home, climbedAt) = (next, -1); else climbedAt = run.Rounds.Count;
            // A new conversation gets everything that is known so far.
            Retire();
            run.Tier = tier; run.Line = line; run.Mode = Mode.Thinking; run.Doing = Core.Doing.Nothing;
            host.Changed(run);
            return true;
        }

        /// <summary>Ends the conversation in the background: its last lines are read first, so that its use is counted.</summary>
        private void Retire()
        {
            if (talk is not { } old) return;
            var last = feed;
            talk = null; feed = null;
            var patience = TimeSpan.FromSeconds(owner.IsCancellationRequested ? 0.1 : 5);
            gaveBack = Task.Run(async () =>
            {
                try
                {
                    if (last is not null) await last.FinishAsync(patience).ConfigureAwait(false);
                    await old.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception e) { Log.Error("run", e); }
            });
        }

        // ---- the screen --------------------------------------------------------------------------------------------

        /// <summary>Reads what the next turn needs. Claude's numbers belong to this read from now on.</summary>
        private async Task LookAgainAsync()
        {
            if (wantWait > 0) { await Task.Delay(TimeSpan.FromSeconds(wantWait), t.Time, Token).ConfigureAwait(false); changed = true; }
            if (changed) await SettleAsync(wantText).ConfigureAwait(false);
            // The screen was settled a moment ago, to see what became of an item, with or without the text that is wanted.
            else if (!(settled && (!wantText || now.Text is not null)) && (wantLook || wantText || wantPicture || !fresh)) { now = await ReadAsync(() => t.Eyes.LookAsync(wantText, Token), TimeSpan.FromSeconds(5)).ConfigureAwait(false); Forward(run.Rounds.Look(now)); }
            settled = false;
            planned = run.Screen = now;
            arrival = null; fresh = true;
            if (!wantPicture) return;
            if (!t.Settings().Pictures) { run.Know("the owner has turned pictures off: use look or read"); return; }
            if (!wantWhole && t.Safety.Showing(now) is not null) { run.Know("no pictures of this app: it keeps passwords"); return; }
            var most = Math.Min(Limits.AllPictures, Limits.Pictures + rounds);
            if (pictures >= most) { run.Know($"no more pictures: {most} is the most for one request"); return; }
            pictures++;
            var whole = wantWhole;
            Picture? taken = null;
            try { taken = await Task.Run(() => t.Eyes.SeeAsync(whole, Token), Token).WaitAsync(TimeSpan.FromSeconds(6), t.Time, Token).ConfigureAwait(false); }
            catch (Exception e) when (e is not OperationCanceledException || !Halted) { Log.Error("see", e); }
            if (taken is null) run.Know("a picture could not be taken: use look or read");
            else { picture = taken; pictureOld = pointed = false; sawPicture = null; }
        }

        private async Task SettleAsync(bool text)
        {
            var opening = arrival is { Step: Step.Open or Step.Web or Step.Go or Step.Scene or Step.Curtain };
            var most = opening ? TimeSpan.FromSeconds(4) : TimeSpan.FromMilliseconds(1500);
            now = await ReadAsync(() => t.Eyes.SettleAsync(text, most, Token), most + TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            changed = false; fresh = true;
            Forward(run.Rounds.Look(now));
        }

        /// <summary>A read that hangs gives a screen without controls, so that no old number can be used.</summary>
        private async Task<ScreenState> ReadAsync(Func<Task<ScreenState>> read, TimeSpan limit)
        {
            try { return await Task.Run(read, Token).WaitAsync(limit, t.Time, Token).ConfigureAwait(false); }
            catch (Exception e) when (e is not OperationCanceledException || !Halted)
            {
                Log.Error("read", e);
                return now with { Controls = [], Drawn = [], Text = null, Partial = true };
            }
        }

        // ---- one step ----------------------------------------------------------------------------------------------

        private const string NotFound = "I could not find the right thing on the screen, so I stopped.";

        private Flow Miss(string fact, string? forOwner = null)
        {
            run.Know("did not work: " + fact);
            lastMiss = forOwner ?? $"That did not work: {Words.Cut(fact, 160).TrimEnd('.')}.";
            missed = true;
            return Flow.Again;
        }

        /// <summary>The step was fine when Claude wrote it, but the screen is another one now.</summary>
        private Flow Stale(string fact)
        {
            run.Know("not done: " + fact);
            if (lastMiss.Length == 0) lastMiss = NotFound;
            stale = true;
            return Flow.Again;
        }

        private async Task<Flow> StepAsync(Step step)
        {
            // The owner is talking: what they say decides whether this still happens.
            await run.Gate.WhenOpen(Token).ConfigureAwait(false);
            Halt();
            if (++steps - progressStep > Limits.Steps) { end = RunEnd.Fail(Stopped("That took too many steps, so I stopped.")); return Flow.End; }
            if (step is not (Step.Say or Step.Show)) spoke = false;
            if (step is not (Step.Done or Step.Show)) showed = false;
            if (Theirs) step = Meant(step);
            switch (step)
            {
                case Step.PutBack p: return await PutBackAsync(p).ConfigureAwait(false);
                case Step.Show s: return await ShowAsync(s).ConfigureAwait(false);
                case var its when Theirs && Acts(its): return await InsteadAsync(its).ConfigureAwait(false);
                case Step.Done when run.Walk && WalkOver() is { } over: return over;
                // Words in a picture say nothing of what a click on them did: a row that is only chosen now, a button that is only there
                // now. The quick model clicks "Order 118" and writes done to "delete order 118" in one try of three (measured), so once
                // in a request it is shown what came of it first.
                case Step.Done when unseenWords && !shownWords:
                    (unseenWords, shownWords, wantLook) = (false, true, true);
                    run.Hint("you clicked words in a picture and had not seen what that did: this is the screen now. If the REQUEST is not done yet, go on with it");
                    return Flow.Again;
                case Step.Done: finished = true; return Flow.End;
                // Nothing has changed since the last list, so another look would show the same. What Claude does not know yet is the text;
                // and when it knows what to do anyway ("look" and then a command), the look is not worth a turn.
                case Step.Look when !changed && turnSteps.Count == 1: looked = true; return Flow.Next;
                case Step.Look: wantLook = true; return Flow.Again;
                case Step.Read: wantText = true; Doing(step); return Flow.Again;
                case Step.See s: wantPicture = true; wantWhole = s.Whole; Doing(step); return Flow.Again;
                case Step.Wait w: wantWait = Math.Clamp(w.Seconds, 1, 15); waited = true; Doing(step); return Flow.Again;
                case Step.Hard:
                    if (!Stronger("Thinking harder", needed: true)) run.Hint("there is no stronger model right now: do the best you can, or tell the owner what is missing");
                    return Flow.Again;
                case Step.Note n: run.Know(Run.NoteMark + Words.Cut(n.Text, Run.MostNote)); return Flow.Next;
                // Asked which button it is, and told in words: the ring says it better, and the owner need not look for it.
                case Step.Say s when Theirs && shows == 0 && s.Text.Length <= Caption && !ShowMe.Keys(run.Request) && ShowMe.Told(s.Text, [.. planned.Controls, .. planned.Drawn]) is { } told:
                    // In its own words: they may hold a warning. What is too long for the ring stays an answer.
                    return await ShowAsync(new(told.N, s.Text)).ConfigureAwait(false);
                // "Usually 180 degrees, but check the recipe": what the owner is sent to read, Cue can read.
                case Step.Say s when turns == 1 && planned.Text is null && planned.Controls.Count > 0 && Lazy().IsMatch(s.Text):
                    wantText = true;
                    run.Hint("you had not read what is on screen: its text is here now, answer from that");
                    return Flow.Again;
                case Step.Say s: Spoke(await CountedAsync(s.Text).ConfigureAwait(false)); return Flow.Next;
                case Step.Card c:
                    // The owner may click its links, so one that would carry something out goes in without its address.
                    run.Card = CardLink().Replace(c.Markdown, m => t.Safety.Check(new Step.Go(m.Value.Trim('(', ')')), now, null, run.OwnersWords, t.Settings()).Ruling == Ruling.Refuse ? "" : m.Value);
                    run.Mode = Mode.Answer; host.Changed(run); return Flow.Next;
                case Step.Ask a: return await QuestionAsync(a).ConfigureAwait(false);
                default: return await ActAsync(step).ConfigureAwait(false);
            }
        }

        /// <summary>The owner's own token is asked too: the linked one hears of a stop a moment later.</summary>
        private bool Halted => owner.IsCancellationRequested || Token.IsCancellationRequested;
        private void Halt() { owner.ThrowIfCancellationRequested(); Token.ThrowIfCancellationRequested(); }

        private void Doing(Step step, ScreenState? on = null)
        {
            run.Line = Words.Doing(step, on ?? planned);
            run.Doing = Words.Kind(step);
            run.Mode = step is Step.Read or Step.See or Step.Wait or Step.Find or Step.Search or Step.Calc or Step.Weather or Step.Clipboard ? Mode.Thinking : Mode.Acting;
            host.Changed(run);
        }

        private void Spoke(string text)
        {
            text = text.Trim();
            if (text.Length == 0) return;
            // Two lines in a row are one answer: the second must not wipe the first.
            run.Said = run.Line = spoke ? run.Said + " " + text : text;
            run.Mode = Mode.Answer;
            host.Changed(run);
            // The same words in the next answer are shown and not said again.
            if (run.Said != lastSaid) host.Speak(run, run.Said);
            lastSaid = run.Said;
            spoke = true; saidTurn = turns;
        }

        private async Task<Flow> QuestionAsync(Step.Ask ask)
        {
            var answer = await WithOwnerAsync(ask.Question, null, false).ConfigureAwait(false);
            if (answer is null) { end = Nobody() ?? new(EndKind.Declined, "Okay, never mind."); return Flow.End; }
            results.Add((ask.Question, answer, true));
            run.Answered(ask.Question, answer);
            // "Shall I click it for you?" "Yes, you do it."
            run.Way = ShowMe.Of(answer, run.Way, goesOn: true);
            wantLook = true;
            return Flow.Again;
        }

        private async Task<string?> WithOwnerAsync(string what, string? detail, bool yesNo)
        {
            // The owner may use the mouse and take their time: neither counts against the request.
            host.Acting(run, false, false);
            using (budget.Pause()) return await host.AskAsync(run, what, detail, yesNo, owner).ConfigureAwait(false);
        }

        private async Task<Flow> ActAsync(Step step)
        {
            run.Settled = false;
            step = Meant(step);
            if (step is Step.Scroll { Page: true } && scrolled)
            {
                // The rest of a list is needed as text when its beginning was read as text.
                wantText = planned.Text is { Length: > 0 };
                return Stale("only one scroll at a time, so that nothing is passed over. This is what the first one shows");
            }
            // Some slips take more than one step to do as they were meant.
            if (step is Step.Close && TabMeant(step) is { } tab)
            {
                if (await ActAsync(tab).ConfigureAwait(false) is not Flow.Next and var stopped) return stopped;
                step = new Step.Key(["ctrl", "w"]);
            }
            if (Rewritten(step) is { } area)
            {
                // The list shows the first 80 characters of a field, without its line breaks. The rest must not get lost.
                if (planned.Text is null) { wantText = true; return Stale("the field holds a text that begins the same way, and you have not read all of it. Here it is: write the whole text again, changed"); }
                if (lastDone is not Step.Key { Keys: ["ctrl", "a"] })
                {
                    if (await ActAsync(new Step.Click(area.N, area.Label)).ConfigureAwait(false) is not Flow.Next and var no) return no;
                    if (await ActAsync(new Step.Key(["ctrl", "a"])).ConfigureAwait(false) is not Flow.Next and var not) return not;
                }
                step = new Step.Write(step is Step.Type type ? type.Text : ((Step.Write)step).Text);
            }
            var aim = await AimAsync(step).ConfigureAwait(false);
            // A window takes up to four seconds to come up, and the owner began to talk meanwhile. What is on the screen afterwards is looked at anew.
            while (run.Gate.Closed)
            {
                await run.Gate.WhenOpen(Token).ConfigureAwait(false);
                Halt();
                changed = true;
                aim = await AimAsync(step).ConfigureAwait(false);
            }
            // The next item in the same answer, and the form has not let go of the last one.
            if (aim.Step is not null && sentTurn == turns && run.Rounds.Overwrites(aim.Step, aim.On))
            {
                if (!await ResetAsync().ConfigureAwait(false)) return NotTaken();
                aim = await AimAsync(step).ConfigureAwait(false);
            }
            if (aim.Step is null) return aim.Old ? Stale(aim.Why) : Miss(aim.Why, NotFound);
            var (aimed, on) = (aim.Step, aim.On);
            // A request that was stopped meanwhile must not touch what the rules know about the next one.
            Halt();
            // Whatever way led here: where the clicks are the owner's, nothing reaches the hands or the shell.
            if (Theirs && Acts(aimed)) return NotTheirs(InWords(aimed));
            if (IsThatForm(aimed, on)) return Flow.Again;
            if (t.Safety.NeedsText(aimed, on)) on = await WithTextAsync(on).ConfigureAwait(false);

            var verdict = NotByItself(aimed, on) ?? Judged(aimed, on);
            // The rules do not know the scenes. A name that is taken may be a slip of the tongue, and the old windows would be gone.
            if (verdict.Ruling == Ruling.Allow && aimed is Step.Scene { Act: SceneAct.Save } save && t.Scenes?.Replaces(save.Name) is { } taken)
                verdict = Verdict.Ask(Kinds.Delete, $"Replace the scene “{Words.Cut(taken, 60)}”?", "It gets the windows that are open now.");
            var settings = t.Settings();
            if (verdict.Ruling == Ruling.Ask && !settings.AsksFor(verdict.Kinds)) verdict = Verdict.Allow;
            var changes = Language.Safety.Changes(aimed, run.OwnersWords);
            var goAhead = verdict.Ruling == Ruling.Allow && changes && NeedsGoAhead(settings);
            if (goAhead) verdict = GoAhead(aimed, on);
            if (verdict.Ruling == Ruling.Refuse)
            {
                refusals++; allRefusals++;
                if (refusals >= Limits.Refusals || allRefusals >= Limits.AllRefusals) { end = RunEnd.Fail(Stopped(verdict.What.Length > 0 ? verdict.What : "I am not allowed to do that.")); return Flow.End; }
                run.Know("not allowed: " + verdict.What);
                lastMiss = verdict.What; missed = true;
                return Flow.Again;
            }
            var key = verdict.What + "\n" + verdict.Detail;
            // A yes that was followed by a miss still holds, but only for the same thing in the same place.
            if (verdict.Ruling == Ruling.Ask && !(approved is { } yes && yes.What == key && Aim.SamePage(yes.On, on)))
            {
                if (await WithOwnerAsync(verdict.What, verdict.Detail, true).ConfigureAwait(false) != "yes")
                {
                    if (Nobody() is { } later) { end = later; return Flow.End; }
                    run.Know("the owner said no to: " + Words.Cut(verdict.What, 150));
                    end = new(EndKind.Declined, "Okay, I left it.");
                    return Flow.End;
                }
                // Before the screen is read again: the yes was for the whole request, also when this step has to be aimed anew.
                if (goAhead) run.GoAhead = true;
                begun |= changes;
                aim = await AimAfterYesAsync(step, aimed, on).ConfigureAwait(false);
                if (aim.Step is null) return Stale(aim.Why);
                (aimed, on) = (aim.Step, aim.On);
                approved = (key, on);
            }

            Halt();
            Doing(aimed, on);
            // "Open Spotify" and on with one's work: there is nothing left to stop, so a click elsewhere is no taking over.
            var hands = Effects.Hands(aimed);
            // Nor when windows of a scene come up one by one: a click into the first of them must not throw the scene away.
            var owns = run.Acting || (hands && !instantly && aimed is not (Step.Curtain or Step.Scene));
            acted |= owns;
            host.Acting(run, true, owns);
            var target = aimed switch { Step.Click c => on.Find(c.N), Step.Type { N: { } n } => on.Find(n), Step.Pick p => on.Find(p.N), Step.Check k => on.Find(k.N), Step.Hover h => on.Find(h.N), _ => null };
            var before = now;
            run.Under = Words.Doing(aimed, on);
            run.Walk = false;
            var result = await DoAsync(aimed, on).ConfigureAwait(false);
            host.Acting(run, false, owns);
            if (aimed is Step.Click && result.Ok && target is { Role: Control.Words }) unseenWords = true;
            var effect = Effects.Of(aimed, target);
            // In a text it takes away a letter. Anywhere else it may delete a file or a message, and bring up a question.
            if (aimed is Step.Key { Keys: [.., "delete"] } && on.Controls.FirstOrDefault(c => c.Focused) is not { IsField: true }) effect = Effect.Large;
            if (result.Moved && effect != Effect.None) effect = Effect.Large;
            t.Old?.After(run.Id, aimed, target, effect, on, result);
            if (effect != Effect.None) fresh = false;
            // A click that the app never answered may have arrived all the same, and so it stays used up.
            if (result is { Ok: false, Moved: false } && !(aimed is Step.Click && Unanswered().IsMatch(result.Fact))) t.Safety.Missed(aimed, on);
            // From here on it is called what the entry is called.
            if (aimed is Step.Pick wanted && result is { Ok: true, Took: { Length: > 0 } took })
            {
                aimed = wanted with { Option = took };
                t.Safety.Took(wanted.N, took, on);
            }
            // A command that ran and then failed has used up its yes as well.
            if (aimed is Step.Run) approved = null;
            // The name was not in the list. What is there instead is news, as after a look, and no reason for a stronger model. The same name
            // once more is a miss like any other, and so is a third guess.
            if (aimed is Step.Pick pick && !result.Ok && result.Data is { } names && offered.Add($"{target?.Label}\n{Spoken.Compact(pick.Option)}") && offered.Count(o => o.StartsWith(target?.Label + "\n", StringComparison.Ordinal)) <= 2)
            {
                changed |= effect == Effect.Large;
                results.Add((Words.Doing(aimed, on), names, false));
                // They stand on this very page: typing one of them there gives nothing away.
                t.Safety.Showing(on with { Text = names });
                lastMiss = $"That did not work: {Words.Cut(result.Fact, 160).TrimEnd('.')}.";
                run.Know("not done: " + result.Fact);
                run.Under = "";
                return Flow.Again;
            }
            // The error a command gave, or the files whose names come close: what a miss says is what the next try goes by.
            if (!result.Ok && result.Data is { } why) { results.Add((Words.Doing(aimed, on), why, false)); t.Safety.Gave(why); run.Got(Words.Doing(aimed, on), why); }
            if (!result.Ok) { changed |= effect == Effect.Large; var miss = Miss(result.Fact); run.Under = ""; return miss; }

            if (hands) moved = opened = true;
            scrolled |= aimed is Step.Scroll;
            // One yes, one time.
            approved = null;
            run.Know(result.Fact.Length > 0 ? result.Fact : Words.Did(aimed, on));
            run.Worked(aimed, run.Facts[^1]);
            // "Opened the scene "Thesis", but Notion is not installed": the owner must hear the second half too.
            var but = aimed is Step.Scene or Step.Curtain ? result.Fact.IndexOf(", but ", StringComparison.Ordinal) : -1;
            if (aimed is Step.Timer or Step.Remind or Step.Cancel or Step.Remember or Step.Forget or Step.Scene { Act: SceneAct.Save or SceneAct.Wrap or SceneAct.Mood or SceneAct.Back } || but > 0) run.Did(Spoken.Upper(result.Fact));
            else if (aimed is Step.System { What: var said } && Pc.SystemWord.Parse(said) is not null) run.Did(Spoken.Upper(outcome = result.Data ?? result.Fact));
            else if (aimed is not (Step.Stage or Step.Put)) run.Did(Words.Did(aimed, on));
            if (result.Data is { } data) { results.Add((Words.Did(aimed, on), data, false)); t.Safety.Gave(data); run.Got(Words.Did(aimed, on), data); if (aimed is Step.Clipboard && Copying && Language.Tables.Is(data)) await CompareAsync(on, data).ConfigureAwait(false); }
            Note(aimed, effect, before);
            if (aimed is Step.Type or Step.Write) run.Sheets.Typed(on, aimed is Step.Type typing ? typing.Text : ((Step.Write)aimed).Text);
            Remember(aimed, target, hands);
            Advance(aimed, target, effect, on, aimed is Step.Pick or Step.Check && result.Fact.Contains(" is already ", StringComparison.Ordinal));
            // Only now: Esc in between would leave neither the step nor that it may be half done, and "keep going" would do it again.
            run.Under = "";
            // Claude wrote its line before it was known what opens.
            if (aimed is Step.Curtain { Text: { Length: > 0 } text }) Spoke(but > 0 ? text.TrimEnd('.', '!', ' ') + result.Fact[but..] + "." : text); else host.Changed(run);
            return aimed.NeedsTurn ? Flow.Again : Flow.Next;
        }

        /// <summary>Remembers what a step did to the screen and to the last picture.</summary>
        private void Note(Step step, Effect effect, ScreenState before)
        {
            if (effect == Effect.Large) { changed = true; arrival = (step, before); }
            // Clicking a place and typing there leaves the picture true. Anything else may have changed what it shows.
            if (step is Step.Point) pointed = true;
            else if (step is Step.Type or Step.Write && effect == Effect.Small) pointed = false;
            else if (effect == Effect.Large) pictureOld = true;
            if (step is Step.Run) wantLook = true;
        }

        // ---- which control, on which screen ------------------------------------------------------------------------

        /// <summary>What to do and the screen its numbers belong to. No step: Why says so, and Old means that the screen has changed.</summary>
        private readonly record struct Aimed(Step? Step, ScreenState On, string Why = "", bool Old = false);

        private async Task<Aimed> AimAsync(Step step)
        {
            if (Aim.OnlyWords(step, planned) is { } not) return new(null, planned, not);
            switch (step)
            {
                // Windows keep their identity, whatever moved: the list Claude saw still says which one it is.
                case Step.Focus or Step.Close or Step.Snap or Step.Minimize { Window: not null }:
                    var n = step switch { Step.Focus f => f.Window, Step.Close c => c.Window, Step.Snap s => s.Window, Step.Minimize m => m.Window!.Value, _ => 0 };
                    return planned.Windows.Any(w => w.N == n) ? new(step, planned) : new(null, planned, $"window {n} is not on the list");

                case Step.Click c:
                    var (control, why) = Aim.Named(c.N, c.Label, planned);
                    if (control is null) return new(null, planned, why!);
                    return await AgainAsync(control).ConfigureAwait(false) is { } click ? new(c with { N = click.N }, now) : Gone("click");

                case Step.Hover h:
                    var (rested, unknown) = Aim.Named(h.N, h.Label, planned);
                    if (rested is null) return new(null, planned, unknown!);
                    return await AgainAsync(rested).ConfigureAwait(false) is { } under ? new(h with { N = under.N }, now) : Gone("hover");

                case Step.Type { N: { } into } type:
                    if (planned.Find(into) is not { } field) return new(null, planned, $"control {into} is not on the list");
                    if (Aim.SomebodyElse(field, planned, run.OwnersWords) is { } person && warned.Add(field.Label)) return new(null, planned, $"that box writes to {Words.Cut(field.Label, 40)}. Click \"{Words.Cut(person, 40)}\" first, then look");
                    return await AgainAsync(field).ConfigureAwait(false) is { } still ? new(type with { N = still.N }, now) : Gone("type");

                case Step.Pick p:
                    var (list, lost) = ListOf(p);
                    if (list is null) return new(null, planned, lost!);
                    return await AgainAsync(list).ConfigureAwait(false) is { } popup ? new(p with { N = popup.N, Label = null }, now) : Gone("pick");

                case Step.Check k:
                    var (box, wrong) = Aim.Named(k.N, k.Label, planned);
                    if (box is null) return new(null, planned, wrong!);
                    return await AgainAsync(box).ConfigureAwait(false) is { } tick ? new(k with { N = tick.N }, now) : Gone(k.On ? "check" : "uncheck");

                case Step.Show { N: { } at } show:
                    if (planned.Find(at) is not { } wanted) return new(null, planned, $"control {at} is not on the list");
                    return await AgainAsync(wanted).ConfigureAwait(false) is { } ringed ? new(show with { N = ringed.N }, now) : Gone("show");

                case Step.Drag d:
                    if (planned.Find(d.From) is not { } from || planned.Find(d.To) is not { } to) return new(null, planned, "one of these controls is not on the list");
                    return await AgainAsync(from).ConfigureAwait(false) is { } a && await AgainAsync(to).ConfigureAwait(false) is { } b ? new(new Step.Drag(a.N, b.N), now) : Gone("drag");

                case Step.Point or Step.Show:
                    if (picture is null || pictureOld || pointed)
                    {
                        var none = picture is null;
                        wantPicture = true;
                        return new(null, now, (none ? "there was no picture to point into" : "the picture was from before the last step") + ", so nothing was " + (step is Step.Show ? "shown" : "clicked") + ". A new picture comes with this turn", true);
                    }
                    if (changed) await SettleAsync(false).ConfigureAwait(false);
                    return Aim.SamePage(planned, now) ? new(step, now) : Gone(step is Step.Show ? "show" : "point");

                // Several lines for a field of one line, right beside an empty text area: "type 4 "Subject"", then write. The area was meant.
                case Step.Write { Text: var text } when text.Contains('\n') && lastField is { Role: "field" or "search" } && planned.Controls.Where(c => c.Role == "textarea").Take(2).ToList() is [{ } area]:
                    return await AimAsync(new Step.Type(area.N, text)).ConfigureAwait(false);

                // At the cursor: no number, but the right window has to be in front.
                case Step.Type or Step.Key or Step.Scroll or Step.Write:
                    // Where the keyboard is after a choice or a tick is up to the program, and a question may have it.
                    if (!changed && (step is Step.Scroll || fresh || lastDone is not (Step.Pick or Step.Check))) return Crowded(step) ?? new(step, now);
                    var (by, before) = arrival ?? (step, now);
                    await SettleAsync(false).ConfigureAwait(false);
                    if (Aim.Arrived(by, planned, before, now)) return Crowded(step) ?? new(step, now);
                    return new(null, now, $"another window is in front than expected, so \"{(step is Step.Key ? "key" : step is Step.Scroll ? "scroll" : "type")}\" was left out", true);

                case Step.Remember r when !OwnerSaid(r.Fact): return new(null, now, "only what the owner tells you to remember is kept");
                case Step.Forget when !Forgetting.Any(w => run.OwnersWords.Contains(w, StringComparison.OrdinalIgnoreCase)): return new(null, now, "only the owner can ask to forget something");
                default: return new(step, now);
            }
        }

        private (Control? Control, string? Why) ListOf(Step.Pick p)
        {
            var (list, lost) = Aim.Named(p.N, p.Label, planned);
            // Called by what it shows now: 7 "Choose..." for the popup Country = "Choose...".
            return list is null && planned.Find(p.N) is { Value: { } shows } named && Spoken.Compact(shows) == Spoken.Compact(p.Label ?? "") ? (named, null) : (list, lost);
        }

        private Aimed Gone(string verb) => new(null, now, $"the screen changed before \"{verb}\", so it was left out. This is how it looks now", true);

        /// <summary>The same controls with the words around them, when the window has not changed. A read costs about a tenth of a second.</summary>
        private async Task<ScreenState> WithTextAsync(ScreenState on)
        {
            var read = await ReadAsync(() => t.Eyes.LookAsync(true, Token), TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            return on with { Text = Aim.SamePage(on, read) ? read.Text ?? "" : "" };
        }

        private async Task<Control?> AgainAsync(Control control)
        {
            if (changed) await SettleAsync(false).ConfigureAwait(false);
            return Aim.Again(control, planned, now);
        }

        /// <summary>
        /// The owner took their time, and the click on Yes was in Cue's own window. So the screen is read again, and the step only
        /// runs when it means the same thing as when the owner said yes.
        /// </summary>
        private async Task<Aimed> AimAfterYesAsync(Step asked, Step aimed, ScreenState then)
        {
            if (!(aimed is Step.Click or Step.Type or Step.Pick or Step.Check or Step.Drag or Step.Key or Step.Scroll or Step.Write or Step.Point)) return new(aimed, then);
            await Task.Delay(TimeSpan.FromMilliseconds(120), t.Time, Token).ConfigureAwait(false);
            now = await ReadAsync(() => t.Eyes.LookAsync(false, Token), TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            changed = false; fresh = true;
            var moved = new Aimed(null, now, "the window in front changed while the owner was deciding, so it was left out", true);
            switch (aimed)
            {
                case Step.Click c: return then.Find(c.N) is { } was && Aim.Again(was, then, now) is { } x ? new(c with { N = x.N }, now) : moved;
                case Step.Type { N: { } n } type: return then.Find(n) is { } field && Aim.Again(field, then, now) is { } y ? new(type with { N = y.N }, now) : moved;
                case Step.Pick p: return then.Find(p.N) is { } list && Aim.Again(list, then, now) is { } z ? new(p with { N = z.N }, now) : moved;
                case Step.Check k: return then.Find(k.N) is { } box && Aim.Again(box, then, now) is { } v ? new(k with { N = v.N }, now) : moved;
                case Step.Drag: return Aim.SamePage(then, now) ? await AimAsync(asked).ConfigureAwait(false) : moved;
                default:
                    var focus = then.Controls.FirstOrDefault(c => c.Focused);
                    var focused = now.Controls.FirstOrDefault(c => c.Focused);
                    var same = focus is null || focused is null || (focus.Role == focused.Role && focus.Label == focused.Label);
                    return Aim.SamePage(then, now) && same ? new(aimed, now) : moved;
            }
        }

        private static readonly string[] Forgetting = ["forget", "delete", "remove", "clear", "no longer", "not anymore", "don't remember", "stop remembering"];
        private static readonly string[] Asking = ["remember", "don't forget", "note that", "make a note", "keep in mind", "from now on", "call me", "my name", "i live", "write down"];

        /// <summary>A page must not be able to plant a fact. So the owner asked for it, or said most of its words.</summary>
        private bool OwnerSaid(string fact)
        {
            var words = run.OwnersWords;
            if (Asking.Any(a => words.Contains(a, StringComparison.OrdinalIgnoreCase))) return true;
            var own = Spoken.Tokens(words).ToHashSet();
            var content = Spoken.Tokens(fact).Where(w => w.Length > 3 && w is not ("owner" or "owners")).ToList();
            return content.Count > 0 && content.Count(own.Contains) * 2 >= content.Count;
        }

        // ---- doing it ----------------------------------------------------------------------------------------------

        /// <summary>The step before copied something, so the clipboard holds what Claude wanted and not what the owner copied last.</summary>
        private bool Copying => lastDone is Step.Key { Keys: ["ctrl", "c"] };

        /// <summary>A sheet needs a moment until what was copied is there. Read at once, it could be what the owner copied before.</summary>
        private async Task<StepResult> CopiedAsync(Step step, ScreenState on)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(300), t.Time, Token).ConfigureAwait(false);
            return await LimitedAsync(ct => t.Shell.DoAsync(step, on, ct), Longest(step)).ConfigureAwait(false);
        }

        /// <summary>A step of Cue's, and whatever window comes up is from it. If the owner was in another one, they are there again when it is over.</summary>
        private async Task<StepResult> DoAsync(Step step, ScreenState on)
        {
            if (!Effects.Hands(step) && !Effects.Opens(step)) return await RouteAsync(step, on).ConfigureAwait(false);
            Stay(on.Handle);
            t.Eyes.Acts(Effects.Opens(step));
            try { return await RouteAsync(step, on).ConfigureAwait(false); }
            finally { await t.Eyes.ActedAsync().ConfigureAwait(false); }
        }

        private Task<StepResult> RouteAsync(Step step, ScreenState on)
        {
            switch (step)
            {
                case Step.Clipboard when Copying: return CopiedAsync(step, on);
                case Step.Click or Step.Type or Step.Pick or Step.Check or Step.Key or Step.Scroll or Step.Drag or Step.Point or Step.Write or Step.Hover or Step.PutBack:
                    if (on.Blocked) return Task.FromResult(StepResult.Miss($"{Words.Cut(on.App, 40)} runs as administrator, so Windows does not let me control it"));
                    return LimitedAsync(ct => t.Hands.DoAsync(step, on, picture, ct), Longest(step));
                case Step.Timer x: return Task.FromResult(SetTimer(x));
                case Step.Remind x: return Task.FromResult(SetReminder(x));
                case Step.Cancel x: return Task.FromResult(t.Timers.Desk.CancelFor(x.Which));
                case Step.Remember x: return Task.FromResult(Told(t.Book.Remember(x.Fact)));
                case Step.Forget x: return Task.FromResult(Told(t.Book.Forget(x.About)));
                case Step.Scene or Step.Stage or Step.Put or Step.Curtain: return SceneAsync(step);
                case Step.Calc x: return Task.FromResult(Calculator.Solve(x.Sum) is { } result ? StepResult.Did($"{Words.Cut(x.Sum, 200)} = {result}") : StepResult.Miss("calc takes numbers with + - * / ( ), sum(1, 2), avg(1, 2), min, max, sqrt and round"));
                case Step.Search x: return LimitedAsync(ct => SearchAsync(x.Words, ct), Longest(step));
                default: return LimitedAsync(ct => t.Shell.DoAsync(step, on, ct), Longest(step));
            }
        }

        /// <summary>The hands may wait some seconds for the owner to stop typing in another window, and then still have their own time.</summary>
        private static TimeSpan Longest(Step step) => TimeSpan.FromSeconds(step switch
        {
            Step.Type x => 21 + x.Text.Length / 40.0, Step.Write x => 21 + x.Text.Length / 40.0, Step.PutBack x => 23 + x.What.Old.Length / 40.0, Step.Pick => 26,
            Step.Run => 90, Step.Open => 30, Step.Find or Step.Weather => 20, Step.Search => 40, _ => 21,
        });

        /// <summary>A hung app must not hang the request. What is given up is also told to stop.</summary>
        private async Task<StepResult> LimitedAsync(Func<CancellationToken, Task<StepResult>> act, TimeSpan limit)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var token = stop.Token;
            try { return await Task.Run(() => act(token), Token).WaitAsync(limit, t.Time, Token).ConfigureAwait(false); }
            catch (TimeoutException) { return StepResult.Miss("it did not finish in time"); }
            catch (Exception e) when (e is not OperationCanceledException || !Halted) { Log.Error("step", e); return StepResult.Miss("it did not work"); }
            // Before the link to the request is gone: work that was given up must hear about it.
            finally { stop.Cancel(); }
        }

        private async Task<StepResult> SearchAsync(string words, CancellationToken ct)
        {
            if (t.Brain is not IWebSearch web || !t.Settings().WebSearch) return StepResult.Miss("searching from here is switched off: use web google and then read");
            try { return await web.SearchAsync(words, ct).ConfigureAwait(false) is { Length: > 0 } found ? StepResult.Did("searched the web", found) : StepResult.Did("searched the web", "nothing was found"); }
            catch (BrainException) { return StepResult.Miss("the search did not work: use web google and then read"); }
        }

        private StepResult SetTimer(Step.Timer x)
        {
            if (x.In < TimeSpan.FromSeconds(1) || x.In > TimeSpan.FromDays(7)) return StepResult.Miss("a timer can run from one second to seven days");
            if (t.Timers.Add(t.Clock.Now, x.Label, false, x.In, after: x.In) is null) return StepResult.Miss("there are too many timers already");
            return StepResult.Did($"set a timer for {Spoken.Say(x.In)}");
        }

        private StepResult SetReminder(Step.Remind x)
        {
            var now = t.Clock.Now;
            var at = x.Every == Repeat.Once ? x.At : Timers.Next(x.At, x.Every, now, TimerDesk.DayOf(run.OwnersWords, x.At));
            if (at <= now) return StepResult.Miss($"that time has already passed; it is {now:yyyy-MM-dd HH:mm} now");
            if (t.Timers.Add(at, x.Label, true, x.In, x.Every, x.In, x.Every == Repeat.Monthly ? TimerDesk.DayOf(run.OwnersWords, x.At) ?? x.At.Day : null) is null) return StepResult.Miss("there are too many reminders already");
            return StepResult.Did($"set a reminder {Spoken.Say(at, t.Clock)}{(x.Every == Repeat.Once ? "" : ", " + Spoken.Say(x.Every))}");
        }

        /// <summary>What the book refuses is for the owner to hear, not for Claude to try again.</summary>
        private StepResult Told(StepResult r)
        {
            if (r.Ok) return r;
            Spoke(r.Fact);
            return StepResult.Did("told the owner: " + r.Fact);
        }

        private async Task<StepResult> SceneAsync(Step step)
        {
            if (t.Scenes is not { } scenes) return StepResult.Miss("scenes are not available");
            var limit = TimeSpan.FromSeconds(45);
            switch (step)
            {
                case Step.Stage x:
                    if (staging) Quietly(scenes.Abandon);
                    scenes.Stage(x.Name); staging = true;
                    return StepResult.Did($"started the scene \"{Words.Cut(x.Name, 40)}\"");
                case Step.Put x:
                    if (!staging) return StepResult.Miss("place needs a stage line first; for a window that is open use snap");
                    scenes.Put(x);
                    return StepResult.Did($"put {x.Slot.ToString().ToLowerInvariant()}: {Words.Cut(x.What, 80)}");
                case Step.Curtain x:
                    var shown = await LimitedAsync(ct => scenes.CurtainAsync(x.Text, ct), limit).ConfigureAwait(false);
                    if (shown.Ok) staging = false;
                    return shown;
                case Step.Scene x:
                    var name = x.Name.Length > 0 ? x.Name : x.Act == SceneAct.Wrap ? scenes.Current ?? "" : "";
                    return x.Act switch
                    {
                        SceneAct.List => new StepResult(true, "listed the scenes", scenes.Names.Count == 0 ? "there are no saved scenes" : scenes.RecallAll() is { Length: > 0 } notes ? notes : string.Join("\n", scenes.Names)),
                        SceneAct.Open => await LimitedAsync(ct => scenes.OpenAsync(name, ct), limit).ConfigureAwait(false),
                        SceneAct.Save => await LimitedAsync(ct => scenes.SaveAsync(name, ct), limit).ConfigureAwait(false),
                        // Asked and answered with yes by now.
                        SceneAct.Wrap => await LimitedAsync(ct => scenes.WrapAsync(name, Language.Safety.MeansClose(run.OwnersWords), ct), limit).ConfigureAwait(false),
                        SceneAct.Mood => await LimitedAsync(ct => scenes.MoodAsync(name, x.Part, ct), limit).ConfigureAwait(false),
                        SceneAct.Back => await LimitedAsync(ct => scenes.BackAsync(name, ct), limit).ConfigureAwait(false),
                        _ => await LimitedAsync(ct => scenes.DeleteAsync(name, ct), limit).ConfigureAwait(false),
                    };
                default: return StepResult.Miss("that is not a scene step");
            }
        }

        /// <summary>Claude put things on the stage and forgot the curtain. The owner still gets the scene.</summary>
        private async Task<RunEnd?> CloseSceneAsync()
        {
            if (!staging) return null;
            var flow = await ActAsync(new Step.Curtain("")).ConfigureAwait(false);
            return flow == Flow.Next ? null : end ?? RunEnd.Fail(lastMiss);
        }

        private RunEnd Finished()
        {
            run.Rounds.Close();
            Restore();
            var last = Last();
            // The count is true, and half of the list was never copied. Nobody else would tell the owner.
            if (last.Line.Length == 0 || LeftOut() + Twice() is not { Length: > 0 } doubt) return last;
            Log.Info("run", "the owner is told what to check");
            if (run.Said.Length > 0) { run.Said += doubt; host.Speak(run, doubt.Trim()); }
            return last with { Line = last.Line + doubt };
        }

        private RunEnd Last()
        {
            if (run.Said.Length > 0) return new(EndKind.Done, run.Said);
            if (run.Card.Length == 0 && run.Rounds is { Held: true, Count: >= Limits.Job }) return new(EndKind.Done, $"{(run.Rounds.Far is { Length: > 0 } far ? far + ". " : "")}The form still shows the last one, so check that it is saved.");
            if (run.Card.Length == 0 && run.Rounds.End is { Length: > 0 } all) return new(EndKind.Done, all);
            if (run.Card.Length > 0) return new(EndKind.Done, "");
            if (run.Rounds.Single is { } one) return new(EndKind.Done, one);
            if (run.Trail.Count > 0) return new(EndKind.Done, run.Trail[^1]);
            // Silence looks like a fault. Say that the words were heard and left alone.
            return new(EndKind.Done, $"I heard “{Words.Cut(run.Request, 60)}”, but found nothing to do.");
        }

        private static void Quietly(Action act)
        {
            try { act(); }
            catch (Exception e) { Log.Error("run", e); }
        }
    }

    /// <summary>The time one request may take, without the time the owner needs to answer a question: so long without progress, and so long in all.</summary>
    private sealed class Budget : IDisposable
    {
        private readonly TimeProvider time;
        private readonly TimeSpan most;
        private readonly CancellationTokenSource spent;
        private readonly CancellationTokenSource either;
        private TimeSpan left, all;
        private long since;

        public Budget(TimeSpan most, TimeSpan whole, TimeProvider time, CancellationToken owner)
        {
            this.time = time; this.most = left = most; all = whole; since = time.GetTimestamp();
            spent = new CancellationTokenSource(most, time);
            either = CancellationTokenSource.CreateLinkedTokenSource(spent.Token, owner);
            Token = either.Token;
        }

        public CancellationToken Token { get; }
        public bool Over => spent.IsCancellationRequested;
        /// <summary>It was the time for all of it that ran out. A timer may ring a moment early.</summary>
        public bool AllUsed => all - time.GetElapsedTime(since) < TimeSpan.FromSeconds(1);

        /// <summary>The request got on, so it may go on, as long as the whole allows.</summary>
        public void Extend()
        {
            Count();
            left = most < all ? most : all;
            if (left > TimeSpan.Zero) spent.CancelAfter(left);
        }

        public Paused Pause()
        {
            Count();
            if (left > TimeSpan.Zero) spent.CancelAfter(Timeout.InfiniteTimeSpan);
            return new Paused(this);
        }

        private void Resume()
        {
            since = time.GetTimestamp();
            if (left > TimeSpan.Zero) spent.CancelAfter(left);
        }

        private void Count()
        {
            var gone = time.GetElapsedTime(since);
            since = time.GetTimestamp();
            left -= gone; all -= gone;
        }

        public void Dispose() { either.Dispose(); spent.Dispose(); }

        public readonly struct Paused(Budget budget) : IDisposable { public void Dispose() => budget.Resume(); }
    }
}
