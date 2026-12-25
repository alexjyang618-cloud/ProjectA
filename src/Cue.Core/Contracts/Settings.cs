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
    public IReadOnlyList<string> TalkKeys { get; init; } = ["rightctrl", "copilot", "ctrl+win"];
    /// <summary>Opens the box with a text cursor.</summary>
    public string TypeKey { get; init; } = "ctrl+alt+space";
    public string? Microphone { get; init; }
    /// <summary>After a tap: this much silence ends the request.</summary>
    public int SilenceMs { get; init; } = 900;
    /// <summary>
    /// How Windows prepares the microphone's sound: "default" (as for any program), "speech" (Windows' own setting for speech
    /// recognition) or "raw" (no effects of the laptop's maker at all). Which one the recogniser hears best differs per laptop.
    /// </summary>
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
    /// And then only the owner's own voice counts, not any that is as loud. Needs a small model, and learns the voice from the requests the
    /// talk key is held for. Off, or while <see cref="OpenMic"/> is off: no model, and nothing is known about the voice.
    /// </summary>
    public bool OnlyMyVoice { get; init; }

    /// <summary>Spoken answers: "always", "tapped" (only after hands-free) or "never".</summary>
    public string Speak { get; init; } = "always";
    public string Voice { get; init; } = "";
    public double VoiceSpeed { get; init; } = 1.1;
    public bool Sounds { get; init; } = true;
    /// <summary>Turn other programs down while the owner talks and, a little, while Cue speaks. Music from the same laptop drowns speech otherwise.</summary>
    public bool QuietOthers { get; init; } = true;

    /// <summary>Ask before sending, paying, deleting, installing and commands that change something. Off is the owner's choice and still never covers passwords.</summary>
    public bool AskFirst { get; init; } = true;
    /// <summary>Claude may look at a picture of the screen when names and text are not enough.</summary>
    public bool Pictures { get; init; } = true;
    public bool WebSearch { get; init; } = true;

    /// <summary>"auto" picks per request. "saver" stays on the quick model. "best" starts on the smart one.</summary>
    public string Power { get; init; } = "auto";
    /// <summary>Per tier: a Claude Code model alias or full id. Aliases follow new releases by themselves.</summary>
    public string QuickModel { get; init; } = "haiku";
    public string SmartModel { get; init; } = "sonnet";
    public string DeepModel { get; init; } = "opus";
    /// <summary>When a day's usage passes this (in API-price dollars; a plan is not billed this), Cue stays on the quick model until midnight. 0: no limit.</summary>
    public double DailySoftLimit { get; init; } = 3;

    /// <summary>For weather and "near me". Empty: ask once.</summary>
    public string HomePlace { get; init; } = "";
    public string OwnerName { get; init; } = "";
    public bool StartWithWindows { get; init; }
    public bool ReducedMotion { get; init; }
    public bool Onboarded { get; init; }
    /// <summary>The owner started the download of the speech models and did not stop it. Then it goes on at the next start.</summary>
    public bool SpeechWanted { get; init; }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip, DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>A missing or broken file gives the defaults; a broken one is kept beside it as settings.broken.json.</summary>
    public static Settings Load(string folder)
    {
        var path = Path.Combine(folder, "settings.json");
        try { if (File.Exists(path)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Options) ?? new(); }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            try { File.Copy(path, Path.Combine(folder, "settings.broken.json"), true); } catch (IOException) { }
        }
        catch (IOException) { }
        return new();
    }

    public void Save(string folder)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "settings.json");
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this, Options));
        File.Move(path + ".tmp", path, true);
    }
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
