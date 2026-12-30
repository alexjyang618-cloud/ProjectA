using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>Finds the timer that is meant, does what was asked and says what came of it, in one plain sentence.</summary>
internal sealed partial class TimerDesk(Timers timers, IClock clock)
{
    internal static readonly TimeSpan SnoozeFor = TimeSpan.FromMinutes(5), Longest = TimeSpan.FromDays(7);
    private static readonly TimeSpan Waits = TimeSpan.FromSeconds(60), JustSet = TimeSpan.FromMinutes(2);
    private (TimerAsk Ask, DateTime At)? pending;

    /// <summary>What Cue asked "which one?" about, as long as an answer may still come.</summary>
    public (TimerAsk Ask, DateTime At)? Pending => pending is { } p && clock.Now - p.At is var ago && ago < Waits && ago >= TimeSpan.Zero ? p : null;

    /// <summary>The answer to "which one?", put together with what was asked. Null: no timer is called that, so it was no answer.</summary>
    public TimerPick? Knows(TimerAsk ask, TimerPick which)
    {
        if (which.Kind.Length > 0 && ask.Pick.Kind.Length > 0 && which.Kind != ask.Pick.Kind) return null;
        if (which.All && ask.Op is not (TimerOp.Cancel or TimerOp.Pause or TimerOp.Resume)) return null;
        var both = which with { Kind = ask.Pick.Kind.Length > 0 ? ask.Pick.Kind : which.Kind };
        return both == ask.Pick || Find(both) is { Count: 0 } ? null : both;
    }

    // ---- which one ----

    /// <summary>All that fit. More than one when the words leave it open.</summary>
    public IReadOnlyList<TimerItem> Find(TimerPick pick) => Find(pick, timers.All);

    private IReadOnlyList<TimerItem> Find(TimerPick pick, IReadOnlyList<TimerItem> all)
    {
        List<TimerItem> mine = [.. all.Where(t => pick.Kind.Length == 0 || t.Kind == pick.Kind)];
        if (pick.Label.Length > 0) mine = ByName(mine, pick.Label);
        if (pick.Length is { } length)
        {
            var exact = mine.Where(t => t.Length == length || t.Was == length).ToList();
            // "The five minute timer" can also be the one that has five minutes left.
            mine = exact.Count > 0 ? exact : Near(mine, length, TimeSpan.FromSeconds(20));
        }
        if (pick.Left is { } left) mine = Near(mine, left, TimeSpan.FromSeconds(60));
        if (mine.Count == 0 || pick.All) return mine;
        var asSet = mine.OrderBy(t => t.Id).ToList();
        var touched = timers.Touched is { } t && mine.Any(x => x.Id == t.Id) ? t.Id : (int?)null;
        TimerItem? one = pick.Which switch
        {
            TimerWhich.First => asSet[0], TimerWhich.Second => asSet.ElementAtOrDefault(1), TimerWhich.Third => asSet.ElementAtOrDefault(2), TimerWhich.Last => asSet[^1],
            TimerWhich.Next => mine[0], TimerWhich.Longest => mine.MaxBy(timers.LeftOf), TimerWhich.Shortest => mine.MinBy(timers.LeftOf),
            TimerWhich.That => mine.FirstOrDefault(x => x.Id == touched),
            // Of two it is the one that was not spoken of. After one was cancelled it is the one that is left.
            TimerWhich.Other when mine.Count == 2 => mine.FirstOrDefault(x => x.Id != touched && touched is not null),
            _ => null,
        };
        if (one is not null) return [one];
        return pick.Which is TimerWhich.Second or TimerWhich.Third ? [] : mine;
    }

    /// <summary>The whole name, then a word of it, then a part of it. "Egg" is "eggs".</summary>
    private static List<TimerItem> ByName(List<TimerItem> all, string label)
    {
        var name = Bare(label);
        var same = all.Where(t => Bare(t.Label) == name).ToList();
        if (same.Count > 0) return same;
        var words = Spoken.Tokens(label).Select(Single).ToList();
        var some = words.Count == 0 ? [] : all.Where(t => Spoken.Tokens(t.Label).Select(Single).ToHashSet() is var has && words.All(has.Contains)).ToList();
        if (some.Count > 0) return some;
        some = [.. all.Where(t => t.Label.Contains(label.Trim(), StringComparison.OrdinalIgnoreCase))];
        // Whoever says "the kitchen timer" and never gave one that name means the timer.
        return some.Count == 0 && name is "kitchen" or "cooking" or "egg" or "oven" && all.Count == 1 && all[0].Label.Length == 0 ? all : some;
    }

