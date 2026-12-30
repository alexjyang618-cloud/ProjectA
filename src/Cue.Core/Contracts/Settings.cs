using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cue.Core;

/// <summary>Everything the owner can change. Saved as settings.json in the data folder. New fields need a sensible default.</summary>
public sealed record Settings
{
    /// <summary>
    /// Talk keys, any of which works: "rightctrl", "ctrl+win", "copilot", "capslock", "f13" to "f24", or a combo such as "ctrl+alt+space".
    /// Many new laptops have a Copilot key where right Ctrl was, so both are there from the start.
    /// Hold to talk and let go, or tap and just talk (it stops when you do).
    /// </summary>
    [Keys]
    public IReadOnlyList<string> TalkKeys { get; init; } = ["rightctrl", "copilot", "ctrl+win"];
    /// <summary>Opens the box with a text cursor.</summary>
    [Keys]
    public string TypeKey { get; init; } = "ctrl+alt+space";
    /// <summary>Dictation keys, named as the talk keys are: hold one, speak, and the words are written at the cursor. Claude is not asked. Empty: none.</summary>
    public IReadOnlyList<string> DictateKeys { get; init; } = ["alt+win"];
    /// <summary>One quick turn of Claude takes false starts out of a dictation and puts its punctuation right before it is written. Off: Claude never sees dictated words.</summary>
    public bool DictateTidy { get; init; }
    public string? Microphone { get; init; }
    /// <summary>After a tap: this much silence ends the request.</summary>
    [Within(200, 10_000)]
    public int SilenceMs { get; init; } = 900;
    /// <summary>
    /// How Windows prepares the microphone's sound: "default" (as for any program), "speech" (Windows' own setting for speech
    /// recognition) or "raw" (no effects of the laptop's maker at all). Which one the recogniser hears best differs per laptop.
    /// </summary>
    [OneOf("default", "speech", "raw")]
    public string MicMode { get; init; } = "default";
    /// <summary>
    /// Keeps the sound of the last 20 requests, and what was heard in each, in a folder on this PC, so that hearing can be
    /// tried again on the owner's own voice. Off: Cue keeps no sound anywhere, and what was kept is deleted.
    /// </summary>
    public bool KeepTakes { get; init; }
    /// <summary>Words and names the owner uses and the recogniser may not know, spelled as they should be written: "Anki", "Priya", "Eastgate".</summary>
    public IReadOnlyList<string> Words { get; init; } = [];
    /// <summary>After an answer Cue listens for a few seconds more, so that a follow-up needs no key.</summary>
    public bool OpenMic { get; init; }
    /// <summary>
    /// And then, and for the wake word, only the owner's own voice counts, not any that is as loud. Needs a small model, and learns the voice from the requests the
    /// talk key is held for. Off, or while <see cref="OpenMic"/> and <see cref="WakeWord"/> are off: no model, and nothing is known about the voice.
    /// </summary>
    public bool OnlyMyVoice { get; init; }
    /// <summary>
    /// "Hey Cue" begins a request without a key. The microphone is open for that all the time; the sound is checked on this PC and is not kept.
    /// Needs a small model. Off: no such model and no open microphone.
    /// </summary>
    public bool WakeWord { get; init; }

    /// <summary>The key came up in the middle of a word: listen until that word is over, 0.6 s at most.</summary>
    public bool RunOn { get; init; }

    /// <summary>Claude is asked as soon as the owner pauses. When they go on talking, that answer is thrown away.</summary>
    public bool HeadStart { get; init; } = true;

    /// <summary>Spoken answers: "always", "tapped" (only after hands-free) or "never".</summary>
    [OneOf("always", "tapped", "never")]
    public string Speak { get; init; } = "always";
    public string Voice { get; init; } = "";
    [Within(0.5, 3)]
    public double VoiceSpeed { get; init; } = 1.1;
    public bool Sounds { get; init; } = true;
    /// <summary>Turn other programs down while the owner talks and, a little, while Cue speaks. Music from the same laptop drowns speech otherwise.</summary>
    public bool QuietOthers { get; init; } = true;

    // Asking first: one yes or no for each kind of action, and nothing else decides it. The levels on the settings page are names for some of
    // these sets. What stands here and makes no sense means yes, and so does what is missing. Refusals hold whatever is chosen, passwords too.
    [Cautious]
    public bool AskPayments { get; init; } = true;
    [Cautious]
    public bool AskSending { get; init; } = true;
    [Cautious]
    public bool AskDeleting { get; init; } = true;
    [Cautious]
    public bool AskInstalling { get; init; } = true;
    [Cautious]
    public bool AskSecurity { get; init; } = true;
    /// <summary>Everything else, once for a request. The only one that is off at first.</summary>
    [Cautious]
    public bool AskAnything { get; init; }

