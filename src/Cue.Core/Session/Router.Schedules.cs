using System.Text.RegularExpressions;
using Cue.Core.Pc;
using Cue.Core.Scenes;

namespace Cue.Core.Session;

/// <summary>
/// "Every weekday at nine, run focus time". Nobody may be at the PC then, and the words are old. So only a routine of the owner's and commands
/// that need neither Claude nor the window in front can be set, and nothing that ends the session.
/// </summary>
public sealed partial class Router
{
    internal const string NoPower = "I never restart, shut down, sign out, sleep or lock the PC at a set time, because open work could be lost while nobody is there.";
    internal const string NoClaude = "At a set time I only run your routines and plain commands, such as “volume 20” or “open Spotify”.";
    internal const string NotSoOften = "I can do things every day, every weekday, once a week or once a month. Say it like this: every Monday at nine, run focus time.";
    internal const string NoSuchTime = "I am not sure which time you mean. Say it with the day, and with morning or evening, such as “tomorrow at seven in the evening”.";
    internal const string OneThing = "At a set time I do one thing. Make a routine of these first, and then tell me when to run it.";

    /// <summary>What Cue does by itself. Null: nothing in this Cue does.</summary>
    internal Timers? Schedules { get; init; }

    private static Instant Do(ScheduleAsk ask) => new([], InstantAct.Schedule) { Schedule = ask };

    /// <summary>Null: these words are about something else.</summary>
    private Instant? Scheduled(string words)
    {
        if (Schedules is not { } set || words.Length > 200) return null;
        var text = Spoken.Clean(Correcting().Replace(Spoken.Clean(words), ""));
        var low = Spoken.Phrase(text);
        if (ScheduleWords.Lists(low)) return Do(new(ScheduleOp.List));
        if (set.All.Count > 0 && Ending(low, set) is { } ends) return Do(ends);
        if (!ScheduleWords.MayBe(text) || ScheduleWords.Take(text, clock.Now) is not { } said || NotOurs().IsMatch(said.Body)) return null;
        return Asked(said) is { } ask ? Do(ask) : null;
    }

    private ScheduleAsk? Ending(string low, Timers set)
    {
        if (RunsWhen().Match(low) is { Success: true } m)
            return ScheduleWords.Find(new(m.Groups["n"].Value, null, false, false), set.All, clock.Now) is { Count: > 0 } those
                ? new(ScheduleOp.Tell, Spoken.Upper($"{(those[0].Routine ? ScheduleWords.Title(those[0]) + " runs" : $"“{those[0].Label}” is done")} {List([.. those.Select(t => ScheduleWords.When(t, clock))])}.")) : null;
        if (ScheduleWords.Ends(low, clock.Now) is not { } end) return null;
        if (end.Which.All) return new(ScheduleOp.Cancel, Ids: [.. set.All.Select(t => t.Id)]);
        var found = ScheduleWords.Find(end.Which, set.All, clock.Now);
        if (found.Count == 0) return end.Which.Named ? new(ScheduleOp.Tell, "Nothing like that is scheduled. Say “what is scheduled” to hear what is.") : null;
        var day = ScheduleWords.Day(end.Which.When, clock.Now);
        if (found.Count > 1 && !(end.Skip && found.All(t => RoutineWords.Key(t.Label) == RoutineWords.Key(found[0].Label))))
            return new(ScheduleOp.Tell, $"There are {found.Count} of those: {List([.. found.Select(t => $"{ScheduleWords.Title(t)} {ScheduleWords.When(t, clock)}")])}. Say it again with the time.");
        // "Cancel focus time tomorrow" is about tomorrow, and not about every day after it.
        return end.Skip || day is not null && found[0].Every != Repeat.Once ? new(ScheduleOp.Skip, Ids: [.. found.Select(t => t.Id)], On: day) : new(ScheduleOp.Cancel, Ids: [.. found.Select(t => t.Id)]);
    }