    private static string Bare(string s) => string.Join(' ', Spoken.Tokens(s).Select(Single));
    private static string Single(string w) => w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss", StringComparison.Ordinal) ? w[..^1] : w;

    private List<TimerItem> Near(List<TimerItem> all, TimeSpan left, TimeSpan give)
    {
        var most = TimeSpan.FromTicks(Math.Max(give.Ticks, left.Ticks / 10));
        var best = all.Where(t => (timers.LeftOf(t) - left).Duration() <= most).OrderBy(t => (timers.LeftOf(t) - left).Duration()).FirstOrDefault();
        return best is null ? [] : [best];
    }

    // ---- doing it ----

    /// <summary>What to say, or null when Claude should look at it.</summary>
    public string? Do(TimerAsk ask)
    {
        pending = null;
        return ask.Op switch
        {
            TimerOp.Snooze => Snooze(ask.Pick, ask.By), TimerOp.Missed => Missed(), TimerOp.Rang => Rang(ask.Pick), TimerOp.Restart => Restart(ask),
            TimerOp.Cancel => Cancel(ask.Pick), _ => Change(ask),
        };
    }

    public string Cancel(TimerPick pick)
    {
        pending = null;
        var kind = pick.Kind.Length > 0 ? pick.Kind : "timer";
        var mine = Find(pick);
        if (mine.Count == 0) return None(pick);
        if (mine.Count > 1 && !pick.All)
        {
            pending = (new(TimerOp.Cancel, pick), clock.Now);
            return $"There are {mine.Count}: {Left(mine)} Say which one, or \"cancel all {kind}s\".";
        }
        var name = The(mine[0]);
        foreach (var item in mine) timers.Cancel(item.Id);
        if (mine.Count > 1) return $"All {mine.Count} {(pick.Kind.Length > 0 ? kind + "s" : "of them")} are off.";
        return name + " is off.";
    }

    private string? Change(TimerAsk ask)
    {
        var mine = Find(ask.Pick);
        if (ask.Pick is { Which: TimerWhich.Any, All: false } && mine.Count > 1)
        {
            // Of two timers only one can go on, and "add five minutes" right after setting one means that one.
            if (ask.Op is TimerOp.Resume or TimerOp.Pause && mine.Where(t => t.Paused == (ask.Op == TimerOp.Resume)).ToList() is { Count: 1 } only) mine = only;
            else if (timers.Touched is { Rang: false } t && clock.Now - t.At < JustSet && mine.FirstOrDefault(x => x.Id == t.Id) is { } last) mine = [last];
        }
        if (mine.Count == 0)
        {
            // "Add five minutes to the pasta timer", when that is the one that has just rung.
            if (ask is { Op: TimerOp.Add, By: { } more } && more > TimeSpan.Zero && Ringing(ask.Pick, timers.Rings.Current).Count > 0) return Snooze(ask.Pick, more);
            return None(ask.Pick);
        }
        if (mine.Count > 1 && !ask.Pick.All)
        {
            pending = (ask, clock.Now);
            return $"Which one? {Left(mine)}";
        }
        // One that comes back every day is not moved by five minutes for one day.
        if (mine.Any(t => t.Every != Repeat.Once)) return null;
        string? said = null;
        foreach (var item in mine) said = Change(item, ask);
        return mine.Count > 1 && said is not null ? $"All {mine.Count} timers {(ask.Op == TimerOp.Pause ? "are paused" : "go on")}." : said;
    }