    /// <summary>All six as one.</summary>
    [JsonIgnore]
    public Kinds Asks
    {
        get => (AskPayments ? Kinds.Pay : 0) | (AskSending ? Kinds.Send : 0) | (AskDeleting ? Kinds.Delete : 0) | (AskInstalling ? Kinds.Run : 0) | (AskSecurity ? Kinds.Secure : 0) | (AskAnything ? Kinds.Rest : 0);
        init => (AskPayments, AskSending, AskDeleting, AskInstalling, AskSecurity, AskAnything) =
            (value.HasFlag(Kinds.Pay), value.HasFlag(Kinds.Send), value.HasFlag(Kinds.Delete), value.HasFlag(Kinds.Run), value.HasFlag(Kinds.Secure), value.HasFlag(Kinds.Rest));
    }

    /// <summary>The owner wants to be asked about a step of these kinds: one of them is enough. No kind, or one that nobody knows, is asked about too.</summary>
    public bool AsksFor(Kinds of) => (of & Asks) != 0 || of == Kinds.None || (of & ~Levels.All) != 0;

    /// <summary>
    /// Only for an older Cue, which has this one switch for all kinds: yes as soon as anything is asked about, so whoever goes back is asked
    /// at least as often. How it is read is in <see cref="SettingsFile"/>.
    /// </summary>
    public bool AskFirst => Asks != Kinds.None;
    /// <summary>Claude may look at a picture of the screen when names and text are not enough.</summary>
    public bool Pictures { get; init; } = true;
    public bool WebSearch { get; init; } = true;

    /// <summary>How Claude is reached: "claude-code" is the signed-in Claude Code and its plan, "api" the owner's own API key, billed per request. The key is not in here.</summary>
    [OneOf("claude-code", "api")]
    public string Brain { get; init; } = "claude-code";
    [JsonIgnore]
    public bool ThroughApi => Brain == "api";

    /// <summary>"auto" picks per request. "saver" stays on the quick model. "best" starts on the smart one.</summary>
    [OneOf("auto", "saver", "best")]
    public string Power { get; init; } = "auto";
    /// <summary>Per tier: a Claude Code model alias or full id. Aliases follow new releases by themselves.</summary>
    [Needed]
    public string QuickModel { get; init; } = "haiku";
    [Needed]
    public string SmartModel { get; init; } = "sonnet";
    [Needed]
    public string DeepModel { get; init; } = "opus";
    /// <summary>When a day's usage passes this (in API-price dollars; a plan is not billed this, an API key is), Cue stays on the quick model until midnight. 0: no limit.</summary>
    [Within(0, 1_000_000)]
    public double DailySoftLimit { get; init; } = 3;

    /// <summary>For weather and "near me". Empty: ask once.</summary>
    public string HomePlace { get; init; } = "";
    public string OwnerName { get; init; } = "";
    /// <summary>Where quick notes go ("note: call the bank"): the folder of an Obsidian vault or any other. Empty: not chosen yet. "off": Claude gets such sentences.</summary>
    public string NotesFolder { get; init; } = "";
    public bool StartWithWindows { get; init; }
    public bool ReducedMotion { get; init; }
    /// <summary>Cue's own small pointer shows where it clicks, and points at what it shows.</summary>
    public bool CuePointer { get; init; } = true;
    public bool Onboarded { get; init; }
    /// <summary>The owner started the download of the speech models and did not stop it. Then it goes on at the next start.</summary>
    public bool SpeechWanted { get; init; }

    /// <summary>What a newer Cue wrote and this one does not know. It goes back into the file as it was.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; init; }

    internal static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip, DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>
    /// A missing file gives the defaults, a broken one what was there before it, and a value that makes no sense the default for that
    /// one setting. What was broken is kept beside it as settings.broken.json.
    /// </summary>
    public static Settings Load(string folder) => Read(folder).Settings;

    /// <summary>The same, with what was wrong.</summary>
    public static SettingsRead Read(string folder) => SettingsFile.Read(folder);

    /// <summary>The version before stays as settings.json.bak. Throws when the disk refuses for longer than a moment.</summary>
    public void Save(string folder) => Session.SmallFile.WriteWhole(SettingsFile.PathIn(folder), JsonSerializer.SerializeToUtf8Bytes(this, Options));
}

/// <summary>Where Cue keeps its files. Tests point it somewhere else.</summary>
public sealed record DataFolders(string Roaming, string Local)
{
    public static DataFolders Default { get; } = new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cue"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cue"));
    public string Models { get; init; } = Path.Combine(Local, "models");
    public string Logs => Path.Combine(Local, "logs");
}
