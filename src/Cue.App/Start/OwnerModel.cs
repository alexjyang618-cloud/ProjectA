using System.Diagnostics;
using System.Windows.Threading;
using Cue.App.Ui;
using Cue.App.Voice;
using Cue.Core;
using Cue.Core.Api;
using Cue.Core.Claude;
using Cue.Core.Scenes;
using Cue.Core.Session;
using Cue.Core.Voice;

namespace Cue.App.Start;

/// <summary>What the settings and the welcome window show and change, taken from the parts of Cue.</summary>
internal sealed class OwnerModel : ISettingsModel, IWelcomeModel
{
    private readonly CueApp app;
    private readonly Dispatcher ui;
    private readonly SettingsHome home;
    private readonly BrainSwitch brain;
    private readonly ClaudeBrain claude;
    private readonly ApiBrain api;
    private readonly ApiKeyFile key;
    private readonly UsageLedger ledger;
    private readonly SpeechModels models;
    private readonly Ears ears;
    private readonly Mouth mouth;
    private readonly Keys keys;
    private readonly SceneStore scenes;
    private readonly Conductor conductor;
    private readonly MicMeter meter;
    private readonly string logs;
    private long told;

    public OwnerModel(CueApp app, Dispatcher ui, SettingsHome home, BrainSwitch brain, ClaudeBrain claude, ApiBrain api, ApiKeyFile key, UsageLedger ledger, SpeechModels models, Ears ears, Mouth mouth, Keys keys,
        SceneStore scenes, Conductor conductor, MicMeter meter, string logs)
    {
        (this.app, this.ui, this.home, this.brain, this.ledger, this.models, this.ears) = (app, ui, home, brain, ledger, models, ears);
        (this.claude, this.api, this.key) = (claude, api, key);
        (this.mouth, this.keys, this.scenes, this.conductor, this.meter, this.logs) = (mouth, keys, scenes, conductor, meter, logs);
        meter.Level += level => Level?.Invoke(level);
        keys.TalkDown += () => TalkKey?.Invoke(true);
        keys.TalkUp += () => TalkKey?.Invoke(false);
        keys.TalkTapped += () => TalkKey?.Invoke(false);
        keys.TalkAborted += () => TalkKey?.Invoke(false);
        conductor.Began += words => Heard?.Invoke(words);
        conductor.Facts.Changed += Tell;
        conductor.Names.Changed += Tell;
        conductor.Routines.Changed += Tell;
        conductor.Schedules.Changed += Tell;
        if (ears.Takes is { } takes) takes.Changed += Tell;
        if (ears.Own is { } own) own.Changed += Tell;
        models.Progress += OnProgress;
        _ = Task.Run(() => { LookForKey(); Tell(); });
    }

    public event Action? Changed;
    public event Action<double>? Level;
    public event Action<bool>? TalkKey;
    public event Action<string>? Heard;

    /// <summary>Something the windows may show is different now.</summary>
    public void Tell() => Changed?.Invoke();

    private void OnProgress(ModelProgress p)
    {
        // Many times a second: enough for a file, too many for a window.
        var now = Environment.TickCount64;
        if (p.Stage is ModelStage.Downloading && now - Interlocked.Read(ref told) < 150) return;
        Interlocked.Exchange(ref told, now);
        Tell();
    }

    // ---- settings ----

    public Settings Settings => home.Now;
    public void Change(Func<Settings, Settings> change) => home.Change(change);
    public string? KeyProblem => keys.Problem;
    public bool KeysPaused { set => app.Recording(value); }

    public Task<IReadOnlyList<Choice>> VoicesAsync() => Task.Run<IReadOnlyList<Choice>>(() => [.. Mouth.Voices().Select(v => new Choice(v.Id, v.Name))]);
    public void Preview(string voice, double speed, string text) => mouth.Say(text, voice);

    public Task<IReadOnlyList<DayUse>> UsageAsync() => Task.Run<IReadOnlyList<DayUse>>(() => [.. ledger.Days(7).OrderBy(d => d.Day).Select(d => new DayUse(d.Day, d.Requests, d.Dollars, d.Billed))]);

    public Task<IReadOnlyList<SceneRow>> ScenesAsync() => Task.Run<IReadOnlyList<SceneRow>>(() => [.. scenes.All.Select(s => new SceneRow(s.Name, About(s), s.Mood.Accent, MoodWords.Line(s.Mood), !s.Mood.Off, Director?.Current is { } open && SceneNames.Same(open, s.Name)))]);

    /// <summary>Knows which scene is open.</summary>
    internal SceneDirector? Director { get; init; }
    public void WrapScene() => app.WrapScene();
    public Task<string?> SceneMoodAsync(string name, bool on) => Task.Run(async () =>
        Director is null ? null : await Director.MoodAsync(name, on ? "on" : "off", CancellationToken.None) is { Ok: false } r ? r.Fact : null);

