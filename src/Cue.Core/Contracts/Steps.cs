namespace Cue.Core;

public enum Slot { Full, Left, Right, TopLeft, TopRight, BottomLeft, BottomRight, LeftThird, MiddleThird, RightThird, LeftWide, RightWide, Top, Bottom, Center }

/// <summary>
/// One line of Claude's answer, parsed. This little language is the only thing Claude can say to the PC: anything that does
/// not parse never runs. Lines run as they arrive, before the answer is finished. The grammar and the prompt text that
/// teaches it live next to each other in Language/ (StepParser, Prompt).
/// </summary>
public abstract record Step
{
    // ---- controls in the front window ----
    /// <summary>click 4 "Save" | double 4 "x" | right 4 "x" | click 4 "b.pdf" ctrl | click 9 "z.pdf" shift: with that key held, to choose several.</summary>
    public sealed record Click(int N, string? Label = null, ClickKind Kind = ClickKind.Single, HeldKey Held = HeldKey.None) : Step;
    /// <summary>hover 4 "Insert": rests the pointer on a control and presses nothing. The next turn shows what came up: a tip, a menu, a preview.</summary>
    public sealed record Hover(int N, string? Label = null) : Step;
    /// <summary>type 4 "text" (into control 4) | type "text" (where the cursor is). \n in quotes is a line break.</summary>
    public sealed record Type(int? N, string Text) : Step;
    /// <summary>pick 7 "Canada" | pick 7 "Country" "Canada": chooses an entry of a drop-down, or a suggestion of a field, without a click before it.</summary>
    public sealed record Pick(int N, string Option, string? Label = null) : Step;
    /// <summary>check 9 "Events" | uncheck 9 "Events": a box, switch, radio button or entry of a list gets this state, whatever it has now.</summary>
    public sealed record Check(int N, string? Label = null, bool On = true) : Step;
    /// <summary>key ctrl+shift+t. Keys are lower-case names from KeyNames.</summary>
    public sealed record Key(IReadOnlyList<string> Keys) : Step
    {
        public bool Equals(Key? other) => other is not null && Keys.SequenceEqual(other.Keys);
        public override int GetHashCode() => Keys.Aggregate(17, (h, k) => HashCode.Combine(h, k));
        public override string ToString() => "Key " + string.Join('+', Keys);
    }
    /// <summary>scroll down 9 | scroll up 3 | scroll top | scroll bottom. Notches, positive is down; ToEnd ignores Notches' size.
    /// scroll down page | scroll up page: on by what is on screen, less a little, so that nothing between two looks is passed over. Page ignores Notches' size too.</summary>
    public sealed record Scroll(int Notches, bool ToEnd = false, bool Page = false) : Step;
    /// <summary>drag 3 7: press on control 3, let go on control 7.</summary>
    public sealed record Drag(int From, int To) : Step;
    /// <summary>point 640 210 "red play button": clicks a place in the newest picture, in picture pixels.</summary>
    public sealed record Point(int X, int Y, string Name, ClickKind Kind = ClickKind.Single, HeldKey Held = HeldKey.None) : Step;

    /// <summary>
    /// show 12 "Click Layer": a ring around control 12 with these words beside it, until the owner has done it. show 640 210 "Click here": the
    /// same around a place in the newest picture (then N is null). It presses nothing.
    /// </summary>
    public sealed record Show(int? N, string Caption, int X = 0, int Y = 0) : Step;

    // ---- look again (each ends the turn; the next turn holds what was asked for) ----
    /// <summary>look: the controls of the front window again.</summary>
    public sealed record Look : Step;
    /// <summary>read: look plus the visible text.</summary>
    public sealed record Read : Step;
    /// <summary>see | see screen: look plus one picture of the window or the whole screen.</summary>
    public sealed record See(bool Whole = false) : Step;
    /// <summary>wait 3: gives something time to finish (at most 15 seconds), then looks.</summary>
    public sealed record Wait(int Seconds) : Step;

    // ---- apps, windows, web ----
    /// <summary>open "Spotify" | open "C:\Users\me\file.pdf" | open "settings:bluetooth" | open "downloads"</summary>
    public sealed record Open(string What) : Step;
    /// <summary>focus 2: brings window 2 of the open-windows list to the front.</summary>
    public sealed record Focus(int Window) : Step;
    /// <summary>close 2: asks window 2 to close, as its X button does.</summary>
    public sealed record Close(int Window) : Step;
    /// <summary>snap 2 left: puts a window in a slot.</summary>
    public sealed record Snap(int Window, Slot Slot) : Step;
    /// <summary>minimize 2 | minimize all</summary>
    public sealed record Minimize(int? Window) : Step;
    /// <summary>web youtube "jazz" | web google "best pizza" : a known site's search in the browser.</summary>
    public sealed record Web(string Site, string Query) : Step;
    /// <summary>go "example.com/page": an address in the browser.</summary>
    public sealed record Go(string Url) : Step;

