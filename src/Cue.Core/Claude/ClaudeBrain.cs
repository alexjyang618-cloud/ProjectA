using System.ComponentModel;
using System.Globalization;

namespace Cue.Core.Claude;

/// <summary>What a process is kept for: a tier's requests, or web searches.</summary>
internal readonly record struct Lane(Tier Tier, bool Web = false)
{
    public static readonly Lane Search = new(Tier.Quick, true);
    public static IEnumerable<Lane> All => [new(Tier.Quick), new(Tier.Smart), new(Tier.Deep), Search];
    public static implicit operator Lane(Tier tier) => new(tier);
    public override string ToString() => Web ? "Search" : Tier.ToString();
}

/// <summary>The numbers and the outside world of the brain, so tests can change them.</summary>
internal sealed record BrainTimes
{
    /// <summary>Unused for this long, the stronger models' processes end (150 MB each).</summary>
    public TimeSpan StrongIdle { get; init; } = TimeSpan.FromMinutes(20);
    /// <summary>
    /// Unused for this long, the quick one ends too. Waiting costs 150 MB and no turns. Warm(), on the hotkey, starts it again, but after a
    /// long rest that has taken up to 4 s, and most requests are said in 2. So it stays for the whole day, and only a night ends it.
    /// </summary>
    public TimeSpan QuickIdle { get; init; } = TimeSpan.FromHours(12);
    public TimeSpan MaxAge { get; init; } = TimeSpan.FromMinutes(50);
    public int MaxRequests { get; init; } = 25;
    public int MaxContext { get; init; } = 30_000;
    public TimeSpan Tick { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>
    /// The smart process starts after the quick one, not beside it. When Cue starts it is held back for this long, because the speech model
    /// loads then and nobody can talk yet. Later it starts as soon as the quick one is loaded, and after this at the latest.
    /// </summary>
    public TimeSpan SmartDelay { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan Clean { get; init; } = TimeSpan.FromSeconds(2);
    /// <summary>Stopping and cleaning take about 12 ms. One that needs longer than this may never be done, so another one is loaded beside it.</summary>
    public TimeSpan Stuck { get; init; } = TimeSpan.FromMilliseconds(150);
    /// <summary>Unused for this long, there is time for the self-test.</summary>
    public TimeSpan Quiet { get; init; } = TimeSpan.FromSeconds(45);
    /// <summary>A self-test that could not run is tried again after this, then after twice as long, and so on.</summary>
    public TimeSpan TestAgain { get; init; } = TimeSpan.FromMinutes(10);
    public Func<Tier, bool, TurnLimits> Limits { get; init; } = TurnLimits.For;
}

internal sealed record BrainWorld
{
    public Func<string?> Find { get; init; } = ClaudeLocator.Find;
    public Func<LaunchSpec, IChild> Start { get; init; } = RealChild.Start;
    public Func<string, CancellationToken, Task<ClaudeStatus>> Status { get; init; } = ClaudeLocator.StatusAsync;
    /// <summary>For a Claude Code that does not give its version by itself.</summary>
    public Func<string, CancellationToken, Task<string?>> Version { get; init; } = ClaudeLocator.VersionAsync;
}

/// <summary>
/// Keeps claude processes loaded and lends one to each request. After a request its conversation is cleared, which takes a few
/// milliseconds and costs nothing, so the next one starts clean and pays only for its own screen.
///
/// Loading a process sends nothing to Claude: no turn is ever spent on warming up (docs/MEASUREMENTS.md says why).
/// Health is information, not a gate: Begin always tries, because the owner may have signed in or paid a second ago.
/// </summary>
public sealed class ClaudeBrain : IBrain, IBrainActivity, IWebSearch, IDisposable
{
    private readonly Func<Settings> settings;
    private readonly DataFolders folders;
    private readonly Func<string> systemPrompt;
    private readonly UsageLedger ledger;
    private readonly BrainWorld world;
    private readonly Timer timer;
    private readonly VersionWatch watch;

    private readonly Lock gate = new();
    private readonly Dictionary<Lane, List<ClaudeProcess>> pool = Lane.All.ToDictionary(l => l, _ => new List<ClaudeProcess>());
    private readonly Dictionary<Lane, Task<ClaudeProcess>> coming = [];
    private readonly Dictionary<Lane, int> lent = Lane.All.ToDictionary(l => l, _ => 0);
    private readonly HashSet<ClaudeProcess> all = [];
    private BrainHealth health = new(BrainState.Starting);
    private long lastUse = Environment.TickCount64, lastFall;
    private DateTime lastTick = DateTime.UtcNow;
    private string? exe;
    /// <summary>Of the newest process that loaded.</summary>
    private volatile string? version;
    private (string Text, string Path, string Rules, string Search) files = ("", "", "", "");
    private int falls;
    private bool canClear = true, asked, warmed, ticking, disposed;
    private volatile bool watching;

    public ClaudeBrain(Func<Settings> settings, DataFolders folders, Func<string> systemPrompt, UsageLedger ledger)
        : this(settings, folders, systemPrompt, ledger, new(), new()) { }

    internal ClaudeBrain(Func<Settings> settings, DataFolders folders, Func<string> systemPrompt, UsageLedger ledger, BrainWorld world, BrainTimes times)
    {
        (this.settings, this.folders, this.systemPrompt, this.ledger, this.world, Times) = (settings, folders, systemPrompt, ledger, world, times);
        watch = new(Path.Combine(folders.Local, "claude.json"), times.TestAgain, TestAsync, () => { if (Health.State == BrainState.Ready) Worked(); }, words => Doubted?.Invoke(words));
        timer = new(_ => Safely(Tick), null, Timeout.Infinite, Timeout.Infinite);
    }

    internal BrainTimes Times { get; }
    public event Action<BrainHealth>? HealthChanged;
    public event Action<TurnUsage>? Used;
    public event Action<BrainActivity>? Activity;
    /// <summary>A new version of Claude Code does not behave as Cue needs it: the words for the owner, once for each version. Health keeps them.</summary>
    public event Action<string>? Doubted;

    public BrainHealth Health { get { lock (gate) return health; } }

    /// <summary>For tests.</summary>
    /// <summary>For tests: nobody used Cue for this long, and the clock ticks.</summary>
    internal void PretendUnused(TimeSpan time) { Volatile.Write(ref lastUse, Environment.TickCount64 - (long)time.TotalMilliseconds); _ = Tick(); }
    internal void PretendSleep() { lock (gate) lastTick = DateTime.UtcNow - Times.Tick * 10; }

    /// <summary>The owner chose another way to Claude: what waits here for a request holds 150 MB for nothing.</summary>
    public void Rest() => LetIdleGo();

    // ---- The self-test ----

    /// <summary>From now on each new version of Claude Code is tried once, when nobody needs Claude. Not for the evals, which count their turns.</summary>
    public void WatchVersions() => watching = true;

    /// <summary>On a process of its own, so that the warm ones stay free for the owner.</summary>
    private async Task<(string?, Verdict)> TestAsync(CancellationToken ct)
    {
        LaunchSpec spec;
        try { spec = Spec(Tier.Quick); } catch (TurnFailed e) { return (null, new(null, e.Why.State.ToString())); }
        string? tried = null;
        // It counts as used, but the owner asked for nothing.
        var verdict = await SelfTest.RunAsync(spec with { Folder = Path.Combine(folders.Local, "brain", "test") }, world.Start, Times.Limits(Tier.Quick, false),
            v => tried = v, usage => ledger.Add(Tier.Quick, usage, false), ct).ConfigureAwait(false);
        return (tried, verdict);
    }

    /// <summary>It says so itself when it is loaded; only one that does not is asked in another way.</summary>
    private async Task NoteVersionAsync(ClaudeProcess p) =>
        version = p.Version ?? (watching && version is null ? await world.Version(p.Spec.Exe, CancellationToken.None).ConfigureAwait(false) : version);

    // ---- Lending ----

    public IBrainTalk Begin(Tier tier)
    {
        Touch();
        // On a worker: the prompt, the disk and starting a program must not hold up the caller.
        return new ClaudeTalk(this, tier, Task.Run(() => TakeAsync(tier)), Times.Limits(tier, false).Start);
    }

    /// <summary>For a question that nobody waits for. It gets a process of its own, so that the warm one stays free for the owner.</summary>
    public IBrainTalk BeginAside(Tier tier)
    {
        Touch();
        return new ClaudeTalk(this, tier, Task.Run(() => TakeNewAsync(tier)), Times.Limits(tier, false).Start);
    }

    public void Warm(Tier tier)
    {
        Touch();
        bool first;
        lock (gate) (first, warmed) = (!warmed, true);
        _ = Task.Run(() => Safely(async () =>
        {
            await RecoverAsync().ConfigureAwait(false);
            KeepWarm(tier);
            var power = settings().Power;
            if (tier != Tier.Quick || power == "saver") return;
            // Only behind a quick one that loads. Where that is there already, a wait only makes "delete this" start on a cold process.
            if (power != "best" && Loads(tier)) await (first ? Task.Delay(Times.SmartDelay) : LoadedAsync(tier, Times.SmartDelay)).ConfigureAwait(false);
            KeepWarm(Tier.Smart);
        }));
    }

    /// <summary>
    /// The search itself takes about 4 s, and there is no quicker way that costs nothing extra. What it finds goes back as it comes:
    /// a summary by the searching process would take 2 s more, and the asking conversation has to read it anyway.
    /// </summary>
    public async Task<string> SearchAsync(string words, CancellationToken ct)
    {
        Touch();
        var found = new List<string>();
        await using var talk = new ClaudeTalk(this, Lane.Search, Task.Run(() => TakeAsync(Lane.Search), ct), Times.Limits(Tier.Quick, false).Start);
        var today = DateTime.Now.ToString("dddd yyyy-MM-dd", CultureInfo.InvariantCulture);
        await foreach (var line in talk.SendAsync(new BrainTurn($"Today is {today}. Look up: {words}"), ct).ConfigureAwait(false)) found.Add(line);
        return Found.Tidy(string.Join('\n', found));
    }

    public void WarmSearch()
    {
        Touch();
        _ = Task.Run(() => Safely(() => { if (settings().WebSearch) KeepWarm(Lane.Search); return Task.CompletedTask; }));
    }

    /// <summary>
    /// Looks again whether Claude Code is there and signed in, for the welcome and settings pages and their "try again" button.
    /// Takes a moment; costs nothing. Whoever asks is about to use it, so a process is loaded as well: that also shows whether a
    /// program that would not start does so now.
    /// </summary>
    public async Task<BrainHealth> CheckAsync(CancellationToken ct = default)
    {
        if ((await LookAsync(ct).ConfigureAwait(false)).State is BrainState.Ready or BrainState.Broken) KeepWarm(Tier.Quick);
        return Health;
    }

    private async Task<BrainHealth> LookAsync(CancellationToken ct = default)
    {
        var path = await Task.Run(FindExe, ct).ConfigureAwait(false);
        if (path is null) return SetHealth(await Task.Run(ClaudeLocator.OnlyScript, ct).ConfigureAwait(false) ? Failure.OnlyScript : Failure.NotInstalled);
        var status = await world.Status(path, ct).ConfigureAwait(false);
        if (status.SignedIn == false) return SetHealth(Failure.SignedOut);
        var before = Health.State;
        if (before is BrainState.SignedOut) LetIdleGo();
        if (before is BrainState.NotInstalled or BrainState.SignedOut or BrainState.Starting || Passed(before)) SetHealth(new BrainHealth(BrainState.Ready));
        return Health;
    }

    /// <summary>Trouble that may be over. A program that will not even load stays broken until it does.</summary>
    private bool Passed(BrainState state) => state is BrainState.Offline && Network.Up || state is BrainState.Broken && Volatile.Read(ref falls) == 0;

    private async Task<ClaudeProcess> TakeAsync(Lane lane)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        await RecoverAsync().ConfigureAwait(false);
        var spec = Spec(lane);
        while (true)
        {
            ClaudeProcess? found;
            Task<ClaudeProcess>? soon = null;
            lock (gate)
            {
                var idle = pool[lane];
                // An equal one, else one that differs only in the wording of the prompt: slightly old beats waiting.
                found = idle.FirstOrDefault(p => p.Alive && p.Spec == spec && !p.Retiring) ?? idle.FirstOrDefault(p => p.Alive && p.Spec.Kind == spec.Kind);
                if (found is not null) idle.Remove(found);
                else coming.Remove(lane, out soon);
                lent[lane]++;
            }
            try
            {
                if (found is not null && !await FreeAsync(lane, found).ConfigureAwait(false))
                {
                    Unlend(lane);
                    BackWhenClean(lane, found);
                    continue;
                }
                found ??= await (soon ?? StartAsync(spec)).ConfigureAwait(false);
                if (found.Alive && found.Spec.Kind == spec.Kind && await found.Clean.ConfigureAwait(false) && found.Alive) return found;
            }
            catch { Unlend(lane); throw; }
            Unlend(lane);
            Forget(found);
            // Each round uses up one process, and a new one is always clean, so this ends.
        }
    }

    private async Task<ClaudeProcess> TakeNewAsync(Lane lane)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        await RecoverAsync().ConfigureAwait(false);
        var spec = Spec(lane);
        lock (gate) lent[lane]++;
        try { return await StartAsync(spec).ConfigureAwait(false); }
        catch { Unlend(lane); throw; }
    }

