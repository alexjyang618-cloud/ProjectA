// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Globalization;
using System.Text.RegularExpressions;
using Cue.Core.Scenes;

namespace Cue.Core.Session;

public enum InstantAct { None, CancelTimers, TimersLeft, ForgetJobs, UndoForget, ForgetName, Note, ReadNotes, UndoNote, Routine, Timers, ReadAloud, Weather, Numbers, Schedule }

/// <summary>Which timers a request means. Kind is "timer", "reminder" or "alarm"; Label is a word of its name, or empty.</summary>
/// <param name="Length">"The ten minute timer".</param>
/// <param name="Left">"The one with five minutes left".</param>
public sealed record TimerPick(string Kind, string Label, bool All, TimeSpan? Length = null, TimeSpan? Left = null, TimerWhich Which = TimerWhich.Any);

/// <summary>A request that needs no AI: steps to run at once, or something only Cue itself can do.</summary>
public sealed record Instant(IReadOnlyList<Step> Steps, InstantAct Act = InstantAct.None, TimerPick? Timers = null, NamePair? Pair = null, RoutineAsk? Routine = null)
{
    /// <summary>With <see cref="InstantAct.Timers"/>: what to do with them.</summary>
    internal TimerAsk? Ask { get; init; }
    /// <summary>For <see cref="InstantAct.ReadAloud"/>.</summary>
    public Voice.ReadWish? Read { get; init; }
    /// <summary>For <see cref="InstantAct.Weather"/>.</summary>
    public Pc.WeatherWish Weather { get; init; }
    /// <summary>For <see cref="InstantAct.Schedule"/>.</summary>
    internal ScheduleAsk? Schedule { get; init; }
}

/// <summary>
/// Commands that run without Claude: exact, safe phrases with one meaning, as speech recognition writes them. Anything with a
/// second part, a doubt or a choice gives null, and Claude takes a second longer to get it right.
/// </summary>
public sealed partial class Router
{
    /// <summary>After "scroll down", for this long "more" means more of that.</summary>
    private static readonly TimeSpan ScrollMemory = TimeSpan.FromSeconds(20);

    private readonly Func<IReadOnlyList<string>> apps;
    private readonly ISceneRunner? scenes;
    private readonly IClock clock;
    private readonly RecentTalk recent;
    /// <summary>When Cue forgot something that it can still bring back.</summary>
    internal Func<DateTime?>? ForgotAt { get; set; }

    private readonly NameBook? names;
    private readonly Func<string?>? browser;

    /// <summary>Some words are about timers only while there are any: "add five minutes".</summary>
    internal Timers? Timers { get; init; }
    private readonly List<(Regex When, Func<Match, Now, object?> Then)> rules = [];
    private (DateTime At, int Notches)? lastScroll;
    /// <summary>What Cue wrote over last. Null: nobody keeps it.</summary>
    public OldText? Old { get; init; }

    private sealed record Now(ScreenState? Screen, string Low, string Text)
    {
        public OpenWindow? Front => Screen?.Windows.FirstOrDefault(w => w.Front) ?? Screen?.Windows.FirstOrDefault(w => Screen.Handle != 0 && w.Handle == Screen.Handle);
    }

    /// <param name="names">Misheard names that the owner has put right.</param>
    /// <param name="browser">The program that opens web pages on this PC, such as "dia.exe".</param>
    public Router(Func<IReadOnlyList<string>> apps, ISceneRunner? scenes, RecentTalk recent, IClock clock, NameBook? names = null, Func<string?>? browser = null)
    {
        this.names = names; this.browser = browser;
        this.apps = apps; this.scenes = scenes; this.recent = recent; this.clock = clock;
        Rules();
        // Builds the expressions now, so that the first command is as fast as the rest.
        Match("warm up", null);
    }

    // ---- words that are not requests ----

    private static readonly HashSet<string> StopWords =
        ["stop", "cancel", "never mind", "nevermind", "forget it", "stop it", "stop that", "cancel that", "cancel it", "abort", "stop stop", "no stop", "wait stop", "stop stop stop",
         "no no stop", "stop talking", "be quiet", "quiet", "shut up", "stop everything", "never mind that", "no never mind", "nothing", "stop cue"];

    /// <summary>These mean "stop" only while Cue is doing something.</summary>
    private static readonly HashSet<string> Halts =
        ["wait", "wait wait", "wait a second", "wait a minute", "hold on", "hang on", "no", "no no", "no no no", "no wait", "wait no", "no dont", "dont", "dont do that", "not that", "enough", "thats enough", "thats wrong", "wrong"];

    /// <summary>"No, the other one", "tell Mia instead": the words replace the request that runs. Others come on top of it.</summary>
    public static bool Replaces(string words) => Instead().IsMatch(Spoken.Clean(words));

    private static readonly HashSet<string> Nods =
        ["thanks", "thank you", "thank you so much", "thank you very much", "thanks a lot", "many thanks", "thats all", "that is all", "okay", "ok", "okay thanks", "okay thank you", "alright", "all right", "great", "great thanks", "good", "good job", "perfect", "cool",
         "nice", "awesome", "wonderful", "got it", "well done", "okay great", "okay cool", "okay good"];

    /// <summary>"stop", "cancel", "never mind": ends what runs.</summary>
    /// <param name="busy">Something is running, so "wait" and "no" mean it too.</param>
    public static bool IsStop(string words, bool busy = false) =>
        StopWords.Contains(Spoken.Phrase(Spoken.Clean(words))) || busy && Halts.Contains(string.Join(' ', Spoken.Tokens(words)));

    /// <summary>"Thanks", "okay": nothing to do, and no reason to stop what runs.</summary>
    public static bool IsNod(string words) => Nods.Contains(string.Join(' ', Spoken.Tokens(words)).Replace(" cue", "", StringComparison.Ordinal));

    /// <summary>A spoken answer to a yes-or-no question. Null: it was neither, so it is not taken for a yes.</summary>
    public static bool? YesOrNo(string words)
    {
        var s = Spoken.Phrase(string.Join(' ', Spoken.Tokens(words.Replace("'", "").Replace("’", ""))));
        if (No().IsMatch(s)) return false;
        return Yes().IsMatch(s) ? true : null;
    }

    /// <summary>The owner's routines, for "when I say ..." and what else is said about them. Null: there are none in this Cue. Running one is the conductor's.</summary>
    public RoutineBook? Routines { get; set; }

    // ---- matching ----

