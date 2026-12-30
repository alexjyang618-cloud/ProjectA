using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Cue.Core.Tests.Session;

internal sealed class FakeKeys : IKeys
{
    public event Action? TalkDown; public event Action? TalkUp; public event Action? TalkTapped; public event Action? TalkAborted;
    public event Action? TypeBox; public event Action? Escape; public event Action? TookOver;
    public volatile bool ActingNow;
    public bool Acting { get => ActingNow; set => ActingNow = value; }
    public event Action? DictateDown; public event Action? DictateUp; public event Action? DictateTapped; public event Action? DictateAborted;
    public void DownToDictate() => DictateDown?.Invoke();
    public void UpFromDictate() => DictateUp?.Invoke();
    public void TapToDictate() => DictateTapped?.Invoke();
    public void AbortDictate() => DictateAborted?.Invoke();
    public void Down() => TalkDown?.Invoke();
    public void Up() => TalkUp?.Invoke();
    public void Tap() => TalkTapped?.Invoke();
    public void Abort() => TalkAborted?.Invoke();
    public void Box() => TypeBox?.Invoke();
    public void Esc() => Escape?.Invoke();
    public void Touch() => TookOver?.Invoke();
    public volatile bool GuidingNow;
    public bool Guiding { get => GuidingNow; set => GuidingNow = value; }
    public event Action<Touch>? Touched;
    /// <summary>What the real keys do: while Cue shows the way it is no taking over.</summary>
    public void Owner(Touch touch) { if (GuidingNow) Touched?.Invoke(touch); else if (ActingNow) TookOver?.Invoke(); }
}

internal sealed class FakeRing : IRing
{
    public readonly ConcurrentQueue<Mark> Marks = new();
    public volatile bool Up;
    /// <summary>What comes up can be seen at once.</summary>
    public bool Seen = true;
    public Box? Now { get; set; }
    public event Action<bool>? Sight;
    public void Show(Mark mark) { Up = true; Now = Seen ? mark.Place : null; Marks.Enqueue(mark); Sight?.Invoke(Seen); }
    public void Hide() => Up = false;
    public void See(bool on) { Now = on ? Marks.Last().Place : null; Sight?.Invoke(on); }
}

internal sealed partial class FakeEars : IEars, IOpenEars, IKeyEars, IEarlyEars
{
    public bool Ready { get; set; } = true;
    public string? Problem { get; set; }
    public string Words = "";
    public Exception? StartFails;
    public TaskCompletionSource<string>? Slow;
    public readonly ConcurrentQueue<string> Calls = new();
    public void Start(bool handsFree) { Calls.Enqueue(handsFree ? "start hands-free" : "start"); if (StartFails is { } e) throw e; }
    public Task<string> StopAsync() { Calls.Enqueue("stop"); return Slow?.Task ?? Task.FromResult(Words); }
    public void Cancel() => Calls.Enqueue("cancel");
    /// <summary>What an open microphone says when it is asked to start.</summary>
    public bool Opens = true;
    public bool Open() { Calls.Enqueue("open"); if (StartFails is { } e) throw e; return Opens; }
    /// <summary>What the ears were told about the key while a take ran.</summary>
    public readonly ConcurrentQueue<string> Key = new();
    public void Held(bool down) => Key.Enqueue(down ? "held" : "tapped");
    public void Hurry() => Key.Enqueue("hurry");
    public event Action? Broke;
    public void Break(string why) { Problem = why; Broke?.Invoke(); }
    public event Action? Voiced;
    public void Voice() => Voiced?.Invoke();
    public event Action<string>? Settled;
    /// <summary>The owner pauses, and these are the words so far.</summary>
    public void Settle(string words) { Hear(words.TrimEnd('.')); Settled?.Invoke(words); }
    public event Action<string>? Partial; public event Action<double>? Level; public event Action<string>? Finished;
    public void Hear(string words) => Partial?.Invoke(words);
    public void Loud(double level) => Level?.Invoke(level);
    public void Finish(string words) => Finished?.Invoke(words);
}