    /// <summary>
    /// Whether to wait for this process, which may still be busy with the request before. False: it did not get done, and another one has
    /// loaded meanwhile. Waiting for it alone took 1.5 s and then the time of loading.
    /// </summary>
    private async Task<bool> FreeAsync(Lane lane, ClaudeProcess p)
    {
        if (p.Clean.IsCompleted || await Task.WhenAny(p.Clean, Task.Delay(Times.Stuck)).ConfigureAwait(false) == p.Clean) return true;
        Log.Info("claude", $"{lane}: still busy with the request before, so another one is loaded");
        KeepWarm(lane, spare: true);
        var spare = LoadedAsync(lane, Times.Limits(lane.Tier, false).Start);
        await Task.WhenAny(p.Clean, spare).ConfigureAwait(false);
        return p.Clean.IsCompleted || !await spare.ConfigureAwait(false);
    }

    /// <summary>It may still get done. One that does not is ended by whoever gave it back (TakeBack).</summary>
    private void BackWhenClean(Lane lane, ClaudeProcess p) => _ = Task.Run(() => Safely(async () =>
    {
        if (!await p.Clean.ConfigureAwait(false)) return;
        lock (gate)
        {
            if (disposed || !p.Alive) return;
            pool[lane].Add(p);
            TrimLocked(lane);
        }
    }));

