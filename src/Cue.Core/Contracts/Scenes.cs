namespace Cue.Core;

/// <summary>One thing on the stage. What is an app name, a full file or folder path, or a web address, by Kind.</summary>
public sealed record SceneItem
{
    public required PutKind Kind { get; init; }
    public required string What { get; init; }
    /// <summary>The app that shows it, as an exe name such as "winword.exe". Empty: the default app.</summary>
    public string Exe { get; init; } = "";
    public string Title { get; init; } = "";
    public Slot? Slot { get; init; }
    /// <summary>Place as fractions of the monitor's work area (0 to 1), so a scene survives another resolution. Wins over Slot when set.</summary>
    public Box? Place { get; init; }
    public int Monitor { get; init; }
    public bool Minimized { get; init; }
    /// <summary>Further tabs of the same browser window, in order.</summary>
    public IReadOnlyList<string> Tabs { get; init; } = [];
}

public sealed record SceneMood
{
    public int? Volume { get; init; }
    public bool? Dark { get; init; }
    /// <summary>Words for Spotify's search or a web address to play. Empty: no change.</summary>
    public string Music { get; init; } = "";
    /// <summary>Accent colour of the title card, "#RRGGBB".</summary>
    public string Accent { get; init; } = "";
}

public sealed record Scene
{
    public required string Name { get; init; }
    public IReadOnlyList<SceneItem> Items { get; init; } = [];
    public SceneMood Mood { get; init; } = new();
    /// <summary>Where the owner stopped, written at "that's a wrap". Shown when the scene opens again.</summary>
    public string LeftOff { get; init; } = "";
    public DateTime? Opened { get; init; }
    public DateTime? Wrapped { get; init; }
    public int TimesOpened { get; init; }
    public TimeSpan TimeSpent { get; init; }
}
