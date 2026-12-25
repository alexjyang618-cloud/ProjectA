namespace Cue.Core.Scenes;

/// <summary>
/// The scenes a new owner finds, so "open focus" does something good on the first day. They use only what every
/// Windows 11 PC has; anything that is missing is skipped with a plain word and the rest still opens. The first
/// "that's a wrap" fills them with the owner's own windows.
/// </summary>
internal static class Starters
{
    /// <summary>Still as it came with Cue. The owner has yet to fill it, so what it holds says nothing about what belongs in it.</summary>
    public static bool Untouched(Scene s) => s.Wrapped is null && All.Any(a => a.Name == s.Name && a.LeftOff == s.LeftOff && SceneBounds.SameParts(a, s));

    public static IReadOnlyList<Scene> All { get; } =
    [
        new()
        {
            Name = "Focus",
            LeftOff = "One thing at a time. Open what you need, and say \"that's a wrap\" when you stop.",
            Mood = new() { Volume = 25, Accent = "#22B8A6" },
            Items = [new() { Kind = PutKind.App, What = "Notepad", Exe = "notepad.exe", Slot = Slot.LeftWide }, new() { Kind = PutKind.App, What = "Clock", Slot = Slot.RightThird }],
        },
        new()
        {
            Name = "Meeting",
            LeftOff = "Calendar on the left, a page for notes on the right.",
            Mood = new() { Volume = 60, Accent = "#6C8CFF" },
            Items = [new() { Kind = PutKind.Url, What = "https://calendar.google.com/calendar/r/day", Title = "Calendar", Slot = Slot.LeftWide }, new() { Kind = PutKind.App, What = "Notepad", Exe = "notepad.exe", Slot = Slot.RightThird }],
        },
        new()
        {
            // An empty, dark and quiet desktop.
            Name = "Wind down",
            LeftOff = "Everything is put away. Good evening.",
            Mood = new() { Volume = 15, Dark = true, Accent = "#8E7CF0" },
        },
    ];
}
