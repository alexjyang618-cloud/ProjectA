using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using Cue.App.Input;
using Cue.App.Pc;
using Cue.App.Screen;
using Cue.App.Staging;
using Cue.App.Ui;
using Cue.App.Voice;
using Cue.Core;
using Cue.Core.Claude;
using Cue.Core.Language;
using Cue.Core.Scenes;
using Cue.Core.Session;
using Cue.Core.Voice;
using Microsoft.Win32;

namespace Cue.App.Start;

/// <summary>
/// Makes every part once, joins them, and keeps the icon by the clock up to date. Made on the UI thread; nothing here may
/// wait for a disk, a device or Claude on that thread.
/// </summary>
internal sealed class CueApp : IDisposable
{
    private readonly Dispatcher ui;
    private readonly DataFolders folders;
    private readonly SettingsHome home;
    private readonly UsageLedger ledger;
    private readonly Shell shell;
    private readonly ClaudeBrain brain;
    private readonly Eyes eyes;
    private readonly SpeechModels models;
    private readonly OtherSound others;
    private readonly Ears ears;
    private readonly Mouth mouth;
    private readonly Keys keys;
    private readonly Stage stage;
    private readonly SceneStore scenes;
    private readonly SceneHost host;
    private readonly SceneDirector director;
    private readonly Conductor conductor;
    private readonly Tray tray;
    private readonly MicMeter meter = new();
    private readonly OwnerModel model;

    private SettingsWindow? settingsWindow;
    private WelcomeWindow? welcome;
    private bool paused, recording, waiting, closed;

    public event Action? Quit;

    public CueApp(Dispatcher ui, DataFolders folders, LogFile log, bool quiet, Pretend? pretend = null)
    {
        (this.ui, this.folders) = (ui, folders);
        home = new SettingsHome(folders.Roaming);
        Log.Info("start", $"Cue {Version} on Windows {Environment.OSVersion.Version}, {RuntimeInformation.ProcessArchitecture}, {Environment.ProcessorCount} threads");
        Settings Now() => home.Now;
        var clock = new SystemClock();

        // First what the owner sees and presses.
        stage = new Stage(ui, Now);
        waiting = !home.Now.Onboarded;
        keys = new Keys(ui, () => paused || recording || waiting ? home.Now with { TalkKeys = [], TypeKey = "" } : home.Now);

        ledger = new UsageLedger(folders, clock);
        shell = new Shell(Now, folders);
        var prompt = new Prompt();
        string Rules() => prompt.System(home.Now, shell.Apps);
        brain = pretend?.Brain(Now, folders, Rules, ledger) ?? new ClaudeBrain(Now, folders, Rules, ledger);
        eyes = new Eyes(home.Now);
        models = new SpeechModels(folders);
        others = new OtherSound(folders.Local, () => home.Now.QuietOthers);
        scenes = new SceneStore(folders);
        ears = new Ears(Now, models, others, pretend?.Mic) { Apps = () => shell.Apps, Scenes = () => scenes.Names };
        mouth = new Mouth(Now, models, others);
        host = new SceneHost(folders);
        director = new SceneDirector(scenes, host, new Backstage(this), clock, Now, BriefAsync);
        conductor = new Conductor(keys, ears, eyes, new Hands(eyes), shell, brain, prompt, new StepReader(), new Safety(), new TierPolicy(Now, ledger),
            director, mouth, stage, stage, clock, Now, folders);

        stage.Submitted += text => _ = conductor.SubmitAsync(text);
        stage.Left += () => { if (conductor.Busy) conductor.Cancel(); };
        conductor.TypeBoxWanted += stage.ToggleTypeBox;
        mouth.Level += stage.Level;
        keys.Escape += stage.Dismiss;

        tray = new Tray(ui);
        tray.Talk += conductor.Talk;
        tray.Type += conductor.Type;
        tray.OpenScene += OpenScene;
        tray.Pause += Pause;
        tray.OpenSettings += ShowSettings;
        tray.Fix += Fix;
        tray.Quit += () => Quit?.Invoke();

        model = new OwnerModel(this, ui, home, brain, ledger, models, ears, mouth, keys, scenes, conductor, meter, log.Folder);
        home.Changed += OnSettings;
        // The names of the apps are in Claude's instructions, so new ones are worth a new process.
        shell.AppsChanged += () => brain.Warm(Tier.Quick);
        ledger.Changed += Show; brain.HealthChanged += _ => Show(); ears.Changed += Show; models.Changed += Show; keys.HealthChanged += Show; scenes.Changed += Show;
        SystemEvents.SessionSwitch += OnSession;

        Show();
        // On the very first start the names come a second later, and a process started before would answer the first request without them.
        if (shell.Apps.Count > 0) brain.Warm(Tier.Quick);
        if (home.Now.StartWithWindows) _ = Task.Run(Autostart.Refresh);
        if (!home.Now.Onboarded) ShowWelcome();
        else if (!quiet) stage.Toast("Cue is ready", $"Hold {KeyWords.Either(home.Now.TalkKeys)} and speak.");
        if (home.Now.Onboarded && Place.Temporary && folders == DataFolders.Default) _ = Task.Run(Place.Settle);
        if (home.Now.SpeechWanted && !(models.Installed && models.VoiceInstalled)) model.SetUpSpeech();
        Log.Info("start", "all parts are up");
    }

