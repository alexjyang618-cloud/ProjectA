using System.Text.RegularExpressions;
using Cue.Core.Notes;

namespace Cue.Core.Session;

/// <summary>What is said about timers that are there already, or that rang.</summary>
public sealed partial class Router
{
    /// <summary>So long after a timer was set, changed or rang, "make it fifteen" may be about it, when nothing was said in between.</summary>
    private static readonly TimeSpan TimerMemory = TimeSpan.FromMinutes(2);
    private static readonly TimerPick AnyTimer = new("timer", "", false);

    private bool Running => Timers is { All.Count: > 0 };

    /// <summary>The timer was the last thing between Cue and the owner: at most the request that set it came since.</summary>
    private bool TimerTalk => Timers?.Touched is { } t && clock.Now - t.At < TimerMemory && recent.All.Count(e => e.At >= t.At) <= (t.Rang || t.At == Aside ? 0 : 1);

    /// <summary>When a timer was changed beside a request that ran. That request, once it is over, is what was talked of last.</summary>
    internal DateTime? Aside { get; set; }

    /// <summary>The timer that was the last thing between Cue and the owner, and still runs or is paused.</summary>
    private TimerItem? Spoke => TimerTalk && Timers is { Touched: { Rang: false } t } timers ? timers.All.FirstOrDefault(x => x.Id == t.Id && !x.Reminder) : null;

    /// <summary>What "keep going", "again" or "go on" would continue here, by when it was last spoken of: a paused timer or a scrolled page. Null: nothing.</summary>
    internal DateTime? GoesOnFrom(string words)
    {
        var low = Spoken.Phrase(Spoken.Clean(words));
        if (low is "again" or "keep going" && lastScroll is { } s && clock.Now - s.At <= ScrollMemory) return s.At;
        return Spoke is { Paused: true } && Resuming().IsMatch(low) ? Timers!.Touched!.Value.At : null;
    }

    /// <summary>"Pause it" is about the timer that was just spoken of: when that was. Null: it is not.</summary>
    internal DateTime? PausesTimer(string words) => Spoke is { Paused: false } && Pausing().IsMatch(Spoken.Phrase(Spoken.Clean(words))) ? Timers!.Touched!.Value.At : null;

    /// <summary>
    /// "Undo that" and "make it fifteen" while a request runs are about that request, unless the timer came after it or the words name what
    /// they mean.
    /// </summary>
    internal bool Loose(Instant instant, string words, DateTime began) => instant.Act switch
    {
        InstantAct.UndoForget => true,
        InstantAct.UndoNote => NoteWords.TakesBackAnything(words),
        InstantAct.Timers or InstantAct.CancelTimers => !Naming().IsMatch(words) && (Pronoun().IsMatch(words) || !Unit().IsMatch(words))
            && !(Timers?.Touched is { } t && t.At >= began) && !(Timers?.Desk.Pending is { } p && p.At >= began),
        _ => false,
    };

    private static Instant Ask(TimerOp op, TimerPick pick, TimeSpan? by = null, double? bare = null) => new([], InstantAct.Timers) { Ask = new(op, pick, by) { Bare = bare } };

    /// <summary>"Cancel that" right after a timer was set means the timer. The words for it, or null.</summary>
    internal string? UndoTimer(string words) => TimerTalk && Timers is { Touched: { Rang: false } t } timers && timers.All.FirstOrDefault(x => x.Id == t.Id) is { } item
        && Undo().IsMatch(Spoken.Phrase(Spoken.Clean(words))) ? $"cancel that {item.Kind}" : null;