    /// <summary>For a talk whose process failed before it said anything.</summary>
    internal Task<ClaudeProcess> Instead(Lane lane, ClaudeProcess? failed)
    {
        if (failed is not null) { Unlend(lane); Forget(failed); }
        return Task.Run(() => TakeAsync(lane));
    }

    /// <summary>
    /// Puts a process back in the pool. When it is there already this happens before Return ends: a request that follows right
    /// away gets the same process and only waits the few milliseconds of its cleaning, instead of starting another one.
    /// </summary>
    internal void Return(Lane lane, Task<ClaudeProcess> process, LiveTurn? last)
    {
        if (process.IsCompletedSuccessfully) TakeBack(lane, process.Result, last);
        else _ = Task.Run(() => Safely(async () => TakeBack(lane, await process.ConfigureAwait(false), last)));
    }

    private void TakeBack(Lane lane, ClaudeProcess with, LiveTurn? last)
    {
        Touch();
        if (last is not null)
        {
            with.Requests++;
            with.Clean = Task.Run(() => CleanAsync(with, last));
        }
        bool closing;
        lock (gate)
        {
            lent[lane]--;
            closing = disposed;
            if (with.Alive && !closing) pool[lane].Add(with);
        }
        _ = Task.Run(() => Safely(async () =>
        {
            if (closing || !await with.Clean.ConfigureAwait(false)) Forget(with);
            if (closing) return;
            if (Worn(with)) with.Retiring = true;
            if (lane.Web || lane.Tier == Tier.Deep || lane.Tier == Tier.Smart && settings().Power == "saver") Trim(lane);
            else KeepWarm(lane);
        }));
    }

