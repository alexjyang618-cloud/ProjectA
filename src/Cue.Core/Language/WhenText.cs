using System.Globalization;
using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>
/// Dates and times for the fields of a web page, which take them only part by part: which day is meant by a text, which part of the
/// field is which, and what goes into it. No Windows in here.
/// </summary>
public static partial class WhenText
{
    public enum Part { Unknown, Year, Month, Day, Hour, Minute, Second, HalfDay }

    /// <summary>Said when a text cannot be read.</summary>
    public const string HowTo = "write a date as 2026-12-24, a time as 14:30, both as 2026-12-24 14:30";

    /// <summary>The day, the time or both, or null. 03/04/2027 is a different day in Boston and in Berlin, so it is none unless the field itself shows the order.</summary>
    public static (DateOnly? Date, TimeOnly? Time)? Read(string text, bool? monthFirst = null)
    {
        var s = Spaces().Replace(text.Trim().TrimEnd('.').Replace(',', ' '), " ").Trim();
        TimeOnly? time = null;
        if (Clock().Match(s) is { Success: true } m && (m.Groups[2].Success || m.Groups["h"].Success))
        {
            var hour = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var minute = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
            var half = m.Groups["h"].Success ? char.ToLowerInvariant(m.Groups["h"].Value[0]) : ' ';
            var second = m.Groups["s"].Success ? int.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture) : 0;
            // No field takes parts of a second, and leaving them out would not be what was asked for.
            if (m.Groups["f"].Success && m.Groups["f"].Value.Any(c => c is >= '1' and <= '9')) return null;
            if (minute > 59 || second > 59 || hour > (half == ' ' ? 23 : 12) || half != ' ' && hour == 0) return null;
            time = new TimeOnly(half switch { 'p' => hour % 12 + 12, 'a' => hour % 12, _ => hour }, minute, second);
            s = s[..m.Index].Trim();
            if (s.Length == 0) return (null, time);
        }
        s = Ordinal().Replace(WeekDay().Replace(s, ""), "$1").Replace(" of ", " ", StringComparison.OrdinalIgnoreCase);
        s = Sept().Replace(s, "Sep");
        if (Slashes().Match(s) is { Success: true } d)
        {
            int a = int.Parse(d.Groups[1].Value, CultureInfo.InvariantCulture), b = int.Parse(d.Groups[2].Value, CultureInfo.InvariantCulture);
            if (a <= 12 && b <= 12 && a != b && monthFirst is null) return null;
            var dayFirst = a > 12 || b <= 12 && monthFirst == false;
            s = $"{d.Groups[3].Value}-{(dayFirst ? b : a)}-{(dayFirst ? a : b)}";
        }
        return DateOnly.TryParseExact(s, ["yyyy-M-d", "yyyy/M/d", "d.M.yyyy", "MMM d yyyy", "MMMM d yyyy", "d MMM yyyy", "d MMMM yyyy", "yyyy MMMM d", "yyyy MMM d"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? (date, time) : null;
    }

    // ---- the parts of a field --------------------------------------------------------------------------------------

    private static readonly Dictionary<string, Part> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["year"] = Part.Year, ["month"] = Part.Month, ["day"] = Part.Day, ["hours"] = Part.Hour, ["minutes"] = Part.Minute, ["seconds"] = Part.Second, ["am/pm"] = Part.HalfDay,
        ["jahr"] = Part.Year, ["monat"] = Part.Month, ["tag"] = Part.Day, ["stunden"] = Part.Hour, ["minuten"] = Part.Minute, ["sekunden"] = Part.Second,
        ["année"] = Part.Year, ["mois"] = Part.Month, ["jour"] = Part.Day, ["heures"] = Part.Hour, ["secondes"] = Part.Second,
        ["año"] = Part.Year, ["mes"] = Part.Month, ["día"] = Part.Day, ["horas"] = Part.Hour, ["minutos"] = Part.Minute, ["segundos"] = Part.Second,
    };

    /// <summary>
    /// Which part is which, in the order they stand. The browser calls them "Month Start date" in its own language; where that says
    /// nothing, the largest number a part takes does. All of them or none: a guess would put the day into the month.
    /// </summary>
    /// <param name="parts">Their names, and the largest numbers they take, 0 when not known.</param>
    public static IReadOnlyList<Part>? Kinds(IReadOnlyList<(string Name, double Most)> parts)
    {
        var kinds = parts.Select(p => Names.GetValueOrDefault(p.Name.Trim().Split(' ')[0])).ToArray();
        if (kinds.Contains(Part.Unknown))
        {
            var dated = parts.Any(p => p.Most > 9000);
            for (var i = 0; i < kinds.Length; i++)
            {
                var most = parts[i].Most;
                var before = kinds.Take(i).ToList();
                kinds[i] = most switch
                {
                    > 9000 => Part.Year,
                    12 when dated && !before.Contains(Part.Month) => Part.Month,
                    >= 28 and <= 31 when dated => Part.Day,
                    11 or 12 or 23 or 24 => Part.Hour,
                    59 or 60 => before.Contains(Part.Minute) ? Part.Second : Part.Minute,
                    1 or 2 when before.Contains(Part.Hour) => Part.HalfDay,
                    _ => Part.Unknown,
                };
            }
        }
        if (kinds.Contains(Part.Unknown) || kinds.Distinct().Count() != kinds.Length) return null;
        var date = kinds.Count(k => k is Part.Year or Part.Month or Part.Day);
        var clock = kinds.Count(k => k is Part.Hour or Part.Minute);
        return date is 0 or 3 && clock is 0 or 2 && date + clock > 0 ? kinds : null;
    }

