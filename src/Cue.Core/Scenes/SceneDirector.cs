namespace Cue.Core.Scenes;

/// <summary>
/// Runs scenes. Open: the title card at once, then everything at the same time. Wrap: remember what is there and where
/// the owner stopped, then put it away. One scene is worked on at a time. Building new ones live is in the other half of
/// this class (SceneDirector.Staging.cs).
/// </summary>
/// <param name="brief">Asks Claude for the "where you left off" note. Without it, or when it is slow or fails, Cue writes the note itself.</param>
public sealed partial class SceneDirector(SceneStore store, ISceneHost host, IStage stage, IClock clock, Func<Settings> settings, Func<SceneBrief, CancellationToken, Task<string>>? brief = null)
    : ISceneRunner, IDisposable
{
    /// <summary>Every wait has a limit. Tests make them short.</summary>
    internal sealed record Limits
    {
        public TimeSpan Busy { get; init; } = TimeSpan.FromSeconds(4);
        public TimeSpan Capture { get; init; } = TimeSpan.FromSeconds(5);
        /// <summary>Remembering the old scene while the owner waits for the new one.</summary>
        public TimeSpan Leave { get; init; } = TimeSpan.FromSeconds(1.5);
        public TimeSpan Place { get; init; } = TimeSpan.FromSeconds(14);
        public TimeSpan Clear { get; init; } = TimeSpan.FromSeconds(4);
        public TimeSpan Finish { get; init; } = TimeSpan.FromSeconds(2);
        public TimeSpan FileTimes { get; init; } = TimeSpan.FromMilliseconds(500);
        public TimeSpan Brief { get; init; } = TimeSpan.FromSeconds(20);
        /// <summary>How often the open scene is brought up to date without being asked.</summary>
        public int KeepUpMinutes { get; init; } = 5;
    }

    /// <summary>The scene that is open now.</summary>
    private sealed class Session(string name, DateTime since, bool sure)
    {
        public string Name { get; set; } = name;
        public DateTime Since { get; } = since;
        /// <summary>What the scene's file says about this visit: it finds the scene again when the owner gives it another name.</summary>
        public DateTime Opened { get; init; } = since;
        /// <summary>False when Cue only believes the scene is open, because it was when Cue last ran.</summary>
        public bool Sure { get; set; } = sure;
        public TimeSpan Spent { get; private set; }
        /// <summary>Parts that are not open this time: they failed, or the owner stopped Cue half way. They stay in the scene.</summary>
        public IReadOnlyList<SceneItem> Missed { get; set; } = [];
        /// <summary>False until everything was tried once. Until then the desktop may still be the one from before.</summary>
        public bool Up { get; set; } = true;
        /// <summary>What was open at the last look, not on disk yet.</summary>
        public IReadOnlyList<SceneItem>? Look { get; set; }
        private DateTime last = since;
        private TimeSpan booked;

        /// <summary>Called every minute, so that hours with the lid closed do not count as time in the scene.</summary>
        public void Tick(DateTime now)
        {
            lock (this)
            {
                var step = now - last;
                if (step > TimeSpan.Zero) Spent += step < TimeSpan.FromMinutes(3) ? step : TimeSpan.FromMinutes(1);
                last = now;
            }
        }

        /// <summary>The time that is not in the scene's file yet. Asking takes it.</summary>
        public TimeSpan NewTime()
        {
            lock (this) { var t = Spent - booked; booked = Spent; return t; }
        }
    }

    internal Limits Within { get; init; } = new();
    internal void TickNow() => Here()?.Tick(clock.Now);
    /// <summary>The newest work that goes on after an answer (Claude's note). Tests wait for it.</summary>
    internal Task Background { get; private set; } = Task.CompletedTask;

    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Lock sessionLock = new();
    private Session? session;
    private bool restored;
    private Timer? minute;

    public IReadOnlyList<string> Names => store.Names;

    public string? Current => Here()?.Name;

    private Session? Here()
    {
        lock (sessionLock)
        {
            if (restored)
            {
                // Renamed or deleted meanwhile, in the settings or by hand. Under the old name it must not come back.
                if (session is { } s && store.All is var all && !all.Any(x => SceneNames.Same(x.Name, s.Name)))
                {
                    if (all.FirstOrDefault(x => x.Opened is { } o && Math.Abs((o - s.Opened).TotalSeconds) < 1) is { } renamed) s.Name = renamed.Name; else Enter(null);
                }
                return session;
            }
            restored = true;
            // Cue was restarted (an update, a crash) in the middle of a scene: its windows are still there.
            var now = clock.Now;
            var open = store.All.Where(s => s.Opened is { } o && o <= now && now - o < TimeSpan.FromHours(16) && !(s.Wrapped >= o)).MaxBy(s => s.Opened);
            if (open is not null) Enter(new Session(open.Name, now, sure: false) { Opened = open.Opened!.Value });
            return session;
        }
    }

    private void Enter(Session? next)
    {
        lock (sessionLock)
        {
            restored = true;
            session = next;
            minute?.Dispose();
            var ticks = 0;
            minute = next is null ? null : new Timer(_ =>
            {
                next.Tick(clock.Now);
                if (Interlocked.Increment(ref ticks) % Within.KeepUpMinutes == 0) _ = KeepUpAsync();
            }, null, 60_000, 60_000);
        }
    }

    // ---- open ------------------------------------------------------------------------------------------------------------

    public Task<StepResult> OpenAsync(string name, CancellationToken ct)
    {
        var match = store.Find(name);
        if (match.Scene is not { } scene) return Task.FromResult(StepResult.Miss(Unknown(name, match.Close)));
        // Before anything else: the owner sees at once that it works.
        // Asked again within a visit there is nothing to remind of. After a night with the lid closed there is.
        var visiting = Here() is { Sure: true, Up: true } here && SceneNames.Same(here.Name, scene.Name) && clock.Now - LeftOff.Last(scene) < TimeSpan.FromHours(2);
        var line = visiting ? "Everything back in its place." : LeftOff.OnCard(scene, clock.Now);
        Quietly(() => stage.Title(new TitleCard(scene.Name, line, Accents.For(scene))));
        return Alone(() => OpenAsync(scene, ct), ct);
    }

    private async Task<StepResult> OpenAsync(Scene scene, CancellationToken ct)
    {
        Abandon();
        var line = $"Setting up {scene.Name}";
        var began = Environment.TickCount64;
        Progress(line, 0, []);
        // Asked for the scene that is open already: put everything back in its place, and the visit goes on.
        var here = Here();
        var same = here is not null && SceneNames.Same(here.Name, scene.Name);
        var again = same && here is { Sure: true, Up: true };
        if (here is not null && !same) await LeaveAsync(here, ct);
        // It may have been wrapped or saved again while this request waited for its turn.
        scene = store.Get(scene.Name) ?? scene;
        if (!again) Enter(here = new Session(scene.Name, clock.Now, sure: true) { Up = false });

        var items = SlotMath.Arrange(scene.Items, Extras?.Monitors ?? 1);
        // Stopped half way, the scene still has all its parts.
        here!.Missed = items;
        // The host notes which windows are there before the first new one opens, so clearing never touches those.
        var clear = Guard(() => host.ClearAsync(items, false, ct), Within.Clear, "clear", ct);
        // Music that plays already does not start over.
        var feel = again ? scene.Mood with { Music = "" } : scene.Mood;
        var mood = Guard(() => host.SetMoodAsync(feel, ct), Within.Clear, "mood", ct);
        var placing = PlaceAllAsync(line, items, ct);
        if (!again) store.Save((store.Get(scene.Name) ?? scene) with { Opened = here.Since, TimesOpened = scene.TimesOpened + 1 }, keepBackup: true);
        var placed = await placing;
        await Task.WhenAll(clear, mood);
        var good = placed.Where(p => p.Result.Ok).Select(p => p.Item).ToList();
        here.Missed = [.. placed.Where(p => !p.Result.Ok).Select(p => p.Item)];
        here.Up = true;
        await FinishAsync(good, ct);
        Log.Info("scenes", $"opened, {good.Count} of {items.Count} parts in {Environment.TickCount64 - began} ms");
        return Outcome($"opened the scene \"{Titles.Short(scene.Name)}\"", items.Count, placed.Select(p => p.Result));
    }

    /// <summary>Everything at the same time, with the progress on the stage.</summary>
    private async Task<IReadOnlyList<(SceneItem Item, StepResult Result)>> PlaceAllAsync(string line, IReadOnlyList<SceneItem> items, CancellationToken ct)
    {
        var trail = new List<string>();
        async Task<(SceneItem, StepResult)> One(SceneItem item)
        {
            var r = await PlaceAsync(item, ct);
            // Shown inside the lock, so that an earlier step never appears after a later one. Nobody else can hold this lock.
            lock (trail)
            {
                trail.Add(r.Ok ? SceneItems.Name(item) : Clause(r));
                Progress(line, (double)trail.Count / items.Count, [.. trail]);
            }
            return (item, r);
        }
        return await Task.WhenAll(items.Select(One));
    }

    private async Task<StepResult> PlaceAsync(SceneItem item, CancellationToken ct)
    {
        var r = await Guard(() => host.PlaceAsync(item, ct), Within.Place, StepResult.Miss($"{SceneItems.Name(item)} did not open in time"), StepResult.Miss($"{SceneItems.Name(item)} could not be opened"), "place", ct);
        return r ?? StepResult.Miss($"{SceneItems.Name(item)} could not be opened");
    }

    private ISceneHostExtras? Extras => host as ISceneHostExtras;

    private Task FinishAsync(IReadOnlyList<SceneItem> placed, CancellationToken ct) =>
        placed.Count == 0 || Extras is not { } extras ? Task.CompletedTask : Guard(() => extras.FinishAsync(placed, ct), Within.Finish, "finish", ct);

    /// <summary>One line that says what worked and, in plain words, what did not.</summary>
    private static StepResult Outcome(string did, int wanted, IEnumerable<StepResult> results)
    {
        var bad = results.Where(r => !r.Ok).Select(Clause).Distinct().ToList();
        if (bad.Count == 0) return StepResult.Did(did);
        var but = SceneItems.List(bad, 4);
        return bad.Count >= wanted && wanted > 0 ? StepResult.Miss(Sentence(but)) : StepResult.Did($"{did}, but {but}");
    }

    private static string Clause(StepResult r) => Titles.Plain(r.Fact).TrimEnd('.', ' ');
    private static string Sentence(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..] + ".";

    // ---- save, wrap, delete ----------------------------------------------------------------------------------------------

    public Task<StepResult> SaveAsync(string name, CancellationToken ct) => Alone(async () =>
    {
        Progress("Remembering this desktop", null, []);
        var seen = await CaptureAsync(Within.Capture, ct);
        if (seen is null) return StepResult.Miss("The windows could not be read just now. Try again.");
        seen = [.. seen.Select(OneWindow.Whole)];
        var items = SceneItems.Tidy(seen.Where(i => !i.Minimized));
        if (items.Count == 0) return StepResult.Miss("Nothing is open that a scene could remember.");
        // After a restart of the PC the last scene only seems to be open. Then this desktop is not its new version.
        var here = Here() is { } h && (h.Sure || store.Get(h.Name)?.Items.Any(i => items.Any(o => SceneItems.Same(i, o))) == true) ? h : null;
        // "Save this" inside a scene updates that scene; anywhere else it gets a name from what is open.
        var wanted = name.Trim().Length > 0 ? SceneNames.Nice(name) : here?.Name ?? store.FreeName(SceneNames.FromItems(items));
        var before = store.Get(wanted);
        if (here is not null && !SceneNames.Same(here.Name, wanted)) Stop(here);
        var now = clock.Now;
        var same = here is not null && SceneNames.Same(here.Name, wanted);
        var scene = (before ?? new Scene { Name = wanted }) with
        {
            Items = [.. items.Select(i => before?.Items.FirstOrDefault(b => SceneItems.Same(b, i)) is { } b ? SceneItems.Enrich(i, b) : i)],
            // The old note was about the windows before. Without one the title card says what is in the scene.
            LeftOff = "",
            Opened = same ? before?.Opened ?? now : now, TimesOpened = Math.Max(1, (before?.TimesOpened ?? 0) + (same ? 0 : 1)),
        };
        if (!store.Save(scene)) return StepResult.Miss("The scene could not be written to the disk. Check that it is not full.");
        if (!same) Enter(new Session(scene.Name, now, sure: true));
        return StepResult.Did($"{(before is null ? "saved the scene" : "updated the scene")} \"{Titles.Short(scene.Name)}\" with {SceneItems.List(items.Select(SceneItems.Name))}{SceneItems.LostTabs(seen.Where(i => !i.Minimized), scene.Items)}");
    }, ct);

    public const string NoScene = "No scene is open. To keep this desktop as one, say \"save this as\" and a name.";

    public Task<StepResult> WrapAsync(string name, CancellationToken ct) => WrapAsync(name, false, ct);

    /// <param name="close">Close the scene's windows instead of minimising them. Windows with unsaved work still ask.</param>
    public Task<StepResult> WrapAsync(string name, bool close, CancellationToken ct)
    {
        Scene? scene;
        if (name.Trim().Length == 0)
        {
            if (Here() is not { } open || (scene = store.Get(open.Name)) is null)
                return Task.FromResult(StepResult.Miss(NoScene));
        }
        else
        {
            var match = store.Find(name);
            if ((scene = match.Scene) is null) return Task.FromResult(StepResult.Miss(Unknown(name, match.Close)));
        }
        return Alone(async () =>
        {
            Abandon();
            Progress($"Putting {scene.Name} away", null, []);
            var here = Here() is { } s && SceneNames.Same(s.Name, scene.Name) ? s : null;
            var seen = await CaptureAsync(Within.Capture, ct);
            // Opened by hand, not by Cue: then only what is known to belong to it may change it.
            var (saved, note, others) = await RememberAsync(here ?? new Session(scene.Name, clock.Now, sure: false), seen, false, ct);
            if (saved is null) return StepResult.Miss("The scene could not be written to the disk, so its windows were left open.");
            if (here is not null) Enter(null);
            // Closing is only for the scene's own windows. Minimising can take everything: that is what a clean desktop is.
            // Without a list of what is whose, nothing is closed.
            var closing = close && seen is not null;
            await Guard(() => host.ClearAsync(closing ? others : [], closing, ct), Within.Clear, "clear", ct);
            BriefLater(saved, note);
            Log.Info("scenes", $"wrapped, {saved.Items.Count} parts");
            var spent = note.ThisTime < TimeSpan.FromMinutes(1) ? "" : $" after {LeftOff.Span(note.ThisTime)}";
            return StepResult.Did($"{(closing ? "closed" : "put away")} the scene \"{Titles.Short(scene.Name)}\"{spent}{SceneItems.LostTabs([], saved.Items)}");
        }, ct);
    }

    public Task<StepResult> DeleteAsync(string name, CancellationToken ct)
    {
        var match = store.Find(name);
        if (match.Scene is not { } scene) return Task.FromResult(StepResult.Miss(Unknown(name, match.Close)));
        // Opening the wrong scene costs nothing. Deleting needs the right name.
        if (SceneNames.Score(name, scene.Name) < 0.9) return Task.FromResult(StepResult.Miss($"There is no scene called \"{Titles.Short(name)}\". Say \"delete {scene.Name}\" if you mean that one."));
        return Alone(() =>
        {
            if (!store.Delete(scene.Name)) return Task.FromResult(StepResult.Miss($"The scene \"{Titles.Short(scene.Name)}\" could not be deleted."));
            if (Here() is { } here && SceneNames.Same(here.Name, scene.Name)) Enter(null);
            return Task.FromResult(StepResult.Did($"deleted the scene \"{Titles.Short(scene.Name)}\""));
        }, ct);
    }

    /// <summary>The owner goes on to another scene without a wrap: the old one is remembered all the same.</summary>
    private async Task LeaveAsync(Session old, CancellationToken ct)
    {
        var seen = await CaptureAsync(Within.Leave, ct) ?? old.Look;
        await RememberAsync(old, seen, false, ct);
        Enter(null);
    }

    /// <summary>
    /// Brings the open scene up to date without a word: most owners close the lid instead of saying "that's a wrap". Each look
    /// is written one round later, so that a PC that is shutting down and closing its windows never empties a scene.
    /// </summary>
    internal async Task KeepUpAsync()
    {
        try
        {
            if (Here() is not { Up: true } here || Volatile.Read(ref build) is not null) return;
            var seen = await CaptureAsync(Within.Capture, CancellationToken.None);
            // Whatever the owner asks for goes first; the next round comes soon.
            if (seen is null || !gate.Wait(0)) return;
            try
            {
                if (!ReferenceEquals(here, Here())) return;
                var before = here.Look;
                here.Look = seen;
                if (before is not null) await RememberAsync(here, before, true, CancellationToken.None);
            }
            finally { gate.Release(); }
        }
        catch (Exception e) { Log.Error("scenes keep up", e); }
    }

    /// <summary>Only the times: the windows now belong to another scene.</summary>
    private void Stop(Session old)
    {
        old.Tick(clock.Now);
        if (store.Get(old.Name) is { } s) store.Save(s with { Wrapped = clock.Now, TimeSpent = s.TimeSpent + old.NewTime() }, keepBackup: true);
    }

    /// <summary>Brings the saved scene up to date with what is on the desktop, with a note where the owner stopped. Scene is null when the disk refused.</summary>
    /// <param name="goesOn">The visit is not over; this is only so that nothing is lost.</param>
    private async Task<(Scene? Scene, SceneBrief Note, IReadOnlyList<SceneItem> Others)> RememberAsync(Session here, IReadOnlyList<SceneItem>? seen, bool goesOn, CancellationToken ct)
    {
        var now = clock.Now;
        here.Tick(now);
        var scene = store.Get(here.Name) ?? new Scene { Name = here.Name };
        var part = new List<SceneItem>();
        var others = new List<SceneItem>();
        var known = 0;
        var monitors = Extras?.Monitors ?? int.MaxValue;
        var missing = scene.Items.Where(s => !(seen ?? []).Any(r => SceneItems.Same(s, r))).ToList();
        foreach (var raw in seen ?? [])
        {
            var before = scene.Items.FirstOrDefault(s => SceneItems.Same(s, raw));
            var item = before is not null ? SceneItems.Enrich(raw, before) : SceneItems.Behind(raw, scene.Items) ?? SceneItems.Unread(raw, missing) ?? raw;
            // Its monitor is at home, and the laptop is not: that is where it belongs again next time.
            if (before is not null && before.Monitor >= monitors) item = item with { Monitor = before.Monitor, Place = before.Place, Slot = before.Slot };
            var mine = before is not null || !ReferenceEquals(item, raw);
            if (mine) known++;
            // A minimised window that was never part of the scene is other work that waits there.
            if ((raw.Minimized && !mine) || SceneItems.IsNoise(raw)) others.Add(raw);
            else part.Add(item);
        }
        var items = SceneItems.Tidy(part).ToList();
        // Everything was minimised first (Win+D) and then wrapped: that says nothing about how the scene should look.
        if (items.Count > 0 && items.All(i => i.Minimized)) items = [.. items.Select(i => i with { Minimized = false })];
        items.AddRange(here.Missed.Where(m => !items.Any(i => SceneItems.Same(i, m))));
        // Nothing open, or after a restart nothing that Cue knows, or stopped a moment after it began, with the windows of
        // the scene before still there: keep the scene as it was.
        var strange = !here.Sure && known == 0 && scene.Items.Count > 0;
        var keep = items.Count == 0 || strange || (!here.Up && here.Spent < TimeSpan.FromMinutes(2));
        if (keep) others = [.. seen ?? []];
        if (known > 0) here.Sure = true;
        var final = keep ? scene.Items : items;
        var touched = await FileTimesAsync(final, ct);
        var written = LeftOff.Write(final, touched, here.Since);
        Scene? updated = scene;
        if (!goesOn || !keep)
        {
            // Not at work in it since the restart: that time is not the scene's.
            var spent = strange ? TimeSpan.Zero : here.NewTime();
            // Where nothing new was seen, the note from the last time still says more than a list of windows.
            updated = scene with { Items = final, LeftOff = written.Length == 0 || keep && scene.LeftOff.Length > 0 ? scene.LeftOff : written, TimeSpent = scene.TimeSpent + spent };
            updated = goesOn ? updated with { Seen = now } : updated with { Wrapped = now };
            if (!store.Save(updated, keepBackup: goesOn)) updated = null;
        }
        return (updated, LeftOff.Brief((updated ?? scene) with { LeftOff = scene.LeftOff }, final, touched, now, here.Spent), others);
    }

    private async Task<IReadOnlyList<SceneItem>?> CaptureAsync(TimeSpan most, CancellationToken ct) =>
        await Guard<IReadOnlyList<SceneItem>?>(async () => await host.CaptureAsync(ct), most, null, null, "capture", ct);

    /// <summary>When each file was last saved. A file on a sleeping disk or a slow network is left out.</summary>
    private async Task<IReadOnlyDictionary<string, DateTime>> FileTimesAsync(IReadOnlyList<SceneItem> items, CancellationToken ct)
    {
        var found = new System.Collections.Concurrent.ConcurrentDictionary<string, DateTime>();
        await Guard(() => Task.WhenAll(items.Where(i => i.Kind == PutKind.File).Select(i => Task.Run(() =>
        {
            try { if (File.Exists(i.What)) found[i.What] = File.GetLastWriteTime(i.What); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        }, ct))), Within.FileTimes, "file times", ct);
        return new Dictionary<string, DateTime>(found);
    }

    private void BriefLater(Scene saved, SceneBrief note)
    {
        // The owner asked to save usage; Cue's own note is good enough.
        if (brief is null || note.Items.Count == 0 || settings().Power.Equals("saver", StringComparison.OrdinalIgnoreCase)) return;
        Background = Task.Run(async () =>
        {
            try
            {
                using var cts = new CancellationTokenSource(Within.Brief);
                var text = LeftOff.Clean(await brief(note, cts.Token).WaitAsync(cts.Token));
                // Opened or wrapped again in the meantime, or edited by hand: then this note is old.
                if (text.Length > 0 && store.Get(saved.Name) is { } now && now.LeftOff == saved.LeftOff && !(now.Opened > saved.Wrapped)) store.Save(now with { LeftOff = text }, keepBackup: true);
            }
            catch (Exception e) { Log.Error("scenes note", e); }
        });
    }

    // ---- telling ---------------------------------------------------------------------------------------------------------

    public string Recall(string name)
    {
        var scene = name.Trim().Length > 0 ? store.Find(name).Scene : store.All.FirstOrDefault(s => LeftOff.Last(s) is not null);
        if (scene is null) return "";
        var told = LeftOff.Tell(scene, clock.Now, IsOpen(scene));
        return name.Trim().Length > 0 ? told : $"{scene.Name}: {told}";
    }

    public string RecallAll()
    {
        var all = store.All;
        var lines = all.Take(8).Select(s => $"**{Titles.Short(s.Name)}**: {LeftOff.Tell(s, clock.Now, IsOpen(s))}");
        return string.Join('\n', all.Count > 8 ? lines.Append($"And {all.Count - 8} more.") : lines);
    }

    private bool IsOpen(Scene s) => Here() is { Sure: true } here && SceneNames.Same(here.Name, s.Name);

    // ---- helpers ---------------------------------------------------------------------------------------------------------

    private string Unknown(string name, IReadOnlyList<string> close)
    {
        if (close.Count > 1) return $"Did you mean {string.Join(", ", close.Take(close.Count - 1))} or {close[^1]}?";
        var names = Names;
        return $"There is no scene called \"{Titles.Short(name)}\"." + (close.Count == 1 ? $" Did you mean {close[0]}?" : names.Count == 0 ? "" : $" You have {SceneItems.List(names, 5)}.");
    }

    private void Progress(string line, double? done, IReadOnlyList<string> trail) =>
        Quietly(() => stage.Render(new Show { Mode = Mode.Acting, Doing = Doing.Scene, Line = line, Progress = done, Trail = trail }));

    private static void Quietly(Action show)
    {
        try { show(); } catch (Exception e) { Log.Error("scenes stage", e); }
    }

    /// <summary>One scene at a time, off the caller's thread, and a cancelled request returns at once.</summary>
    private async Task<StepResult> Alone(Func<Task<StepResult>> work, CancellationToken ct)
    {
        if (!await gate.WaitAsync(Within.Busy, ct).ConfigureAwait(false)) return StepResult.Miss("Cue is still busy with the last scene. Try again in a moment.");
        try { return await Task.Run(work, ct).ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    /// <summary>Calls the host with a time limit. A host that fails or hangs costs that one part, never the scene.</summary>
    private static async Task<T> Guard<T>(Func<Task<T>> call, TimeSpan most, T late, T failed, string what, CancellationToken ct)
    {
        Task<T>? task = null;
        try { return await (task = call()).WaitAsync(most, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { Forget(task); throw; }
        catch (TimeoutException) when (task is { IsCompleted: false }) { Forget(task); Log.Info("scenes " + what, "took too long"); return late; }
        catch (Exception e) { Log.Error("scenes " + what, e); return failed; }
    }

    private static Task Guard(Func<Task> call, TimeSpan most, string what, CancellationToken ct) =>
        Guard(async () => { await call().ConfigureAwait(false); return true; }, most, false, false, what, ct);

    /// <summary>Nobody waits for it any more; its error must not come back later.</summary>
    private static void Forget(Task? task) => task?.ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    public void Dispose()
    {
        Abandon();
        lock (sessionLock) { minute?.Dispose(); minute = null; }
    }
}