    private string? Change(TimerItem item, TimerAsk ask)
    {
        var left = timers.LeftOf(item);
        TimerItem? made;
        switch (ask.Op)
        {
            case TimerOp.Pause:
                if (item.Paused) return $"{The(item)} is paused already, with {Time(left)} left.";
                if (left <= TimeSpan.Zero) return $"{The(item)} is done.";
                made = timers.Change(item.Id, t => t with { Left = timers.LeftOf(t) });
                return made is null ? null : $"{The(made)} is paused with {Time(left)} left.";
            case TimerOp.Resume:
                if (!item.Paused) return $"{The(item)} is running, with {Time(left)} left.";
                made = timers.Change(item.Id, t => t with { Left = null, Due = clock.UtcNow + (t.Left ?? TimeSpan.Zero) });
                return made is null ? null : $"{The(made)} goes on, with {Time(left)} left.";
            case TimerOp.Add when ask.By is { } by:
                if (left + by <= TimeSpan.Zero) return $"{The(item)} has only {Time(left)} left.";
                if (left + by > Longest && !item.Reminder) return "A timer can run for seven days at most.";
                made = timers.Change(item.Id, t => t with
                {
                    Due = t.Due is { } due ? due + by : null, At = t.At + by, Left = t.Left is { } l ? l + by : null,
                    // Two minutes less than one minute, on a timer that was given more before: its length cannot be read off any more.
                    Length = t.Length is { } whole && whole + by > TimeSpan.Zero ? whole + by : t.Length, Was = t.Was ?? t.Length,
                });
                if (made is null) return null;
                return made.Reminder ? $"{The(made)} is {Spoken.Say(made.At, clock)} now." : $"{The(made, item)} has {Time(left + by)} left now.";
            case TimerOp.Set:
                if ((ask.By ?? Whole(item, ask.Bare)) is not { } whole || whole < TimeSpan.FromSeconds(1)) return null;
                if (whole > Longest) return "A timer can run for seven days at most.";
                made = timers.Change(item.Id, t => t with { Length = whole, Was = null, Left = t.Paused ? whole : null, Due = clock.UtcNow + whole });
                return made is null ? null : made.Paused ? $"{The(made, item)} is paused with {Time(whole)} left." : $"{The(made, item)} rings in {Time(whole)} now.";
            default: return null;
        }
    }

    /// <summary>"Make it two" is two hours when the timer was set in hours, and minutes otherwise.</summary>
    private static TimeSpan? Whole(TimerItem item, double? bare)
    {
        if (bare is not { } n) return null;
        if (item.Length is { } was && was < TimeSpan.FromMinutes(1)) return TimeSpan.FromSeconds(n);
        return item.Length is { TotalHours: >= 1 } h && h.TotalHours == Math.Floor(h.TotalHours) && n <= 12 ? TimeSpan.FromHours(n) : TimeSpan.FromMinutes(n);
    }

    private string? Restart(TimerAsk ask)
    {
        var pick = ask.Pick;
        var ringing = Ringing(pick, timers.Rings.Up);
        if (ringing.Count == 0)
        {
            var mine = Find(pick);
            if (mine.Count > 1 && pick.Which == TimerWhich.Any && timers.Touched is { } t && clock.Now - t.At < JustSet && mine.FirstOrDefault(x => x.Id == t.Id) is { } last) mine = [last];
            if (mine.Count > 1) { pending = (ask, clock.Now); return $"Which one? {Left(mine)}"; }
            if (mine.Count == 1)
            {
                if (mine[0].Length is not { } whole) return null;
                var made = timers.Change(mine[0].Id, x => x with { Left = null, Due = clock.UtcNow + whole });
                return made is null ? null : $"{The(made)} starts again, with {Time(whole)}.";
            }
        }
        // It is over already: the same one once more.
        if (Ringing(pick, ringing.Count > 0 ? ringing : timers.Rings.Lately).LastOrDefault() is not { Item: { Length: { } length } over }) return None(pick);
        timers.Rings.End(ringing); timers.Rings.Settled();
        return timers.Add(clock.Now, over.Label, false, length, after: length) is { } again ? $"{The(again)} starts again, with {Time(length)}." : Full;
    }

    // ---- what rang ----

    private const string Full = "There are too many timers already. Cancel one first.";

    /// <summary>Those of 'rang' that are meant. Without a name: all of the kind.</summary>
    public static IReadOnlyList<Rung> Ringing(TimerPick pick, IReadOnlyList<Rung> rang)
    {
        List<TimerItem> items = [.. rang.Where(r => pick.Kind.Length == 0 || r.Item.Kind == pick.Kind).Select(r => r.Item)];
        if (pick.Label.Length > 0) items = ByName(items, pick.Label);
        if (pick.Length is { } length) items = [.. items.Where(t => t.Length == length || t.Was == length)];
        List<Rung> mine = [.. rang.Where(r => items.Any(i => ReferenceEquals(i, r.Item)))];
        return mine.Count < 2 ? mine : pick.Which switch
        {
            TimerWhich.First => [mine[0]], TimerWhich.Second => [mine[1]], TimerWhich.Third => [.. mine.Skip(2).Take(1)], TimerWhich.Last or TimerWhich.That => [mine[^1]], _ => mine,
        };
    }