    /// <param name="screen">What is in front, or null when it is not known yet. Commands that depend on it then give null.</param>
    /// <param name="ahead">Nobody knows yet whether these words are a request, so "more" still means what it meant before them.</param>
    public Instant? Match(string words, ScreenState? screen, bool ahead = false)
    {
        // Before everything else: a note may say anything, and be long.
        if (Noted(words) is { } note) { if (!ahead) lastScroll = null; return note; }
        // Before the rest: "when I say focus time, ..." is long, and is full of words that are commands.
        if (Routines is { } book && RoutineWords.Read(words, book) is { } routine) return new Instant([], InstantAct.Routine, Routine: routine);
        // "At nine, volume 20" has a command in it, and none of the rules may read it as one for now.
        if (Scheduled(words) is { } later) { if (!ahead) lastScroll = null; return later; }
        // "No, volume ten": what comes after it is the command.
        var text = Spoken.Clean(Correcting().Replace(Spoken.Clean(words), ""));
        if (text.Length is 0 or > 200) return null;
        var now = new Now(screen, Spoken.Phrase(text), text);
        foreach (var (when, then) in rules)
        {
            var m = when.Match(now.Low);
            if (!m.Success) continue;
            if (then(m, now) is not { } found) continue;
            if (!ahead) lastScroll = found is Step.Scroll { ToEnd: false } s ? (clock.Now, s.Notches) : null;
            return found switch { Step step => new Instant([step]), Instant i => i, _ => null };
        }
        if (!ahead) lastScroll = null;
        return null;
    }