    /// <summary>Whether a day is written with the month first where this field is. Null when its parts do not say: with the year in front, both are possible.</summary>
    public static bool? MonthFirst(IReadOnlyList<Part> parts)
    {
        var date = parts.Where(p => p is Part.Year or Part.Month or Part.Day).ToList();
        return date is [Part.Month, Part.Day, Part.Year] ? true : date is [Part.Day, Part.Month, Part.Year] ? false : null;
    }

    /// <summary>What is typed into one part.</summary>
    public static string Keys(Part part, DateOnly date, TimeOnly time, bool halves) => part switch
    {
        Part.Year => date.Year.ToString("0000", CultureInfo.InvariantCulture), Part.Month => date.Month.ToString("00", CultureInfo.InvariantCulture), Part.Day => date.Day.ToString("00", CultureInfo.InvariantCulture),
        Part.Hour => (halves ? (time.Hour + 11) % 12 + 1 : time.Hour).ToString("00", CultureInfo.InvariantCulture), Part.Minute => time.Minute.ToString("00", CultureInfo.InvariantCulture),
        Part.Second => time.Second.ToString("00", CultureInfo.InvariantCulture), Part.HalfDay => time.Hour < 12 ? "a" : "p", _ => "",
    };

    /// <summary>A part that nobody has filled in says "0"; one that holds a zero says "00".</summary>
    public static bool Empty(string value) => value.Trim() is "" or "0" || !value.Any(char.IsLetterOrDigit);

    /// <summary>The part holds what was typed.</summary>
    public static bool Holds(string value, string keys) => keys.Length == 1 ? value.StartsWith(keys, StringComparison.OrdinalIgnoreCase)
        : !Empty(value) && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var has) && has == int.Parse(keys, CultureInfo.InvariantCulture);

    /// <summary>
    /// What the field shows, put together from its parts: the value of the whole field was seen to be an old one. As it has to be
    /// written when the parts are known, else as it looks. Empty when no part is filled in.
    /// </summary>
    public static string Shown(IReadOnlyList<(string Name, string Value)> parts)
    {
        if (parts.All(p => Empty(p.Value))) return "";
        var looks = string.Join(' ', parts.Select(p => Empty(p.Value) ? "--" : p.Value.Trim()));
        if (parts.Any(p => Empty(p.Value)) || Kinds([.. parts.Select(p => (p.Name, 0.0))]) is not { } kinds) return looks;
        string? Of(Part part) => kinds.ToList().IndexOf(part) is >= 0 and var at ? parts[at].Value.Trim() : null;
        var date = Of(Part.Year) is { } year ? $"{year.PadLeft(4, '0')}-{Of(Part.Month)!.PadLeft(2, '0')}-{Of(Part.Day)!.PadLeft(2, '0')}" : "";
        var clock = "";
        if (Of(Part.Hour) is { } hours)
        {
            if (!int.TryParse(hours, NumberStyles.None, CultureInfo.InvariantCulture, out var hour)) return looks;
            if (Of(Part.HalfDay) is { } half) hour = hour % 12 + (half.StartsWith("p", StringComparison.OrdinalIgnoreCase) ? 12 : 0);
            clock = $"{hour:00}:{Of(Part.Minute)!.PadLeft(2, '0')}{(Of(Part.Second) is { } second ? ":" + second.PadLeft(2, '0') : "")}";
        }
        return $"{date} {clock}".Trim();
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    /// <summary>14:30, 14:30:00, 2:30 pm, 2 p.m., also behind a date.</summary>
    [GeneratedRegex(@"(?:^|(?<=\d)T|\s(?:at\s)?)(\d{1,2})(?::(\d{2})(?::(?<s>\d{2})(?:\.(?<f>\d+))?)?)?(?:\s?(?<h>[ap])\.?\s?m\.?)?$", RegexOptions.IgnoreCase)] private static partial Regex Clock();
    [GeneratedRegex(@"^(?:mon|tues?|wed(?:nes)?|thu(?:rs?)?|fri|sat(?:ur)?|sun)(?:day)?\.?\s+(?=\S)", RegexOptions.IgnoreCase)] private static partial Regex WeekDay();
    [GeneratedRegex(@"\b(\d{1,2})(?:st|nd|rd|th)\b", RegexOptions.IgnoreCase)] private static partial Regex Ordinal();
    [GeneratedRegex(@"\bSept\b", RegexOptions.IgnoreCase)] private static partial Regex Sept();
    [GeneratedRegex(@"^(\d{1,2})[/-](\d{1,2})[/-](\d{4})$")] private static partial Regex Slashes();
}
