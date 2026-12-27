using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cue.Core.Voice;

/// <summary>How a kept take ended. The names stand in files: add, do not rename.</summary>
public enum TakeEnd { Key, Silence, NoSpeech, TooLong, Failed, Cancelled }

/// <summary>
/// What is written beside the sound of a kept take: enough to play it to a <see cref="Listener"/> again as it was, and to
/// compare. Places are samples at 16 kHz, counted from the first one the microphone gave.
/// </summary>
public sealed record KeptTake
{
    public DateTimeOffset When { get; init; }
    /// <summary>Hands-free from the first moment. A tap that turned a held take into one is in <see cref="HandsFreeAt"/>.</summary>
    public bool HandsFree { get; init; }
    public int? HandsFreeAt { get; init; }
    /// <summary>Where the owner held the key down in a take that was hands-free by then: no silence ends it from there on. Null when that did not happen, or was a tap.</summary>
    public int? HeldAt { get; init; }
    /// <summary>Where the key came up, or in a hands-free take was pressed again. Null when no key ended it.</summary>
    public int? KeyUpAt { get; init; }
    /// <summary>
    /// Where Cue had its words and stopped listening. The sound behind it was only taped, for a second: a last word that was
    /// cut off is there, and a listener that waits longer can be tried on it. Null in files from before, and when nothing follows.
    /// </summary>
    public int? StoppedAt { get; init; }
    public TakeEnd End { get; init; }

    /// <summary>The words of the recogniser, before names were put right.</summary>
    public string Heard { get; init; } = "";
    /// <summary>The words as they were passed on.</summary>
    public string Given { get; init; } = "";
    /// <summary>The last words that were shown while the owner still talked.</summary>
    public string Shown { get; init; } = "";

    public string Microphone { get; init; } = "";
    public bool Bluetooth { get; init; }
    public string MicMode { get; init; } = "";
    /// <summary>What Listener was made with.</summary>
    public int SilenceMs { get; init; } = 900;
    /// <summary>How loud the owner was in the take before, as the gate was told; 0 when not known.</summary>
    public float OwnerLevel { get; init; }
    /// <summary>The voice model was not loaded yet: loudness alone decided what is a voice.</summary>
    public bool LoudnessOnly { get; init; }

    /// <summary>From the start of the take to its first sound.</summary>
    public int? FirstSoundMs { get; init; }
    /// <summary>The same as the microphone's own thread saw it, which is what the log says: open, and first sound.</summary>
    public int? MicOpenMs { get; init; }
    public int? MicFirstSoundMs { get; init; }
    /// <summary>From the key that came up, or the silence that ended it, to the words.</summary>
    public int? WordsMs { get; init; }
    public string Version { get; init; } = "";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,          // the owner may read it: an apostrophe stays one
    };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>Null when the text is something else.</summary>
    public static KeptTake? FromJson(string text)
    {
        try { return JsonSerializer.Deserialize<KeptTake>(text, Options); }
        catch (JsonException) { return null; }
    }
}

/// <summary>What the microphone knows about itself and its last opening. The times are null until sound came.</summary>
public sealed record MicFacts(string Name = "", bool Bluetooth = false, int? OpenMs = null, int? FirstSoundMs = null);
