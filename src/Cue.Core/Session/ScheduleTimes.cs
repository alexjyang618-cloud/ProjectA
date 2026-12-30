using System.Globalization;

namespace Cue.Core.Session;

/// <summary>
/// Reads "every weekday at nine", "at 8:30 tomorrow", "in twenty minutes" and "on the last day of every month". The clock itself is read by
/// <see cref="Spoken.When"/>, so "at nine" means here what it means for a reminder.
/// </summary>
internal static class ScheduleTimes
{
    private static readonly string[] Days = ["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"];
    private static readonly string[] Months = ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];
    private static readonly string[] Ordinals =
        ["first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth", "eleventh", "twelfth", "thirteenth", "fourteenth", "fifteenth",
         "sixteenth", "seventeenth", "eighteenth", "nineteenth", "twentieth"];
    private static readonly HashSet<string> ClockWords =
        ["am", "pm", "oclock", "past", "to", "after", "before", "half", "quarter", "noon", "midday", "midnight", "oh", "o", "a", "an", "minute", "minutes", "min", "mins", "hour", "hours", "second", "seconds", "and"];
    private static readonly HashSet<string> Small = ["at", "on", "by", "around", "this", "the", "in"];

    /// <summary>What a stretch of words says about when. The parts that are not said are null.</summary>
    internal sealed class Parts
    {
        public Repeat Every;
        public DayOfWeek? Weekday;
        public int? Day;
        public bool Never, Unclear, Next, Clock;
        public string? Part, Once;
        /// <summary>What is left for <see cref="Spoken.When"/>.</summary>
        public List<string> Rest = [];
        public bool Recurs => Every != Repeat.Once || Never;
    }

    /// <summary>Null: there is a word in it that is not about time.</summary>
    internal static Parts? Read(string phrase)
    {
        var w = Spoken.Parts(phrase);
        if (w.Length is 0 or > 16) return null;
        var p = new Parts();
        for (var i = 0; i < w.Length; i++)
        {
            string word = w[i], next = i + 1 < w.Length ? w[i + 1] : "";
            if (word is "every" or "each")
            {
                if (p.Recurs) { if (next is not ("month" or "week" or "day")) return null; }
                if (next == "single") next = ++i + 1 < w.Length ? w[i + 1] : "";
                i++;
                if (next is "day") { p.Every = p.Every == Repeat.Once ? Repeat.Daily : p.Every; }
                else if (next is "weekday" or "workday" or "weekdays") p.Every = Repeat.Weekdays;
                else if (next is "work" or "working" or "business" or "week" && i + 1 < w.Length && w[i + 1] == "day") { p.Every = Repeat.Weekdays; i++; }
                else if (next is "morning" or "afternoon" or "evening" or "night") (p.Every, p.Part) = (Repeat.Daily, next);
                else if (next == "week") p.Every = Repeat.Weekly;
                else if (next == "month") p.Every = Repeat.Monthly;
                else if (Array.IndexOf(Days, next) is >= 0 and var d)
                {
                    (p.Every, p.Weekday) = (Repeat.Weekly, (DayOfWeek)d);
                    if (Working(w, ref i)) (p.Every, p.Weekday) = (Repeat.Weekdays, null);
                    else if (i + 1 < w.Length && (Array.IndexOf(Days, w[i + 1]) >= 0 || w[i + 1] == "and")) p.Never = true;
                }
                else if (next is "other" or "second" or "third" or "hour" or "half" or "minute" or "weekend" or "year" or "few" or "two" or "three" or "four" or "quarter" || next.Length > 0 && next.All(char.IsAsciiDigit)) p.Never = true;
                else return null;
            }
            else if (word is "daily") p.Every = Repeat.Daily;
            else if (word is "nightly") (p.Every, p.Part) = (Repeat.Daily, "night");
            else if (word is "weekdays" or "workdays") p.Every = Repeat.Weekdays;
            else if (word is "weekly") p.Every = Repeat.Weekly;
            else if (word is "monthly") p.Every = Repeat.Monthly;
            else if (word is "hourly" or "weekends" or "yearly") p.Never = true;
            else if (word.EndsWith("days", StringComparison.Ordinal) && Array.IndexOf(Days, word[..^1]) is >= 0 and var many)
            {
                if (p.Weekday is not null) p.Never = true;
                (p.Every, p.Weekday) = (Repeat.Weekly, (DayOfWeek)many);
            }
            else if (Array.IndexOf(Days, word) is >= 0 and var one)
            {
                if (Working(w, ref i)) p.Every = Repeat.Weekdays;
                else if (p.Weekday is not null || p.Once is not null) p.Never = true;
                else { p.Weekday = (DayOfWeek)one; p.Once = word; p.Rest.Add(word); }
            }
            else if (word is "last" && next == "day") { p.Day = 31; i++; if (i + 2 < w.Length && w[i + 1] == "of" && w[i + 2] is "the" && i + 3 < w.Length && w[i + 3] == "month") { p.Every = Repeat.Monthly; i += 3; } }
            else if (word == "of" && next is "every" or "each" or "the" or "month") { }
            else if (word == "month" && p.Every == Repeat.Monthly) { }
            else if (word == "day" && p.Day is not null) { }
            // "Every other day", "every two hours".
            else if (p.Never && word is "day" or "days" or "week" or "weeks" or "month" or "months" or "weekday" or "weekend") { }
            else if (Ordinal(w, ref i) is { } date) { if (p.Day is not null) return null; p.Day = date; }
            else if (Array.IndexOf(Months, word) >= 0) p.Unclear = true;
            else if (word == "next" && (Array.IndexOf(Days, next) >= 0 || next == "week")) { p.Unclear = p.Next = true; if (next == "week") i++; }
            else if (word is "today" or "tonight" or "tomorrow") { if (p.Once is not null) return null; p.Once = word; p.Rest.Add(word); }
            else if (word is "morning" or "afternoon" or "evening" or "night") { p.Part = word; p.Rest.Add(word); }
            else if (Small.Contains(word)) p.Rest.Add(word);
            else if (ClockWords.Contains(word) || Array.IndexOf(Months, word) < 0 && IsNumber(word)) { p.Clock |= word is "noon" or "midday" or "midnight" || IsNumber(word) || word is "half" or "quarter" or "hour" or "minute"; p.Rest.Add(word); }
            else return null;
        }
        // "On Monday" together with "every week" is every Monday. Alone it is the next one.
        if (p.Every == Repeat.Weekly) { p.Rest.RemoveAll(x => Array.IndexOf(Days, x) >= 0); p.Once = null; }
        else if (p.Every != Repeat.Once && p.Once is not null) p.Never = true;
        if (p.Day is not null && p.Every != Repeat.Monthly) p.Unclear = true;
        return p;
    }

    /// <summary>"Monday to Friday".</summary>
    private static bool Working(string[] w, ref int i)
    {
        if (w[i] != "monday" || i + 2 >= w.Length || w[i + 1] is not ("to" or "through" or "till" or "until") || w[i + 2] != "friday") return false;
        i += 2;
        return true;
    }

    private static bool IsNumber(string w) => w.All(c => char.IsAsciiDigit(c) || c is ':' or '.') && char.IsAsciiDigit(w[0]) || Spoken.Whole(w) is not null;

    /// <summary>"31st", "first", "twenty first".</summary>
    private static int? Ordinal(string[] w, ref int i)
    {
        var word = w[i];
        if (word.Length is 3 or 4 && word[^2..] is "st" or "nd" or "rd" or "th" && int.TryParse(word[..^2], NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 31) return n;
        // "In a second" is a length.
        if (word != "second" || i > 0 && w[i - 1] == "the")
            if (Array.IndexOf(Ordinals, word) is >= 0 and var o) return o + 1;
        if (word == "thirtieth") return 30;
        if (word is "twenty" or "thirty" && i + 1 < w.Length && Array.IndexOf(Ordinals, w[i + 1]) is >= 0 and < 9 and var low && (word == "twenty" || low == 0)) { i++; return (word == "twenty" ? 21 : 31) + low; }
        return null;
    }

    /// <summary>Null: these words are no time.</summary>
    public static ScheduleTime? When(string phrase, DateTime now)
    {
        if (Read(phrase) is not { } p) return null;
        phrase = phrase.Trim(' ', ',');
        if (p.Never) return new(TimeKind.Never, phrase);
        var text = string.Join(' ', p.Rest);
        if (!p.Recurs)
        {
            if (p.Unclear) return p.Clock || p.Next || p.Day is not null ? new(TimeKind.Unclear, phrase) : null;
            if (Seven(p) && Both(p, now) is { } early) return new(TimeKind.Which, phrase, early);
            if (Spoken.When(text, now) is { } at)
                return new(TimeKind.Sure, phrase, at, After: p.Rest[0] is "in" or "after" && !(p.Rest.Count > 1 && p.Rest[1] == "the") ? at - now : null);
            if (!p.Clock) return p.Once is not null || p.Part is not null ? new(TimeKind.NoClock, phrase) : null;
            if (p.Rest[0] is "in" or "after") return null;
            // "At five", at eleven in the evening.
            if (Both(p, now) is { } two) return new(TimeKind.Which, phrase, two);
            if (Half(p, "pm", now) is { } only) return new(TimeKind.Sure, phrase, only);
            return Early(text) ? new(TimeKind.Unclear, phrase) : null;
        }
        if (p.Every == Repeat.Weekly && p.Weekday is null || p.Every == Repeat.Monthly && p.Day is null) return new(TimeKind.Never, phrase);
        if (!p.Clock) return p.Rest.All(x => Small.Contains(x) || x == p.Part) ? new(TimeKind.NoClock, phrase, Every: p.Every, Day: p.Day) : null;
        // The time alone, on a day of which nothing is over yet.
        var midnight = p.Rest.Contains("midnight");
        var clock = "tomorrow " + (p.Part is { } part && !midnight && !p.Rest.Contains(part) ? part + " " : "") + string.Join(' ', midnight ? p.Rest.Where(x => x != p.Part) : p.Rest);
        if (p.Rest[0] is "in" or "after" && !(p.Rest.Count > 1 && p.Rest[1] == "the")) return null;
        if (!Seven(p) && Spoken.When(clock, now) is { } first) return new(TimeKind.Sure, phrase, First(p, first.TimeOfDay, now), p.Every, Day: p.Day);
        if (Both(p, now) is { } either) return new(TimeKind.Which, phrase, First(p, either.TimeOfDay, now), p.Every, Day: p.Day);
        return Early(clock) ? new(TimeKind.Unclear, phrase) : null;
    }

    /// <summary>Seven is when people get up and when they eat, so without a word for it nobody knows which one is meant. An alarm has the same rule.</summary>
    private static bool Seven(Parts p) => p.Part is null && p.Once != "tonight" && Half(p, "am", new DateTime(2000, 1, 1)) is { Hour: 7 };

    /// <summary>The morning, when the words fit the morning and the evening, both are still to come and nothing says which.</summary>
    private static DateTime? Both(Parts p, DateTime now) => Half(p, "am", now) is { } am && Half(p, "pm", now) is not null ? am : null;

    private static DateTime? Half(Parts p, string half, DateTime now)
    {
        if (p.Part is not null || p.Once == "tonight" || p.Rest.Contains("am") || p.Rest.Contains("pm")) return null;
        // The day first, so that "am" stands behind the time: "at seven tomorrow".
        var day = p.Recurs ? "tomorrow" : p.Once ?? "";
        return Spoken.When($"{day} {string.Join(' ', p.Rest.Where(x => x != p.Once))} {half}".Trim(), now);
    }

    /// <summary>"Tonight at one": a time, but nobody can say of which day.</summary>
    private static bool Early(string text) => Spoken.When(string.Join(' ', text.Split(' ').Where(x => x is not ("night" or "evening" or "morning" or "afternoon" or "in" or "the" or "tonight" or "today" or "this" or "tomorrow"))) + " am", new DateTime(2000, 1, 1)) is not null;

    /// <summary>The first day of the recurrence on which this time is still to come.</summary>
    private static DateTime First(Parts p, TimeSpan clock, DateTime now)
    {
        var day = now.Date;
        if (p.Every == Repeat.Weekly) day = day.AddDays(((int)p.Weekday! - (int)day.DayOfWeek + 7) % 7);
        if (p.Every == Repeat.Monthly) day = day.AddDays(Math.Min(p.Day!.Value, DateTime.DaysInMonth(day.Year, day.Month)) - day.Day);
        return Timers.Next(day + clock, p.Every, now, p.Day);
    }

    /// <summary>An answer to "in the morning or in the evening?". Null: it was neither.</summary>
    public static ScheduleTime? Chosen(ScheduleTime time, string answer, DateTime now)
    {
        var words = Spoken.Parts(answer);
        var morning = words.Any(w => w is "morning" or "am");
        var evening = words.Any(w => w is "evening" or "pm" or "night" or "afternoon");
        return morning == evening ? null : When($"{time.Said} {(morning ? "am" : "pm")}", now) is { Kind: TimeKind.Sure } sure ? sure
            : When(time.Said + (morning ? " in the morning" : " in the evening"), now) is { Kind: TimeKind.Sure } other ? other : null;
    }

    /// <summary>An answer to "at what time?".</summary>
    public static ScheduleTime? Added(ScheduleTime time, string answer, DateTime now) =>
        When($"{time.Said} {answer}", now) ?? When($"{time.Said} at {answer}", now);

    // ---- in words ----

    /// <summary>"every weekday at 9:00 AM", "tomorrow at 8:30 AM".</summary>
    public static string Say(DateTime at, Repeat every, int? day, IClock clock) => every == Repeat.Once ? Spoken.Say(at, clock) : $"{Say(at, every, day)} at {Spoken.Time(at, clock.Hours24)}";

    private static string Say(DateTime at, Repeat every, int? day) => every switch
    {
        Repeat.Weekly => $"every {at.DayOfWeek}",
        Repeat.Monthly => (day ?? at.Day) is var d && d == 31 ? "on the last day of every month" : $"on the {Nth(d)} of every month",
        _ => Spoken.Say(every),
    };

    private static string Nth(int n) => n + (n is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    public static string Say(TimerItem item, IClock clock) => Say(item.At, item.Every, item.Day, clock);
}
