using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>
/// Finds the time in "every weekday at nine, run focus time", "run focus time at nine" and "every weekday run focus time at nine", and writes
/// what Cue says about schedules. What may be done by itself is decided in Router.Schedules.cs.
/// </summary>
internal static partial class ScheduleWords
{
    /// <summary>So many words at the beginning or the end can be about time: "on the last day of every month at half past nine in the morning".</summary>
    private const int Longest = 14;

    /// <summary>A sentence taken apart.</summary>
    /// <param name="Leads">The time came first, so everything behind it is the request. At the end it may belong to the request: "tell Sam we meet at five".</param>
    internal sealed record Split(ScheduleTime When, string Body, bool Leads);

    /// <summary>Fast: nearly everything that is said has no such word.</summary>
    public static bool MayBe(string text) => text.Length <= 200 && Timely().IsMatch(text);

    /// <summary>Null: there is no time in it, or nothing else.</summary>
    public static Split? Take(string text, DateTime now)
    {
        text = Setting().Replace(text, "");
        var w = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string From(int a, int b) => string.Join(' ', w[a..b]);
        // The longest stretch that is a time, and rather one that says it whole.
        (int At, ScheduleTime When)? Best(IEnumerable<int> cuts, Func<int, string> part)
        {
            (int At, ScheduleTime When)? kept = null;
            foreach (var cut in cuts)
            {
                if (ScheduleTimes.When(part(cut), now) is not { } t) continue;
                if (t.Kind != TimeKind.NoClock) return (cut, t);
                kept ??= (cut, t);
            }
            return kept;
        }
        var most = Math.Min(Longest, w.Length - 1);
        if (most < 1) return null;
        var head = Head().IsMatch(text) ? Best(Enumerable.Range(1, most).Reverse(), n => From(0, n)) : null;
        // "Every weekday run focus time at nine".
        if (head is { When.Kind: TimeKind.NoClock } day && Best(Enumerable.Range(day.At + 1, Math.Max(0, w.Length - day.At - 1)).Where(n => w.Length - n <= Longest && Tail().IsMatch(w[n])), n => $"{From(0, day.At)} {From(n, w.Length)}") is { When.Kind: TimeKind.Sure or TimeKind.Which } both)
            return Body(From(day.At, both.At)) is { Length: > 0 } between ? new(both.When, between, true) : null;
        if (head is { } first) return Body(From(first.At, w.Length)) is { Length: > 0 } rest ? new(first.When, rest, true) : null;
        var last = Best(Enumerable.Range(w.Length - most, most).Where(n => Tail().IsMatch(w[n])), n => From(n, w.Length));
        return last is { } l && Body(From(0, l.At)) is { Length: > 0 } before ? new(l.When, before, false) : null;
    }

    private static string Body(string s) => Spoken.Clean(Joined().Replace(s.Trim(' ', ',', ':', '.'), ""));

    // ---- what is set already ----

    /// <summary>"What is scheduled?", "what runs on its own?". "What's on my schedule" is about a calendar.</summary>
    public static bool Lists(string low) => Listing().IsMatch(low);

    /// <summary>What is left of the name when the time is taken out of it, and that time.</summary>
    internal sealed record Wanted(string Name, ScheduleTimes.Parts? When, bool All, bool Named);

    /// <summary>"Cancel the nine o'clock focus time": what comes after the verb. Null: it is about something else.</summary>
    public static (bool Skip, Wanted Which)? Ends(string low, DateTime now)
    {
        if (!ForGood().IsMatch(low) && Skipping().Match(low) is { Success: true } s && Which(s.Groups["t"].Value) is { } one) return (true, one);
        return Cancelling().Match(low) is { Success: true } c && Which(c.Groups["t"].Value) is { } which ? (false, which) : null;
    }