    private async Task<bool> CleanAsync(ClaudeProcess with, LiveTurn last)
    {
        var whole = last.Answered;
        if (!await with.SettleAsync(last).ConfigureAwait(false)) return false;
        if (canClear)
        {
            if (await with.ClearAsync(Times.Clean).ConfigureAwait(false)) return true;
            // Alive but not cleared: this version cannot do it. From now on a conversation goes on until it is long.
            if (with.Alive) { canClear = false; Log.Info("claude", "cannot clear a conversation, using fresh processes instead"); }
            return false;
        }
        return whole && with.Context < Times.MaxContext;
    }

    private bool Worn(ClaudeProcess p) =>
        p.Requests >= Times.MaxRequests || p.Context > Times.MaxContext || Environment.TickCount64 - p.Born > Times.MaxAge.TotalMilliseconds;

    // ---- Keeping one ready ----

    /// <summary>Makes sure one good process of this tier is idle, lent or on its way. An old one stays in use until the new one is ready.</summary>
    /// <param name="spare">Also when one is lent.</param>
    private void KeepWarm(Lane lane, bool spare = false)
    {
        LaunchSpec spec;
        try { spec = Spec(lane); }
        catch (TurnFailed) { return; }
        Task<ClaudeProcess> start;
        lock (gate)
        {
            if (disposed || coming.ContainsKey(lane) || lent[lane] > 0 && !spare) return;
            if (pool[lane].Any(p => p.Alive && p.Spec == spec && !p.Retiring && !Worn(p))) { TrimLocked(lane); return; }
            // A program that dies as soon as it starts is not started over and over.
            if (falls >= 2 && Environment.TickCount64 - lastFall < Math.Min(60_000, 5_000 * falls)) return;
            coming[lane] = start = Task.Run(() => StartAsync(spec));
        }
        _ = Task.Run(() => Safely(async () =>
        {
            ClaudeProcess? fresh = null;
            try
            {
                fresh = await start.ConfigureAwait(false);
                if (await fresh.Ready.WaitAsync(Times.Limits(lane.Tier, false).Start).ConfigureAwait(false) is not null) fresh = null;
            }
            catch (TurnFailed) { }
            catch (TimeoutException) { fresh?.Kill(Failure.NoStart); fresh = null; }
            lock (gate)
            {
                // Not ours any more when a request took it meanwhile.
                if (!coming.TryGetValue(lane, out var now) || now != start) return;
                coming.Remove(lane);
                if (fresh is null || disposed) return;
                pool[lane].Add(fresh);
                TrimLocked(lane);
            }
            // The prompt may have changed while it loaded: at the very first start the list of apps comes a second later.
            KeepWarm(lane);
        }));
    }

