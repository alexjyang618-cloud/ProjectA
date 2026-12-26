namespace Cue.Core.Scenes;

/// <summary>
/// A new scene, built while Claude is still writing it. Every put starts to open at once. Places are worked out again
/// after each one, so clashing slots end up side by side: a window that is already there glides over.
/// </summary>
public sealed partial class SceneDirector
{
    private sealed class Part(SceneItem item)
    {
        public SceneItem Item { get; } = item;
        public (int Monitor, Box Place) Want { get; set; }
        public (int Monitor, Box Place)? At { get; set; }
        public StepResult? Result { get; set; }
        public Task? Work { get; set; }
    }

    private sealed class Build(string name)
    {
        public string Name { get; } = name;
        public CancellationTokenSource Stop { get; } = new();
        public List<Part> Parts { get; } = [];
        public List<string> Problems { get; } = [];
        /// <summary>The old scene is remembered and the desktop is being cleared. Starts with the first put.</summary>
        public Task? Ready { get; set; }
        public Task Clearing { get; set; } = Task.CompletedTask;
        /// <summary>Held while the progress is shown, so that steps appear in order. Only this scene's own work takes it.</summary>
        public Lock Showing { get; } = new();
    }

    /// <summary>Windows on the main screen before the next one goes to a second screen, if there is one.</summary>
    private const int MainScreen = 4;

    private readonly Lock buildLock = new();
    private Build? build;

    // The stage is never called inside buildLock: it may wait for the UI thread, and the UI thread may be in Abandon.
    public void Stage(string name)
    {
        var b = new Build(store.FreeName(SceneNames.Nice(name)));
        lock (buildLock) { Abandon(); build = b; }
        Announce(b);
    }

    private void Announce(Build b)
    {
        Quietly(() => stage.Title(new TitleCard(b.Name, "New scene", Accents.For(b.Name))));
        Progress($"Setting up {b.Name}", 0, []);
    }

    public void Put(Step.Put put)
    {
        // Claude forgot the stage line: that is no reason to lose the windows.
        bool forgot;
        lock (buildLock) forgot = build is null;
        if (forgot) Stage("Untitled");
        lock (buildLock)
        {
            if (build is not { } b) return;
            if (SceneItems.From(put, out var problem) is not { } item) { b.Problems.Add(problem); return; }
            if (b.Parts.Any(p => SceneItems.Same(p.Item, item))) return;
            if (b.Parts.Count >= SceneItems.Most) { b.Problems.Add($"{SceneItems.Name(item)} was one window too many"); return; }
            b.Parts.Add(new Part(item));
            LayOut(b);
        }
    }

    /// <summary>Works out where everything goes and sends each part there that is not on its way already. What failed leaves no hole.</summary>
    private void LayOut(Build b)
    {
        var parts = b.Parts.Where(p => !SceneItems.Failed(p.Result)).ToList();
        var slots = parts.Select(p => p.Item.Slot).ToList();
        var main = slots.Count > MainScreen && (Extras?.Monitors ?? 1) > 1 ? MainScreen : slots.Count;
        var places = SlotMath.Arrange([.. slots.Take(main)]).Select(p => (0, p)).Concat(SlotMath.Arrange([.. slots.Skip(main)]).Select(p => (1, p))).ToList();
        for (int i = 0; i < places.Count; i++) parts[i].Want = places[i];
        b.Ready ??= Task.Run(() => MakeRoomAsync(b));
        foreach (var p in parts.Where(p => p.Work is null && p.At != p.Want && p.Result is not { Ok: false })) p.Work = Task.Run(() => OpenPartAsync(b, p));
    }

    private async Task MakeRoomAsync(Build b)
    {
        var ct = b.Stop.Token;
        if (!await gate.WaitAsync(Within.Busy, ct)) return;
        try
        {
            if (Here() is { } old) await LeaveAsync(old, ct);
            await MoodBackAsync();
            IReadOnlyList<SceneItem> keep;
            lock (buildLock) keep = [.. b.Parts.Select(p => p.Item)];
            b.Clearing = Guard(() => host.ClearAsync(keep, false, ct), Within.Clear, "clear", ct);
        }
        finally { gate.Release(); }
    }

