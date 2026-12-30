using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>A timer by its place among the others.</summary>
public enum TimerWhich { Any, First, Second, Third, Last, Next, Longest, Shortest, Other, That }

internal enum TimerOp { Add, Set, Pause, Resume, Restart, Snooze, Missed, Rang, Cancel }

/// <summary>What the owner wants of a timer that is there, or was.</summary>
/// <param name="By">How much more (or less), how long from now, or when to ring again.</param>
internal sealed record TimerAsk(TimerOp Op, TimerPick Pick, TimeSpan? By = null)
{
    /// <summary>"Make it fifteen": the timer itself says fifteen what.</summary>
    public double? Bare { get; init; }
}

/// <summary>How people name a timer, a stretch of time and what they say to one that rings. Only words; which timers there are is not known here.</summary>
internal static partial class TimerWords
{
    /// <summary>"the ten minute timer", "my alarm", "all timers", "the timer for the pasta", "the last timer", "the timer with five minutes left". Null: it is something else.</summary>
    /// <param name="answer">Cue has just asked which one, so "the pasta one", "the first" and "pasta" say it too.</param>
    public static TimerPick? Target(string text, bool answer = false)
    {
        var s = text.Trim();
        if (Named().Match(s) is { Success: true } m)
        {
            var kind = m.Groups["k"].Value is "countdown" ? "timer" : m.Groups["k"].Value;
            var pick = new TimerPick(kind, "", m.Groups["a"].Success || m.Groups["s"].Success);
            if (Which(m.Groups["d"].Value.Trim(), pick) is not { } first) return null;
            pick = first;
            if (m.Groups["left"].Success) return Spoken.Length(m.Groups["left"].Value) is { } left ? pick with { Left = left } : null;
            if (!m.Groups["of"].Success) return m.Groups["p"].Value is "that " or "this " && pick == new TimerPick(kind, "", false) ? pick with { Which = TimerWhich.That } : pick;
            // "Reset the timer to ten minutes" says what it should be, and not which one it is.
            if (m.Groups["to"].Success && Amount(m.Groups["of"].Value) is not null) return null;
            if (Spoken.Length(m.Groups["of"].Value) is { } length) return pick with { Length = length };
            return Label(Article().Replace(m.Groups["of"].Value, ""), 6) is { Length: > 0 } label && pick.Label.Length == 0 ? pick with { Label = label } : null;
        }
        if (s is "that one" or "this one") return new TimerPick("", "", false, Which: TimerWhich.That);
        if (!answer && !One().IsMatch(s)) return null;
        if (s is "all" or "both" or "all of them" or "both of them" or "all of those" or "the lot" or "everything") return new TimerPick("", "", true);
        if (Remaining().Match(s) is { Success: true } r && Spoken.Length(r.Groups["left"].Value) is { } rest) return new TimerPick("", "", false, Left: rest);
        return Which(Article().Replace(One().Replace(s, ""), ""), new TimerPick("", "", false));
    }

    private static TimerPick? Which(string d, TimerPick pick)
    {
        if (d.Length == 0 || Filler().IsMatch(d)) return pick;
        var which = d switch
        {
            "first" or "1st" or "oldest" => TimerWhich.First, "second" or "2nd" => TimerWhich.Second, "third" or "3rd" => TimerWhich.Third,
            "last" or "latest" or "newest" or "most recent" => TimerWhich.Last, "next" or "soonest" => TimerWhich.Next, "longest" or "longer" or "long" => TimerWhich.Longest,
            "shortest" or "shorter" or "short" => TimerWhich.Shortest, "other" => TimerWhich.Other, _ => TimerWhich.Any,
        };
        if (which != TimerWhich.Any) return pick with { Which = which };
        var words = Spoken.Parts(d); var at = 0;
        if (Spoken.Length(words, ref at) is { } length)
        {
            // "The ten minute pasta timer"
            if (at == words.Length) return pick with { Length = length };
            return Label(string.Join(' ', words[at..]), 2) is { } both ? pick with { Length = length, Label = both } : null;
        }
        return Label(d, 3) is { } label ? pick with { Label = label } : null;
    }

    /// <summary>"seven am" is a time and "music and the" the end of something else: those are no names.</summary>
    private static string? Label(string s, int most) => s.Length == 0 || s.Split(' ').Length > most || NoLabel().IsMatch(s) ? null : s;

    /// <summary>"five minutes", "five more minutes", "another minute", "a couple of minutes", "ten more", and "fifteen" as a bare number.</summary>
    public static (TimeSpan? Length, double? Bare, bool More)? Amount(string text)
    {
        var more = Extra().IsMatch(text);
        var s = Space().Replace(Extra().Replace(text, m => m.Value is "another" ? "another" : ""), " ").Trim();
        // "another minute" is one, "another five minutes" are five.
        s = Another().Replace(s, m => m.Groups["one"].Success ? "one " + m.Groups["one"].Value : "").Trim();
        s = Couple().Replace(s, "two ");
        if (Spoken.Length(s) is { } length) return (length, null, more);
        return Spoken.Whole(s) is { } n && n is > 0 and <= 999 ? (null, (double)n, more) : null;
    }

    // ---- what is said to a timer that rings ----

    internal enum Reply { Stop, Snooze }