    private bool Loads(Lane lane) { lock (gate) return coming.ContainsKey(lane); }

    /// <summary>Waits until the process on its way is loaded. False: there is none, or not within this time.</summary>
    private async Task<bool> LoadedAsync(Lane lane, TimeSpan most)
    {
        Task<ClaudeProcess>? start;
        lock (gate) if (!coming.TryGetValue(lane, out start)) return pool[lane].Any(p => p.Alive);
        try { return await (await start.WaitAsync(most).ConfigureAwait(false)).Ready.WaitAsync(most).ConfigureAwait(false) is null; }
        catch (Exception e) when (e is TurnFailed or TimeoutException or ObjectDisposedException) { return false; }
    }

    private void Trim(Lane lane) { lock (gate) TrimLocked(lane); }

    /// <summary>One idle process per lane: the newest.</summary>
    private void TrimLocked(Lane lane)
    {
        var idle = pool[lane];
        idle.RemoveAll(p => !p.Alive);
        if (idle.Count < 2) return;
        var keep = idle.Where(p => !p.Retiring).MaxBy(p => p.Number) ?? idle.MaxBy(p => p.Number)!;
        foreach (var p in idle.Where(p => p != keep).ToList()) { idle.Remove(p); all.Remove(p); p.Close(); }
    }