    private static Wanted? Which(string text)
    {
        if (OtherKinds().IsMatch(text)) return null;
        var named = Scheduled().IsMatch(text);
        var t = Space().Replace(Around().Replace(Scheduled().Replace(text, " "), " "), " ").Trim();
        if (Everything().IsMatch(t)) return named ? new("", null, true, true) : null;
        var w = Article().Replace(t, "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // The time stands before the name or behind it.
        for (var n = Math.Min(Longest, w.Length); n > 0; n--)
        {
            if (Read(w[..n]) is { } before) return Made(w[n..], before);
            if (Read(w[^n..]) is { } behind) return Made(w[..^n], behind);
        }
        return Made(w, null);

        ScheduleTimes.Parts? Read(string[] part) => ScheduleTimes.Read(string.Join(' ', part)) is { Never: false, Unclear: false } p && (p.Recurs || p.Clock || p.Once is not null || p.Part is not null) ? p : null;
        Wanted? Made(string[] rest, ScheduleTimes.Parts? when) => Article().Replace(string.Join(' ', rest), "") is var name && (name.Length > 0 || named) ? new(name, when, false, named) : null;
    }

    /// <summary>The schedules that these words mean.</summary>
    public static IReadOnlyList<TimerItem> Find(Wanted want, IReadOnlyList<TimerItem> all, DateTime now)
    {
        IEnumerable<TimerItem> mine = all;
        if (want.Name.Length > 0)
        {
            var key = RoutineWords.Key(Running().Replace(want.Name, ""));
            var words = Spoken.Tokens(want.Name);
            var same = all.Where(t => RoutineWords.Key(t.Label) == key || RoutineWords.Key(t.Label) == RoutineWords.Key(want.Name)).ToList();
            // "The eleven o'clock mute" for "mute the PC", but only with a time or the word: "stop the music" is about now.
            mine = same.Count > 0 ? same : want.When is null && !want.Named ? [] : all.Where(t => !t.Routine && words.All(Spoken.Tokens(t.Label).Contains));
        }
        if (want.When is { } p)
        {
            var clock = Clocks(p);
            mine = mine.Where(t => (clock is null || clock.Contains(t.At.TimeOfDay)) && (!p.Recurs || t.Every == p.Every) && (p.Weekday is not { } d || t.At.DayOfWeek == d || t.Every is Repeat.Daily or Repeat.Weekdays)
                && (p.Part is null || Fits(p.Part, t.At.Hour)) && (Day(p, now) is not { } day || On(t, day)));
        }
        return [.. mine];
    }

    private static bool Fits(string part, int hour) => part switch { "morning" => hour is >= 4 and < 12, "afternoon" => hour is >= 12 and < 18, "evening" => hour >= 17, _ => hour is >= 18 or < 5 };

    /// <summary>"Nine o'clock" is both of them. Null: no time was said.</summary>
    private static HashSet<TimeSpan>? Clocks(ScheduleTimes.Parts p)
    {
        if (!p.Clock) return null;
        var text = string.Join(' ', p.Rest.Where(x => x != p.Once && x != p.Part && x is not ("in" or "the")));
        var none = new DateTime(2000, 1, 1);
        return [.. new[] { text, text + " am", text + " pm" }.Select(x => Spoken.When(x, none)).OfType<DateTime>().Select(x => x.TimeOfDay)];
    }

    /// <summary>The one day that was named: "tomorrow", "on Monday".</summary>
    public static DateTime? Day(ScheduleTimes.Parts? p, DateTime now) => p is null || p.Recurs || p.Once is not { } once ? null : once switch
    {
        "today" or "tonight" => now.Date, "tomorrow" => now.Date.AddDays(1), _ => Enumerable.Range(0, 7).Select(n => now.Date.AddDays(n)).First(d => d.DayOfWeek == p.Weekday),
    };

    /// <summary>It is done on this day, unless it is left out.</summary>
    public static bool On(TimerItem t, DateTime day) => t.At.Date == day || t.Every != Repeat.Once && day > t.At.Date && Timers.Next(t.At, t.Every, day.AddTicks(-1), t.Day).Date == day;

    // ---- what the owner reads ----

    /// <summary>"run focus time", "mute your PC", "do this: volume 20".</summary>
    public static string What(string label, bool routine)
    {
        if (routine) return "run " + Low(label);
        var said = Mine().Replace(label, "your");
        return RoutineWords.Begins(said) ? Low(said) : "do this: " + said;
    }

    public static string What(TimerItem t) => What(t.Label, t.Routine);

    /// <summary>For the stage and the list: "Focus time", "Mute the PC".</summary>
    public static string Title(TimerItem t) => Spoken.Upper(t.Label);

    /// <summary>"USB drive" stays as it is.</summary>
    private static string Low(string s) => s.Length > 1 && char.IsUpper(s[0]) && !char.IsUpper(s[1]) ? char.ToLowerInvariant(s[0]) + s[1..] : s;

    /// <summary>"every weekday at 9:00 AM, but not tomorrow".</summary>
    public static string When(TimerItem t, IClock clock)
    {
        var when = ScheduleTimes.Say(t, clock);
        return t.Skip is { } day && t.Every != Repeat.Once && day >= clock.Now.Date ? $"{when}, but not {DayOf(day, clock.Now)}" : when;
    }

    public static string DayOf(DateTime day, DateTime now) => (day.Date - now.Date).Days switch { 0 => "today", 1 => "tomorrow", _ => "on " + day.DayOfWeek };

    /// <summary>"Focus time did not run at 9:00 AM, because the screen was locked."</summary>
    public static string Missed(Rung r, IClock clock)
    {
        var at = ScheduleTimes.Say(r.Item.At, Repeat.Once, null, clock);
        if (r.Item.At.Date == clock.Now.Date.AddDays(-1)) at = $"yesterday at {clock.Time(r.Item.At)}";
        var what = r.Item.Routine ? $"{Title(r.Item)} did not run {at}" : $"“{r.Item.Label}” was not done {at}";
        return $"{what}, because {Because(r.Not)}.";
    }

    public static string Because(WhyNot why) => why switch
    {
        WhyNot.Locked => "the screen was locked", WhyNot.Busy => "you or I were busy", WhyNot.Call => "you were in a call", WhyNot.Paused => "Cue was paused",
        WhyNot.NoAnswer => "nobody answered my question", WhyNot.Power => "I never do that to the PC at a set time", WhyNot.Gone => "that routine is gone",
        _ => "the PC was asleep or Cue was closed",
    };

    [GeneratedRegex(@"\b(?:at|every|each|daily|nightly|hourly|weekly|monthly|tomorrow|today|tonight|noon|midday|midnight|weekdays|weekends|workdays|\w+days|monday|tuesday|wednesday|thursday|friday|saturday|sunday|in \S+ \S+|on the|this (?:morning|afternoon|evening)|by)\b", RegexOptions.IgnoreCase)] private static partial Regex Timely();
    [GeneratedRegex(@"^(?:in|at|on|by|every|each|daily|nightly|hourly|weekly|monthly|tomorrow|today|tonight|this|next|the|around|weekdays|weekends|noon|midnight|\w+days?)\b", RegexOptions.IgnoreCase)] private static partial Regex Head();
    [GeneratedRegex(@"^(?:in|at|on|by|every|each|daily|nightly|hourly|weekly|monthly|tomorrow|today|tonight|this|next|the|around|weekdays|weekends|noon|midnight|\w+days?),?$", RegexOptions.IgnoreCase)] private static partial Regex Tail();
    [GeneratedRegex(@"^schedule (?:it so that |that )?(?:you |cue )?|^from now on,? ", RegexOptions.IgnoreCase)] private static partial Regex Setting();
    [GeneratedRegex(@"^(?:(?:please|then|and|to|for|i want you to|i'd like you to|you should|cue should|can you|could you)\b[, ]*)+|(?:,? (?:for|to run|to start))$", RegexOptions.IgnoreCase)] private static partial Regex Joined();
    [GeneratedRegex(@"^(?:what|which)(?: things| routines| commands| runs)?(?:'s| is| are|s| have i| did i| do i have| have you got| do you have)(?: currently| all)? (?:scheduled?|set to run|on a schedule|on the schedule)$|^(?:what|which routines?) (?:runs?|happens|do you do|do you run|will run)(?: on (?:its|their|your) own| by (?:itself|themselves|yourself)| automatically| on a schedule)$|^(?:show|list|read|tell)(?: me)?(?: all)?(?: of)?(?: my| the| your)? (?:schedules|scheduled (?:things|routines|commands|runs|tasks))$|^what are (?:my|the|your) schedules$|^(?:is|do i have) anything (?:scheduled|on a schedule)$|^do i have (?:any )?schedules$", RegexOptions.IgnoreCase)] private static partial Regex Listing();
    [GeneratedRegex(@"^(?:skip|leave out|(?:don't|do not) (?:run|start|do)) (?<t>.+)$", RegexOptions.IgnoreCase)] private static partial Regex Skipping();
    [GeneratedRegex(@"^(?:cancel|delete|remove|unschedule|stop|end|clear|get rid of|turn off|never|don't|do not)(?: (?:running|starting|doing|run))? (?<t>.+)$", RegexOptions.IgnoreCase)] private static partial Regex Cancelling();
    [GeneratedRegex(@"\b(?:timers?|alarms?|reminders?|meetings?|events?|appointments?|calls?|notes?)\b", RegexOptions.IgnoreCase)] private static partial Regex OtherKinds();
    [GeneratedRegex(@"\b(?:that (?:is|are|'s) )?(?:schedules?|scheduled)\b", RegexOptions.IgnoreCase)] private static partial Regex Scheduled();
    [GeneratedRegex(@"\b(?:any ?more|any longer|again|from running|by itself|on its own|automatically|the one|one|run|for)\b|(?:^|\s)(?:of|to)(?=\s|$)", RegexOptions.IgnoreCase)] private static partial Regex Around();
    [GeneratedRegex(@"^(?:(?:all|everything|every|the|my|of|things?)\s*)+$", RegexOptions.IgnoreCase)] private static partial Regex Everything();
    [GeneratedRegex(@"^(?:(?:the|my|a|an|all)(?: |$))+", RegexOptions.IgnoreCase)] private static partial Regex Article();
    [GeneratedRegex(@"^(?:run|running|start|starting|do|doing) ", RegexOptions.IgnoreCase)] private static partial Regex Running();
    [GeneratedRegex(@"\bmy\b", RegexOptions.IgnoreCase)] private static partial Regex Mine();
    [GeneratedRegex(@"\b(?:any ?more|any longer|again)\b", RegexOptions.IgnoreCase)] private static partial Regex ForGood();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();
}