    /// <summary>Before the rules for music, scrolling and new timers: these words are about a timer only because it was just spoken of.</summary>
    private void TimerTalks()
    {
        // Cue has asked which one: "the pasta one", "the first", "both". "The ten minute timer" is an answer then, and no new timer.
        When(".+", (_, now) => Timers?.Desk.Pending is { } open && recent.All.Count(e => e.At >= open.At) <= 1 && TimerWords.Target(now.Low, answer: true) is { } which && Timers.Desk.Knows(open.Ask, which) is { } pick
            ? Ask(open.Ask.Op, pick, open.Ask.By, open.Ask.Bare) : null);
        When("(?<go>.+)", (m, _) => Spoke is { Paused: true } && Resuming().IsMatch(m.Groups["go"].Value) ? Ask(TimerOp.Resume, That) : null);
        When("(?<it>.+)", (m, _) => PausesTimer(m.Groups["it"].Value) is not null ? Ask(TimerOp.Pause, That) : null);
        When("(restart|reset) (it|that|this)|start (it|that) (over|again|over again)|start over", (_, _) => Spoke is not null ? Ask(TimerOp.Restart, That) : null);
    }

    private static readonly TimerPick That = AnyTimer with { Which = TimerWhich.That };

    private void TimerRules()
    {
        // "cancel the timer", "stop the ten minute timer", "delete the reminder to call mom", "turn the pasta timer off"
        When("(cancel|stop|delete|clear|remove|turn off|shut off|switch off|end|kill|get rid of|dismiss) (?<t>.+)|(turn|shut|switch) (?<t>.+(timer|alarm|reminder)s?) off", (m, _) =>
            Meant(m.Groups["t"].Value) is { } pick ? new Instant([], InstantAct.CancelTimers, pick) : null);

        When("(pause|hold|freeze|suspend) (?<t>.+)", (m, _) => OfTimer(m) is { } pick ? Ask(TimerOp.Pause, pick) : null);
        When("(resume|continue|unpause|unfreeze|un pause) (?<t>.+)", (m, _) => OfTimer(m) is { } pick ? Ask(TimerOp.Resume, pick) : null);
        When("(restart|reset|rerun|repeat|start over) (?<t>.+?)( again)?|(start|run|set) (?<t>.+?) (over|over again|again|anew|from the (beginning|start|top))|(the )?same timer( again)?", (m, _) =>
            !m.Groups["t"].Success ? Ask(TimerOp.Restart, AnyTimer) : OfTimer(m) is { All: false } pick && !m.Value.StartsWith("set a ", StringComparison.Ordinal) ? Ask(TimerOp.Restart, pick) : null);
        When("(start|go on with|carry on with) (?<t>.+)", (m, _) => Timers?.All.Any(t => t.Paused) == true && OfTimer(m) is { Length: null } pick ? Ask(TimerOp.Resume, pick) : null);

        // "add two minutes to the pasta timer", "put five more minutes on it"
        When("(add|put|tack) (?<a>.+?) (to|on|onto) (?<t>.+)|give (?<t>it|that|.*timer) (?<a>.+)", (m, now) => More(m.Groups["a"].Value, m.Groups["t"].Value, 1, now.Low.StartsWith("add ", StringComparison.Ordinal)));
        When("(extend|lengthen|increase|prolong) (?<t>.+?) by (?<a>.+)|(make|set) (?<t>it|that|.*?timer) (?<a>[a-z0-9 .\\-]+?) longer", (m, _) => More(m.Groups["a"].Value, m.Groups["t"].Value, 1));
        When("(take|remove|subtract|cut|knock) (?<a>.+?) (off of|off|from) (?<t>.+)|(shorten|reduce|decrease|cut) (?<t>.+?) by (?<a>.+)|(make|set) (?<t>it|that|.*?timer) (?<a>[a-z0-9 .\\-]+?) shorter", (m, _) => More(m.Groups["a"].Value, m.Groups["t"].Value, -1));
        // Without a name. What rings, or rang a moment ago, comes first; then a timer that runs. Without either the words are about something else.
        When(".*(more|another|extra|additional).*|add .+", (_, now) =>
        {
            if (Timers is null || TimerWords.Amount(Bringing().Replace(now.Low, "")) is not { } a || !a.More && !now.Low.StartsWith("add ", StringComparison.Ordinal)) return null;
            // "Ten more" needs a timer that was just spoken of, and "another one" is not one minute.
            if (a.Length is null && (now.Low.Contains("another") || !TimerTalk && Timers.Rings.Up.Count == 0)) return null;
            var by = a.Length ?? TimeSpan.FromMinutes(a.Bare!.Value);
            return Timers.Rings.Current.Count > 0 ? Ask(TimerOp.Snooze, new("", "", false), by) : Timers.All.Any(t => !t.Reminder) ? Ask(TimerOp.Add, AnyTimer, by) : null;
        });

        // "change the timer to fifteen minutes", "make the pasta timer 8 minutes", "set my timer to an hour"
        When("(?<v>change|make|set|reset|switch|adjust|move|put) (?<t>(the |my |that |this )?([a-z0-9 \\-]+? )?timer)( to| into| at| be)? (?<a>[a-z0-9 .\\-]+?)( instead| long)?", (m, now) =>
        {
            if (Target(m.Groups["t"].Value) is not { Kind: "timer", All: false } pick || TimerWords.Amount(m.Groups["a"].Value) is not { More: false } a) return null;
            // "Set the timer to ten minutes" sets one when there is none.
            var set = m.Groups["v"].Value is "set" or "put" or "make" && Timers?.All.Any(t => !t.Reminder) != true;
            return set ? a.Length is { } t && t <= TimeSpan.FromDays(1) && pick.Length is null ? new Step.Timer(t, Spoken.Upper(pick.Label)) : null : Ask(TimerOp.Set, pick, a.Length, a.Bare);
        });
        // "make it fifteen", "fifteen minutes instead"
        When("(make|change|set|switch) (it|that)( to| into)? (?<a>.+?)( instead| in total| altogether)?|(?<a>.+) instead|i meant? (?<a>.+)", (m, _) =>
            TimerTalk && Timers!.Touched is { Rang: false } t && Timers.All.FirstOrDefault(x => x.Id == t.Id) is { Reminder: false } && TimerWords.Amount(m.Groups["a"].Value) is { More: false } a
                ? Ask(TimerOp.Set, AnyTimer with { Which = TimerWhich.That }, a.Length, a.Bare) : null);

        When("snooze.*", (_, now) => TimerWords.ToSnooze(now.Low) is { } s ? Ask(TimerOp.Snooze, s.Pick ?? new("", "", false), s.By) : null);
    }