    // For the checks, which look at the same parts the owner uses.
    internal Conductor Conductor => conductor;
    internal Stage Stage => stage;
    internal Eyes Eyes => eyes;
    internal Shell Shell => shell;
    internal Ears Ears => ears;
    internal SceneStore Scenes => scenes;
    internal UsageLedger Ledger => ledger;

    public static string Version { get; } = typeof(CueApp).Assembly.GetName().Version?.ToString(3) ?? "";

    /// <summary>Cue was started once more: that is how an owner without a key asks for it.</summary>
    public void Knocked()
    {
        if (welcome is not null) welcome.Bring(); else conductor.Type();
    }

    public void OpenScene(string name) => _ = conductor.SubmitAsync($"open the {name} scene");

    // ---- windows ----

    public void ShowSettings() => ui.BeginInvoke(() =>
    {
        if (settingsWindow is null)
        {
            settingsWindow = new SettingsWindow(model);
            settingsWindow.Closed += (_, _) => { settingsWindow = null; Recording(false); meter.Stop(); };
        }
        settingsWindow.Bring();
    });

    public void ShowWelcome() => ui.BeginInvoke(() =>
    {
        if (welcome is null)
        {
            welcome = new WelcomeWindow(model);
            welcome.Closed += (_, _) => { welcome = null; meter.Stop(); };
        }
        welcome.Bring();
    });

    /// <summary>The line in the menu about something that does not work. The welcome window can repair Claude and speech.</summary>
    private void Fix()
    {
        if (brain.Health.State is BrainState.NotInstalled or BrainState.SignedOut || !models.Installed || ears.Damaged) ShowWelcome(); else ShowSettings();
    }

    // ---- keys on and off ----

    public void Recording(bool on) { recording = on; keys.Reload(); }

    /// <summary>The welcome window reached its last page, or was closed: the talk key works from now on.</summary>
    public void Ready() { waiting = false; keys.Reload(); Show(); }

    /// <summary>The owner is through the welcome window and keeps Cue.</summary>
    public void Keep()
    {
        if (folders != DataFolders.Default) return;
        _ = Task.Run(() => { if (Place.Settle()) stage.Toast("Cue is ready", "You find it in the Start menu and by the clock."); });
    }

    internal void Pause(bool on)
    {
        paused = on;
        if (on) conductor.Cancel();
        keys.Reload();
        Show();
    }

    // ---- keeping up ----

