namespace Cue.Core;

public enum Mode { Hidden, Listening, Thinking, Acting, Answer, Asking, Error }

/// <summary>What kind of thing Cue is doing right now, for the orb. Nothing: it only thinks. Showing: it waits for the owner to click where the ring is. ReadingAloud: a text is being read to them.</summary>
public enum Doing { Nothing, Reading, Searching, Clicking, Typing, Working, Command, Scene, Slow, Showing, ReadingAloud }

/// <summary>
/// What the overlay shows. The conductor (Session/) sends a new one whenever something changes; the window renders the
/// newest and animates between them. Every field is final text.
/// </summary>
public sealed record Show
{
    public Mode Mode { get; init; }
    /// <summary>The owner's words so far, live while listening.</summary>
    public string Heard { get; init; } = "";
    /// <summary>The short line: "Opening Spotify", or the spoken answer.</summary>
    public string Line { get; init; } = "";
    /// <summary>The longer answer in Markdown, or empty.</summary>
    public string Card { get; init; } = "";
    /// <summary>Steps so far in plain words, newest last, for the small trail under the line.</summary>
    public IReadOnlyList<string> Trail { get; init; } = [];
    /// <summary>Asking only: Yes/No buttons when true, a text answer when false.</summary>
    public bool YesNo { get; init; }
    /// <summary>Asking only: the exact thing to be approved, such as a command or a message.</summary>
    public string Detail { get; init; } = "";
    /// <summary>Asking only: it came up by itself, at a set time. Enter is no yes to it, because whoever presses it may be typing somewhere else.</summary>
    public bool Alone { get; init; }
    /// <summary>Thinking and Acting: what the line is about.</summary>
    public Doing Doing { get; init; }
    /// <summary>Acting only: how far a scene is, 0 to 1.</summary>
    public double? Progress { get; init; }
    public Tier? Tier { get; init; }
    /// <summary>Cue shows the way and the owner does it. So the PC is theirs, also in the moment in which Cue thinks about what comes next.</summary>
    public bool Yours { get; init; }
    /// <summary>The request still runs, so this stays until something newer comes: an answer whose longer half is being written has no time limit yet.</summary>
    public bool More { get; init; }
    /// <summary>When the end of something will be hidden, counted from now, or zero. So the ring around the orb shows the time that is really left.</summary>
    public TimeSpan Stay { get; init; }
    /// <summary>Cue opened the microphone by itself after this answer, or these are the words that came in that way: shown quietly, without a sound.</summary>
    public bool Open { get; init; }
}

/// <summary>The scene title card, over the whole screen for a moment while windows glide into place.</summary>
public sealed record TitleCard(string Name, string LeftOff, string Accent);

public interface IStage
{
    /// <summary>From any thread.</summary>
    void Render(Show show);
    /// <summary>0 to 1, about 30 times a second while listening or speaking; drives the waveform.</summary>
    void Level(double level);
    void Title(TitleCard card);
    /// <summary>A small message that is not part of a request: a timer rang, an update, a problem.</summary>
    void Toast(string title, string text);
}
