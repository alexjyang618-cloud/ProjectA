using System.Globalization;
using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>"How many days until Christmas", "what day is July 4th", "what's the date next Friday". Only days that stand on the same date every year; Easter and Thanksgiving are for Claude.</summary>
internal static partial class Dates
{
    private static readonly Dictionary<string, (string Name, int Month, int Day)> Feasts = new()
    {
        ["christmas"] = ("Christmas", 12, 25), ["christmas day"] = ("Christmas", 12, 25), ["xmas"] = ("Christmas", 12, 25), ["christmas eve"] = ("Christmas Eve", 12, 24), ["boxing day"] = ("Boxing Day", 12, 26),
        ["new year's eve"] = ("New Year's Eve", 12, 31), ["new years eve"] = ("New Year's Eve", 12, 31), ["new year's day"] = ("New Year's Day", 1, 1), ["new years day"] = ("New Year's Day", 1, 1), ["new year's"] = ("New Year's Day", 1, 1), ["new years"] = ("New Year's Day", 1, 1),
        ["the new year"] = ("New Year's Day", 1, 1), ["new year"] = ("New Year's Day", 1, 1), ["halloween"] = ("Halloween", 10, 31), ["valentine's day"] = ("Valentine's Day", 2, 14), ["valentines day"] = ("Valentine's Day", 2, 14), ["valentine's"] = ("Valentine's Day", 2, 14),
        ["st patrick's day"] = ("St. Patrick's Day", 3, 17), ["st. patrick's day"] = ("St. Patrick's Day", 3, 17), ["saint patrick's day"] = ("St. Patrick's Day", 3, 17), ["st patricks day"] = ("St. Patrick's Day", 3, 17),
    };
    private static readonly string[] Months = ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];
    private static readonly string[] Nth = ["", "first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth", "eleventh", "twelfth", "thirteenth", "fourteenth", "fifteenth", "sixteenth", "seventeenth", "eighteenth", "nineteenth", "twentieth",
        "twenty first", "twenty second", "twenty third", "twenty fourth", "twenty fifth", "twenty sixth", "twenty seventh", "twenty eighth", "twenty ninth", "thirtieth", "thirty first"];

    /// <param name="Name">What it is called in the answer. Empty: by its date.</param>
    private readonly record struct Found(DateTime Date, string Name);

    public static string? Answer(string low, DateTime now)
    {
        var today = now.Date;
        if (Until().Match(low) is { Success: true } u) return Left(u.Groups["x"].Value, today, u.Groups["w"].Success);
        if (Relative().Match(low) is { Success: true } r)
        {
            if (r.Groups["t"].Value is { Length: > 0 } near) return $"{Spoken.Upper(near)} {(near == "yesterday" ? "was" : "is")} {Long(today.AddDays(near == "yesterday" ? -1 : 1), today)}.";
            if (r.Groups["n"].Success) return Ahead(r.Groups["n"].Value, r.Groups["u"].Value) is { } days ? $"That is {Long(today.AddDays(days), today)}." : null;
            var day = Weekday(r.Groups["d"].Value, today);
            if (!r.Groups["next"].Success) return day == today ? null : $"{day.DayOfWeek} is {Short(day, today)}.";
            // For some "next Friday" is the coming one, for others the one after it. Both are said.
            return day == today ? $"Next {day.DayOfWeek} is {Short(day.AddDays(7), today)}." : $"This {day.DayOfWeek} is {Short(day, today)}, and the one after is {Short(day.AddDays(7), today)}.";
        }
        if (Which().Match(low) is { Success: true } q && Find(q.Groups["x"].Value, today, q.Groups["was"].Success) is { } f)
            return f.Name.Length > 0 ? $"{f.Name} {(f.Date < today ? "was" : "is")} on {Long(f.Date, today)}." : $"{Short(f.Date, today)} {(f.Date < today ? "was" : "is")} a {f.Date.DayOfWeek}.";
        return null;
    }

    private static string? Left(string x, DateTime today, bool weeks)
    {
        Found? found = Array.IndexOf(Months, x) is >= 0 and var month ? month + 1 == today.Month ? null : new(new DateTime(today.Year + (month + 1 < today.Month ? 1 : 0), month + 1, 1), "")
            : DayName().Match(x) is { Success: true } d ? Weekday(d.Groups["d"].Value, today) is var day && day != today ? new(day, day.DayOfWeek.ToString()) : null : Find(x, today, false);
        if (found is not { } f || f.Date < today) return null;
        var name = f.Name.Length > 0 ? f.Name : Short(f.Date, today);
        var days = (f.Date - today).Days;
        if (days < 2) return $"{name} is {(days == 0 ? "today" : "tomorrow")}.";
        static string N(int n, string what) => $"{n:#,##0} {what}{(n == 1 ? "" : "s")}";
        var left = !weeks || days < 7 ? N(days, "day") : days % 7 == 0 ? N(days / 7, "week") : $"{N(days / 7, "week")} and {N(days % 7, "day")}";
        return $"There {(weeks && days is >= 7 and < 14 ? "is" : "are")} {left} until {name}.";
    }

    /// <summary>The next day of that name or date, today included. 'past': the last one.</summary>
    private static Found? Find(string x, DateTime today, bool past)
    {
        var year = 0;
        if (YearEnd().Match(x) is { Success: true } y)
        {
            year = y.Groups["y"].Success ? int.Parse(y.Groups["y"].Value, CultureInfo.InvariantCulture) : y.Groups["next"].Success ? today.Year + 1 : y.Groups["last"].Success ? today.Year - 1 : today.Year;
            x = x[..y.Index];
            if (x.EndsWith(" on", StringComparison.Ordinal)) x = x[..^3];
            if (x.EndsWith(" fall", StringComparison.Ordinal)) x = x[..^5];
        }
        if (Feasts.TryGetValue(x, out var feast)) return On(feast.Month, feast.Day, feast.Name);
        if (MonthDay().Match(x) is { Success: true } m) return Day(m.Groups["n"].Value) is { } n ? On(Array.IndexOf(Months, m.Groups["m"].Value) + 1, n, "") : null;
        if (year > 0 || OfMonth().Match(x) is not { Success: true } o || Day(o.Groups["n"].Value) is not { } only) return null;
        // "The 15th" of this month, or of the next one when it is over.
        var first = new DateTime(today.Year, today.Month, 1);
        if (past ? only >= today.Day : only < today.Day) first = first.AddMonths(past ? -1 : 1);
        return only <= DateTime.DaysInMonth(first.Year, first.Month) ? new(first.AddDays(only - 1), "") : null;

        Found? On(int month, int day, string name)
        {
            if (day > DateTime.DaysInMonth(2000, month)) return null;
            if (year > 0) return day <= DateTime.DaysInMonth(year, month) ? new(new DateTime(year, month, day), name) : null;
            // February 29 is there every few years.
            for (var i = 0; i < 9; i++)
                if (today.Year + (past ? -i : i) is var at && day <= DateTime.DaysInMonth(at, month) && new DateTime(at, month, day) is var date && (past ? date < today : date >= today)) return new(date, name);
            return null;
        }
    }

    private static int? Day(string said) => Number().Match(said) is { Success: true } n ? int.Parse(n.Groups["n"].Value, CultureInfo.InvariantCulture) is >= 1 and <= 31 and var d ? d : null
        : Array.IndexOf(Nth, said) is >= 1 and var i ? i : Spoken.Whole(said) is >= 1 and <= 31 and var w && w == Math.Floor(w) ? (int)w : null;

    private static DateTime Weekday(string name, DateTime today)
    {
        var date = today;
        while (!date.DayOfWeek.ToString().Equals(name, StringComparison.OrdinalIgnoreCase)) date = date.AddDays(1);
        return date;
    }

    private static int? Ahead(string number, string unit) => (number is "a" or "one" ? 1 : Spoken.Whole(number)) is { } n && n == Math.Floor(n) && n is >= 1 and <= 1000 ? (int)n * (unit.StartsWith("week", StringComparison.Ordinal) ? 7 : 1) : null;

    private static string Short(DateTime d, DateTime today) => d.ToString(d.Year == today.Year || d > today && (d - today).Days < 60 ? "MMMM d" : "MMMM d, yyyy", CultureInfo.InvariantCulture);
    private static string Long(DateTime d, DateTime today) => $"{d.DayOfWeek}, {Short(d, today)}";

    private const string Weekdays = "(?<d>monday|tuesday|wednesday|thursday|friday|saturday|sunday)", MonthNames = "(?<m>january|february|march|april|may|june|july|august|september|october|november|december)";
    [GeneratedRegex(@"^((how many (days|(?<w>weeks))( (are there|is it|are left|left|do we have|to go))?|how long( is it| do we have)?|(days|(?<w>weeks))) (until|till|til|before)|how many (days|(?<w>weeks)) to) (?<x>.+)$", RegexOptions.ExplicitCapture)] private static partial Regex Until();
    [GeneratedRegex(@"^((what|which) (day|date) (is|(?<was>was)|will)|(what|which) (day|weekday|day of the week|date) (does|(?<was>did))|(what|which) (weekday|day of the week) (is|(?<was>was))|what('s| is| (?<was>was)) the (date|day)( of| on)?)( it( be)?( on)?)? (?<x>.+?)( (on|fall|fall on|falls on|land on|be|be on))?$", RegexOptions.ExplicitCapture)] private static partial Regex Which();
    [GeneratedRegex(@"^((what|which) (day|date)( of the week)? (is|was|will)( it( be)?)?|what('s| is| was) the (date|day)( of| on| for)?)( on)? ((?<t>tomorrow|yesterday)|(the |this |(?<next>next ))?" + Weekdays + @"|(in )?(?<n>\w+( \w+)?) (?<u>days?|weeks?)( from (now|today))?)$|^what('s| is| was) (?<t>tomorrow|yesterday)('s|s)? date$|^(what's|what is) the date (this |(?<next>next ))?" + Weekdays + "$", RegexOptions.ExplicitCapture)] private static partial Regex Relative();
    [GeneratedRegex("^(this |on )?" + Weekdays + "$", RegexOptions.ExplicitCapture)] private static partial Regex DayName();
    [GeneratedRegex("^((the )?" + MonthNames + @" (the )?(?<n>\w+( \w+)?)|(the )?(?<n>\w+( \w+)??) (of )?" + MonthNames + ")$", RegexOptions.ExplicitCapture)] private static partial Regex MonthDay();
    [GeneratedRegex(@"^the (?<n>\d{1,2}(st|nd|rd|th)|[a-z]+( [a-z]+)?)$", RegexOptions.ExplicitCapture)] private static partial Regex OfMonth();
    [GeneratedRegex(@"( in| of)? ((?<y>(19|20|21)\d\d)|this year|(?<next>next year)|(?<last>last year))$", RegexOptions.ExplicitCapture)] private static partial Regex YearEnd();
    [GeneratedRegex(@"^(?<n>\d{1,2})(st|nd|rd|th)?$", RegexOptions.ExplicitCapture)] private static partial Regex Number();
}