    private static string About(Scene s)
    {
        var parts = new List<string> { s.Items.Count == 1 ? "1 window" : $"{s.Items.Count} windows" };
        if (s.TimesOpened > 0) parts.Add(s.TimesOpened == 1 ? "opened once" : $"opened {s.TimesOpened} times");
        if (s.Wrapped is { } at) parts.Add("last on " + ((DateTime.Today - at.Date).TotalDays < 7 ? at.ToString("dddd") : at.ToString("d")));
        return string.Join(", ", parts);
    }

    public void OpenScene(string name) => app.OpenScene(name);

    public Task<string?> RenameSceneAsync(string from, string to) => Task.Run(() => scenes.Rename(from, to));

    public Task<string?> DeleteSceneAsync(string name) => Task.Run(() => scenes.Delete(name) ? null : (string?)"The scene could not be deleted.");

    public Task<IReadOnlyList<FactRow>> FactsAsync() => Task.FromResult<IReadOnlyList<FactRow>>([.. conductor.Facts.All.Reverse().Select(f => new FactRow(f.Text, f.Text))]);

    public Task<string?> ForgetAsync(string id) => Task.Run(() =>
    {
        if (conductor.Facts.All.FirstOrDefault(f => f.Text == id) is { } fact) conductor.Facts.Remove(fact);
        return (string?)null;
    });

    public IReadOnlyList<NameRow> Names => [.. conductor.Names.All.Reverse().Select(p => new NameRow(p.Heard, p.Heard, p.Meant, p.Times >= NameBook.Sure))];

    public Task ForgetNameAsync(string id) => Task.Run(() =>
    {
        if (conductor.Names.All.FirstOrDefault(p => p.Heard == id) is { } pair) conductor.Names.Remove(pair);
    });

    public Task<IReadOnlyList<Cue.Core.Notes.Vault>> VaultsAsync() => conductor.Notes?.VaultsAsync() ?? Task.FromResult<IReadOnlyList<Cue.Core.Notes.Vault>>([]);

    public Task<IReadOnlyList<RoutineRow>> RoutinesAsync() => Task.FromResult<IReadOnlyList<RoutineRow>>([.. conductor.Routines.All.Select(r => new RoutineRow(r.Name, string.Join('\n', r.Steps.Select((s, i) => $"{i + 1}. {s}"))))]);
    public Task<string?> DeleteRoutineAsync(string name) => Task.Run(() => conductor.Routines.Remove(name));

    public Task<IReadOnlyList<ScheduleRow>> SchedulesAsync() => Task.FromResult<IReadOnlyList<ScheduleRow>>([.. conductor.Scheduled().Select(s => new ScheduleRow(s.Id, s.Name, s.When))]);
    public Task RemoveScheduleAsync(int id) => Task.Run(() => conductor.Schedules.Cancel(id));

    public Task<string?> StartWithWindowsAsync(bool on) => Task.Run(() =>
    {
        var problem = Autostart.Set(on);
        if (problem is null) home.Change(s => s with { StartWithWindows = on });
        return problem;
    });

    public Task<bool?> StartsWithWindowsAsync() => Task.Run(() =>
    {
        var on = Autostart.On();
        if (on is { } now && now != home.Now.StartWithWindows) home.Change(s => s with { StartWithWindows = now });
        return on;
    });

    public void OpenLogs() => _ = Task.Run(() => { Directory.CreateDirectory(logs); Open("explorer.exe", $"\"{logs}\""); });
    public string Version => CueApp.Version;

    // ---- Claude ----

    public BrainHealth Claude => brain.Health;
    public async Task CheckClaudeAsync()
    {
        if (ThroughApi) { await Task.Run(LookForKey); await api.CheckAsync(); } else await claude.CheckAsync();
        Tell();
    }

    public bool ThroughApi => home.Now.ThroughApi;
    public void ThinkThroughApi(bool on) => home.Change(s => s with { Brain = on ? "api" : "claude-code" });