    private async Task OpenPartAsync(Build b, Part p)
    {
        try
        {
            if (b.Ready is { } ready) await ready;
            for (int moves = 0; ; moves++)
            {
                (int Monitor, Box Place) want;
                lock (buildLock) want = p.Want;
                var r = await PlaceAsync(Placed(p, want), b.Stop.Token);
                lock (buildLock)
                {
                    if (!ReferenceEquals(build, b)) { p.Work = null; return; }
                    // It is open; a move that did not work does not make it a failure.
                    if (p.Result is not { Ok: true }) p.Result = r;
                    p.At = want;
                }
                lock (b.Showing)
                {
                    string[] trail;
                    int all;
                    lock (buildLock) (trail, all) = ([.. b.Parts.Where(x => x.Result is not null).Select(x => x.Result!.Ok ? SceneItems.Name(x.Item) : Clause(x.Result))], b.Parts.Count);
                    // Not quite full before the curtain: Claude may still add something.
                    Progress($"Setting up {b.Name}", trail.Length / (all + 1.0), trail);
                }
                lock (buildLock) if (!r.Ok || p.Want == want || moves >= 8) { p.Work = null; return; }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error("scenes part", e); }
        lock (buildLock) { p.Result ??= StepResult.Miss($"{SceneItems.Name(p.Item)} could not be opened"); p.Work = null; }
    }

    private static SceneItem Placed(Part p, (int Monitor, Box Place) at) => p.Item with { Place = at.Place, Monitor = at.Monitor, Slot = null };

    public async Task<StepResult> CurtainAsync(string text, CancellationToken ct)
    {
        Build? b;
        lock (buildLock) b = build;
        if (b is null || b.Parts.Count == 0)
        {
            Abandon();
            return StepResult.Miss(b is { Problems.Count: > 0 } ? Sentence(SceneItems.List(b.Problems)) : "There was nothing to put into the scene.");
        }
        try
        {
            await PartsAsync(b, ct);
            // The others take the room of what did not open.
            lock (buildLock) if (b.Parts.Any(p => p.Result is { Ok: true }) && b.Parts.Any(p => SceneItems.Failed(p.Result))) LayOut(b);
            await PartsAsync(b, ct);
            return await Alone(() => RaiseCurtainAsync(b, text, ct), ct);
        }
        catch (OperationCanceledException) { Abandon(); throw; }
    }

    private async Task PartsAsync(Build b, CancellationToken ct)
    {
        // Each part has its own limit; this one is for the case that parts were moved again and again.
        var until = Environment.TickCount64 + (long)(Within.Place * 2 + Within.Busy).TotalMilliseconds;
        while (Environment.TickCount64 < until)
        {
            List<Task> open;
            lock (buildLock) open = [.. b.Parts.Select(p => p.Work).OfType<Task>()];
            if (open.Count == 0) return;
            try { await Task.WhenAll(open).WaitAsync(TimeSpan.FromMilliseconds(Math.Max(1, until - Environment.TickCount64)), ct); }
            catch (TimeoutException) { return; }
        }
    }

    private async Task<StepResult> RaiseCurtainAsync(Build b, string text, CancellationToken ct)
    {
        List<SceneItem> good;
        List<StepResult> results;
        lock (buildLock)
        {
            // Another request took the stage while this one waited.
            if (!ReferenceEquals(build, b)) return StepResult.Miss("The new scene was stopped.");
            build = null;
            // An app that is slow to start belongs to the scene like the others.
            good = [.. b.Parts.Where(p => !SceneItems.Failed(p.Result)).Select(p => Placed(p, p.Want))];
            results = [.. b.Parts.Select(p => p.Result ?? StepResult.Did("")), .. b.Problems.Select(StepResult.Miss)];
        }
        await b.Clearing.WaitAsync(ct);
        if (good.Count == 0) return Outcome("", results.Count, results);
        await FinishAsync(good, ct);
        var now = clock.Now;
        var scene = new Scene
        {
            Name = store.FreeName(b.Name), Opened = now, TimesOpened = 1, Mood = new() { Accent = Accents.For(b.Name) },
            Items = [.. good.Select(i => i with { Title = i.Title.Length > 0 ? i.Title : SceneItems.Name(i) })],
        };
        var saved = store.Save(scene);
        Enter(new Session(scene.Name, now, sure: true) { Start = scene, Placed = true });
        Progress(text.Trim().Length > 0 ? Titles.Short(text, 200) : $"{scene.Name} is ready", 1, [.. good.Select(SceneItems.Name)]);
        Log.Info("scenes", $"staged, {good.Count} of {b.Parts.Count} parts");
        var outcome = Outcome($"set up the new scene \"{Titles.Short(scene.Name)}\" with {SceneItems.List(good.Select(SceneItems.Name))}", results.Count + 1, results);
        return saved ? outcome : outcome with { Fact = outcome.Fact + ", but it could not be saved to the disk" };
    }

    /// <summary>Stops building. What is open stays open; nothing is saved.</summary>
    public void Abandon()
    {
        lock (buildLock)
        {
            build?.Stop.Cancel();
            build = null;
        }
    }
}
