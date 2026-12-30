using Cue.Core;

namespace Cue.App.Ui;

// What the settings and welcome windows need from the rest of Cue. The integrator implements these over Voice, Claude,
// Session and Scenes. The windows call every method from the UI thread; anything slow is a Task and must not block that
// thread. Events may come from any thread. A method that can fail returns a sentence for the owner, or null when it went well.

/// <summary>One entry of a list to pick from. Id is what is saved ("" for the Windows default), Name is what is shown.</summary>
public sealed record Choice(string Id, string Name);

/// <summary>The microphone, for a level meter. Both windows use it.</summary>
public interface IMicrophoneModel
{
    /// <summary>Microphones there are now, without the "Windows default" entry; the window adds that itself.</summary>
    Task<IReadOnlyList<Choice>> MicrophonesAsync();
    /// <summary>Starts sending <see cref="Level"/> from this microphone (null: Windows default), instead of any before.
    /// Called when the page with the meter is shown or another microphone is picked. Null when it works, else why not.</summary>
    Task<string?> StartMeterAsync(string? microphone);
    /// <summary>The page is gone. Must let the microphone go, so Windows' own microphone sign goes out.</summary>
    void StopMeter();
    /// <summary>0 to 1, about 30 times a second while the meter runs.</summary>
    event Action<double>? Level;
}

/// <summary>One day of use. Dollars are what the same use costs at API prices; a plan is not billed them. Billed is the part that the owner's API account is.</summary>
public sealed record DayUse(DateOnly Day, int Requests, double Dollars, double Billed = 0);

/// <summary>Where the API key comes from: a file of Cue's own, or the variable ANTHROPIC_API_KEY.</summary>
public enum ApiKeyFrom { Nowhere, Here, Environment }

/// <summary>How Claude is reached and how that stands. Both windows use it.</summary>
public interface IClaudeModel
{
    /// <summary>Of the way that is chosen.</summary>
    BrainHealth Claude { get; }
    /// <summary>Looks at it again; Changed follows.</summary>
    Task CheckClaudeAsync();
    /// <summary>With the owner's API key, not through Claude Code.</summary>
    bool ThroughApi => false;
    void ThinkThroughApi(bool on) { }
    ApiKeyFrom ApiKey => ApiKeyFrom.Nowhere;
    /// <summary>Tries the key, which costs nothing, and keeps it when it is not refused. Null when it was kept, else why not.</summary>
    Task<string?> UseApiKeyAsync(string key) => Task.FromResult<string?>(null);
    Task RemoveApiKeyAsync() => Task.CompletedTask;
}

/// <summary>A scene as the list shows it. About is one short line, such as "5 things, opened 12 times, last on Friday".</summary>
/// <param name="Mood">What it does to sound and dark mode, in a line, or empty when it does nothing.</param>
/// <param name="MoodOn">That is not switched off.</param>
/// <param name="Open">It is the scene that is open now.</param>
public sealed record SceneRow(string Name, string About, string Accent = "", string Mood = "", bool MoodOn = true, bool Open = false);

/// <summary>What Cue remembers about the owner. Id is any text that finds it again.</summary>
public sealed record FactRow(string Id, string Text);

/// <summary>A name that Cue puts right by itself after the owner's yes. Sure: it no longer asks. Id finds it again.</summary>
public sealed record NameRow(string Id, string Heard, string Meant, bool Sure);

/// <summary>A routine: its name, and its steps with their numbers, one on each line.</summary>
public sealed record RoutineRow(string Name, string Steps);

/// <summary>What Cue does by itself: the routine or the command, and when, in plain words.</summary>
public sealed record ScheduleRow(int Id, string Name, string When);

public interface ISettingsModel : IMicrophoneModel, IClaudeModel
{
    /// <summary>The settings in force.</summary>
    Settings Settings { get; }
    /// <summary>Applies a change at once and saves it (away from the UI thread). <see cref="Settings"/> has it when this returns.</summary>
    void Change(Func<Settings, Settings> change);
    /// <summary>Settings, Claude's state or use changed somewhere else; the window reads what it shows again.</summary>
    event Action? Changed;

    /// <summary>The talk key went down (true) or up (false), as the hotkey code sees it. Drives the live test.</summary>
    event Action<bool>? TalkKey;
    /// <summary>Why a key does not work ("Another program uses Ctrl+Alt+Space."), or null.</summary>
    string? KeyProblem { get; }
    /// <summary>While true the window records a new key: the talk key and the typed-box key must do nothing.</summary>
    bool KeysPaused { set; }

    /// <summary>How many requests are kept on the disk with their sound. Quick: the window asks for it at every change.</summary>
    int KeptTakes { get; }
    void OpenTakes();
    /// <summary>Null when all are gone, else why not.</summary>
    Task<string?> DeleteTakesAsync();

    /// <summary>A new check of which sound of the microphone is understood best, or why there cannot be one now.</summary>
    Task<(Cue.Core.Voice.SoundCheck? Check, string? Problem)> SoundCheckAsync();