    private ScheduleAsk? Asked(ScheduleWords.Split said)
    {
        var (when, body, leads) = said;
        var (what, routine, power) = Doable(body, leads, when.Every != Repeat.Once);
        // "Mute the PC today" and, in the evening, "play music tonight" are said for now.
        if (when.Kind == TimeKind.NoClock && when.Every == Repeat.Once && Nowish().IsMatch(when.Said) && !(when.Said.Contains("tonight", StringComparison.OrdinalIgnoreCase) && clock.Now.Hour < 17)) return null;
        if (power is null && what is null)
        {
            if (when.Kind == TimeKind.NoClock && when.Every == Repeat.Once) return null;
            if (Unknown().Match(body) is { Success: true } no && Routines is { } book && book.Get(no.Groups["n"].Value) is null)
                return new(ScheduleOp.Tell, $"There is no routine called {RoutineWords.Trim(no.Groups["n"].Value)}. " + (book.All.Count == 0 ? "You have none yet." : $"You have {List(book.Names)}."));
            if (RoutineWords.Split(body) is { Count: > 1 } parts && parts.All(p => Doable(p, leads, true) is { What: not null })) return new(ScheduleOp.Tell, OneThing);
            // Only words that are surely an order for later. "Tell Sam we meet at five" is one for now.
            if (!(leads ? Later() : LaterAtEnd()).IsMatch(body)) return null;
        }
        return when.Kind switch
        {
            TimeKind.Never => new(ScheduleOp.Tell, NotSoOften),
            TimeKind.Unclear => new(ScheduleOp.Tell, NoSuchTime),
            _ when power is not null => new(ScheduleOp.Remind, body, When: when, Why: power),
            _ when what is null => new(ScheduleOp.Remind, body, When: when, Why: NoClaude),
            _ when what.Length > 120 => new(ScheduleOp.Tell, "That is too long to keep. Make a routine of it, and tell me when to run that."),
            _ => new(ScheduleOp.Set, what, routine, when),
        };
    }

    /// <summary>What Cue would do by itself at a set time.</summary>
    /// <param name="leads">Words behind the time are surely the request. Before it, "search for flights at nine" may be all of it.</param>
    private (string? What, bool Routine, string? Power) Doable(string body, bool leads, bool often)
    {
        if (EndsSession(body)) return (null, false, NoPower);
        if (Routines is { } book && RoutineWords.Find(body, book, w => Match(w, null, ahead: true) is not null) is { } routine)
            return routine.Steps.FirstOrDefault(EndsSession) is { } step ? (null, true, $"{routine.Name} has the step “{Words.Cut(step.TrimEnd('.'), 60)}”. {NoPower}") : (routine.Name, true, null);
        return Alone(body, leads, often) ? (body, false, null) : (null, false, null);
    }

    /// <summary>It ends the session or leaves the PC to itself. Also for the steps of a routine, before each run.</summary>
    internal bool EndsSession(string words) => PowerWords().IsMatch(Spoken.Phrase(Spoken.Clean(words))) || Match(words, null, ahead: true) is { } found && found.Steps.Any(EndsSession);

    internal static bool EndsSession(Step step) => step switch
    {
        Step.System s => SystemWord.Parse(s.What) is { Ends: true } || Bare(s.What) is "lock" or "sleep",
        Step.Key k => k.Keys.Contains("win") && k.Keys.Contains("l"),
        Step.Run r => PowerCommand().IsMatch(r.Command),
        _ => false,
    };

