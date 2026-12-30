using System.Globalization;

namespace Cue.Core.Session;

/// <summary>What a step is called on screen, in plain words: while it runs and once it is done.</summary>
internal static class Words
{
    /// <summary>At most n characters, never half of one, with an ellipsis when something was cut.</summary>
    public static string Cut(string? s, int n)
    {
        s ??= "";
        if (s.Length <= n) return s;
        var end = Math.Max(0, n - 1);
        if (end > 0 && char.IsHighSurrogate(s[end - 1])) end--;
        return s[..end].TrimEnd() + "…";
    }

    private static string Q(string? s) => "“" + Cut(s?.ReplaceLineEndings(" "), 40) + "”";
    private static string Name(string? label, string fallback) => string.IsNullOrWhiteSpace(label) ? fallback : Q(label);
    private static string Label(int? n, ScreenState s, string fallback) => Name(n is { } i ? s.Find(i)?.Label : null, fallback);
    private static string Window(int n, ScreenState s) => s.Windows.FirstOrDefault(w => w.N == n)?.App is { Length: > 0 } app ? app : "a window";

    /// <summary>Of an opened thing: a file's name, not its whole path.</summary>
    public static string Thing(string what)
    {
        if (what.StartsWith("settings:", StringComparison.OrdinalIgnoreCase)) return what[9..].Replace("network-", "") + " settings";
        var cut = what.TrimEnd('\\', '/').LastIndexOfAny(['\\', '/']);
        return Cut(cut >= 0 && !what.Contains("://") ? what.TrimEnd('\\', '/')[(cut + 1)..] : Spoken.Upper(what), 40);
    }

    public static string Host(string url)
    {
        var s = url.Contains("://") ? url[(url.IndexOf("://", StringComparison.Ordinal) + 3)..] : url;
        s = s.Split('/', '?', '#')[0];
        return Cut(s.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? s[4..] : s, 40);
    }

    public static string Site(string site) => site.ToLowerInvariant() switch
    {
        "youtube" => "YouTube", "github" => "GitHub", "linkedin" => "LinkedIn", "maps" => "Google Maps", "tiktok" => "TikTok", "x" => "X", var s => Cut(Spoken.Upper(s), 30),
    };

    public static string Keys(IReadOnlyList<string> keys) => string.Join("+", keys.Select(k => k switch
    {
        "win" => "Win", "pagedown" => "Page Down", "pageup" => "Page Up", "esc" or "escape" => "Esc", _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(k),
    }));

    private static string Place(Slot slot) => slot switch
    {
        Slot.Full => "full screen", Slot.TopLeft => "top left", Slot.TopRight => "top right", Slot.BottomLeft => "bottom left", Slot.BottomRight => "bottom right",
        Slot.LeftThird => "left third", Slot.MiddleThird => "middle third", Slot.RightThird => "right third", Slot.LeftWide => "left, wide", Slot.RightWide => "right, wide",
        _ => slot.ToString().ToLowerInvariant(),
    };

    /// <summary>What the orb shows for a step.</summary>
    public static Doing Kind(Step step) => step switch
    {
        Step.Look or Step.Read or Step.See or Step.Clipboard => Core.Doing.Reading,
        Step.Find or Step.Search or Step.Web or Step.Weather => Core.Doing.Searching,
        Step.Click or Step.Pick or Step.Check or Step.Point or Step.Drag or Step.Hover => Core.Doing.Clicking,
        Step.Type or Step.Write or Step.Key or Step.PutBack or Step.TakeBack => Core.Doing.Typing,
        Step.Run => Core.Doing.Command,
        Step.Scene or Step.Stage or Step.Put or Step.Curtain => Core.Doing.Scene,
        Step.Wait => Core.Doing.Slow,
        Step.Show => Core.Doing.Showing,
        _ => Core.Doing.Working,
    };

    public static string Doing(Step step, ScreenState seen) => step switch
    {
        Step.Click c => $"Clicking {Label(c.N, seen, Name(c.Label, "a button"))}",
        Step.Hover h => $"Pointing at {Label(h.N, seen, Name(h.Label, "a button"))}",
        Step.PutBack => "Putting the old text back",
        Step.Type { N: { } n } => $"Typing into {Label(n, seen, "the field")}",
        Step.Type or Step.Write => "Typing",
        Step.Pick p => $"Choosing {Q(p.Option)}",
        Step.Check c => $"{(c.On ? "Ticking" : "Clearing")} {Label(c.N, seen, Name(c.Label, "a box"))}",
        Step.Key k => $"Pressing {Keys(k.Keys)}",
        Step.Scroll => "Scrolling",
        Step.Drag => "Dragging",
        Step.Point p => $"Clicking {Name(p.Name, "a spot")}",
        Step.Show => "Your turn",
        Step.Look or Step.Read => "Reading the screen",
        Step.See => "Taking a look",
        Step.Wait => "Waiting a moment",
        Step.Open o => $"Opening {Thing(o.What)}",
        Step.Focus f => $"Switching to {Window(f.Window, seen)}",
        Step.Close c => $"Closing {Window(c.Window, seen)}",
        Step.Snap s => $"Moving {Window(s.Window, seen)}",
        Step.Minimize { Window: { } n } => $"Minimizing {Window(n, seen)}",
        Step.Minimize => "Minimizing everything",
        Step.Web w => $"Searching {Site(w.Site)}",
        Step.Go g => $"Opening {Host(g.Url)}",
        Step.Volume => "Setting the volume",
        Step.Media => "One moment",
        Step.Brightness => "Setting the brightness",
        Step.System s when Pc.SystemWord.Parse(s.What) is { } word => word.Doing,
        Step.System s => Did(s, seen),
        Step.Find => "Looking for files",
        Step.Search => "Searching the web",
        Step.Calc => "Adding it up",
        Step.Run => "Running a command",
        Step.Copy => "Copying",
        Step.Clipboard => "Reading the clipboard",
        Step.Weather => "Checking the weather",
        Step.Scene { Act: SceneAct.Open } s => $"Opening {Q(s.Name)}",
        Step.Scene { Act: SceneAct.Save } s => $"Saving {Q(s.Name)}",
        Step.Scene { Act: SceneAct.Wrap } => "Wrapping up",
        Step.Scene { Act: SceneAct.Delete } s => $"Deleting {Q(s.Name)}",
        Step.Scene { Act: SceneAct.Mood } s => $"Changing {Q(s.Name)}",
        Step.Scene { Act: SceneAct.Back } s => $"Bringing back {Q(s.Name)}",
        Step.Stage s => $"Setting up {Q(s.Name)}",
        Step.Put => "Setting up",
        Step.Curtain => "Almost there",
        _ => "Working on it",
    };