/// <summary>The PC of the unit tests: one screen that steps can change through a script.</summary>
internal sealed class FakePc : IEyes, IHands, IShell
{
    public volatile ScreenState Screen = Screens.Editor();
    public Func<Step, ScreenState, StepResult>? OnStep;
    /// <summary>When set, every action waits for it (and stops when cancelled, unless Deaf).</summary>
    public volatile TaskCompletionSource? Hold;
    public bool Deaf, EyesHang;
    public int Looks, Settles, Pictures;
    /// <summary>Before every read: what a page does by itself meanwhile.</summary>
    public Action? OnRead;
    /// <summary>Actions that were told to stop while they were held.</summary>
    public int Stopped;
    public readonly ConcurrentQueue<(Step Step, ScreenState Seen)> Did = new();
    public readonly ConcurrentQueue<Step> Started = new();
    public IReadOnlyList<string> Apps { get; set; } = ["Spotify", "Google Chrome", "Notepad", "File Explorer", "Word", "Microsoft Teams", "Settings"];

    /// <summary>The window that the owner went to while a job stays in <see cref="Screen"/>. Null: they are where Cue is.</summary>
    public volatile ScreenState? Elsewhere;
    private long stays;
    public readonly ConcurrentQueue<long> Stays = new();
    public readonly ConcurrentQueue<string> Moves = new();
    public void Stay(long window) { Volatile.Write(ref stays, window); Stays.Enqueue(window); }
    public void Acts(bool opens) => Moves.Enqueue(opens ? "opens" : "acts");
    public Task ActedAsync() { Moves.Enqueue("acted"); return Task.CompletedTask; }
    public async Task<ScreenState> GlanceAsync(CancellationToken ct) { Interlocked.Increment(ref Looks); return Elsewhere ?? await Read(false, ct); }

    public async Task<ScreenState> LookAsync(bool withText, CancellationToken ct) { Interlocked.Increment(ref Looks); return Volatile.Read(ref stays) == 0 && Elsewhere is { } theirs ? theirs : await Read(withText, ct); }
    public Task<ScreenState> SettleAsync(bool withText, TimeSpan atMost, CancellationToken ct) { Interlocked.Increment(ref Settles); return Read(withText, ct); }
    private async Task<ScreenState> Read(bool text, CancellationToken ct)
    {
        OnRead?.Invoke();
        if (EyesHang) await new TaskCompletionSource().Task.WaitAsync(ct);
        return Screen with { Text = text ? Screen.Text ?? "the words of the page" : null };
    }
    public Task<Picture?> SeeAsync(bool whole, CancellationToken ct) { Interlocked.Increment(ref Pictures); return Task.FromResult<Picture?>(new Picture([1, 2, 3], 640, 400, new Box(0, 0, 1920, 1200), whole)); }

    async Task<StepResult> IHands.DoAsync(Step step, ScreenState seen, Picture? picture, CancellationToken ct) => await Act(step, seen, ct);
    async Task<StepResult> IShell.DoAsync(Step step, ScreenState seen, CancellationToken ct) => await Act(step, seen, ct);

    private async Task<StepResult> Act(Step step, ScreenState seen, CancellationToken ct)
    {
        Started.Enqueue(step);
        if (Hold is { } h) { if (Deaf) await h.Task; else try { await h.Task.WaitAsync(ct); } catch (OperationCanceledException) { Interlocked.Increment(ref Stopped); throw; } }
        ct.ThrowIfCancellationRequested();
        var result = OnStep?.Invoke(step, seen) ?? StepResult.Did("did " + step.GetType().Name.ToLowerInvariant());
        Did.Enqueue((step, seen));
        return result;
    }

    public IReadOnlyList<Step> Steps => [.. Did.Select(d => d.Step)];

    /// <summary>A shutdown counts down.</summary>
    public volatile bool Counting;
    string? IShell.CallOff() { if (!Counting) return null; Counting = false; return "Called off."; }
}

