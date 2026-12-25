namespace Cue.Core.Scenes;

/// <summary>The sound and the colours of the PC, as they are or as they should be. A part that is null could not be read, or is left alone.</summary>
public sealed record MoodNow
{
    /// <summary>Which speakers or headphones the sound is about. Each has a volume of its own.</summary>
    public string Output { get; init; } = "";
    public int? Volume { get; init; }
    public bool? Muted { get; init; }
    /// <summary>Dark mode of the apps. Windows keeps it apart from its own.</summary>
    public bool? AppsDark { get; init; }
    /// <summary>Dark mode of the taskbar and the Start menu.</summary>
    public bool? WindowsDark { get; init; }

    internal bool Nothing => Volume is null && Muted is null && AppsDark is null && WindowsDark is null;
}

/// <summary>A host that can read what a mood changes, so that it can be put back. Without it a mood is only set.</summary>
public interface IMoodHost
{
    /// <param name="output">Null: what plays now. Else that one device; without it the sound is null.</param>
    Task<MoodNow> ReadMoodAsync(string? output, CancellationToken ct);
    /// <summary>Sets the parts that are not null, the sound on the device that is named.</summary>
    Task PutMoodAsync(MoodNow values, CancellationToken ct);
}
