namespace Cue.Core.Voice;

/// <summary>
/// Decides whether the microphone stays prepared between takes: opened, but not recording. The same laptop opens it in
/// 40 ms at one time and in 300 ms at another (seen on the owner's), so one measurement at start says little. Every real
/// take counts: one slow opening, and the device stays prepared from then on. Only a microphone that is built into the PC.
/// </summary>
public sealed class MicPace
{
    /// <summary>Longer than this swallows the beginning of a first word.</summary>
    public const int SlowMs = 60;

    private string? device;
    private bool builtIn, slow, listed;

    /// <summary>True when the device should stay open after a take.</summary>
    public bool Keep => slow && builtIn && !listed;

    /// <summary>The device that is about to be used. What is known stays with it; another one starts anew.</summary>
    /// <param name="builtIn">Surely a part of the PC. A headset would lose its good sound for music while its microphone is open.</param>
    public void Device(string id, bool builtIn)
    {
        if (id != device) (device, slow, listed) = (id, false, false);
        this.builtIn = builtIn;
    }

    /// <summary>How long an opening took. True when the device stays prepared because of it.</summary>
    public bool Opened(long ms)
    {
        var before = Keep;
        // A fast one proves nothing: a prepared device opens at once, and so does one that was used a moment ago.
        slow |= ms > SlowMs;
        return Keep && !before;
    }

    /// <summary>Windows shows its microphone sign although nothing is recorded. The owner would not like that, so never again.</summary>
    public void ListedInUse() => listed = true;
}