    // ---- the PC itself ----
    public sealed record Volume(int? Level, VolumeMove Move = VolumeMove.Set) : Step;
    public sealed record Media(MediaKey What) : Step;
    /// <summary>brightness 60 | brightness up | brightness down 10. By is not 0 when it is meant from where it is now.</summary>
    public sealed record Brightness(int Level, int By = 0) : Step { public const int Some = 20; }
    /// <summary>system lock | sleep | screenshot | darkmode | lightmode | emptybin | showdesktop, and the words of Pc/SystemWord: wifi off, bluetooth on,
    /// airplane, nightlight, dnd (without on or off: how it is), output "Jabra", battery, restart, shutdown, signout, hibernate, cancelshutdown, cuesettings</summary>
    public sealed record System(string What) : Step;
    /// <summary>find "tax pdf 2025": looks for files; the next turn holds the best matches with their paths.</summary>
    public sealed record Find(string Query) : Step;
    /// <summary>search "lakers score last night": looks it up on the web without opening a browser; the next turn holds what was found.</summary>
    public sealed record Search(string Words) : Step;
    /// <summary>calc "(1200 + 1850) / 2": the next turn holds the result.</summary>
    public sealed record Calc(string Sum) : Step;
    /// <summary>run "Get-PSDrive C": PowerShell. The next turn holds the output. Safety decides whether the owner is asked first.</summary>
    public sealed record Run(string Command) : Step;
    /// <summary>timer 10m "pasta"</summary>
    public sealed record Timer(TimeSpan In, string Label) : Step;
    /// <summary>remind "2026-12-24 17:30" "call mom" | remind "2026-12-28 09:00" "stretch" every weekday (or day, week, month). At is the first time.</summary>
    public sealed record Remind(DateTime At, string Label, Repeat Every = Repeat.Once) : Step
    {
        /// <summary>"In twenty minutes": so long from now, whatever the clocks do meanwhile. Null: at a time on the clock.</summary>
        public TimeSpan? In { get; init; }
    }
    /// <summary>cancel "pasta": takes away a timer or reminder by a word of its name; cancel "timer" when there is just one, cancel all.</summary>
    public sealed record Cancel(string Which) : Step;
    /// <summary>copy "text": puts text on the clipboard.</summary>
    public sealed record Copy(string Text) : Step;
    /// <summary>clipboard: the next turn holds the clipboard's text.</summary>
    public sealed record Clipboard : Step;
    /// <summary>weather "Boston" "tomorrow": a fast built-in lookup; the next turn holds the forecast. Place may be empty (the owner's home place).</summary>
    public sealed record Weather(string Place) : Step;

    // ---- scenes ----
    /// <summary>scene open|save|wrap|delete "name" | scene list</summary>
    /// <param name="Part">Only for Mood, and only from the owner's own words: what is changed, as MoodWords.Changed takes it.</param>
    public sealed record Scene(SceneAct Act, string Name = "", string Part = "") : Step;
    /// <summary>stage "Laptop shopping": starts building a new scene; the put lines that follow fill it.</summary>
    public sealed record Stage(string Name) : Step;
    /// <summary>put left url "https://..." | put right app "Notion" | put bottom file "C:\..." | put left web google "words"</summary>
    public sealed record Put(Slot Slot, PutKind Kind, string What, string? Query = null) : Step;
    /// <summary>curtain "Everything is up.": the scene is complete, show it. The text is spoken.</summary>
    public sealed record Curtain(string Text) : Step;

    // ---- talking and thinking ----
    /// <summary>say "short answer": shown large and spoken.</summary>
    public sealed record Say(string Text) : Step;
    /// <summary>card ... end card: a longer Markdown answer, shown in the card and not spoken.</summary>
    public sealed record Card(string Markdown) : Step;
    /// <summary>write ... end write: text that goes in at the cursor, replacing the selection.</summary>
    public sealed record Write(string Text) : Step
    {
        /// <summary>The owner dictated it: line breaks at its end are meant, and it is fitted to what stands before the cursor.</summary>
        public bool Dictated { get; init; }
    }
    /// <summary>ask "Which one, A or B?": waits for the owner's answer; it arrives in the next turn.</summary>
    public sealed record Ask(string Question) : Step;
    /// <summary>note "text": kept for the rest of this request.</summary>
    public sealed record Note(string Text) : Step;
    public sealed record Remember(string Fact) : Step;
    public sealed record Forget(string About) : Step;
    /// <summary>hard: hand this request to the next stronger model.</summary>
    public sealed record Hard : Step;
    public sealed record Done : Step;

    /// <summary>
    /// "Put it back": the text that Cue replaced goes into its field again. It comes from the owner's words alone (Session/OldText.cs) and
    /// never from Claude: the step language has no word for it.
    /// </summary>
    public sealed record PutBack(Replaced What) : Step { public override string ToString() => "PutBack"; }

    /// <summary>
    /// "Scratch that", said into the dictation key: the piece right before the cursor goes, if it is still what Cue wrote there. It comes from
    /// the owner's words alone (Session/LastDictated.cs), and the step language has no word for it.
    /// </summary>
    public sealed record TakeBack(Written What) : Step { public override string ToString() => "TakeBack"; }

    /// <summary>The turn is over after this step, and Claude gets another turn that holds its result.</summary>
    public bool NeedsTurn => this is Look or Read or See or Wait or Find or Search or Calc or Run or Clipboard or Weather or Ask or Hard or Hover or Scene { Act: SceneAct.List } || this is System { What: var what } && Pc.SystemWord.Parse(what) is { Asks: true };
}

public enum ClickKind { Single, Double, Right }
/// <summary>A key that is down during a click.</summary>
public enum HeldKey { None, Ctrl, Shift }
public enum VolumeMove { Set, Up, Down, Mute, Unmute }
/// <summary>How often a reminder comes back.</summary>
public enum Repeat { Once, Daily, Weekdays, Weekly, Monthly }
public enum MediaKey { PlayPause, Play, Pause, Next, Previous }
/// <summary>Mood changes what a scene does to the volume and dark mode. Back brings its version before. Claude does not know these two.</summary>
public enum SceneAct { Open, Save, Wrap, Delete, List, Mood, Back }
public enum PutKind { Url, App, File, Web }
