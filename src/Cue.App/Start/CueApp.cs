using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Threading;
using Cue.App.Input;
using Cue.App.Pc;
using Cue.App.Screen;
using Cue.App.Staging;
using Cue.App.Ui;
using Cue.App.Voice;
using Cue.Core;
using Cue.Core.Api;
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
    /// <summary>The two ways to reach Claude, and the one that the settings choose.</summary>
    private readonly ClaudeBrain claude;
    private readonly ApiBrain api;
    private readonly BrainSwitch brain;
    internal const string KeyVariable = "ANTHROPIC_API_KEY";
    private readonly Eyes eyes;
    private readonly SpeechModels models;
    private readonly OtherSound others;
    private readonly Ears ears;
    private readonly Mouth mouth;
    private readonly Keys keys;
    private readonly Stage stage;
    private readonly Ring ring;
    private readonly CuePointer pointer;
    private readonly Numbers numbers;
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
        var clock = new SystemClock(TimeFormat.Hours24);

        // First what the owner sees and presses.
        stage = new Stage(ui, Now);
        waiting = !home.Now.Onboarded;
        keys = new Keys(ui, Now, () => paused || recording || waiting);

        ledger = new UsageLedger(folders, clock);
        shell = new Shell(Now, folders);
        shell.OwnSettings = ShowSettings;
        Power.Failed = words => stage.Toast("Cue", words);
        var prompt = new Prompt();
        string Rules() => prompt.System(home.Now, shell.Apps);
        claude = pretend?.Brain(Now, folders, Rules, ledger) ?? new ClaudeBrain(Now, folders, Rules, ledger);
        // Only this Windows user can read the file. The variable is for whoever has set it up for other programs, and only when Cue has no key of its own.
        var key = new ApiKeyFile(Path.Combine(folders.Local, "api.key"), b => ProtectedData.Protect(b, null, DataProtectionScope.CurrentUser), b => ProtectedData.Unprotect(b, null, DataProtectionScope.CurrentUser));
        api = new ApiBrain(Now, () => key.Exists ? key.Read() : home.Now.ThroughApi ? Environment.GetEnvironmentVariable(KeyVariable) : null, Rules, ledger);
        brain = new BrainSwitch(Now, claude, api);
        eyes = new Eyes(home.Now);
        models = new SpeechModels(folders);
        others = new OtherSound(folders.Local, () => home.Now.QuietOthers);
        scenes = new SceneStore(folders);
        ears = new Ears(Now, models, others, pretend?.Mic) { Apps = () => shell.Apps, Scenes = () => scenes.Names, Takes = new TakeStore(Path.Combine(folders.Local, "takes"), () => home.Now.KeepTakes, Version),
            Own = new OwnVoice(Path.Combine(folders.Local, "voice.bin"), () => OwnVoice.Wanted(home.Now), new SpeakerSource(models)),
            Phrase = new WakeWord(() => home.Now.WakeWord, new WakeSource(models)), Resting = () => paused || waiting, Calling = CallWatch.InCall };
        _ = ears.Own.Settle();
        _ = Task.Run(ears.Takes.Tidy);
        mouth = new Mouth(Now, models, others);
        host = new SceneHost(folders);
        director = new SceneDirector(scenes, host, new Backstage(this), clock, Now, BriefAsync);
        pointer = new CuePointer(ui, Now, () => stage.Where);
        conductor = new Conductor(keys, ears, eyes, new Hands(eyes) { Pointer = pointer }, shell, brain, prompt, new StepReader(), new Safety { Hours24 = () => clock.Hours24 }, new TierPolicy(Now, ledger),
            director, mouth, stage, stage, clock, Now, folders) { Ring = ring = new Ring(ui, eyes, Now), Numbers = numbers = new Numbers(ui, Now, () => stage.Floor), Pointer = pointer, InCall = CallWatch.InCall, Locked = LockWatch.Locked };
        ring.Placed += stage.MakeRoom;
        conductor.ChangeSettings = home.Change;
        conductor.Notes = new Cue.Core.Notes.NoteBook(Now, folder => home.Change(s => s with { NotesFolder = folder }), Cue.Core.Notes.NotePlaces.Default, folders, clock);
        // A note that could not be written when Cue was last open.
        _ = conductor.Notes.PourAsync();
        pointer.Join(ring);

        stage.Lines = conductor.Lines;
        stage.Submitted += text => _ = conductor.SubmitAsync(text);
        stage.Left += conductor.WentDark;
        stage.Closed += conductor.PutAway;
        stage.Stopped += conductor.Cancel;
        stage.StopAt += keys.StopAt;
        stage.RingAnswered += conductor.AnswerRing;
        stage.Typing += conductor.Typing;
        stage.Settled += keys.PassOn;
        stage.Lost += keys.Hold;
        stage.OwnerActed = () => keys.OwnerActed;
        stage.Typing += on => keys.Boxed = on;
        stage.Submitted += _ => keys.Boxed = false;
        conductor.TypeBoxWanted += stage.ToggleTypeBox;
        mouth.Level += stage.Level;
        keys.Escape += stage.Dismiss;

        tray = new Tray(ui);
        tray.Talk += conductor.Talk;
        tray.Type += conductor.Type;
        tray.OpenScene += OpenScene;
        tray.WrapScene += WrapScene;
        tray.Pause += Pause;
        tray.OpenSettings += ShowSettings;
        tray.Fix += Fix;
        tray.Quit += () => Quit?.Invoke();

        model = new OwnerModel(this, ui, home, brain, claude, api, key, ledger, models, ears, mouth, keys, scenes, conductor, meter, log.Folder) { Director = director };
        home.Changed += OnSettings;
        ledger.Changed += Show; brain.HealthChanged += _ => Show(); ears.Changed += Show; models.Changed += Show; keys.HealthChanged += Show; scenes.Changed += Show; director.Changed += Show;
        models.Progress += OnProgress;
        // At the very first start the list comes a second after Claude's first process, which was told of no apps.
        shell.AppsChanged += () => brain.Warm(Tier.Quick);
        claude.Doubted += words => { if (!home.Now.ThroughApi) stage.Toast("Claude Code", words); };
        Input.Paster.Lost += words => stage.Toast("Clipboard", words);
        SystemEvents.SessionSwitch += OnSession;
        SystemEvents.PowerModeChanged += OnPower;
        ears.StartWaking();
        conductor.WakeWordChanged();

        Show();
        claude.WatchVersions();
        brain.Warm(Tier.Quick);
        if (home.Now.StartWithWindows) _ = Task.Run(Autostart.Refresh);
        if (!home.Now.Onboarded) ShowWelcome();
        else if (!quiet) stage.Toast("Cue is ready", HowToAsk());
        if (home.Trouble is { } trouble) stage.Toast("Settings", trouble);
        if (Place.Standing == Cue.Core.Pc.Standing.Older && folders == DataFolders.Default)
            stage.Toast("A newer Cue is installed", $"This is {Version}, and it changes nothing about the installed {Place.Settled ?? "one"}. To use that, quit this one from its icon by the clock and start Cue from the Start menu.");
        if (home.Now.Onboarded && Place.Temporary && Place.Standing == Cue.Core.Pc.Standing.Newer && folders == DataFolders.Default)
            _ = Task.Run(() => { if (!Place.Settle()) stage.Toast("Cue", "Cue could not copy itself to your programs. Check that the disk is not full, restart the PC and start this Cue again."); });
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

    public static string Version { get; } = typeof(CueApp).Assembly.GetName().Version?.ToString(3) ?? "";

    /// <summary>Cue was started once more: that is how an owner without a key asks for it.</summary>
    public void Knocked()
    {
        if (welcome is not null || !home.Now.Onboarded) ShowWelcome(); else conductor.Type();
    }

    /// <summary>An older Cue.exe was started beside this one. It knocked and went, and the owner may have meant it as an update.</summary>
    public void OlderStarted() => stage.Toast("A newer Cue is installed", "The file you opened is an older Cue, so it changed nothing. You can delete it.");

    public void OpenScene(string name) => _ = conductor.SubmitAsync($"open the {name} scene");

    public void WrapScene() => _ = conductor.SubmitAsync("wrap up this scene");

    // ---- windows ----

    public void ShowSettings() => ShowSettings(null);

    /// <param name="page">Null: where it is, or the first.</param>
    private void ShowSettings(int? page) => ui.BeginInvoke(() =>
    {
        if (settingsWindow is null)
        {
            settingsWindow = new SettingsWindow(model);
            settingsWindow.Closed += (_, _) => { settingsWindow = null; Recording(false); if (welcome is null) meter.Stop(); };
        }
        settingsWindow.Bring();
        if (page is { } p) settingsWindow.Go(p);
    });

    private void ShowWelcome(int? page = null) => ui.BeginInvoke(() =>
    {
        if (welcome is null)
        {
            welcome = new WelcomeWindow(model);
            welcome.Closed += (_, _) => { welcome = null; if (settingsWindow is null) meter.Stop(); };
        }
        welcome.Bring();
        if (page is { } p) welcome.Go(p);
    });

    /// <summary>The line in the menu about something that does not work: opens the page where that is put right. In the order of <see cref="Problem"/>.</summary>
    private void Fix()
    {
        const int first = 0, microphone = 1, speech = 2, talking = 0, thisPc = 6;
        if (brain.Health.State is BrainState.NotInstalled or BrainState.SignedOut && !home.Now.ThroughApi) ShowWelcome(first);
        else if (brain.Health.State is not (BrainState.Ready or BrainState.Starting)) ShowSettings(thisPc);
        else if (keys.Problem is not null) ShowSettings(talking);
        else if (!models.Installed || ears.Damaged) ShowWelcome(speech);
        else if (Problem() == brain.Health.Message) ShowSettings(thisPc);
        else ShowWelcome(microphone);
    }

    /// <summary>What an owner can do right now to be heard. The download of speech may still run, or never have been started.</summary>
    private string HowToAsk() => models.Installed ? $"Hold {KeyWords.Either(home.Now.TalkKeys)} and speak."
        : home.Now.SpeechWanted && models.Problem(ModelKind.Hearing) is null ? $"Speech is still being downloaded. Until it is there, press {KeyWords.Say(home.Now.TypeKey)} and type."
        : $"Press {KeyWords.Say(home.Now.TypeKey)} and type. To speak, set up speech: right-click the icon by the clock.";

    /// <summary>The download of speech is over, well or not. The window that showed it may be closed long since.</summary>
    public void SpeechOver(bool there) => ui.BeginInvoke(() =>
    {
        if (closed || welcome is not null) return;
        if (there) stage.Toast("Cue can hear you now", HowToAsk());
        else if (models.Problem(ModelKind.Hearing) is { } why) stage.Toast("Speech", why + " To try again, right-click the icon by the clock.");
    });

    // ---- keys on and off ----

    public void Recording(bool on) { recording = on; keys.Reload(); }

    /// <summary>The welcome window reached its last page, or was closed: the talk key works from now on.</summary>
    public void Ready() { waiting = false; keys.Reload(); ears.Settle(); Show(); }

    /// <summary>The welcome window was closed before its end. Without a word it would look as if Cue were gone.</summary>
    public void Later()
    {
        if (!home.Now.Onboarded) stage.Toast("Cue is still here", "It sits by the clock, behind the small arrow. Start Cue again to go on with the setup.");
    }

    /// <summary>The owner is through the welcome window and keeps Cue.</summary>
    public void Keep()
    {
        if (folders != DataFolders.Default) return;
        _ = Task.Run(() =>
        {
            var where = Place.Settle() ? " Cue is in the Start menu, and by the clock behind the small arrow." : " Cue could not copy itself to your programs, so leave its folder where it is.";
            stage.Toast("Cue is ready", HowToAsk() + where);
        });
    }

    internal void Pause(bool on)
    {
        paused = conductor.Paused = on;
        if (on) conductor.Cancel();
        keys.Reload();
        ears.Settle();
        Show();
    }

    // ---- keeping up ----

    private void OnSettings(Settings before, Settings after)
    {
        eyes.Settings = after;
        if (before.CuePointer && !after.CuePointer) pointer.Hide();
        if (!before.TalkKeys.SequenceEqual(after.TalkKeys) || before.TypeKey != after.TypeKey || !before.DictateKeys.SequenceEqual(after.DictateKeys)) keys.Reload();
        if (before.Microphone != after.Microphone || before.MicMode != after.MicMode) ears.Reload();
        if (before.KeepTakes && !after.KeepTakes && ears.Takes is { } takes) _ = Task.Run(takes.Clear);
        if (before.NotesFolder != after.NotesFolder) _ = conductor.Notes?.PourAsync();
        if (OwnVoice.Wanted(before) != OwnVoice.Wanted(after)) _ = ears.Own?.Settle();
        if (before.WakeWord != after.WakeWord) { _ = ears.Phrase?.Settle(); conductor.WakeWordChanged(); }
        if (before.Voice != after.Voice)
        {
            mouth.Reload();
            // Chosen by name, so it is wanted: get it.
            if (after.Voice.StartsWith("natural", StringComparison.OrdinalIgnoreCase) && !models.VoiceInstalled) _ = GetVoiceAsync();
        }
        // What Claude is told and which model it is follow from the settings. Loaded now, the next request has them.
        if (before.Brain != after.Brain)
        {
            brain.SettingsChanged();
            if (after.ThroughApi) claude.Rest();
        }
        else if (!waiting) brain.Warm(Tier.Quick);
        Show();
    }

    private async Task GetVoiceAsync()
    {
        stage.Toast("Voice", $"This voice is a download of {SpeechModels.SizeText(ModelKind.Voice)}. Until it is here, a voice of Windows speaks.");
        if (!await models.InstallAsync(ModelKind.Voice) && models.Problem(ModelKind.Voice) is { } why) stage.Toast("Voice", why);
    }

    private long progressAt;

    /// <summary>The menu shows how far the download is. Every two seconds is often enough for that.</summary>
    private void OnProgress(ModelProgress p)
    {
        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref progressAt) < 2000) return;
        Interlocked.Exchange(ref progressAt, now);
        Show();
    }

    private void OnSession(object sender, SessionSwitchEventArgs e)
    {
        // Nobody can see or stop what happens behind the lock screen.
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect) { LockWatch.Told = true; conductor.Away(); }
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect) LockWatch.Told = false;
    }

    /// <summary>The lid was closed. A request must not go on clicking when the PC wakes up, perhaps the next morning.</summary>
    private void OnPower(object sender, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Suspend) conductor.Away(); else if (e.Mode == PowerModes.Resume) conductor.Woke(); }

    private void Show()
    {
        if (closed) return;
        var s = home.Now;
        tray.Update(new TrayState(scenes.Names, UsageToday(), paused, Problem(), KeyWords.Either(s.TalkKeys), KeyWords.Say(s.TypeKey), waiting, director.Current, ears.Waiting));
        model?.Tell();
    }

    private string UsageToday()
    {
        var today = ledger.Today;
        if (today.Requests == 0) return "";
        var said = $"Today: {today.Requests} request{(today.Requests == 1 ? "" : "s")}";
        if (home.Now.ThroughApi) return today.Billed > 0 ? $"{said}, {WeekChart.Money(today.Billed)}" : said;
        return ledger.Plan.FirstOrDefault(p => p.Kind == "five_hour") is { } plan ? $"{said}, {plan.Used * 100:0}% of the 5-hour limit used" : said;
    }

    /// <summary>The first thing that keeps Cue from working, as a sentence, or null.</summary>
    private string? Problem()
    {
        if (waiting) return null;
        if (brain.Health is { State: not (BrainState.Ready or BrainState.Starting) } h) return SettingsWindow.ClaudeWords(h, home.Now.ThroughApi);
        if (keys.Problem is { } k) return k;
        if (!models.Installed && (models.Running(ModelKind.Hearing)?.Text ?? models.Problem(ModelKind.Hearing)) is { } r) return r;
        // Loading takes two seconds at every start and is no problem.
        if (ears is { Ready: false, Starting: false, Problem: { } e }) return e;
        // Last, because Cue still works: Claude is ready, but something about it is new.
        return brain.Health.Message is { Length: > 0 } doubt ? doubt : null;
    }

    /// <summary>Asks the quick model for the "where you left off" note of a scene.</summary>
    private async Task<string> BriefAsync(SceneBrief brief, CancellationToken ct)
    {
        // Nobody waits for it, but the owner may well ask for something right behind the scene.
        await using var talk = home.Now.ThroughApi ? brain.Begin(Tier.Quick) : claude.BeginAside(Tier.Quick);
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
        SystemEvents.PowerModeChanged -= OnPower;
        void Try(Action a) { try { a(); } catch (Exception e) { Log.Error("close", e); } }
        // What the owner notices first: keys, sound and windows.
        Try(() => conductor.Notes?.Dispose()); Try(tray.Dispose); Try(conductor.Dispose); Try(keys.Dispose); Try(mouth.Dispose); Try(ring.Dispose); Try(numbers.Dispose); Try(pointer.Dispose); Try(stage.Dispose); Try(others.Dispose);
        Try(Flush);
        // A driver or a hung program must not keep Cue from leaving.
        var rest = Task.Run(() => { Try(meter.Dispose); Try(ears.Dispose); Try(models.Dispose); Try(claude.Dispose); Try(api.Dispose); Try(director.Dispose); Try(host.Dispose); Try(shell.Dispose); Try(eyes.Dispose); });
        rest.Wait(TimeSpan.FromSeconds(4));
        Log.Info("start", "closed");
    }

    /// <summary>
    /// The stage as the scenes see it. Windows of a scene come up one by one for seconds; how far that is must not wipe the words of
    /// an owner who is talking meanwhile, a question, or "Stopped". The conductor knows about these.
    /// </summary>
    private sealed class Backstage(CueApp cue) : IStage
    {
        public void Render(Show show) => cue.conductor.Progress(show);
        public void Level(double level) => cue.stage.Level(level);
        public void Title(TitleCard card) => cue.stage.Title(card);
        public void Toast(string title, string text) => cue.stage.Toast(title, text);
    }
}

/// <summary>What the checks put in the place of the world outside: Claude's program and the microphone. Everything else is always the real thing.</summary>
internal sealed record Pretend(Func<Func<Settings>, DataFolders, Func<string>, UsageLedger, ClaudeBrain> Brain, IMic Mic);