    private void When(string pattern, Func<Match, Now, object?> then) =>
        rules.Add((new Regex("^(?:" + pattern + ")$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture), then));
    private void When(string pattern, Step step) => When(pattern, (_, _) => step);

    private void Rules()
    {
        Numbering();
        TimerTalks(); Clicks(); Sound(); Switches(); Tabs(); Scrolling(); Editing(); Scenes(); Windows(); Machine(); Clocks(); Talk(); Places();
        Reading(); Keys(); Phrases(); Facts(); Shortcuts(); AtHome();
    }

    // Letters used below: (?<n>...) is a number in words or digits.
    private const string N = @"(?<n>[a-z0-9 .\-]+?)( ?%| percent)?";

    private void Sound()
    {
        object? Level(Match m, Now _) => Percent(m.Groups["n"].Value) is { } n ? new Step.Volume(n) : null;
        const string sound = "(the |my )?(volume|sound|audio)( level)?";
        When($"(set |put |turn |change |make )?{sound}(( up| down)? to| at)? {N}|turn (up|down) {sound} to {N}", Level);
        When($"(set |put |turn )?{sound} (to |at )?(max|maximum|full|full blast|all the way up)|(max|maximum|full) volume|turn {sound} all the way up|turn it all the way up", new Step.Volume(100));
        When($"(turn |crank )?{sound} up( a bit| a little| a little bit| some)?|turn up {sound}( a bit| a little)?|turn it up( a bit| a little| a little bit| some)?|(a bit |a little |make it )?louder|raise {sound}|increase {sound}", new Step.Volume(null, VolumeMove.Up));
        When($"(turn )?{sound} down( a bit| a little| a little bit| some)?|turn down {sound}( a bit| a little)?|turn it down( a bit| a little| a little bit| some)?|(a bit |a little |make it )?(quieter|softer)|lower {sound}|decrease {sound}", new Step.Volume(null, VolumeMove.Down));
        // In a call "mute" is the microphone, not the speakers.
        When($"mute|mute it|mute (the |my )?(pc|computer|laptop|speakers?|volume|sound|audio)|turn {sound} off|turn off {sound}|{sound} off", (_, now) => Calling(now, "mute it") ? null : new Step.Volume(null, VolumeMove.Mute));
        When($"unmute|unmute it|unmute (the |my )?(pc|computer|laptop|speakers?|volume|sound|audio)|turn {sound} (back )?on|turn {sound} on again", (_, now) => Calling(now, "unmute it") ? null : new Step.Volume(null, VolumeMove.Unmute));

        const string track = "(song|track)";
        const string playing = "(the |this |my )?(music|song|track|video|playback|podcast|spotify)";
        When($"pause|pause (it|that|this)|(pause|stop) {playing}|stop playing", new Step.Media(MediaKey.Pause));
        When($"play|resume|unpause|(resume|unpause|continue) {playing}|keep playing|continue playing|resume playing", new Step.Media(MediaKey.Play));
        When($"(play |go to |skip to )?(the )?next {track}|skip (this |the )?{track}", new Step.Media(MediaKey.Next));
        When($"(play |go to |go back to )?(the )?previous {track}|go back (a|one) {track}", new Step.Media(MediaKey.Previous));
    }

    private static bool Calling(Now now, string sure) =>
        now.Low is "mute" or "unmute" || now.Low == sure
            ? now.Screen is not { } s || s.Exe is "zoom.exe" or "ms-teams.exe" or "teams.exe" or "webex.exe" or "ciscocollabhost.exe" or "discord.exe" or "slack.exe" or "skype.exe" or "whatsapp.exe"
              || s.Url?.Contains("meet.google.", StringComparison.OrdinalIgnoreCase) == true || s.Title.StartsWith("Meet", StringComparison.Ordinal)
            : false;

    private static readonly HashSet<string> Browsers = ["chrome.exe", "msedge.exe", "brave.exe", "firefox.exe", "opera.exe", "vivaldi.exe", "arc.exe", "zen.exe", "comet.exe", "dia.exe", "chromium.exe"];
    internal static bool IsBrowser(ScreenState? s) => s is not null && Browsers.Contains(s.Exe);
    private static bool HasTabs(ScreenState? s) => IsBrowser(s) || s?.Exe is "explorer.exe" or "notepad.exe";

    private void Tabs()
    {
        void Tab(string pattern, params string[] keys) => When(pattern, (_, now) => HasTabs(now.Screen) ? new Step.Key(keys) : null);
        void Page(string pattern, params string[] keys) => When(pattern, (_, now) => IsBrowser(now.Screen) ? new Step.Key(keys) : null);
        Tab("(open |make )?(a )?new tab", "ctrl", "t");
        Tab("close (the |this |that |my )?(current )?tab", "ctrl", "w");
        Tab("(go to |switch to )?(the )?next tab", "ctrl", "tab");
        Tab("(go to |switch to |go back to )?(the )?previous tab", "ctrl", "shift", "tab");
        Page("(reopen|re open|bring back|restore) (the |my )?(last |last closed |closed )?tab", "ctrl", "shift", "t");
        Page("(refresh|reload)( (the |this )?page| it| this)?", "f5");
        Page("go back|(go )?back (a|one) page|go back to the (last|previous) page", "alt", "left");
        Page("go forward|(go )?forward (a|one) page", "alt", "right");
        Page("zoom in( a bit| a little| more)?", "ctrl", "plus");
        Page("zoom out( a bit| a little| more)?", "ctrl", "-");
        Page("reset (the )?zoom|normal zoom|zoom to (100|a hundred|one hundred)( ?%| percent)?", "ctrl", "0");
        Page("(open )?(a )?new (browser )?window", "ctrl", "n");
        When("(open )?(a |an )?(new )?(private|incognito) (window|tab|browser window)|go incognito", (_, now) => now.Screen?.Exe is "chrome.exe" or "msedge.exe" or "brave.exe" or "dia.exe" ? new Step.Key(["ctrl", "shift", "n"]) : null);
        string[] places = ["first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth"];
        When($"(go to |switch to |open |show )(the |my )?(?<n>{string.Join('|', places)}|last) tab", (m, now) => IsBrowser(now.Screen) ? new Step.Key(["ctrl", m.Groups["n"].Value == "last" ? "9" : (Array.IndexOf(places, m.Groups["n"].Value) + 1).ToString(CultureInfo.InvariantCulture)]) : null);
    }

    private void Scrolling()
    {
        const int normal = 9, bit = 4, lot = 25;
        When("(scroll|go|page) (?<way>up|down)(?<much> more| a bit| a little| a little bit| a lot| slowly| a bit more| a little more)?|scroll (a bit|a little) (?<way>up|down)", (m, now) =>
        {
            if (now.Low.StartsWith("go ", StringComparison.Ordinal)) return null;
            var n = now.Low.Contains("a lot") ? lot : now.Low.Contains("a bit") || now.Low.Contains("a little") ? bit : normal;
            return new Step.Scroll(m.Groups["way"].Value == "down" ? n : -n);
        });
        When("(scroll |go |jump )(all the way )?(back )?(up )?to the (very )?top( of (the|this) page)?|scroll all the way up|scroll to top|back to top", new Step.Scroll(-1, true));
        When("(scroll |go |jump )(all the way )?(down )?to the (very )?(bottom|end)( of (the|this) page)?|scroll all the way down|scroll to bottom", new Step.Scroll(1, true));
        When("more|again|a (bit|little) more|keep going|keep scrolling|scroll more|continue scrolling", (_, now) =>
        {
            if (now.Low is "keep scrolling" or "scroll more" && lastScroll is null) return new Step.Scroll(normal);
            if (lastScroll is not { } last || clock.Now - last.At > ScrollMemory) return null;
            return new Step.Scroll(now.Low.Contains("bit") || now.Low.Contains("little") ? Math.Sign(last.Notches) * bit : last.Notches);
        });
    }

    private void Editing()
    {
        // Right after Cue forgot something, and with nothing done since, it means that.
        When("undo|undo (that|it|this)|(bring|get) (it|that|them|those|everything) back|remember (it|that|them) again", (_, _) => ForgotAt?.Invoke() is { } at && recent.All.Count(e => e.At >= at) <= 1 ? new Instant([], InstantAct.UndoForget) : null);
        // The text that Cue replaced a moment ago goes back into its field. Everything else that can be undone is Ctrl+Z, or for Claude.
        // After "volume 20" the text was not the last thing that Cue did any more. An answer changes nothing.
        When(OldText.Asked, (_, now) => OldText.Named(now.Low) || Old?.Age is { } age && recent.All.Where(e => clock.Now - e.At <= age).Skip(1).All(e => e.Answer.Length > 0) ? Old?.For(now.Low, now.Screen) : null);
        // Right after Cue did something, "undo" may mean that, and that is not always Ctrl+Z.
        When("undo|undo (that|it|this)", (_, _) => recent.All.LastOrDefault() is { } last && clock.Now - last.At < TimeSpan.FromSeconds(60) ? null : new Step.Key(["ctrl", "z"]));
        When("redo|redo (that|it|this)", new Step.Key(["ctrl", "y"]));
        // Right after an answer, and with nothing selected, "copy that" means the answer. Whether something is selected has to be known first.
        string? Answered() => recent.All.LastOrDefault() is { Answer.Length: > 0 } last && clock.Now - last.At < TimeSpan.FromSeconds(90) ? last.Answer : null;
        When("copy (that|it|this|the answer)|copy that (for me|down)", (_, now) => now.Screen is { Selection: null } && Answered() is { } answer ? new Step.Copy(answer) : null);
        When("copy|copy (that|this|it)|copy (the )?selection|copy (the )?selected text", (_, now) => now.Screen is null && now.Low != "copy" && Answered() is not null ? null : new Step.Key(["ctrl", "c"]));
        When("paste|paste (that|this|it)( here| in| in here)?|paste here", new Step.Key(["ctrl", "v"]));
        When("select all|select everything", new Step.Key(["ctrl", "a"]));
        When("save|save (it|this|the file|the document|my work|the changes)", (_, now) => now.Screen is { } s && Editors.Contains(s.Exe) ? new Step.Key(["ctrl", "s"]) : null);
        When("(press|hit) (the )?(?<k>enter|return|escape|tab|space|space bar|spacebar)( key)?", (m, _) => new Step.Key([m.Groups["k"].Value switch
        {
            "return" => "enter", "escape" => "esc", "space bar" or "spacebar" => "space", var k => k,
        }]));
    }

    // ---- scenes ----

    private static readonly HashSet<string> Editors = ["winword.exe", "excel.exe", "powerpnt.exe", "notepad.exe", "photoshop.exe", "illustrator.exe", "mspaint.exe", "acrobat.exe", "code.exe", "onenote.exe", "soffice.bin", "wordpad.exe", "obs64.exe", "figma.exe"];

    private void Scenes()
    {
        if (scenes is null) return;
        SceneMoods();
        object? Open(Match m, Now _) => Named(m.Groups["s"].Value) is { } name ? new Step.Scene(SceneAct.Open, name) : null;
        When("(open|start|set|load|launch|begin|switch to|go to|bring up|resume|show)( up)? (the |my )?(?<s>.+?) (scene|setup|set up)|(open|start|load|switch to) (the )?scene (?<s>.+)|(?<s>.+) scene|set the (scene|stage) for (the |my )?(?<s>.+)", Open);
        // Heard or said a little differently ("my thesis" for "PhD thesis"), but clearly about a scene.
        When("(open|start|load|launch|bring up|resume|show|switch to|go to)( up)? (the |my )?(?<s>.+?) scene|(open|start|load|switch to) (the )?scene (?<s>.+)", (m, _) => Like(m.Groups["s"].Value) is { } name ? new Step.Scene(SceneAct.Open, name) : null);
        // Without the word "scene" only when nothing else has that name.
        When("(open|start|resume) (the |my )?(?<s>.+)", (m, now) => Named(m.Groups["s"].Value) is { } name && AppMatch.Find(m.Groups["s"].Value, apps()) is null ? Open(m, now) : null);
        When("save (this|the|my)( current)? (scene|setup|set up|layout|desktop|workspace|arrangement|stage) as (a |the |my )?(?<s>.+?)( scene)?|save this as (a |the |my )(new )?scene (called|named) (?<s>.+)|save this as (the |my )?(?<s>.+?) scene", (m, _) => Save(m.Groups["s"].Value));
        // "save this as deep work": in Word that would be the document, unless it has a name and stands beside other windows.
        When("save this as (?<s>.+)", (m, now) =>
        {
            var name = m.Groups["s"].Value;
            if (Named(name) is null && (now.Screen is not { } s || Editors.Contains(s.Exe) && !Arranged(s) || NoName().IsMatch(name) || name.Count(c => c == ' ') > 2)) return null;
            return Save(name);
        });
        When("((and )?(that's|that is|thats|it's|its) a wrap|wrap up (this |the )?scene)( for (today|tonight|this))?", (_, _) => scenes!.Current is { } c ? new Step.Scene(SceneAct.Wrap, c) : new Step.Say(SceneDirector.NoScene));
        When("wrap (it|this) up( for (today|tonight))?", (_, _) => scenes!.Current is { } c ? new Step.Scene(SceneAct.Wrap, c) : null);
        When("(close|quit|exit) (this|the|my) scene", (_, _) => scenes!.Current is { } c ? new Step.Scene(SceneAct.Wrap, c) : new Step.Say(SceneDirector.NoScene));
        When("(wrap up|put away) (the |my )?(?<s>.+?)( scene)?|(close|quit|exit) (the |my )?(?<s>.+?) scene", (m, _) => Named(m.Groups["s"].Value) is { } name ? new Step.Scene(SceneAct.Wrap, name) : null);
        When("(what|which) scenes (do i have|are there|have i got|did i save)|(list|show)( me)? (all )?(my |the )?scenes|what are my scenes", (_, _) =>
        {
            if (scenes!.Names is not { Count: > 0 } names) return new Step.Say("You have no scenes yet. Arrange your windows, then say: save this as deep work.");
            var say = new Step.Say($"You have {List(names)}.");
            return scenes.RecallAll() is { Length: > 0 } notes ? new Instant([say, new Step.Card(notes)]) : say;
        });
        // From the notes on this PC, so the answer is there at once. Only for a name that is a scene; the rest is for Claude.
        const string doing = "what was i (doing|working on|up to|busy with)|what (did|had) i (do|been doing|work on|worked on)|where (did i leave off|did i stop|was i|had i left off|did i get to)";
        When($"({doing})( last)? (in|on|with|for) (the |my )?(?<s>.+?)( scene)?( last time| the last time| before| yesterday)?", (m, _) => Named(m.Groups["s"].Value) is { } name && scenes!.Recall(name) is { Length: > 0 } told ? new Step.Say(told) : null);
        When("where (did i leave off|did i stop|was i|had i left off)( last time| the last time| before| yesterday)?", (_, _) => scenes!.Recall("") is { Length: > 0 } told ? new Step.Say(told) : null);
    }

    /// <summary>The front document is saved already, and another window stands next to it: "this" is what is on the desktop.</summary>
    private static bool Arranged(ScreenState s) => !Nameless().IsMatch(s.Title.Trim().TrimStart('*')) && s.Windows.FirstOrDefault(w => w.Front) is { Box: { Empty: false } front } &&
        s.Windows.Any(w => !w.Front && !w.Minimized && w.Box.W * w.Box.H * 6 >= front.W * front.H && !SlotMath.Clash(w.Box, front));

    private Step? Save(string name)
    {
        name = name.Trim();
        if (name.Length is < 2 or > 40 || Second().IsMatch(name)) return null;
        return new Step.Scene(SceneAct.Save, Named(name) ?? Spoken.Upper(name));
    }

    private string? Named(string spoken)
    {
        var key = Spoken.Compact(spoken);
        return key.Length == 0 ? null : scenes?.Names.FirstOrDefault(n => Spoken.Compact(n) == key);
    }

    /// <summary>More words than the name has are about something else: "open the file from my thesis scene".</summary>
    private string? Like(string spoken) =>
        SceneNames.Pick(spoken, scenes!.Names) is { } name && Spoken.Tokens(spoken).Count() <= Spoken.Tokens(name).Count() + 1 ? name : null;

    internal static string List(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "", 1 => names[0], _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
    };

    // ---- windows ----

    private void Windows()
    {
        Role();
        const string it = "(this|it|that|this window|the window|the current window|this app|current window)";
        void Front(string pattern, Func<int, Step> step) => When(pattern, (_, now) => now.Front is { } w ? step(w.N) : null);
        Front("close (this|the|the current|that|current) window", n => new Step.Close(n));
        Front($"minimi[sz]e|minimi[sz]e {it}", n => new Step.Minimize(n));
        Front($"maximi[sz]e|maximi[sz]e {it}", n => new Step.Snap(n, Slot.Full));
        const string half = "( side| half)?( of (the|my) screen)?";
        foreach (var (word, slot) in new[] { ("left", Slot.Left), ("right", Slot.Right) })
            Front($"snap {word}|snap {it}( to)?( the)? {word}{half}|(put|move) {it} (on|to)( the)? {word}{half}", n => new Step.Snap(n, slot));
        When("(put|snap|move) (?<a>.+?) (on|to) the (?<way>left|right)" + half, (m, now) =>
            now.Screen is { } s && AppMatch.Window(m.Groups["a"].Value, s.Windows, false) is { } w ? new Step.Snap(w.N, m.Groups["way"].Value == "left" ? Slot.Left : Slot.Right) : null);
        When("show (me )?(the |my )?desktop|go to (the |my )?desktop|minimi[sz]e (everything|all|all windows|all my windows|all the windows)", new Step.System("showdesktop"));
        When("minimi[sz]e (?<a>.+)", (m, now) => now.Screen is { } s && AppMatch.Window(m.Groups["a"].Value, s.Windows, false) is { } w ? new Step.Minimize(w.N) : null);
        When("maximi[sz]e (?<a>.+)", (m, now) => now.Screen is { } s && AppMatch.Window(m.Groups["a"].Value, s.Windows, false) is { } w ? new Step.Snap(w.N, Slot.Full) : null);
        When("(close|quit|exit) (?<a>.+)", (m, now) => now.Screen is { } s && AppMatch.Window(m.Groups["a"].Value, s.Windows, false) is { } w ? new Step.Close(w.N) : null);
        When("(switch|change|go back|go) (over )?to (?<a>.+)|focus( on)? (?<a>.+)|show me (?<a>.+)", (m, now) =>
        {
            var name = Bare(m.Groups["a"].Value);
            if (now.Screen is { } s && AppMatch.Window(name, s.Windows, true) is { } w) return new Step.Focus(w.N);
            return now.Low.StartsWith("switch to ", StringComparison.Ordinal) && now.Screen is not null && AppMatch.Find(name, apps()) is { } app ? new Step.Open(app) : null;
        });
    }

    private static string Bare(string name) => Article().Replace(name, "");

    // ---- the machine ----

    private static readonly Dictionary<string, string> Pages = new()
    {
        ["bluetooth"] = "bluetooth", ["wifi"] = "network-wifi", ["wi fi"] = "network-wifi", ["internet"] = "network", ["network"] = "network", ["display"] = "display", ["screen"] = "display",
        ["sound"] = "sound", ["audio"] = "sound", ["volume"] = "sound", ["update"] = "windowsupdate", ["windows update"] = "windowsupdate", ["notification"] = "notifications",
        ["notifications"] = "notifications", ["battery"] = "batterysaver", ["power"] = "powersleep", ["mouse"] = "mousetouchpad", ["touchpad"] = "devices-touchpad", ["printer"] = "printers", ["printers"] = "printers",
        ["background"] = "personalization-background", ["wallpaper"] = "personalization-background", ["windows"] = "home", ["pc"] = "home", ["computer"] = "home",
    };

    private void Machine()
    {
        const string pc = "(the |my |this )?(computer|pc|laptop|screen|machine)";
        When($"lock|lock {pc}|lock it", new Step.System("lock"));
        When($"put {pc} to sleep", new Step.System("sleep"));
        When("(take |grab |capture )?(a )?(screenshot|screen shot|screen capture)", new Step.System("screenshot"));
        When("(turn on |switch to |enable |use |go )?dark mode( on)?|turn dark mode on|turn off light mode|light mode off", new Step.System("darkmode"));
        When("(turn on |switch to |enable |use |go )?light mode( on)?|turn light mode on|turn off dark mode|turn dark mode off|dark mode off", new Step.System("lightmode"));
        When("empty (the |my )?(recycle bin|recycling bin|trash)", new Step.System("emptybin"));
        const string light = "(the |my )?((screen )?brightness|screen)( level)?";
        When($"(set |put |turn |change )?{light}(( up| down)? to| at)? {N}", (m, now) => now.Low.Contains("brightness") && Percent(m.Groups["n"].Value) is { } n ? new Step.Brightness(n) : null);
        When("(set |turn )?(the |my )?(screen )?brightness (to |all the way )?(max|maximum|full|up all the way)|(max|maximum|full) brightness", new Step.Brightness(100));
        const string some = "( a (little|bit|little bit|lot))?";
        When($"(turn |bring )?(up|raise|increase) (the |my )?(screen )?brightness{some}|(turn |bring )?(the |my )?(screen )?brightness up{some}|(make )?(the |my )?screen{some} brighter|make (the |my )?screen{some} brighter|brighten (the |my )?screen{some}", new Step.Brightness(0, Step.Brightness.Some));
        When($"(turn |bring )?(down|lower|reduce|decrease) (the |my )?(screen )?brightness{some}|(turn |bring )?(the |my )?(screen )?brightness down{some}|(make )?(the |my )?screen{some} (dimmer|darker)|make (the |my )?screen{some} (dimmer|darker)|dim (the |my )?screen{some}", new Step.Brightness(0, -Step.Brightness.Some));
        When($"(turn )?(the |my )?(screen )?brightness (?<way>up|down) (by )?{N}", (m, _) => Percent(m.Groups["n"].Value) is { } n and > 0 ? new Step.Brightness(0, m.Groups["way"].Value == "up" ? n : -n) : null);
        // Shell knows which browser Windows opens pages with.
        When("(open|start|launch|open up|go to|switch to) (the |my |a |the default |my default )?(web |internet )?browser", new Step.Open("browser"));
        When("(open |show |show me |go to )(the |my )?(?<p>[a-z ]+?) settings", (m, _) => Pages.TryGetValue(m.Groups["p"].Value, out var page) ? new Step.Open("settings:" + page) : null);
        When("(open|show|show me|go to) (the |my )?(?<f>downloads|documents|pictures|desktop|videos|music) folder|(open|show me) (the |my )?(?<f>downloads)", (m, _) => new Step.Open(m.Groups["f"].Value));
    }

    // ---- time ----

    private void Clocks()
    {
        // "set a timer for ten minutes", "ten minute timer", "pasta timer for 8 minutes", "timer for 8 minutes for the pasta"
        When("(set |start |make |give me |create )?(a |an |the |my )?(?<l>[a-z ]+? )?timer (for |of )?(?<t>.+?)( (for|called|named|to) (the |my |a )?(?<m>[a-z][a-z ]+))?", (m, now) =>
        {
            if (Spoken.Length(m.Groups["t"].Value) is not { } t || t > TimeSpan.FromDays(1)) return null;
            // "Cancel the timer for ten minutes" is about one that runs, and so is "make the timer 15 minutes".
            if (NoNewTimer().IsMatch(m.Groups["l"].Value)) return null;
            if (now.Low.StartsWith("make the ", StringComparison.Ordinal) && Timers?.All.Any(x => !x.Reminder) == true) return null;
            var label = m.Groups["m"].Success ? m.Groups["m"].Value : m.Groups["l"].Value.Trim();
            if (label is "another" or "new" or "second" or "quick") label = "";
            // "make tea and set a timer": there was more to it.
            return Second().IsMatch(label) || label.Split(' ').Length > 3 ? null : new Step.Timer(t, Spoken.Upper(label));
        });
        When("(set |start |make |give me |create )?(a |an )?(?<t>.+?) timer( (for|called|named) (the |my |a )?(?<m>[a-z][a-z ]+))?", (m, _) =>
            Spoken.Length(Plural(m.Groups["t"].Value)) is { } t && t <= TimeSpan.FromDays(1) && !Second().IsMatch(m.Groups["m"].Value) ? new Step.Timer(t, Spoken.Upper(m.Groups["m"].Value)) : null);
        When("time (me )?(for )?(?<t>.+)", (m, _) => Spoken.Length(m.Groups["t"].Value) is { } t && t <= TimeSpan.FromDays(1) ? new Step.Timer(t, "") : null);
        TimerRules();
        When("how (much time|much longer|long|many minutes) (is |are )?(left|remaining|to go)( on (the |my )?timers?)?|(what|which) (timers?|reminders?|alarms?) (do i have|are (running|set|on|there)|did i set)|(list|show)( me)? (my |the |all my )?(timers?|reminders?|alarms?)|how('s| is) (the |my )timer( doing| looking)?|(check |what's )(the |my )(timer|timers|reminders)", (_, _) => new Instant([], InstantAct.TimersLeft));

        MoreTimerRules();
        When("remind me (to |that |about )?(?<w>.+)", (_, now) => Reminder(Reminding().Replace(now.Text, ""), Telling().IsMatch(now.Low)));
        // "An alarm for seven" may be meant for the morning or the evening, and a wrong one is only noticed when it is too late.
        When("(set |make )?(an |a |the |my )?alarm (for |at )?(?<w>.+)|wake me( up)? (?<w>.+)", (m, _) =>
            Certain().IsMatch(m.Groups["w"].Value) && At(m.Groups["w"].Value) is { } at ? new Step.Remind(at, "Alarm") { In = In(m.Groups["w"].Value) } : null);

        When("what time is it|what's the time|what is the time|whats the time|tell me the time|(the |current )?time|what time it is|do you know what time it is|(have you )?got the time", (_, _) => new Step.Say("It is " + clock.Time(clock.Now) + "."));
        When("what('s| is)?( the| today's| todays)? date( today| is it| is it today)?|whats the date( today)?|what day is it( today)?|what day is today|what('s| is) today|today's date|the date", (_, _) =>
            new Step.Say("Today is " + clock.Now.ToString("dddd, MMMM d", CultureInfo.InvariantCulture) + "."));
    }

    [GeneratedRegex(@"\b(cancel|stop|end|delete|remove|clear|turn|shut|switch|dismiss|snooze|pause|hold|resume|continue|restart|reset|repeat|change|extend|add|take|the|my|that|this|is|did|does|was|how|when|what|no|not|don't)\b", RegexOptions.IgnoreCase)] private static partial Regex NoNewTimer();

    private static string Plural(string t) => Compound().Replace(t, "$1s");

    private DateTime? At(string text)
    {
        var now = clock.Now;
        if (Spoken.When(text, now) is not { } at) return null;
        return at > now && at - now < TimeSpan.FromDays(370) ? at : null;
    }

    /// <summary>
    /// The moment may come first ("at five pm to call mom") or last ("call mom at five pm"). A long tail that reads as a moment
    /// wins over a short one: "tomorrow at five pm", not "at five pm".
    /// </summary>
    /// <param name="told">What follows is a thing or a statement, "about the meeting" or "that the meeting is", and no order.</param>
    private Step? Reminder(string text, bool told)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var n = Math.Min(8, words.Length - 1); n >= 1; n--)
        {
            var head = string.Join(' ', words[..n]).TrimEnd(',');
            var rest = words[n..];
            if (rest.Length > 1 && rest[0].ToLowerInvariant() is "to" or "that" or "about" && At(head) is { } at) return Remind(at, string.Join(' ', rest[1..]), In(head));
        }
        // "Remind me about the meeting at four", "that the meeting is at four": the meeting is at four. When to say so is another question.
        if (told) return null;
        for (var n = 1; n < words.Length; n++)
            if (words.Length - n <= 8 && Moment().IsMatch(words[n]) && At(string.Join(' ', words[n..])) is { } at) return Remind(at, string.Join(' ', words[..n]), In(string.Join(' ', words[n..])));
        return null;
    }

    private static TimeSpan? In(string text) => Regex.Match(text, "^(in|after) (?<l>.+)$", RegexOptions.IgnoreCase) is { Success: true } m ? Spoken.Length(m.Groups["l"].Value) : null;

    private static Step? Remind(DateTime at, string what, TimeSpan? after)
    {
        what = what.Trim().Trim(',', '.');
        // A second moment in the words ("call mom at five") means it was read the wrong way round.
        return what.Length < 2 || Leftover().IsMatch(what) ? null : new Step.Remind(at, Spoken.Upper(what)) { In = after };
    }

    // ---- answers Cue knows by itself ----

    private void Talk()
    {
        When("(what's|what is|whats|calculate|compute|how much is|how much's|what does|work out) (?<e>.+?)( equal| make)?", (m, _) => Sum(m.Groups["e"].Value, true));
        When("(?<e>.*\\d.*|.*(plus|minus|times|divided|multiplied|percent of|squared|cubed|square root).*)", (m, _) => Sum(m.Groups["e"].Value, false));
        // "Forget it" means stop, and "forget that I moved" is about the facts. This is about the jobs.
        When("forget (about )?(what|everything|all|the things?|the stuff)( that)? you( have|'ve)?( just)? (did|done)( so far| for me| today)?|forget (about )?(the|your|my|our) (last|recent|previous|earlier) (job|request|conversation)s?|forget (about )?the last (thing|few things|task) you( just)? did|forget (about )?(what|everything) we( just)? (did|talked about)|forget (this|our) conversation",
            (_, _) => new Instant([], InstantAct.ForgetJobs));
        // The other way round is how people say it: "Dia is via". A fact about anything else is for Claude.
        When("forget (that )?(?<a>.+?) (is|means|meant) (?<b>.+)", (m, _) => names?.Told(m.Groups["a"].Value, m.Groups["b"].Value) is { } pair ? new Instant([], InstantAct.ForgetName, Pair: pair) : null);
        When("what can you do|what can i (say|ask|ask you)|help|help me|how do you work|what do you do", (_, _) => new Instant([new Step.Say("Just say what you want done."), new Step.Card(Help)]));
    }

    private static Step? Sum(string text, bool asked) => Sums.Solve(text, asked) is { } s ? new Step.Say($"{Spoken.Upper(s.Question)} is {s.Answer}.") : null;

    internal const string Help = """
        **On screen**: "Reply that I will be there at six", "Click save", "Fill in my address", "Sum up this page", "Read this to me"
        **Any button, also one without a name**: "Show numbers", then "Twelve"
        **Apps and windows**: "Open Spotify", "Put this on the left", "Close everything except Word"
        **Find and ask**: "Find the tax PDF from March", "What does this error mean?", "Will it rain tomorrow?"
        **The PC**: "Volume 40", "Dark mode", "How full is my disk?", "Timer for ten minutes"
        **Scenes**: "Save this as deep work", "Open my thesis scene", "That's a wrap"
        **Routines**: "When I say focus time, open Spotify and set the volume to 20", then "Focus time"
        **On a schedule**: "Every weekday at nine, run focus time", "What is scheduled?"

        Say **stop** at any time, or press Esc. If you touch the mouse or keyboard, I stop too.
        """;

    // ---- apps, sites, searches ----

    /// <summary>Sites by the name people say. Their addresses are fixed here, so nothing on a screen can change them.</summary>
    private static readonly Dictionary<string, string> Sites = new()
    {
        ["youtube"] = "https://www.youtube.com/", ["gmail"] = "https://mail.google.com/", ["google"] = "https://www.google.com/", ["googlemaps"] = "https://www.google.com/maps",
        ["googledrive"] = "https://drive.google.com/", ["googledocs"] = "https://docs.google.com/", ["googlesheets"] = "https://sheets.google.com/", ["googleslides"] = "https://slides.google.com/",
        ["googlecalendar"] = "https://calendar.google.com/", ["googlephotos"] = "https://photos.google.com/", ["reddit"] = "https://www.reddit.com/", ["github"] = "https://github.com/",
        ["amazon"] = "https://www.amazon.com/", ["netflix"] = "https://www.netflix.com/", ["wikipedia"] = "https://www.wikipedia.org/", ["twitter"] = "https://x.com/", ["instagram"] = "https://www.instagram.com/",
        ["facebook"] = "https://www.facebook.com/", ["linkedin"] = "https://www.linkedin.com/", ["twitch"] = "https://www.twitch.tv/", ["tiktok"] = "https://www.tiktok.com/", ["pinterest"] = "https://www.pinterest.com/",
        ["ebay"] = "https://www.ebay.com/", ["hackernews"] = "https://news.ycombinator.com/", ["stackoverflow"] = "https://stackoverflow.com/",
    };

    private static readonly Dictionary<string, string> Searchable = new()
    {
        ["google"] = "google", ["theweb"] = "google", ["web"] = "google", ["theinternet"] = "google", ["internet"] = "google", ["online"] = "google", ["youtube"] = "youtube",
        ["wikipedia"] = "wikipedia", ["reddit"] = "reddit", ["github"] = "github", ["amazon"] = "amazon", ["googlemaps"] = "maps", ["maps"] = "maps",
    };

    private void Places()
    {
        object? Search(string site, string what) =>
            Searchable.TryGetValue(Spoken.Compact(site), out var known) && what.Trim() is { Length: > 0 } q && !Second().IsMatch(q) && !Elsewhere().IsMatch(q) && !Pointing().IsMatch(q) ? new Step.Web(known, q) : null;
        // The query keeps the owner's own spelling, so these read the text and not the lower-case copy.
        When("(search|find|look up|look|google|check|browse).*", (_, now) =>
            SearchFor().Match(now.Text) is { Success: true } a && Search(a.Groups["s"].Value, a.Groups["q"].Value) is { } x ? x
            : SearchOn().Match(now.Text) is { Success: true } b && Search(b.Groups["s"].Value, b.Groups["q"].Value) is { } y ? y
            : GoogleIt().Match(now.Text) is { Success: true } c ? Search("google", c.Groups["q"].Value) : null);

        When("(go to|open up|open|visit|pull up|bring up|take me to|show me|navigate to|launch|start|run|fire up) (?<x>.+)", (m, now) =>
        {
            var what = m.Groups["x"].Value;
            if (Address(what) is { } url) return new Step.Go(url);
            var name = Bare(what);
            var going = Going().IsMatch(now.Low);
            // "go to settings" can be a page inside the app in front, so only "open" and its kind open apps.
            if (!going && AppMatch.Find(name, apps()) is { } app) return new Step.Open(app);
            return !Launching().IsMatch(now.Low) && Sites.TryGetValue(Spoken.Compact(name), out var home) && AppMatch.Find(name, apps()) is null ? new Step.Go(home) : null;
        });
    }

    /// <summary>"youtube dot com", "example.com", "github dot com slash microsoft". Only well-known endings, so that "report.pdf" is no address.</summary>
    private static string? Address(string said)
    {
        var s = said.ToLowerInvariant().Replace(" dot ", ".").Replace(" slash ", "/").Replace("https://", "").Replace("http://", "").Trim().TrimEnd('/');
        // "you tube.com": recognition split the name.
        if (s.Contains(' ')) { var joined = s.Replace(" ", ""); if (s.Split(' ').Length > 3 || !Sites.ContainsKey(joined.Split('.')[0])) return null; s = joined; }
        return Domain().IsMatch(s) ? "https://" + s : null;
    }

    private static int? Percent(string text) => Spoken.Whole(text) is { } n && n == Math.Floor(n) && n is >= 0 and <= 100 ? (int)n : null;

    [GeneratedRegex(@"^(yes|yeah|yep|yup|yes sir|sure|sure thing|ok|okay|do it|go ahead|go for it|confirm|confirmed|send it|please do|absolutely|definitely|correct|thats right|thats fine|sounds good|yes yes)( (yes|please|do it|do that|go ahead|go for it|send it|sure|thats fine|thats right|thats correct|sounds good|thank you|thanks))*$")]
    private static partial Regex Yes();
    [GeneratedRegex(@"^(no|nope|nah|dont|do not|not now|not yet|cancel|stop|never mind|nevermind|wait|hold on|no way|leave it|forget it)( (no|dont|do not|do it|do that|send it|stop|cancel|wait|never mind|leave it|not now|not yet|thanks|thank you))*$")]
    private static partial Regex No();
    [GeneratedRegex(@"^(oh )?(no|nope|not|actually|wait|stop|cancel|never ?mind|forget|i mean|i meant|sorry|scratch|rather|hold on|hang on|don't|do not|wrong)\b|\binstead\b", RegexOptions.IgnoreCase)]
    private static partial Regex Instead();
    [GeneratedRegex(@"^(?:(?:(?:oh|uh|wait) )*(?:no|wait|sorry|actually)\s*,\s*|actually )+(?=\S)", RegexOptions.IgnoreCase)] private static partial Regex Correcting();
    /// <summary>The start of a second thing to do.</summary>
    [GeneratedRegex(@"\b(then|after that|afterwards|also|once|when you|before you)\b|(,| and| &) (please )?(click|open|close|play|send|type|scroll|go|find|select|press|show|tell|read|like|follow|message|copy|paste|write|make|put|pick|choose|add|buy|order|watch|start|stop|pause|summari[sz]e|save|download|email|text|call|set|turn|switch|give|compare|check|look|search|explain|let|remind)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Second();
    /// <summary>Where a search should open: a choice this table cannot make.</summary>
    [GeneratedRegex(@" (in|on|with|using|to) (a |the |my )?(new |other |second |left |right |private |incognito )*(tab|window|monitor|screen|chrome|edge|firefox|brave|browser|spotify|phone|tv|reddit|youtube|amazon|wikipedia|github|side)$", RegexOptions.IgnoreCase)]
    private static partial Regex Elsewhere();
    /// <summary>"This song", "the author": only the screen says what that is.</summary>
    [GeneratedRegex(@"^(it|this|that|these|those|him|her|them|his|their|my|our)\b|\b(this|these|those)\b|^the (same|author|title|name|names|address|company|product|song|artist|album|band|book|movie|film|show|word|words|error|message|price|place|person|man|woman|guy|item|article|recipe|selection|selected|highlighted|first|second|last)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Pointing();
    [GeneratedRegex(@"^(?:search|look on|look up on|find on|check|browse)(?: on| in)? (?<s>.+?) for (?<q>.+)$", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)] private static partial Regex SearchFor();
    [GeneratedRegex(@"^(?:search|look up|find|look)(?: for)? (?<q>.+) (?:on|in) (?<s>\S+(?: \S+)?)$", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)] private static partial Regex SearchOn();
    [GeneratedRegex(@"^google (?<q>(?!it$|that$|this$|maps|docs|drive|sheets|slides|calendar|photos|chrome).+)$", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)] private static partial Regex GoogleIt();
    [GeneratedRegex(@"^([a-z0-9]([a-z0-9-]*[a-z0-9])?\.)+(com|org|net|edu|gov|io|dev|ai|app|co|uk|de|fr|es|it|nl|se|ch|at|jp|ca|au|nz|in|eu|us|tv|me|info|news|xyz|gg|so|fm)(/[a-z0-9._/-]*)?$")]
    private static partial Regex Domain();
    [GeneratedRegex(@"^(go to|visit|take me to|navigate to|show me)\b")] private static partial Regex Going();
    [GeneratedRegex(@"^(launch|start|run|fire up)\b")] private static partial Regex Launching();
    [GeneratedRegex(@"^(the |my )+| (app|application|program|window)$")] private static partial Regex Article();
    [GeneratedRegex(@"\b(second|minute|hour)$")] private static partial Regex Compound();
    [GeneratedRegex(@"^remind me (to |that |about )?", RegexOptions.IgnoreCase)] private static partial Regex Reminding();
    [GeneratedRegex(@"^remind me (about|that|i|i'm|i've|my|the|we|we're|there|there's|it's|it) ")] private static partial Regex Telling();
    [GeneratedRegex(@"^(in|at|on|by|tomorrow|today|tonight|this|monday|tuesday|wednesday|thursday|friday|saturday|sunday)$", RegexOptions.IgnoreCase)] private static partial Regex Moment();
    /// <summary>Words that still say when, so the moment was not read in full.</summary>
    [GeneratedRegex(@"\b(today|tomorrow|tonight|morning|afternoon|evening|weekend|(tomorrow|(mon|tues|wednes|thurs|fri|satur|sun)day) night|(next|this|every|each|last) \w+|next|this|every|on|by|at|in|(at|by) (noon|midnight|\d{1,2}(:\d\d)?( ?[ap]\.?m\.?)?)|in (\w+ ){1,4}(minutes?|hours?|days?|weeks?|months?|years?))$|^(every|each|next|later)\b"
        // A day that no rule reads: "on January 5th", "on the first", "on 1/5", "on Wednesday" when it is Wednesday.
        + @"|\b(january|february|march|april|may|june|july|august|september|october|november|december)( (the )?(\d{1,2}(st|nd|rd|th)?|" + Nth + @"))?(,? \d{4})?$|\b(\d{1,2}(st|nd|rd|th)|on the (last|" + Nth + @")|\d{1,2}[/.-]\d{1,2}([/.-]\d{2,4})?)$"
        // More than one time, and "the day after", of which the rest was taken for the moment.
        + @"|\b(daily|nightly|weekly|monthly|yearly|hourly|weekdays?|weekends|weeknights?|(mon|tues|wednes|thurs|fri|satur|sun)days?|(every|each)( \w+){2,3}|and|or|but|after|before|from|until|till|from now)$"
        // "An hour before my flight at six".
        + @"|\b(minutes?|hours?|days?|weeks?|months?) (before|after|prior to|ahead of)\b", RegexOptions.IgnoreCase)] private static partial Regex Leftover();
    private const string Nth = "(twenty |thirty )?(first|second|third|fourth|fifth|sixth|seventh|eighth|ninth)|tenth|eleventh|twelfth|(thir|four|fif|six|seven|eigh|nine)teenth|twentieth|thirtieth";
    /// <summary>"Save this as ..." a file, a picture, or "as it is": nothing a scene would be called.</summary>
    [GeneratedRegex(@"^(a|an|it|is|we|you|he|she|they|before|usual|always|discussed|well|soon|my|this|that)\b|'s\b|\.\w{2,4}$|\b(pdf|document|file|draft|copy|template|jpe?g|png|image|picture|photo|screenshot|bookmark|favou?rites?|default|contact|resume|cv|note|word|excel|csv)\b", RegexOptions.IgnoreCase)] private static partial Regex NoName();
    /// <summary>A new document that was never saved.</summary>
    [GeneratedRegex(@"^(document|book|presentation|untitled|unbenannt|drawing)[ -]?\d*( |$)", RegexOptions.IgnoreCase)] private static partial Regex Nameless();
    [GeneratedRegex(@"\b([ap]\.?m\b|noon|midnight|morning|afternoon|evening|tonight|1[3-9]:\d\d|2[0-3]:\d\d)|^in\b|\d ?[ap]m\b", RegexOptions.IgnoreCase)] private static partial Regex Certain();
}