    /// <summary>What these words say to something that rings. Null: they are about something else.</summary>
    public static (Reply Say, TimeSpan? By, TimerPick? Pick)? ToRing(string words)
    {
        var s = Spoken.Phrase(Spoken.Clean(words));
        if (Router.IsStop(words) || Router.IsNod(words) || Off().IsMatch(s)) return (Reply.Stop, null, null);
        if (Ending().Match(s) is { Success: true } e && Target(e.Groups["t"].Value) is { Left: null } pick) return (Reply.Stop, null, pick);
        return ToSnooze(s) is { } by ? (Reply.Snooze, by.By, by.Pick) : null;
    }

    /// <summary>"snooze", "snooze the alarm for ten", "five more minutes", "remind me again in half an hour".</summary>
    public static (TimeSpan? By, TimerPick? Pick)? ToSnooze(string s)
    {
        if (SnoozeAlone().Match(s) is { Success: true } m)
        {
            TimerPick? pick = null;
            if (m.Groups["t"].Success && (pick = Target(m.Groups["t"].Value)) is null) return null;
            if (!m.Groups["a"].Success) return (null, pick);
            return Minutes(m.Groups["a"].Value) is { } by ? (by, pick) : null;
        }
        if (Later().IsMatch(s)) return (null, null);
        if (AgainIn().Match(s) is { Success: true } again) return Minutes(again.Groups["a"].Value) is { } by ? (by, null) : null;
        if (GiveMe().Match(s) is { Success: true } give && Amount(give.Groups["a"].Value) is { } amount && (amount.More || give.Groups["g"].Value.StartsWith("add", StringComparison.Ordinal))) return ((amount.Length ?? Of(amount.Bare)), null);
        return null;
    }

    private static TimeSpan? Minutes(string text) => Amount(text) is { } a ? a.Length ?? Of(a.Bare) : null;
    private static TimeSpan? Of(double? minutes) => minutes is { } n ? TimeSpan.FromMinutes(n) : null;

    private const RegexOptions Plain = RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant;
    [GeneratedRegex(@"^(?<a>(all|both|every)( of)? )?(?<p>(the|my|that|this|those|these|our) )?(?<d>.+? )?(?<k>timer|alarm|reminder|countdown)(?<s>s)?( (with|that has|that's got|thats got|which has) (?<left>.+?)( left| remaining| to go)( on it)?| (for|called|named|about|(?<to>to)) (?<of>.+))?$", Plain)] private static partial Regex Named();
    [GeneratedRegex(@" ones?$", Plain)] private static partial Regex One();
    [GeneratedRegex(@"^(the )?(one |timer )?(with|that has) (?<left>.+?)( left| remaining| to go)( on it)?$", Plain)] private static partial Regex Remaining();
    [GeneratedRegex(@"^(the|my|a|an|that|this)\b ?", Plain)] private static partial Regex Article();
    [GeneratedRegex(@"^(current|running|active|whole|damn|stupid|bloody|little|existing)$", Plain)] private static partial Regex Filler();
    [GeneratedRegex(@"\b(and|or|the|my|your|a|an|is|then|all|every|each|no|not|any|am|pm|p\.m|a\.m|oclock|o'clock|noon|midnight|tomorrow|today|tonight|\d+(:\d+)?|app|new|another|again|when|if|except|but|last|seconds?|minutes?|hours?|days?)\b", Plain)] private static partial Regex NoLabel();
    [GeneratedRegex(@"\b(more|extra|additional|another)\b", Plain)] private static partial Regex Extra();
    [GeneratedRegex(@"^(an? )?another (?<one>(second|minute|hour)\b)?", Plain)] private static partial Regex Another();
    [GeneratedRegex(@"^(a )?couple( of)? ", Plain)] private static partial Regex Couple();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();
    [GeneratedRegex(@"^(silence|dismiss|dismiss (it|that|this|all|them)|(turn|shut|switch) (it|that|this|them) off|(turn|shut|switch) off (it|that)|stop (ringing|beeping|it all|them|all of them|the (ringing|beeping|noise|sound|chime))|(i'm|im|i am) (up|awake|coming|on it)|i (heard|hear) (you|it|that)|enough|that's enough|thats enough|got that|yes i know|i know|okay okay|okay stop|okay i'm up|heard)$", Plain)] private static partial Regex Off();
    [GeneratedRegex(@"^(stop|cancel|turn off|shut off|switch off|end|silence|dismiss|clear|kill|mute|quiet) (?<t>.+)$", Plain)] private static partial Regex Ending();
    [GeneratedRegex(@"^(snooze (?!for |by )(?<t>.*?(timer|alarm|reminder)s?)|snooze (it|that|this)|snooze)( (for |by )?(?<a>.+))?$", Plain)] private static partial Regex SnoozeAlone();
    [GeneratedRegex(@"^(later|not yet|remind me (later|again)( later)?|ask me later|again later|a bit later|in a bit)$", Plain)] private static partial Regex Later();
    [GeneratedRegex(@"^((remind|tell|wake|call|ping) me( up)?( again| about (it|that|this)( again)?)?|ring( again)?|again|and again|once more|try again) in (?<a>.+?)( again| more)?$", Plain)] private static partial Regex AgainIn();
    [GeneratedRegex(@"^(?<g>add |give me |give it |i need |i want |make it |let me have |just )?(?<a>.+)$", Plain)] private static partial Regex GiveMe();
}