    /// <summary>Kept in memory: the windows ask often, and the disk may be slow.</summary>
    private volatile ApiKeyFrom from;
    public ApiKeyFrom ApiKey => from;
    private void LookForKey() => from = key.Exists ? ApiKeyFrom.Here : string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(CueApp.KeyVariable)) ? ApiKeyFrom.Nowhere : ApiKeyFrom.Environment;

    public async Task<string?> UseApiKeyAsync(string fresh)
    {
        var tried = await api.TryKeyAsync(fresh);
        // Offline, or a limit: nobody knows whether it is good, and it is the one that the owner wants.
        if (tried.State == BrainState.SignedOut) return tried.Message;
        try { await Task.Run(() => key.Write(fresh)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            Log.Error("api key", e);
            return "Cue could not write the key to this PC. Check that the disk is not full.";
        }
        await CheckClaudeAsync();
        return null;
    }

    public async Task RemoveApiKeyAsync()
    {
        try { await Task.Run(key.Remove); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("api key", e); }
        await CheckClaudeAsync();
    }

    public string InstallCommand => ClaudeLocator.InstallCommand;

    public Task<string?> OpenSignInAsync() => Task.Run(() =>
    {
        if (ClaudeLocator.Find() is not { } exe) return "Claude Code is not installed yet.";
        // cmd keeps its window open, so an error can be read. The outer quotes belong to cmd's own rules.
        return Open("cmd.exe", $"/k \"\"{exe}\" auth login\"") ? null : $"Open PowerShell and run: {ClaudeLocator.SignInCommand}";
    });

    private static bool Open(string file, string arguments)
    {
        try { using var p = Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true }); return true; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { Log.Error("open", e); return false; }
    }

    // ---- microphone ----

    public Task<IReadOnlyList<Choice>> MicrophonesAsync() => Task.Run<IReadOnlyList<Choice>>(() => [.. Ears.Microphones().Select(m => new Choice(m.Id, m.Name))]);
    public Task<string?> StartMeterAsync(string? microphone) => meter.StartAsync(microphone, home.Now.MicMode);
    public void StopMeter() => meter.Stop();
    public string? Microphone { get => home.Now.Microphone; set => home.Change(s => s with { Microphone = value }); }
    public void OpenMicrophonePrivacy() => Open("ms-settings:privacy-microphone", "");

    public Task<(SoundCheck? Check, string? Problem)> SoundCheckAsync() => Task.Run(ears.NewSoundCheck);

    public int KeptTakes => ears.Takes?.Count ?? 0;
    public void OpenTakes() => _ = Task.Run(() => { if (ears.Takes is { } t) { Directory.CreateDirectory(t.Folder); Open("explorer.exe", $"\"{t.Folder}\""); } });
    public Task<string?> DeleteTakesAsync() => Task.Run(() => ears.Takes?.Clear() != false ? null : (string?)"Some of them are open in another program. Close it, then delete them again.");

    public string OwnVoice => ears.Own?.Status ?? "";
    public string WakeWord => ears.WakeStatus;

    // ---- speech ----

    public SpeechSetup Speech
    {
        get
        {
            if (models.Installed && !ears.Damaged) return new(true);
            if (models.Running(ModelKind.Hearing) is { } r) return new(false, true, r.Fraction, r.Text);
            return new(false, Problem: models.Problem(ModelKind.Hearing) ?? (ears.Damaged ? "Speech did not work and has to be downloaded again." : null));
        }
    }

    public string SpeechSize => $"{(ModelFiles.Hearing.Size + ModelFiles.Voice.Size) / 1_000_000.0:0} MB";

    /// <summary>Hearing first: Cue works from then on, with a Windows voice until its own has arrived too.</summary>
    public void SetUpSpeech() => _ = Task.Run(async () =>
    {
        home.Change(s => s with { SpeechWanted = true });
        if (ears.Damaged) await models.RemoveAsync(ModelKind.Hearing);
        Tell();
        var had = models.Installed;
        var there = await models.InstallAsync(ModelKind.Hearing);
        if (!had) app.SpeechOver(there);
        if (there) await models.InstallAsync(ModelKind.Voice);
        Tell();
    });

    public void CancelSpeech() { home.Change(s => s with { SpeechWanted = false }); models.Cancel(ModelKind.Hearing); models.Cancel(ModelKind.Voice); }

    // ---- the first try ----

    public string TalkKeyName => KeyWords.Say(home.Now.TalkKeys.FirstOrDefault() ?? "rightctrl");
    public string TypeKeyName => KeyWords.Say(home.Now.TypeKey);
    public string MoreTalkKeys
    {
        get
        {
            var more = home.Now.TalkKeys.Skip(1).Select(k => k == "copilot" ? "the Copilot key" : KeyWords.Say(k)).ToList();
            if (more.Count == 0) return "";
            var said = more.Count == 1 ? more[0] : string.Join(", ", more.SkipLast(1)) + " and " + more[^1];
            return $"{char.ToUpper(said[0])}{said[1..]} work{(more.Count == 1 ? "s" : "")} too.";
        }
    }
    public void BeginTryOut() => app.Ready();

    public void Finish(bool completed)
    {
        app.Ready();
        if (!completed) { app.Later(); return; }
        home.Change(s => s with { Onboarded = true });
        app.Keep();
    }
}