    private void MoreTimerRules()
    {
        // "how long is left on the pasta timer", "when does the ten minute timer go off"
        When("how (much time|much longer|much|long|many minutes)( is| are|'s| do i have| does| has)?( left| remaining| to go)? (on|for|in|until|till|with) (?<t>.+?)( left| remaining| to go| (goes|go) off| rings| is (done|over|up)| ends| have| has)?|(when|what time) (does|will|is|do) (?<t>.+?) (go off|going off|ring|end|finish|done|over|up|due|set for)|(how is|how's|check|check on|what about) (?<t>.+?)( doing| looking)?|how (much time|long) (does|has) (?<t>.+?) (have|got)( left)?|how (much time|long) is (?<t>.+?) (set for|at)", (m, _) =>
            Target(m.Groups["t"].Value) is { } pick ? new Instant([], InstantAct.TimersLeft, pick) : null);

        When("what did i miss( while i (was|were) (away|gone|out|asleep|sleeping|in the .+))?|did i miss (anything|something|any)( while i was (away|gone|out|asleep))?|(what|who) (was|is) (that|it)( (ringing|beeping|sound|noise|chime))?|what (just )?(rang|went off)|what's (that )?(ringing|beeping|that (sound|noise))|anything while i was (away|gone|out)", (_, _) =>
            Timers is { Rings.Missed.Count: > 0 } ? Ask(TimerOp.Missed, new("", "", true)) : null);
        When("did i miss (?<t>(a|an|any|the|my) .+)|(what|which) (?<t>(timer|alarm|reminder)s?) (did i miss|went off|rang|(has|have) (gone off|rung)|is (that|this|it|ringing)|was (that|it))( .*)?|(any|do i have any) missed (?<t>(timer|alarm|reminder)s?)", (m, _) =>
            Loosely(m.Groups["t"].Value) is { } pick ? Ask(TimerOp.Rang, pick with { All = true }) : null);
        When("(did|has|have) (?<t>.+?) (go|gone|went) off( yet| already| while i was (away|gone|out))?|(did|has|have) (?<t>.+?) (ring|rung|rang|finish|finished|end|ended|run out|run down)( yet| already| while i was (away|gone|out))?|is (?<t>.+?) (done|over|finished|up|ringing)( yet| already)?", (m, _) =>
            Loosely(m.Groups["t"].Value) is { } pick ? Ask(TimerOp.Rang, pick) : null);
    }