internal static class Screens
{
    public static ScreenState Of(string app, string exe, long handle, string title, params (string Role, string Label)[] controls) => new()
    {
        App = app, Exe = exe, Handle = handle, Title = title, Bounds = new Box(0, 0, 1000, 800),
        Controls = [.. controls.Select((c, i) => new Control(i + 1, c.Role, c.Label, new Box(10, 20 * i, 80, 18)))],
        Windows = [new OpenWindow(1, handle, app, title, new Box(0, 0, 1000, 800), Front: true), new OpenWindow(2, 777, "Spotify", "Spotify", new Box(0, 0, 500, 500))],
    };

    public static ScreenState Editor() => Of("Notepad", "notepad.exe", 100, "notes.txt", ("button", "Save"), ("field", "Name"), ("button", "Cancel"), ("field", "Search"), ("button", "Send"));
}

/// <summary>Lines of the pretend Claude: each stands for one step.</summary>
internal static class Lines
{
    private static readonly ConcurrentDictionary<string, Step> Known = new();
    private static int count;
    public static string For(Step step) { var line = "step " + Interlocked.Increment(ref count); Known[line] = step; return line; }
    public static Step? Step(string line) => Known.GetValueOrDefault(line);
}

internal sealed class FakeReader : IStepReader
{
    public async IAsyncEnumerable<Step> ReadAsync(IAsyncEnumerable<string> lines, Action<string>? dropped, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var line in lines.WithCancellation(ct))
            if (Lines.Step(line) is { } step) yield return step; else dropped?.Invoke(line);
    }
}

internal sealed class FakePrompt : IPrompt
{
    public readonly List<TurnInput> Turns = [];
    public string System(Settings settings, IReadOnlyList<string> apps) => "rules";
    /// <summary>So many characters more in every turn.</summary>
    public int Pad;
    public string Turn(TurnInput input) { lock (Turns) { Turns.Add(input); return $"turn {Turns.Count - 1} {new string('.', Pad)}"; } }
}

/// <summary>Plays a script: one entry per turn, of steps, plain text lines, exceptions, and tasks to wait for.</summary>
internal sealed class FakeBrain(FakePrompt prompt) : IBrain, IWebSearch
{
    public Func<string, string> Found = _ => "";
    public Task<string> SearchAsync(string words, CancellationToken ct) => Task.Run(() => Found(words), ct);
    public int Searchers;
    /// <summary>What Claude says to a question that is no turn of a request, and those questions.</summary>
    public Func<string, string> Aside = _ => "";
    public readonly ConcurrentQueue<string> Asides = new();
    public void WarmSearch() => Interlocked.Increment(ref Searchers);

    private readonly ConcurrentQueue<Func<TurnInput, IEnumerable<object>>> script = new();
    public Func<TurnInput, IEnumerable<object>>? Always;
    public readonly ConcurrentQueue<Tier> Begun = new(), Warmed = new();
    public readonly ConcurrentQueue<Picture?> Pictures = new();
    public int Disposed;
    /// <summary>How many tokens the conversation has after this many of its turns. Null: Claude does not tell.</summary>
    public Func<int, int>? Size;
    public BrainHealth Health { get; } = new(BrainState.Ready);
    public event Action<BrainHealth>? HealthChanged { add { } remove { } }
    public event Action<TurnUsage>? Used { add { } remove { } }

    public FakeBrain Then(params object[] lines) { script.Enqueue(_ => lines); return this; }
    public FakeBrain Then(Func<TurnInput, IEnumerable<object>> turn) { script.Enqueue(turn); return this; }
    public IBrainTalk Begin(Tier tier) { Begun.Enqueue(tier); return Last = new Talk(this, prompt, tier); }
    public void Warm(Tier tier) => Warmed.Enqueue(tier);

    public volatile Talk? Last;