    /// <summary>How far Cue is with "Only my voice", as a sentence. Empty while that is off.</summary>
    string OwnVoice => "";
    /// <summary>Why the wake word does not work yet, or not with this microphone. Empty while it does, or is off.</summary>
    string WakeWord => "";

    /// <summary>Voices of this PC, best first. Id is what goes into Settings.Voice.</summary>
    Task<IReadOnlyList<Choice>> VoicesAsync();
    /// <summary>Speaks the text with a voice that is not saved yet. Interrupts itself.</summary>
    void Preview(string voice, double speed, string text);

    /// <summary>The last 7 days, oldest first, today last. Days without use may be left out.</summary>
    Task<IReadOnlyList<DayUse>> UsageAsync();

    Task<IReadOnlyList<SceneRow>> ScenesAsync();
    void OpenScene(string name);
    Task<string?> RenameSceneAsync(string from, string to);
    Task<string?> DeleteSceneAsync(string name);
    /// <summary>Puts the open scene away, as "that's a wrap" does.</summary>
    void WrapScene() { }
    /// <summary>Whether the scene may change the volume, dark mode and music.</summary>
    Task<string?> SceneMoodAsync(string name, bool on) => Task.FromResult<string?>(null);

    Task<IReadOnlyList<FactRow>> FactsAsync();
    Task<string?> ForgetAsync(string id);

    /// <summary>Misheard app names that the owner has put right, the newest first. Quick.</summary>
    IReadOnlyList<NameRow> Names { get; }
    Task ForgetNameAsync(string id);

    /// <summary>The Obsidian vaults on this PC, for quick notes.</summary>
    Task<IReadOnlyList<Cue.Core.Notes.Vault>> VaultsAsync();

    Task<IReadOnlyList<RoutineRow>> RoutinesAsync();
    Task<string?> DeleteRoutineAsync(string name);

    /// <summary>What Cue does by itself, the next one first.</summary>
    Task<IReadOnlyList<ScheduleRow>> SchedulesAsync() => Task.FromResult<IReadOnlyList<ScheduleRow>>([]);
    Task RemoveScheduleAsync(int id) => Task.CompletedTask;

    /// <summary>Turns starting with Windows on or off in Windows itself, and in the settings. Null when it worked, else why not.</summary>
    Task<string?> StartWithWindowsAsync(bool on);
    /// <summary>Whether Windows starts Cue now, as Windows itself says it. Null: not known.</summary>
    Task<bool?> StartsWithWindowsAsync() => Task.FromResult<bool?>(null);

    void OpenLogs();
    string Version { get; }
}

/// <summary>How far the speech model is. Fraction is 0 to 1 while Busy, or null when only "working" is known.</summary>
public sealed record SpeechSetup(bool Ready, bool Busy = false, double? Fraction = null, string Doing = "", string? Problem = null);

public interface IWelcomeModel : IMicrophoneModel, IClaudeModel
{
    /// <summary>Claude, speech or the microphone changed; the window reads what it shows again. From any thread.</summary>
    event Action? Changed;

    /// <summary>The line to paste into PowerShell to install Claude Code.</summary>
    string InstallCommand { get; }
    /// <summary>Opens a terminal in which the owner signs in to Claude Code. Null when it opened, else what to do instead.</summary>
    Task<string?> OpenSignInAsync();

    /// <summary>The microphone in use (null: Windows default), and choosing another.</summary>
    string? Microphone { get; set; }
    void OpenMicrophonePrivacy();

    SpeechSetup Speech { get; }
    /// <summary>For example "482 MB".</summary>
    string SpeechSize { get; }
    /// <summary>Starts the download and setup, or goes on with one that stopped. Progress comes through <see cref="Speech"/>.</summary>
    void SetUpSpeech();
    void CancelSpeech();

    /// <summary>The talk key as a person says it, such as "right Ctrl".</summary>
    string TalkKeyName { get; }
    /// <summary>The key that opens the typing box, such as "Ctrl+Alt+Space".</summary>
    string TypeKeyName { get; }
    /// <summary>The other talk keys, such as "The Copilot key and Ctrl+Windows work too.", or empty.</summary>
    string MoreTalkKeys { get; }
    /// <summary>The first page of the last step is shown: from now on the real talk key works, with the real stage.</summary>
    void BeginTryOut();
    /// <summary>The final words of a request the owner spoke during the try-out.</summary>
    event Action<string>? Heard;

    /// <summary>The owner is done (or closed the window). Saves Settings.Onboarded when true.</summary>
    void Finish(bool completed);
}

/// <summary>What the tray menu shows. OpenNow is the name of the scene that is open. Problem is a sentence such as "Claude Code is signed out", or null. Waiting: the keys do nothing before the last page of the welcome window.</summary>
public sealed record TrayState(IReadOnlyList<string> Scenes, string UsageToday, bool Paused = false, string? Problem = null, string TalkKey = "right Ctrl", string TypeKey = "Ctrl+Alt+Space", bool Waiting = false, string? OpenNow = null, bool Waking = false);