    /// <summary>"a timer", "any alarms", "one of my timers".</summary>
    private static TimerPick? Loosely(string t) => TimerWords.Target(Some().Replace(t, "")) is { Kind.Length: > 0 } pick ? pick : null;

    private static TimerPick? Target(string t) => TimerWords.Target(t) is { Kind.Length: > 0 } pick ? pick : null;

    /// <summary>The name of a timer; also "the last one" while the talk is about timers.</summary>
    private TimerPick? Meant(string t) => TimerWords.Target(t) is { } pick && (pick.Kind.Length > 0 || Running && TimerTalk) ? pick : null;

    /// <summary>Only a timer can be stopped and started. For a reminder Claude finds the right answer.</summary>
    private TimerPick? OfTimer(Match m) => Meant(m.Groups["t"].Value) is { Kind: "timer" or "" } pick ? pick with { Kind = "timer" } : null;

    private Instant? More(string amount, string target, int sign, bool adding = false)
    {
        if (TimerWords.Amount(amount) is not { } a) return null;
        var pick = target is "it" or "that" or "this" ? TimerTalk ? AnyTimer with { Which = TimerWhich.That } : null
            : Target(target)
            // "Add two minutes to the pasta"
            ?? (Meant(target) is { } one ? one with { Kind = "timer" } : Article().Replace(target, "") is var name && Timers?.All.Any(t => !t.Reminder && t.Label.Equals(name, StringComparison.OrdinalIgnoreCase)) == true ? AnyTimer with { Label = name } : null);
        return pick is null ? null : Ask(TimerOp.Add, pick, sign * (a.Length ?? TimeSpan.FromMinutes(a.Bare!.Value)));
    }

    [GeneratedRegex(@"^(cancel|cancel (that|it)|undo( that| it)?|delete (that|it)|take (that|it) back|turn (that|it) off)$")] private static partial Regex Undo();
    [GeneratedRegex(@"^(pause|hold|freeze) (it|that|this)$")] private static partial Regex Pausing();
    [GeneratedRegex(@"^(resume|unpause|un pause|continue|go on|carry on|keep going|(resume|unpause|continue|start) (it|that|this)( again)?)$")] private static partial Regex Resuming();
    [GeneratedRegex(@"\b(timers?|alarms?|reminders?|countdown|snooze|notes?)\b", RegexOptions.IgnoreCase)] private static partial Regex Naming();
    [GeneratedRegex(@"\b(it|that|this|instead|meant?)\b", RegexOptions.IgnoreCase)] private static partial Regex Pronoun();
    [GeneratedRegex(@"\b(minutes?|seconds?|hours?)\b", RegexOptions.IgnoreCase)] private static partial Regex Unit();
    [GeneratedRegex(@"^(a|an|any|one)( of my| of the)? ")] private static partial Regex Some();
    [GeneratedRegex(@"^(add|give me|give it|i need|i want|make it|let me have|put on|just|maybe) ")] private static partial Regex Bringing();
}
