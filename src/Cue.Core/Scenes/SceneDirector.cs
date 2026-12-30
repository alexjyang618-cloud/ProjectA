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
        /// <summary>So many looks in a row without any window of the scene, and it is over: half an hour of other work.</summary>
        public int GoneLooks { get; init; } = 6;
        /// <summary>The same while its windows wait minimised: the owner may well come back to them. Two hours.</summary>
        public int ParkedLooks { get; init; } = 24;
        /// <summary>The same after a night or a restart, when it was never seen since.</summary>
        public int UnseenLooks { get; init; } = 3;
        /// <summary>The PC slept this long: that was a night, not a lunch.</summary>
        public TimeSpan Night { get; init; } = TimeSpan.FromHours(4);
        /// <summary>A scene without windows cannot be told by them, so it ends after this time.</summary>
        public TimeSpan Empty { get; init; } = TimeSpan.FromHours(8);
    }

    /// <summary>What was on the desktop, and when.</summary>
    /// <param name="Night">A night had passed by then.</param>
    private sealed record Seen(IReadOnlyList<SceneItem> Items, DateTime At, bool Night);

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
        public Seen? Look { get; set; }
        /// <summary>The scene as it was when this visit began, or when the owner last saved it. What Cue writes by itself never costs this version.</summary>
        public Scene Start { get; set; } = new() { Name = name };
        /// <summary>The windows that showed the first parts of the scene, whatever they show now.</summary>
        public HashSet<long> Own { get; } = [];
        /// <summary>Cue put the windows up in this visit, so the host knows which they are.</summary>
        public bool Placed { get; init; }
        /// <summary>One of the scenes that come with Cue, not filled yet: other windows are no sign that it is over.</summary>
        public bool Blank { get; init; }
        /// <summary>The PC slept for a night since the scene was opened. It is followed as long as its windows are there, but nothing joins it by itself any more.</summary>
        public bool Slept { get; private set; }
        /// <summary>How many looks in a row found the owner at other work.</summary>
        public int Away { get; set; }
        /// <summary>At the wrap nothing of it was open any more, for a while already.</summary>
        public bool KeptOld { get; set; }
        public DateTime LastThere { get; private set; } = since;
        private TimeSpan there;
        private DateTime last = since;
        private TimeSpan booked;

        /// <summary>The owner was at work in the scene at this time.</summary>
        public void Here(DateTime at) { lock (this) { if (at > LastThere) LastThere = at; there = Spent; Away = 0; } }

        /// <summary>The time in the scene that is not in its file yet, without the other work since. Asking takes it.</summary>
        public TimeSpan TimeThere() { lock (this) { var t = there - booked; if (t <= TimeSpan.Zero) return TimeSpan.Zero; booked = there; return t; } }

        /// <summary>Called every minute, so that hours with the lid closed do not count as time in the scene.</summary>
        public void Tick(DateTime now, TimeSpan night)
        {
            lock (this)
            {
                var step = now - last;
                if (step >= night) { Slept = true; Sure = false; }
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
    internal void TickNow() => Here()?.Tick(clock.Now, Within.Night);
    /// <summary>The newest work that goes on after an answer (Claude's note). Tests wait for it.</summary>
    internal Task Background { get; private set; } = Task.CompletedTask;

    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Lock sessionLock = new();
    private Session? session;
    private bool restored;
    private Timer? minute;

    /// <summary>Another scene is open now, or none. From any thread.</summary>
    public event Action? Changed;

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
                    if (all.FirstOrDefault(x => x.Opened is { } o && Math.Abs((o - s.Opened).TotalSeconds) < 1) is { } renamed) s.Name = renamed.Name; else { Enter(null); MoodBackLater(); }
                }
                return session;
            }
            restored = true;
            // Cue was restarted (an update, a crash) in the middle of a scene: its windows are still there.
            var now = clock.Now;
            var open = store.All.Where(s => s.Opened is { } o && o <= now && now - o < (s.Items.Count == 0 ? Within.Empty : TimeSpan.FromHours(16)) && !(s.Wrapped >= o)).MaxBy(s => s.Opened);
            if (open is not null) Enter(new Session(open.Name, now, sure: false) { Opened = open.Opened!.Value, Start = open, Blank = Starters.Untouched(open) });
            // The scene was over before Cue came back. What its mood did is still there.
            else MoodBackLater();
            return session;
        }
    }

    private void Enter(Session? next)
    {
        lock (sessionLock)
        {
            restored = true;
            // Told on another thread: whoever listens may ask back or wait for the window.
            if (!ReferenceEquals(session, next)) _ = Task.Run(() => Quietly(() => Changed?.Invoke()));
            session = next;
            minute?.Dispose();
            var ticks = 0;
            minute = next is null ? null : new Timer(_ =>
            {
                next.Tick(clock.Now, Within.Night);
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
        if (!again) Enter(here = new Session(scene.Name, clock.Now, sure: true) { Up = false, Start = scene, Placed = true, Blank = Starters.Untouched(scene) });

        var items = SlotMath.Arrange(scene.Items, Extras?.Monitors ?? 1);
        // Stopped half way, the scene still has all its parts.
        here!.Missed = items;
        // The host notes which windows are there before the first new one opens, so clearing never touches those.
        var clear = Guard(() => host.ClearAsync(items, false, ct), Within.Clear, "clear", ct);
        // Music that plays already does not start over.
        var feel = again ? scene.Mood with { Music = "" } : scene.Mood;
        var mood = Guard(() => MoodAsync(feel, ct), Within.Clear, "mood", ct);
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
    private static StepResult Outcome(string did, int wanted, IEnumerable<StepResult> all)
    {
        var results = all.ToList();
        var bad = results.Where(r => !r.Ok).Select(Clause).Distinct().ToList();
        // It opened, but not quite as it was: a file from another folder.
        var other = results.Where(r => r is { Ok: true, Data.Length: > 0 }).Select(r => Titles.Plain(r.Data!).TrimEnd('.', ' ')).Distinct().ToList();
        if (other.Count > 0 && (bad.Count == 0 || bad.Count < wanted)) return StepResult.Did($"{did}, but {SceneItems.List([.. other, .. bad], 4)}");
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
        if (!store.Save(scene, before: same ? here!.Start : null)) return StepResult.Miss("The scene could not be written to the disk. Check that it is not full.");
        if (!same) { Enter(here = new Session(scene.Name, now, sure: true)); await MoodBackAsync(); }
        // From now on the scene is what the owner just saved.
        here!.Start = scene; here.Missed = []; here.Look = null; here.Sure = true; here.Here(now);
        Learn(here, seen);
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
            var visit = here ?? new Session(scene.Name, clock.Now, sure: false) { Start = scene };
            var (saved, note, others) = await RememberAsync(visit, Now(seen, visit), Why.Asked, ct);
            if (saved is null) return StepResult.Miss("The scene could not be written to the disk, so its windows were left open.");
            var mood = Task.CompletedTask;
            if (here is not null) { Enter(null); mood = MoodBackAsync(); }
            // Closing is only for the scene's own windows. Minimising can take everything: that is what a clean desktop is.
            // Without a list of what is whose, nothing is closed.
            var closing = close && seen is not null;
            await Guard(() => host.ClearAsync(closing ? others : [], closing, ct), Within.Clear, "clear", ct);
            await mood;
            BriefLater(saved, note);
            Log.Info("scenes", $"wrapped, {saved.Items.Count} parts");
            var spent = note.ThisTime < TimeSpan.FromMinutes(1) ? "" : $" after {LeftOff.Span(note.ThisTime)}";
            return StepResult.Did($"{(closing ? "closed" : "put away")} the scene \"{Titles.Short(scene.Name)}\"{spent}{SceneItems.LostTabs([], saved.Items)}" + (visit.KeptOld ? ", but kept it as it was, because none of its windows were open" : ""));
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
            if (Here() is { } here && SceneNames.Same(here.Name, scene.Name)) { Enter(null); MoodBackLater(); }
            return Task.FromResult(StepResult.Did($"deleted the scene \"{Titles.Short(scene.Name)}\""));
        }, ct);
    }

    /// <summary>The owner goes on to another scene without a wrap: the old one is remembered all the same.</summary>
    private async Task LeaveAsync(Session old, CancellationToken ct)
    {
        var seen = Now(await CaptureAsync(Within.Leave, ct), old) ?? old.Look;
        await RememberAsync(old, seen, Why.Leaving, ct);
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
                here.Tick(clock.Now, Within.Night);
                var before = here.Look;
                here.Look = Now(seen, here);
                if (before is not null) await RememberAsync(here, before, Why.GoesOn, CancellationToken.None);
                if (Over(here, here.Look!)) await EndAsync(here);
            }
            finally { gate.Release(); }
        }
        catch (Exception e) { Log.Error("scenes keep up", e); }
    }

    /// <summary>Only the times: the windows now belong to another scene.</summary>
    private void Stop(Session old)
    {
        old.Tick(clock.Now, Within.Night);
        if (store.Get(old.Name) is { } s) store.Save(s with { Wrapped = clock.Now, TimeSpent = s.TimeSpent + old.NewTime() }, keepBackup: true);
    }

    /// <summary>Brings the saved scene up to date with what is on the desktop, with a note where the owner stopped. Scene is null when the disk refused.</summary>
    private async Task<(Scene? Scene, SceneBrief Note, IReadOnlyList<SceneItem> Others)> RememberAsync(Session here, Seen? look, Why why, CancellationToken ct)
    {
        var now = clock.Now;
        here.Tick(now, Within.Night);
        var (seen, goesOn, asked) = (look?.Items, why == Why.GoesOn, why == Why.Asked);
        var scene = store.Get(here.Name) ?? new Scene { Name = here.Name };
        var whose = look is null ? Whose.Scene : Judge(here, look.Items);
        var elsewhere = whose is Whose.Parked or Whose.Gone;
        // Gone on to the next scene before Cue ever looked: the windows were exchanged in this visit, and the owner did that in the scene.
        if (why == Why.Leaving && elsewhere && here.Away == 0 && here.LastThere == here.Since) asked = true;
        // What nobody asked for never lets other work into the scene. A wrap does as it is told, except when the scene was left long before.
        var closed = !asked && (whose is Whose.Crowded or Whose.Moved || elsewhere || look is { Night: true } || scene.Items.Count == 0);
        here.KeptOld = asked && elsewhere && !here.Blank && here.Away >= 2;
        var leave = here.KeptOld || !asked && (elsewhere || whose == Whose.Moved);
        if (look is not null && !elsewhere) here.Here(look.At);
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
            if (before is not null && before.Monitor >= monitors) item = item with { Monitor = before.Monitor, Place = before.Place, Slot = before.Slot, Minimized = before.Minimized };
            var mine = before is not null || !ReferenceEquals(item, raw) || here.Own.Contains(raw.Window);
            if (mine) known++;
            // A minimised window that was never part of the scene is other work that waits there.
            if ((raw.Minimized && !mine) || SceneItems.IsNoise(raw) || closed && !mine) others.Add(raw);
            else part.Add(item);
        }
        var items = SceneItems.Tidy(part).ToList();
        // Everything was minimised first (Win+D) and then wrapped: that says nothing about how the scene should look.
        if (items.Count > 0 && items.All(i => i.Minimized)) items = [.. items.Select(i => i with { Minimized = false })];
        // Counted before the parts that did not open are put back: they alone are not what the scene looks like now.
        var none = items.Count == 0;
        items.AddRange(here.Missed.Where(m => !items.Any(i => SceneItems.Same(i, m))));
        // Among many other windows a part that is not there was more likely lost in them than given up.
        if (!asked && whose == Whose.Crowded) items.AddRange(missing.Where(m => !items.Any(i => SceneItems.Same(i, m))).Take(Math.Max(0, scene.Items.Count - items.Count)).ToList());
        // Nothing open, or after a restart nothing that Cue knows, or stopped a moment after it began, with the windows of
        // the scene before still there: keep the scene as it was.
        var strange = !here.Sure && known == 0 && scene.Items.Count > 0;
        var keep = none || strange || leave || (!here.Up && here.Spent < TimeSpan.FromMinutes(2));
        if (keep) others = [.. seen ?? []];
        // A look from the evening before says nothing about this morning.
        if (known > 0 && (look is null || look.Night == here.Slept)) here.Sure = true;
        var final = keep ? scene.Items : items;
        var touched = await FileTimesAsync(final, ct);
        var written = LeftOff.Write(final, touched, here.Since);
        Scene? updated = scene;
        if (!goesOn || !keep)
        {
            // Not at work in it since the restart: that time is not the scene's.
            var spent = strange ? TimeSpan.Zero : elsewhere && !asked ? here.TimeThere() : here.NewTime();
            // Where nothing new was seen, the note from the last time still says more than a list of windows.
            updated = scene with { Items = final, LeftOff = written.Length == 0 || keep && scene.LeftOff.Length > 0 ? scene.LeftOff : written, TimeSpent = scene.TimeSpent + spent };
            // Written the morning after, it is still from the evening before.
            updated = goesOn ? updated with { Seen = now - look!.At > TimeSpan.FromHours(1) ? look.At : now } : updated with { Wrapped = now };
            if (!store.Save(updated, before: here.Start)) updated = null;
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
