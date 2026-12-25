namespace Cue.Core.Voice;

/// <summary>
/// A take without words, and the microphone is to blame: it gave no sound, or only began when the owner had spoken. Then going away
/// as if nothing had been said would leave them to try it again and again.
/// </summary>
public static class NoSound
{
    /// <summary>Who lets go sooner than this has pressed the key by mistake, and most microphones need up to a third of a second.</summary>
    public const int AskedMs = 700;
    /// <summary>So much of the beginning is missing that the words were in it.</summary>
    public const int MissedMs = 1000;
    /// <summary>Digital silence. The quietest room is a hundred times louder.</summary>
    private const float Nothing = 1e-5f;

    public const string HeadsetText = "The headset was still waking up, so I heard nothing. Wait a second after you press the key, or choose another microphone in Cue's settings.";
    public const string NothingText = "No sound came from the microphone. Try again, or choose another one in Cue's settings.";
    public const string LateText = "The microphone started late, so I missed what you said. Please say it again.";

    /// <summary>A sentence for the owner, or null when the microphone did its part.</summary>
    /// <param name="askedMs">How long the owner held the key or was listened to.</param>
    /// <param name="soundMs">How much sound came in that time.</param>
    /// <param name="loudest">The loudest moment of it.</param>
    /// <param name="muted">What to say when the sound was silence through and through.</param>
    public static string? Why(double askedMs, double soundMs, float loudest, bool headset, string muted)
    {
        if (soundMs > 600 && loudest < Nothing) return muted;
        if (askedMs < AskedMs) return null;
        // A headset that woke up late and was then listened to for longer than that: nobody spoke.
        if (soundMs > 0 && (askedMs - soundMs < MissedMs || soundMs > askedMs - soundMs)) return null;
        return headset ? HeadsetText : soundMs > 0 ? LateText : NothingText;
    }
}
