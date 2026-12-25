namespace Cue.Core.Scenes;

/// <summary>When a scene is over although nobody said so, what its mood changed, and what the owner may ask about both.</summary>
public sealed partial class SceneDirector
{
    /// <summary>Why the scene is brought up to date.</summary>
    private enum Why { GoesOn, Leaving, Asked }

    private readonly MoodKeeper? moods = host is IMoodHost m ? new(m, store.MoodFile) : null;

    /// <summary>The newest work on the mood that nobody waits for. Tests do.</summary>
    internal Task MoodWork { get; private set; } = Task.CompletedTask;

    // ---- is it still the scene -------------------------------------------------------------------------------------------

    private Seen? Now(IReadOnlyList<SceneItem>? seen, Session here)
    {
        if (seen is null) return null;
        here.Tick(clock.Now, Within.Night);
        Learn(here, seen);
        return new(seen, clock.Now, here.Slept);
    }

    /// <summary>Notes which windows show the scene's first parts, to know them when they show something else later.</summary>
    private void Learn(Session here, IReadOnlyList<SceneItem> seen)
    {
        if (here.Placed && Extras is { } extras) here.Own.UnionWith(extras.Placed);
        foreach (var w in SceneBounds.Of(here.Start.Items, here.Own, seen)) if (w.Window != 0) here.Own.Add(w.Window);
    }

    private Whose Judge(Session here, IReadOnlyList<SceneItem> seen) =>
        SceneBounds.Judge(here.Start.Items, here.Own, store.Get(here.Name)?.Items ?? [], seen);

    /// <summary>The owner went on to other work without a word, some time ago.</summary>
    private bool Over(Session here, Seen look)
    {
        if (here.Start.Items.Count == 0) return here.Slept || look.At - here.Opened > Within.Empty;
        var whose = Judge(here, look.Items);
        if (whose is not (Whose.Parked or Whose.Gone))
        {
            here.Here(look.At);
            // Its windows are there after a night: the visit goes on.
            if (whose is Whose.Scene or Whose.Crowded) here.Sure = true;
            return false;
        }
        here.Away++;
        // A scene that is yet to be filled is not over because its Notepad is closed. A night ends it too.
        if (here.Blank && here.Sure) return false;
        return here.Away >= (!here.Sure ? Within.UnseenLooks : whose == Whose.Gone ? Within.GoneLooks : Within.ParkedLooks);
    }

    /// <summary>Ends the visit without a word and without touching a window. The scene stays as it was when its own windows were last there.</summary>
    private async Task EndAsync(Session old)
    {
        Enter(null);
        if (store.Get(old.Name) is { } s)
            store.Save(s with { Wrapped = old.LastThere > old.Opened ? old.LastThere : old.Opened, TimeSpent = s.TimeSpent + old.TimeThere() }, keepBackup: true);
        Log.Info("scenes", "ended by itself");
        await MoodBackAsync();
    }

    // ---- mood ------------------------------------------------------------------------------------------------------------

    private async Task MoodAsync(SceneMood mood, CancellationToken ct)
    {
        mood = MoodWords.InForce(mood);
        if (moods is null) { await host.SetMoodAsync(mood, ct); return; }
        var music = mood.Music.Length > 0 ? host.SetMoodAsync(new() { Music = mood.Music }, ct) : Task.CompletedTask;
        await Task.WhenAll(moods.ChangeAsync(mood, ct), music);
    }

    /// <summary>What the mood changed is put back. Also when the request is stopped meanwhile: the scene is over either way.</summary>
    private Task MoodBackAsync(Func<bool>? still = null) =>
        moods is null ? Task.CompletedTask : Guard(() => moods.ChangeAsync(new(), CancellationToken.None, still), Within.Clear, "mood back", CancellationToken.None);

    private void MoodBackLater() => MoodWork = moods is null ? Task.CompletedTask : Task.Run(() => MoodBackAsync(() => { lock (sessionLock) return session is null; }));

    public string MoodOf(string name)
    {
        name = name.Trim().Length > 0 ? name : Current ?? "";
        return name.Length > 0 && store.Find(name).Scene is { } s ? MoodWords.Tell(s.Name, s.Mood) : "";
    }

    public Task<StepResult> MoodAsync(string name, string part, CancellationToken ct)
    {
        if (name.Trim().Length == 0) name = Current ?? "";
        if (name.Length == 0) return Task.FromResult(StepResult.Miss("No scene is open. Say which one you mean, such as \"the thesis scene should not change the volume\"."));
        var match = store.Find(name);
        if (match.Scene is not { } found) return Task.FromResult(StepResult.Miss(Unknown(name, match.Close)));
        return Alone(async () =>
        {
            var scene = store.Get(found.Name) ?? found;
            if (MoodWords.Changed(scene.Mood, part) is not { } mood) return StepResult.Miss("Cue can change the volume, dark mode and the music of a scene.");
            if (!store.Save(scene with { Mood = mood }, keepBackup: true)) return StepResult.Miss("The scene could not be written to the disk. Check that it is not full.");
            // The scene is open: it shows at once. Music that plays goes on.
            if (Here() is { } here && SceneNames.Same(here.Name, scene.Name) && moods is not null)
                await Guard(() => moods.ChangeAsync(MoodWords.InForce(mood), CancellationToken.None), Within.Clear, "mood", ct);
            return StepResult.Did($"changed the scene \"{Titles.Short(scene.Name)}\". {MoodWords.Tell(scene.Name, mood)}".TrimEnd('.'));
        }, ct);
    }

    // ---- the version before ----------------------------------------------------------------------------------------------

    public string? Replaces(string name)
    {
        if (name.Trim().Length == 0 || store.Get(SceneNames.Nice(name)) is not { } old) return null;
        return Here() is { Sure: true } here && SceneNames.Same(here.Name, old.Name) ? null : old.Name;
    }

    public Task<StepResult> BackAsync(string name, CancellationToken ct)
    {
        if (name.Trim().Length == 0) name = Current ?? "";
        var match = store.Find(name);
        if (match.Scene is not { } found) return Task.FromResult(StepResult.Miss(Unknown(name, match.Close)));
        return Alone(async () =>
        {
            if (store.Back(found.Name) is not { } back) return StepResult.Miss($"There is no earlier version of the scene \"{Titles.Short(found.Name)}\".");
            // Or the next look would write today's windows over it again.
            if (Here() is { } here && SceneNames.Same(here.Name, back.Name)) { Stop(here); Enter(null); await MoodBackAsync(); }
            var parts = back.Items.Count == 0 ? "no windows" : SceneItems.List(back.Items.Select(SceneItems.Name));
            return StepResult.Did($"brought back the scene \"{Titles.Short(back.Name)}\" as it was before, with {parts}");
        }, ct);
    }
}