    public string Snooze(TimerPick pick, TimeSpan? by)
    {
        var rings = timers.Rings;
        var mine = Ringing(pick, rings.Current);
        if (mine.Count == 0) return rings.Current.Count == 0 ? "Nothing is ringing." : $"No {Called(pick)} is ringing.";
        var wait = by ?? SnoozeFor;
        if (wait < TimeSpan.FromSeconds(1) || wait > TimeSpan.FromDays(1)) return "I can ring again in up to a day.";
        rings.End(mine); rings.Settled();
        var all = true;
        foreach (var r in mine) all &= timers.Add(clock.Now, r.Item.Label, r.Item.Reminder, r.Item.Length, after: wait) is not null;
        return all ? $"Okay, again in {Spoken.Say(wait)}." : Full;
    }

    private string Missed()
    {
        var missed = timers.Rings.Missed;
        if (missed.Count == 0) return "Nothing rang.";
        timers.Rings.End(missed);
        // What was to be done by itself and was not has not rung either.
        List<Rung> rang = [.. missed.Where(r => !r.Item.Runs)], left = [.. missed.Where(r => r.Item.Runs)];
        var said = rang.Count == 0 ? "" : $"{(rang.Count == 1 ? "One rang" : $"{rang.Count} rang")}. {string.Join(". ", rang.TakeLast(6).Select(r => $"{Rung(r)}, {When(r)}"))}.";
        return $"{said} {string.Join(' ', left.TakeLast(6).Select(r => ScheduleWords.Missed(r, clock)))}".Trim();
    }

    private string Rang(TimerPick pick)
    {
        var rang = Ringing(pick with { Which = TimerWhich.Any }, timers.Rings.Lately);
        // What nobody has heard is what is asked about.
        if (rang.Any(r => !r.Heard)) rang = [.. rang.Where(r => !r.Heard)];
        else if (pick.All) return $"No, you did not miss {(pick.Kind == "alarm" ? "an" : "a")} {pick.Kind}.";
        else if (Find(pick) is { Count: > 0 } running) return $"Not yet. {Left(running)}";
        if (rang.Count == 0) return $"No, no {Called(pick)} rang.";
        timers.Rings.End(rang);
        return $"Yes. {string.Join(". ", rang.TakeLast(6).Select(r => $"{Rung(r)}, {When(r)}"))}.";
    }

    private string When(Rung r) => Spoken.Say(clock.Local(r.Utc), clock);

    // ---- words ----

    /// <summary>"Pasta: 4 minutes left. Call: at 4:00 PM."</summary>
    public string Left(IReadOnlyList<TimerItem> items) =>
        string.Join(". ", items.Take(5).Select(x => (x.Label.Length > 0 ? x.Label + ": " : x.Reminder ? "Reminder: " : items.Count > 1 ? Spoken.Upper(Named(x)) + ": " : "")
            + (x.Paused ? $"{Spoken.Say(x.Left!.Value)} left, paused" : x.Reminder ? Spoken.Say(x.At, clock) + (x.Every == Repeat.Once ? "" : ", " + Spoken.Say(x.Every)) : Spoken.Say(timers.LeftOf(x)) + " left"))) + ".";

    /// <summary>The answer to "how long is left on the pasta timer".</summary>
    public string LeftOf(TimerPick pick) => Find(pick) is { Count: > 0 } mine ? Left(mine) : None(pick);

    private string None(TimerPick pick)
    {
        var other = timers.All.Where(t => pick.Kind.Length == 0 || t.Kind == pick.Kind).ToList();
        return $"There is no {Called(pick)}.{(other.Count > 0 && Called(pick) != pick.Kind ? " " + Left(other) : "")}";
    }

    /// <summary>"pasta timer", "10 minute timer"</summary>
    private static string Called(TimerPick pick)
    {
        var kind = pick.Kind.Length > 0 ? pick.Kind : "timer";
        var which = pick.Which switch { TimerWhich.Second => "second ", TimerWhich.Third => "third ", TimerWhich.Other => "other ", _ => "" };
        var label = pick.Label.Length == 0 ? "" : kind == "reminder" ? $" for {pick.Label}" : "";
        return $"{which}{(pick.Length is { } l ? Adjective(l) + " " : "")}{(label.Length == 0 && pick.Label.Length > 0 ? pick.Label + " " : "")}{kind}{label}{(pick.Left is { } left ? $" with {Spoken.Say(left)} left" : "")}";
    }