    private async Task<ClaudeProcess> StartAsync(LaunchSpec spec)
    {
        IChild child;
        try { child = await Task.Run(() => world.Start(spec)).ConfigureAwait(false); }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Error("claude start", e);
            exe = null;
            Fell();
            throw new TurnFailed(Failure.NoStart);
        }
        var p = new ClaudeProcess(child, spec);
        p.PlanSeen += info => ledger.NotePlan(PlanWindow.Read(info), info.Is("isUsingOverage"));
        lock (gate)
        {
            if (disposed) { p.Kill(Failure.Stopped); throw new ObjectDisposedException(nameof(ClaudeBrain)); }
            all.Add(p);
            if (!ticking) { ticking = true; lastTick = DateTime.UtcNow; timer.Change(Times.Tick, Times.Tick); }
        }
        // As tasks, not events: a program can be gone before anybody could listen.
        _ = p.Gone.ContinueWith(t => OnEnded(p, t.Result), TaskScheduler.Default);
        _ = p.Ready.ContinueWith(t =>
        {
            if (t.Result is { } why) { Log.Info("claude", $"{spec.Lane} did not load: {why.State}"); return; }
            Log.Info("claude", $"{spec.Lane} loaded in {Environment.TickCount64 - p.Born} ms");
            falls = 0;
            Safely(() => NoteVersionAsync(p));
            if (Health.State is BrainState.Starting or BrainState.Broken) SetHealth(new BrainHealth(BrainState.Ready));
        }, TaskScheduler.Default);
        AskOnce();
        return p;
    }

    /// <summary>A process ended that we did not end ourselves (those are out of 'all' first).</summary>
    private void OnEnded(ClaudeProcess p, Failure why)
    {
        bool idle, early;
        lock (gate)
        {
            if (!all.Remove(p)) return;
            idle = pool[p.Spec.Lane].Remove(p);
            early = Environment.TickCount64 - p.Born < 20_000 && p.Requests == 0;
        }
        Log.Info("claude", $"{p.Spec.Lane} process ended: {why.State}");
        if (early) Fell();
        if (why.State == BrainState.SignedOut || early && !why.Again || falls >= 3) SetHealth(why);
        // Its loss is noticed now rather than at the next request.
        if (idle && !early) _ = Task.Run(() => Safely(() => { if (!p.Spec.Web) KeepWarm(p.Spec.Lane); return Task.CompletedTask; }));
    }

    private void Fell()
    {
        Interlocked.Increment(ref falls);
        lastFall = Environment.TickCount64;
    }

    private void Forget(ClaudeProcess p)
    {
        lock (gate) { all.Remove(p); foreach (var idle in pool.Values) idle.Remove(p); }
        p.Close();
    }

    private void Unlend(Lane lane) { lock (gate) lent[lane]--; }

    private void Touch() { Volatile.Write(ref lastUse, Environment.TickCount64); watch.MakeWay(); }

    /// <summary>The PC was asleep: connections are dead without either side knowing, and the first request would hang on one.</summary>
    private bool Slept(DateTime now) => ticking && now - lastTick > Times.Tick * 3;

    /// <summary>Every 30 s while a process is loaded; no turns, no network. Stops by itself when everything has gone cold.</summary>
    private Task Tick()
    {
        List<ClaudeProcess> old = [];
        var idle = TimeSpan.FromMilliseconds(Environment.TickCount64 - Volatile.Read(ref lastUse));
        bool slept, quick, free;
        lock (gate)
        {
            var now = DateTime.UtcNow;
            slept = Slept(now);
            lastTick = now;
            quick = pool[Tier.Quick].Count > 0;
            free = lent.Values.All(n => n == 0);
            foreach (var (lane, list) in pool)
                if (slept || idle > (lane == Tier.Quick ? Times.QuickIdle : Times.StrongIdle)) { old.AddRange(list); list.Clear(); }
            foreach (var p in old) all.Remove(p);
            if (all.Count == 0 && coming.Count == 0 && !(slept && quick) && health.State is not (BrainState.LimitReached or BrainState.Offline)) { ticking = false; timer.Change(Timeout.Infinite, Timeout.Infinite); }
        }
        foreach (var p in old) p.Close();
        if (old.Count > 0) Log.Info("claude", slept ? "the PC slept, so the processes were replaced" : $"{old.Count} unused processes ended");
        if (slept && quick && idle < Times.QuickIdle) KeepWarm(Tier.Quick);
        // Nobody has to ask first: the icon by the clock shows it.
        if (Health is { State: BrainState.LimitReached, LimitResets: { } at } && at <= DateTimeOffset.Now || Health.State is BrainState.Offline && Network.Up) SetHealth(new BrainHealth(BrainState.Ready));
        if (watching && free && !slept && idle >= Times.Quiet && version is { } v && Health.State == BrainState.Ready && Network.Up) watch.Quiet(v);
        return Task.CompletedTask;
    }

    // ---- What to start ----

    private LaunchSpec Spec(Lane lane)
    {
        var s = settings();
        var (model, effort) = lane.Tier switch
        {
            // On "low" it acts on the first control that fits the word: 7 wrong rows of 10, against 2 of 10. It costs about a tenth of a second (measured).
            Tier.Quick => (s.QuickModel, "medium"),
            Tier.Smart => (s.SmartModel, "low"),
            _ => (s.DeepModel, "medium"),
        };
        if (FindExe() is not { } path)
        {
            var why = ClaudeLocator.OnlyScript() ? Failure.OnlyScript : Failure.NotInstalled;
            SetHealth(why);
            throw new TurnFailed(why);
        }
        var folder = Path.Combine(folders.Local, "brain");
        var (_, prompt, rules, search) = Files(folder);
        return new(path, lane.Tier, model, effort, lane.Web, lane.Web ? search : prompt, rules, Path.Combine(folder, "empty"));
    }

    private (string Text, string Path, string Rules, string Search) Files(string folder)
    {
        var now = files;
        var text = now.Text;
        try { text = systemPrompt(); } catch (Exception e) { Log.Error("claude prompt", e); }
        if (now.Path.Length > 0 && now.Text == text && File.Exists(now.Path) && File.Exists(now.Rules) && File.Exists(now.Search)) return now;
        try { return files = (text, SmallFiles.Write(folder, "prompt", text), SmallFiles.Write(folder, "rules", LaunchSpec.Rules), SmallFiles.Write(folder, "search", Found.Prompt)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("claude prompt file", e);
            throw new TurnFailed(new(BrainState.Broken, "Cue could not write to its own folder. Check that the disk is not full."));
        }
    }

    private string? FindExe()
    {
        if (exe is { } known && File.Exists(known)) return known;
        return exe = world.Find();
    }

    // ---- Health ----

    /// <summary>Asks once per start whether the owner is signed in, beside loading the first process.</summary>
    private void AskOnce()
    {
        lock (gate) { if (asked) return; asked = true; }
        _ = Task.Run(() => Safely(() => LookAsync()));
    }

    /// <summary>Forgets a trouble that may have passed, at the moment the owner wants something.</summary>
    private async Task RecoverAsync()
    {
        bool slept;
        lock (gate) slept = Slept(DateTime.UtcNow);
        // The owner opened the lid and pressed the key before the timer came round.
        if (slept) await Tick().ConfigureAwait(false);
        var now = Health;
        switch (now.State)
        {
            case BrainState.NotInstalled or BrainState.SignedOut: await LookAsync().ConfigureAwait(false); break;
            case BrainState.Offline or BrainState.Broken when Passed(now.State):
            case BrainState.LimitReached when now.LimitResets is null || now.LimitResets <= DateTimeOffset.Now: SetHealth(new BrainHealth(BrainState.Ready)); break;
        }
    }

    internal void Worked() => SetHealth(new BrainHealth(BrainState.Ready));

    internal void Failed(Tier tier, Failure why)
    {
        Log.Info("claude", $"{tier} failed: {why.State}");
        if (why.OneModel) { ledger.NoteLimit(tier, why.Resets); return; }
        // These are about one request. The next one may be fine, so the icon by the clock shows no trouble.
        if (why == Failure.Declined || why == Failure.TooLong || why == Failure.TooSlow) return;
        SetHealth(why);
        if (why.State == BrainState.SignedOut) LetIdleGo();
    }

    /// <summary>They hold the old sign-in.</summary>
    private void LetIdleGo()
    {
        List<ClaudeProcess> old;
        lock (gate) { old = [.. pool.Values.SelectMany(l => l)]; foreach (var l in pool.Values) l.Clear(); foreach (var p in old) all.Remove(p); }
        foreach (var p in old) p.Close();
    }

    private BrainHealth SetHealth(Failure why) => SetHealth(new BrainHealth(why.State, why.Message, why.Resets));

    private BrainHealth SetHealth(BrainHealth next)
    {
        // It works, but not as it should. Every answer that comes says "ready", and must not wipe that out.
        if (next.State == BrainState.Ready) next = next with { Message = watch.Doubt ?? "" };
        lock (gate)
        {
            if (disposed || health == next) return health;
            health = next;
        }
        Log.Info("claude", $"health: {next.State}");
        try { HealthChanged?.Invoke(next); } catch (Exception e) { Log.Error("claude health", e); }
        return next;
    }

    internal void Busy(BrainActivity what)
    {
        try { Activity?.Invoke(what); } catch (Exception e) { Log.Error("claude activity", e); }
    }

    internal void Bill(Tier tier, TurnUsage usage, bool newRequest)
    {
        ledger.Add(tier, usage, newRequest);
        Log.Info("claude", $"{tier}: first word {usage.FirstTextMs:0} ms, whole {usage.TotalMs:0} ms, {usage.Input + usage.CacheRead + usage.CacheWrite} in, {usage.Output} out");
        // Not on the thread that reads Claude's output.
        _ = Task.Run(() => { try { Used?.Invoke(usage); } catch (Exception e) { Log.Error("claude used", e); } });
    }

    private static async void Safely(Func<Task> work)
    {
        try { await work().ConfigureAwait(false); }
        catch (Exception e) when (e is TurnFailed or ObjectDisposedException or OperationCanceledException) { }
        catch (Exception e) { Log.Error("claude", e); }
    }

    /// <summary>Ends every process. Waits a second at most; they also leave by themselves when Cue is gone.</summary>
    public void Dispose()
    {
        List<ClaudeProcess> old;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            old = [.. all];
            all.Clear();
            coming.Clear();
            foreach (var l in pool.Values) l.Clear();
        }
        timer.Dispose();
        watch.Dispose();
        Task.WaitAll([.. old.Select(p => Task.Run(p.KillNow))], TimeSpan.FromSeconds(1));
        ledger.Flush();
    }
}