    public sealed class Talk(FakeBrain brain, FakePrompt prompt, Tier tier) : IBrainTalk, IBrainActivity
    {
        public event Action<BrainActivity>? Activity;
        public void Do(BrainActivity what) => Activity?.Invoke(what);
        public Tier Tier => tier;
        public TurnUsage? LastUsage { get; private set; }
        private int sent;
        public ValueTask DisposeAsync() { Interlocked.Increment(ref brain.Disposed); return ValueTask.CompletedTask; }
        public async IAsyncEnumerable<string> SendAsync(BrainTurn turn, [EnumeratorCancellation] CancellationToken ct)
        {
            // A question of its own, that no prompt was made for.
            if (!turn.Text.StartsWith("turn ", StringComparison.Ordinal)) { brain.Asides.Enqueue(turn.Text); await Task.Yield(); foreach (var line in brain.Aside(turn.Text).Split('\n')) yield return line; yield break; }
            TurnInput input;
            lock (prompt.Turns) input = prompt.Turns[int.Parse(turn.Text.Split(' ')[1])];
            brain.Pictures.Enqueue(turn.Picture);
            sent++;
            LastUsage = brain.Size is { } size ? new TurnUsage("fake", 100, size(sent) - 200, 100, 10, 0, 1, 1) : null;
            var lines = brain.script.TryDequeue(out var next) ? next(input) : brain.Always?.Invoke(input) ?? [new Step.Done()];
            foreach (var line in lines)
            {
                await Task.Yield();
                ct.ThrowIfCancellationRequested();
                switch (line)
                {
                    case Exception e: throw e;
                    case Task t: await t.WaitAsync(ct); break;
                    case Step s: yield return Lines.For(s); break;
                    default: yield return line.ToString()!; break;
                }
            }
        }
    }
}

internal sealed class FakeSafety : ISafety
{
    public Func<Step, ScreenState, string, Verdict>? Rule;
    /// <summary>The real rules instead of the pretended ones.</summary>
    public Cue.Core.Language.Safety? Real;
    public readonly ConcurrentQueue<Step> Checked = new();
    public Verdict Check(Step step, ScreenState seen, Picture? picture, string request, Settings settings) { Checked.Enqueue(step); return Real?.Check(step, seen, picture, request, settings) ?? Rule?.Invoke(step, seen, request) ?? Verdict.Allow; }
    public void Begin() => Real?.Begin();
    public void GoesOn(Func<string> now) => Real?.GoesOn(now);
    public void Told(string text, bool line, bool owners) => Real?.Told(text, line, owners);
    public string? Showing(ScreenState seen) => Real?.Showing(seen);
    public void Gave(string text, bool facts) => Real?.Gave(text, facts);
    public void Several() => Real?.Several();
    public void Missed(Step step, ScreenState seen) => Real?.Missed(step, seen);
    public void Took(int control, string option, ScreenState seen) => Real?.Took(control, option, seen);
    public bool NeedsText(Step step, ScreenState seen) => Real?.NeedsText(step, seen) ?? false;
}

internal sealed class FakePolicy : ITierPolicy
{
    public Func<string, Tier> First = _ => Tier.Quick;
    public Tier Top = Tier.Deep;
    /// <summary>For each request, whether the policy was told that the owner is being shown the way.</summary>
    public readonly ConcurrentQueue<(string Request, bool Way)> Started = new();
    public Tier Start(string request, ScreenState screen, bool way = false) { Started.Enqueue((request, way)); return First(request); }
    public Tier? Escalate(Tier from) => from < Top ? from + 1 : null;
    public Func<Tier, Tier> Later = t => t;
    public int Asked;
    public Tier GoOn(Tier from) { Asked++; return Later(from); }
}