    /// <summary>"The timer for Pasta", "The 10 minute timer" when there are others, "The timer".</summary>
    /// <param name="before">As it was before the change: that is how the owner knows it.</param>
    private string The(TimerItem t, TimerItem? before = null) => t.Kind == "alarm" ? "The alarm" : t.Label.Length > 0 ? $"The {t.Kind} for {t.Label}"
        : timers.All.Count(x => x.Kind == t.Kind) > 1 ? "The " + Named(before ?? t) : $"The {t.Kind}";

    /// <summary>"10 minute timer"</summary>
    public static string Named(TimerItem t) => t.Length is { } l ? $"{Adjective(l)} {t.Kind}" : t.Kind;

    private static string Adjective(TimeSpan t) => Many().Replace(Spoken.Say(t), "$1");

    /// <summary>To the second: a hundredth of a second has always gone by, and "4 minutes 59 seconds" is not what was asked for.</summary>
    private static string Time(TimeSpan t) => Spoken.Say(TimeSpan.FromSeconds(Math.Max(1, Math.Round(t.TotalSeconds))));

    private static string Rung(Rung r) => r.Item.Label.Length > 0 ? r.Item.Label : Spoken.Upper(Named(r.Item));

    // ---- what stands on the screen, and what is said ----

    public RingCard? Card(IReadOnlyList<Rung> up, bool loud)
    {
        if (up.Count == 0) return null;
        if (up.Count == 1)
        {
            var (title, text) = (Title(up[0].Item), Text(up[0].Item));
            if (up[0].Late) text += $" (This was due {Spoken.Say(up[0].Item.At, clock)}, while Cue was off or the PC slept.)";
            // Whoever comes back wants to know how long ago that was.
            else if (!loud) text += $"{(text.EndsWith('.') ? "" : ".")} It rang {When(up[0])}.";
            return new(title, text, !loud);
        }
        var kinds = up.Select(r => r.Item.Kind).Distinct().ToList();
        return new(kinds.Count == 1 ? Spoken.Upper(kinds[0]) + "s" : "Timers and reminders", string.Join('\n', up.TakeLast(5).Select(r => $"{Rung(r)}, {When(r)}")), !loud);
    }

    public string Aloud(Rung r)
    {
        var (item, title) = (r.Item, Title(r.Item));
        if (item.Label.Length > 0 && item.Kind != "alarm") return r.Late ? $"{title}, a little late: {item.Label}" : $"{title}: {item.Label}";
        return !r.Late ? Text(item) : item.Kind == "alarm" ? "Your alarm is a little late. It is time." : Text(item).TrimEnd('.') + ", a little late.";
    }

    private static string Title(TimerItem t) => Spoken.Upper(t.Kind);
    private static string Text(TimerItem t) => t.Label.Length > 0 && t.Kind != "alarm" ? t.Label : t.Reminder ? "It is time." : t.Length is { } length ? $"Your timer for {Spoken.Say(length)} is done." : "Your timer is done.";

    // ---- for Claude ----

    /// <summary>What is set, with a name for each that has none of its own, so that Claude can say which one it means.</summary>
    public IReadOnlyList<string> Known()
    {
        var all = timers.All.Take(10).ToList();
        var now = clock.Now;
        return [.. all.Select(x => $"{Spoken.Upper(x.Kind)}{(x.Label.Length > 0 ? $" \"{x.Label}\"" : "")} is {(x.Paused ? $"paused with {Spoken.Say(x.Left!.Value)} left" : $"set for {x.At:yyyy-MM-dd HH:mm}")}{(x.Every == Repeat.Once ? "" : " and " + Spoken.Say(x.Every))}{(x.Label.Length > 0 ? "" : $" (cancel \"{Handle(x, all)}\")")}")];
    }

    /// <summary>"timer" while it is the only one without a name, then "10 minute timer", then "timer at 14:04".</summary>
    private static string Handle(TimerItem t, IReadOnlyList<TimerItem> all)
    {
        var others = all.Where(x => x != t && x.Label.Length == 0 && x.Kind == t.Kind).ToList();
        if (others.Count == 0) return t.Kind;
        if (t.Length is { } && others.All(x => x.Length != t.Length)) return Named(t);
        return others.All(x => $"{x.At:HH:mm}" != $"{t.At:HH:mm}") ? $"{t.Kind} at {t.At:HH:mm}" : $"{t.Kind} at {t.At:HH:mm:ss}";
    }