    public static string Did(Step step, ScreenState seen) => step switch
    {
        Step.Click { Kind: ClickKind.Right } c => $"Right-clicked {Label(c.N, seen, Name(c.Label, "a button"))}",
        Step.Click { Held: not HeldKey.None } c => $"{c.Held}+clicked {Label(c.N, seen, Name(c.Label, "a button"))}",
        Step.Hover h => $"Pointed at {Label(h.N, seen, Name(h.Label, "a button"))}",
        Step.PutBack => "The old text is back",
        Step.Click c => $"Clicked {Label(c.N, seen, Name(c.Label, "a button"))}",
        Step.Type { N: { } n } => $"Typed into {Label(n, seen, "the field")}",
        Step.Type or Step.Write => "Typed the text",
        Step.Pick p => $"Chose {Q(p.Option)} in {Label(p.N, seen, Name(p.Label, "the list"))}",
        Step.Check c => $"{(c.On ? "Ticked" : "Cleared")} {Label(c.N, seen, Name(c.Label, "a box"))}",
        Step.Key k => $"Pressed {Keys(k.Keys)}",
        Step.Scroll s => s.ToEnd ? (s.Notches < 0 ? "Went to the top" : "Went to the bottom") : (s.Notches < 0 ? "Scrolled up" : "Scrolled down") + (s.Page ? " a page" : ""),
        Step.Drag => "Dragged it over",
        Step.Point p => $"Clicked {Name(p.Name, "a spot")}",
        Step.Show s => $"Showed {Label(s.N, seen, "a spot")}",
        Step.Open o => $"Opened {Thing(o.What)}",
        Step.Focus f => $"Switched to {Window(f.Window, seen)}",
        Step.Close c => $"Closed {Window(c.Window, seen)}",
        Step.Snap s => $"Moved {Window(s.Window, seen)}: {Place(s.Slot)}",
        Step.Minimize { Window: { } n } => $"Minimized {Window(n, seen)}",
        Step.Minimize => "Minimized everything",
        Step.Web w => $"Searched {Site(w.Site)}",
        Step.Go g => $"Opened {Host(g.Url)}",
        Step.Volume { Move: VolumeMove.Mute } => "Muted",
        Step.Volume { Move: VolumeMove.Unmute } => "Sound is on",
        Step.Volume { Move: VolumeMove.Up } => "Volume up",
        Step.Volume { Move: VolumeMove.Down } => "Volume down",
        Step.Volume v => $"Volume {v.Level}%",
        Step.Media m => m.What switch { MediaKey.Next => "Next track", MediaKey.Previous => "Previous track", MediaKey.Pause => "Paused", MediaKey.Play => "Playing", _ => "Play or pause" },
        Step.Brightness b => b.By == 0 ? $"Brightness {b.Level}%" : b.By > 0 ? "Brighter" : "Dimmer",
        Step.System s => s.What switch
        {
            "lock" => "Locked", "sleep" => "Going to sleep", "screenshot" => "Took a screenshot", "darkmode" => "Dark mode is on", "lightmode" => "Light mode is on",
            "emptybin" => "Emptied the recycle bin", "showdesktop" => "Showing the desktop", var what => Spoken.Upper(what),
        },
        Step.Find => "Looked for files",
        Step.Search s => $"Searched the web for {Q(s.Words)}",
        Step.Calc => "Did the sum",
        Step.Run => "Ran a command",
        Step.Copy => "Copied",
        Step.Clipboard => "Read the clipboard",
        Step.Weather => "Checked the weather",
        Step.Scene { Act: SceneAct.Open } s => $"{Spoken.Upper(Cut(s.Name, 40))} is open",
        Step.Scene { Act: SceneAct.Save } s => $"Saved the scene {Q(s.Name)}",
        Step.Scene { Act: SceneAct.Wrap } s => s.Name.Length == 0 ? "Wrapped up" : $"Wrapped up {Q(s.Name)}",
        Step.Scene { Act: SceneAct.Delete } s => $"Deleted the scene {Q(s.Name)}",
        Step.Scene { Act: SceneAct.Mood } s => $"Changed the scene {Q(s.Name)}",
        Step.Scene { Act: SceneAct.Back } s => $"Brought back the scene {Q(s.Name)}",
        Step.Curtain => "The scene is set",
        _ => "Done",
    };
}