    /// <summary>A command that means the same whatever window is in front.</summary>
    private bool Alone(string body, bool leads, bool often)
    {
        if (Match(body, null, ahead: true) is { } plain && Fits(plain)) return true;
        // "Mute" is the microphone in a call. "Close Spotify" needs a window that is there at that time, and not now.
        if (Match(body, Desk, ahead: true) is { Steps: [Step.Volume] }) return true;
        return Handled().Match(Spoken.Phrase(body)) is { Success: true } m && AppMatch.Find(m.Groups["a"].Value, apps()) is { } app
            && Match(body, Desk with { Windows = [new OpenWindow(1, 1, app, app, new Box(0, 0, 100, 100), Front: false)] }, ahead: true) is { Steps: [Step.Close or Step.Minimize or Step.Focus or Step.Snap] };

        bool Fits(Instant i) => i.Act switch
        {
            InstantAct.ReadNotes => leads,
            // "Tomorrow at nine, what's the weather?" wants to know it now.
            InstantAct.Weather => leads && often,
            InstantAct.None => i.Steps.Count > 0 && i.Steps.All(s => s switch
            {
                Step.Volume or Step.Media or Step.Brightness or Step.Open or Step.Go => true,
                Step.Web or Step.Timer => leads,
                Step.Scene scene => scene.Act != SceneAct.Save,
                // Which scene is open then, nobody knows now.
                Step.Say say => say.Text == SceneDirector.NoScene,
                Step.System sys => SystemWord.Parse(sys.What) is not { Kind: SystemKind.CallOff or SystemKind.CueSettings },
                _ => false,
            }),
            _ => false,
        };
    }

    private static readonly ScreenState Desk = new() { App = "File Explorer", Exe = "explorer.exe", Title = "Files", Handle = 2, Windows = [] };

    /// <summary>These have a time of their own already, or are questions about one.</summary>
    [GeneratedRegex(@"^(?:remind|wake|alarm|timer|snooze|note|remember|make a note|(?:what|when|where|who|why|how|which|is|are|was|will|does|do|did|has|have|should)\b(?!(?:'?s| is) the weather))|\b(?:alarms?|reminders?)\b", RegexOptions.IgnoreCase)] private static partial Regex NotOurs();
    [GeneratedRegex(@"\b(?:today|this|tonight)\b|^in the ", RegexOptions.IgnoreCase)] private static partial Regex Nowish();
    [GeneratedRegex(@"^(?:when|what time|how often) (?:does|will|do you|is) (?:run |start )?(?<n>.+?)(?: run| start| scheduled| done| next| again)*$", RegexOptions.IgnoreCase)] private static partial Regex RunsWhen();
    [GeneratedRegex(@"^(?:run|start|do|begin|launch|open)(?: up)? (?:the |my |our )?(?:(?<n>.+) routine|routine (?:called |named )?(?<n>.+))$", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)] private static partial Regex Unknown();
    [GeneratedRegex(@"^(?:reply|answer|respond|send|tell|text|email|e-mail|message|write|post|type|read|check|summari[sz]e|archive|delete|sort|clean|download|print|refresh|reload|click|press|run|close|quit|upload|forward|fill|copy|translate)\b", RegexOptions.IgnoreCase)] private static partial Regex Later();
    [GeneratedRegex(@"^(?:check|summari[sz]e|archive|delete|sort|clean|download|print|refresh|reload|click|press|run|close|quit|upload|back up)\b", RegexOptions.IgnoreCase)] private static partial Regex LaterAtEnd();
    [GeneratedRegex(@"^(?:close|quit|exit|minimi[sz]e|maximi[sz]e|switch to|go to|focus|focus on|show me) (?:the |my )?(?<a>.+)$", RegexOptions.IgnoreCase)] private static partial Regex Handled();
    [GeneratedRegex(@"^(?:please )?(?:(?:shut|power|turn|switch) ?(?:down|off)|shutdown|restart|re-?boot|(?:sign|log) ?(?:me )?(?:out|off)|hibernate|sleep|go to sleep|suspend|lock)(?: (?:the |my |this )?(?:pc|computer|laptop|machine|screen|windows))?$|^(?:turn|switch|shut|power) (?:the |my |this )?(?:pc|computer|laptop|machine|windows) (?:off|down)$|^(?:put|send) (?:the |my |this )?(?:pc|computer|laptop|machine|screen) (?:to|in|into) (?:sleep|hibernation|standby)(?: mode)?$", RegexOptions.IgnoreCase)] private static partial Regex PowerWords();
    [GeneratedRegex(@"\b(?:shutdown|logoff|restart-computer|stop-computer|rundll32\S*\s+(?:user32|powrprof)|psshutdown|tsdiscon|rwinsta|lockworkstation|setsuspendstate)\b|win32shutdown", RegexOptions.IgnoreCase)] private static partial Regex PowerCommand();
}