    /// <summary>cancel "...", as Claude writes it.</summary>
    public StepResult CancelFor(string which)
    {
        pending = null;
        var all = timers.All;
        var name = which.Trim();
        var every = name.Equals("all", StringComparison.OrdinalIgnoreCase);
        IReadOnlyList<TimerItem> mine = every ? all : [.. all.Where(i => i.Label.Equals(name, StringComparison.OrdinalIgnoreCase))];
        if (mine.Count == 0 && name.Length > 0) mine = [.. all.Where(i => i.Label.Length == 0 && Handle(i, all).Equals(name, StringComparison.OrdinalIgnoreCase))];
        if (mine.Count == 0 && name.Length > 0) mine = [.. all.Where(i => i.Label.Contains(name, StringComparison.OrdinalIgnoreCase))];
        if (mine.Count == 0 && ByTime().Match(name) is { Success: true } time) mine = [.. all.Where(i => $"{i.At:HH:mm:ss}".StartsWith(time.Value, StringComparison.Ordinal))];
        if (mine.Count == 0 && TimerWords.Target(name.ToLowerInvariant()) is { } pick) mine = Find(pick);
        if (mine.Count == 0 && !name.Any(char.IsDigit)) mine = [.. all.Where(i => name.StartsWith(i.Kind, StringComparison.OrdinalIgnoreCase) || name.Length == 0)];
        // It has rung, and it is the sound that should end.
        if (mine.Count == 0 && timers.Rings.Up is { Count: > 0 } up && TimerWords.Target(name.ToLowerInvariant(), answer: true) is { } rung && Ringing(rung, up) is { Count: > 0 } ringing) { timers.Rings.End(ringing); return StepResult.Did("stopped the ringing"); }
        // Two timers with one name: the owner most likely means that name, but which one is a guess.
        if (mine.Count == 0 || mine.Count > 1 && !every)
        {
            var nameless = all.Count(i => i.Label.Length == 0) > 1;
            return StepResult.Miss($"{(mine.Count == 0 ? "nothing" : "more than one")} is called \"{Words.Cut(name, 40)}\"; set are: {string.Join("; ", all.Take(10).Select(i => i.Label.Length > 0 ? $"{i.Kind} \"{i.Label}\"" : nameless ? $"\"{Handle(i, all)}\"" : $"a {i.Kind} without a name"))}");
        }
        foreach (var item in mine) timers.Cancel(item.Id);
        return StepResult.Did(mine.Count > 1 ? $"turned off all {mine.Count} timers and reminders" : $"turned off the {(mine[0].Label is { Length: > 0 } label and not "Alarm" ? $"{mine[0].Kind} {label}" : all.Count(x => x.Kind == mine[0].Kind) > 1 ? Named(mine[0]) : mine[0].Kind)}");
    }

    /// <summary>The day of the month that the owner's words ask for, when the date Claude wrote lies in a month that is too short for it.</summary>
    public static int? DayOf(string request, DateTime at)
    {
        if (at.Day < 28 || at.Day != DateTime.DaysInMonth(at.Year, at.Month)) return null;
        var s = request.ToLowerInvariant();
        if (Last().IsMatch(s)) return 31;
        return ThirtyFirst().IsMatch(s) ? 31 : Thirtieth().IsMatch(s) ? 30 : TwentyNinth().IsMatch(s) ? 29 : null;
    }

    [GeneratedRegex(@"(\w)s\b")] private static partial Regex Many();
    [GeneratedRegex(@"\d{1,2}:\d\d(:\d\d)?")] private static partial Regex ByTime();
    [GeneratedRegex(@"\b(last day|end) of (the|each|every) month\b|\bmonth'?s? end\b")] private static partial Regex Last();
    [GeneratedRegex(@"\b31st\b|\b(the|day) 31\b(?!:)|\bthirty[ -]first\b")] private static partial Regex ThirtyFirst();
    [GeneratedRegex(@"\b30th\b|\b(the|day) 30\b(?!:)|\bthirtieth\b")] private static partial Regex Thirtieth();
    [GeneratedRegex(@"\b29th\b|\b(the|day) 29\b(?!:)|\btwenty[ -]ninth\b")] private static partial Regex TwentyNinth();
}