internal sealed class FakeScenes : ISceneRunner
{
    public List<string> Known = ["Thesis", "Deep work"];
    public readonly ConcurrentQueue<string> Calls = new();
    public IReadOnlyList<string> Names => Known;
    public string? Current { get; set; }
    /// <summary>What did not work, as the real one says it: ", but Notion is not installed".</summary>
    public string But = "";
    public readonly Dictionary<string, string> Notes = [];
    public string Recall(string name) => Notes.GetValueOrDefault(name, "");
    public string RecallAll() => string.Join('\n', Notes.Where(n => n.Key.Length > 0).Select(n => $"**{n.Key}**: {n.Value}"));
    /// <summary>When set, the windows take until then to come up.</summary>
    public volatile TaskCompletionSource? Hold;
    private async Task<StepResult> Call(string what, CancellationToken ct = default) { Calls.Enqueue(what); if (Hold is { } wait) await wait.Task.WaitAsync(ct); return StepResult.Did(what + But); }
    public Task<StepResult> OpenAsync(string name, CancellationToken ct) => Call("open " + name);
    public Task<StepResult> SaveAsync(string name, CancellationToken ct) => Call("save " + name);
    public Task<StepResult> WrapAsync(string name, CancellationToken ct) => Call("wrap " + name);
    public Task<StepResult> WrapAsync(string name, bool close, CancellationToken ct) => Call((close ? "close " : "wrap ") + name);
    public Task<StepResult> DeleteAsync(string name, CancellationToken ct) => Call("delete " + name);
    public readonly Dictionary<string, string> Moods = [];
    public string? Taken;
    public string? Replaces(string name) => name == Taken ? name : null;
    public string MoodOf(string name) => Moods.GetValueOrDefault(name, "");
    public Task<StepResult> MoodAsync(string name, string part, CancellationToken ct) => Call($"mood {name}: {part}");
    public Task<StepResult> BackAsync(string name, CancellationToken ct) => Call("back " + name);
    public void Stage(string name) => Calls.Enqueue("stage " + name);
    public void Put(Step.Put put) => Calls.Enqueue("put " + put.What);
    public Task<StepResult> CurtainAsync(string text, CancellationToken ct) => Call("curtain " + text, ct);
    public void Abandon() => Calls.Enqueue("abandon");
}

internal sealed partial class FakeStage : IStage, IAsker, IVoiceOut, ISpeaks, IRingStage
{
    /// <summary>What rings, as it stands on the stage now. Something new there counts as a toast too, for the tests that only want to see that it came.</summary>
    public volatile RingCard? Ring;
    public int Chimes;
    public void Ringing(RingCard? card) { if (card is { Quiet: false } && card.Text != Ring?.Text) Toasts.Enqueue((card.Title, card.Text)); Ring = card; }
    public void Chime() => Interlocked.Increment(ref Chimes);
    public event Action<bool>? Speaking;
    /// <summary>The voice has said everything.</summary>
    public void Silent() { Sound(true); Sound(false); }
    public void Sound(bool on) => Speaking?.Invoke(on);
    public readonly ConcurrentQueue<Show> Shows = new();
    public readonly ConcurrentQueue<(string Title, string Text)> Toasts = new();
    public readonly ConcurrentQueue<string> Said = new();
    public readonly ConcurrentQueue<string> Questions = new(), Details = new();
    public volatile TaskCompletionSource<bool> Yes = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public volatile TaskCompletionSource<string?> Answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int Hushed, Closed;
    public double Level;
    public Show Now => Shows.LastOrDefault() ?? new Show();
    public void Render(Show show) => Shows.Enqueue(show);
    void IStage.Level(double level) => Level = level;
    public void Title(TitleCard card) { }
    public void Toast(string title, string text) => Toasts.Enqueue((title, text));
    public void Say(string text) => Said.Enqueue(text);
    public void Stop() => Interlocked.Increment(ref Hushed);
    public async Task<bool> ConfirmAsync(string what, string? detail, CancellationToken ct) { Questions.Enqueue(what); Details.Enqueue(detail ?? ""); try { return await Yes.Task.WaitAsync(ct); } catch (OperationCanceledException) { Interlocked.Increment(ref Closed); return false; } }
    public async Task<string?> AskAsync(string question, CancellationToken ct) { Questions.Enqueue(question); try { return await Answer.Task.WaitAsync(ct); } catch (OperationCanceledException) { Interlocked.Increment(ref Closed); return null; } }
}