    private void OnSettings(Settings before, Settings after)
    {
        eyes.Settings = after;
        if (!before.TalkKeys.SequenceEqual(after.TalkKeys) || before.TypeKey != after.TypeKey) keys.Reload();
        if (before.Microphone != after.Microphone) ears.Reload();
        if (before.Voice != after.Voice)
        {
            mouth.Reload();
            // Chosen by name, so it is wanted: get it.
            if (after.Voice.StartsWith("natural", StringComparison.OrdinalIgnoreCase) && !models.VoiceInstalled) _ = models.InstallAsync(ModelKind.Voice);
        }
        Show();
    }

    private void OnSession(object sender, SessionSwitchEventArgs e)
    {
        // Nobody can see or stop what happens behind the lock screen.
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect) conductor.Cancel();
    }

    private void Show()
    {
        if (closed) return;
        var s = home.Now;
        tray.Update(new TrayState(scenes.Names, UsageToday(), paused, Problem(), KeyWords.Say(s.TalkKeys.FirstOrDefault() ?? ""), KeyWords.Say(s.TypeKey)));
        model?.Tell();
    }

    private string UsageToday()
    {
        var today = ledger.Today;
        if (today.Requests == 0) return "";
        var said = $"Today: {today.Requests} request{(today.Requests == 1 ? "" : "s")}";
        return ledger.Plan.FirstOrDefault(p => p.Kind == "five_hour") is { } plan ? $"{said}, {plan.Used * 100:0}% of the 5-hour limit used" : said;
    }

    /// <summary>The first thing that keeps Cue from working, as a sentence, or null.</summary>
    private string? Problem()
    {
        if (waiting) return null;
        if (brain.Health is { State: not (BrainState.Ready or BrainState.Starting) } h) return SettingsWindow.ClaudeWords(h);
        if (keys.Problem is { } k) return k;
        if (models.Running(ModelKind.Hearing) is { } r) return r.Text;
        // Loading takes two seconds at every start and is no problem.
        return ears is { Ready: false, Starting: false, Problem: { } e } ? e : null;
    }

    /// <summary>Asks the quick model for the "where you left off" note of a scene.</summary>
    private async Task<string> BriefAsync(SceneBrief brief, CancellationToken ct)
    {
        await using var talk = brain.Begin(Tier.Quick);
        var note = new StringBuilder();
        await foreach (var line in talk.SendAsync(new BrainTurn(brief.ToPrompt()), ct)) note.AppendLine(line);
        return note.ToString();
    }

    // ---- the end ----

    /// <summary>Windows is going down, and may not wait for the rest.</summary>
    public void Flush() { home.Save(); ledger.Flush(); }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        SystemEvents.SessionSwitch -= OnSession;
        void Try(Action a) { try { a(); } catch (Exception e) { Log.Error("close", e); } }
        // What the owner notices first: keys, sound and windows.
        Try(tray.Dispose); Try(conductor.Dispose); Try(keys.Dispose); Try(mouth.Dispose); Try(stage.Dispose); Try(others.Dispose);
        Try(Flush);
        // A driver or a hung program must not keep Cue from leaving.
        var rest = Task.Run(() => { Try(meter.Dispose); Try(ears.Dispose); Try(models.Dispose); Try(brain.Dispose); Try(director.Dispose); Try(host.Dispose); Try(shell.Dispose); Try(eyes.Dispose); });
        rest.Wait(TimeSpan.FromSeconds(4));
        Log.Info("start", "closed");
    }

    /// <summary>
    /// The stage as the scenes see it. Windows of a scene come up one by one for seconds; how far that is must not wipe the words of
    /// an owner who is talking meanwhile.
    /// </summary>
    private sealed class Backstage(CueApp cue) : IStage
    {
        public void Render(Show show) { if (!cue.conductor.Listening) cue.stage.Render(show); }
        public void Level(double level) => cue.stage.Level(level);
        public void Title(TitleCard card) => cue.stage.Title(card);
        public void Toast(string title, string text) => cue.stage.Toast(title, text);
    }
}

/// <summary>What the checks put in the place of the world outside: Claude's program and the microphone. Everything else is always the real thing.</summary>
internal sealed record Pretend(Func<Func<Settings>, DataFolders, Func<string>, UsageLedger, ClaudeBrain> Brain, IMic Mic);
