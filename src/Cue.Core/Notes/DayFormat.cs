using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Notes;

/// <summary>
/// Dates in the way Obsidian writes them, with the tokens of Moment.js: "YYYY-MM-DD", "YYYY/MM-MMMM/dddd Do", "GGGG-[W]WW".
/// The names of days and months are English, as in Obsidian's own language. A token that is not known here gives null.
/// </summary>
internal static partial class DayFormat
{
    public const string Usual = "YYYY-MM-DD";

    /// <param name="hours">Also the time of day. A daily note whose name has one would be another file every minute, so that is not followed.</param>
    public static string? Write(string format, DateTime at, bool hours = false)
    {
        var s = new StringBuilder();
        foreach (Match m in Tokens().Matches(format))
        {
            var t = m.Value;
            if (t.Length > 1 && t[0] == '[' && t[^1] == ']') { s.Append(t, 1, t.Length - 2); continue; }
            if (t.Length > 1 && t[0] == '\\') { s.Append(t, 1, t.Length - 1); continue; }
            if (!char.IsAsciiLetter(t[0]) || t.Length == 1 && !Single.Contains(t[0])) { s.Append(t); continue; }
            if ((Day(t, at) ?? (hours ? Time(t, at) : null)) is not { } text) return null;
            s.Append(text);
        }
        return s.ToString();
    }

    /// <summary>Letters that are a token by themselves. Any other single letter stands for itself.</summary>
    private const string Single = "MDdwWQNYygGeEaAhHkmsSxXzZLl";

    private static string? Day(string t, DateTime at)
    {
        var en = CultureInfo.InvariantCulture;
        return t switch
        {
            "YYYY" or "Y" or "y" or "yyyy" => N(at.Year, t.Length), "YY" or "yy" => N(at.Year % 100, 2),
            "Q" => N((at.Month + 2) / 3, 1), "Qo" => Th((at.Month + 2) / 3),
            "M" or "MM" => N(at.Month, t.Length), "Mo" => Th(at.Month), "MMM" => at.ToString("MMM", en), "MMMM" => at.ToString("MMMM", en),
            "D" or "DD" => N(at.Day, t.Length), "Do" => Th(at.Day), "DDD" => N(at.DayOfYear, 1), "DDDD" => N(at.DayOfYear, 3), "DDDo" => Th(at.DayOfYear),
            "d" or "e" => N((int)at.DayOfWeek, 1), "do" => Th((int)at.DayOfWeek), "dd" => at.ToString("dddd", en)[..2], "ddd" => at.ToString("ddd", en), "dddd" => at.ToString("dddd", en),
            "E" => N(at.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)at.DayOfWeek, 1),
            "W" or "WW" => N(ISOWeek.GetWeekOfYear(at), t.Length), "Wo" => Th(ISOWeek.GetWeekOfYear(at)), "GGGG" => N(ISOWeek.GetYear(at), 4), "GG" => N(ISOWeek.GetYear(at) % 100, 2),
            "w" or "ww" => N(Week(at).Week, t.Length), "wo" => Th(Week(at).Week), "gggg" => N(Week(at).Year, 4), "gg" => N(Week(at).Year % 100, 2),
            _ => null,
        };
    }

    private static string? Time(string t, DateTime at)
    {
        var twelve = (at.Hour + 11) % 12 + 1;
        return t switch
        {
            "H" or "HH" => N(at.Hour, t.Length), "h" or "hh" => N(twelve, t.Length), "m" or "mm" => N(at.Minute, t.Length), "s" or "ss" => N(at.Second, t.Length),
            "a" => at.Hour < 12 ? "am" : "pm", "A" => at.Hour < 12 ? "AM" : "PM", "LT" => $"{twelve}:{at.Minute:00} {(at.Hour < 12 ? "AM" : "PM")}", _ => null,
        };
    }

    /// <summary>The week as Moment counts it in English: from Sunday, and the first one is the one with January 1.</summary>
    private static (int Year, int Week) Week(DateTime at)
    {
        var saturday = at.Date.AddDays(6 - (int)at.DayOfWeek);
        return (saturday.Year, (saturday.DayOfYear - 1) / 7 + 1);
    }

    private static string N(int n, int digits) => n.ToString("D" + digits, CultureInfo.InvariantCulture);
    private static string Th(int n) => n + (n % 100 is >= 11 and <= 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    // The order is Moment's own: the longer token first.
    [GeneratedRegex(@"\[[^\[\]]*\]|\\.|Mo|MM?M?M?|Do|DDDo|DD?D?D?|ddd?d?|do?|w[ow]?|W[oW]?|Qo?|N{1,5}|Y{5,6}|YYYY|YY|y{2,4}|yo?|Y|g{4,5}|gg|G{4,5}|GG|e|E|a|A|hh?|HH?|kk?|mm?|ss?|S{1,9}|x|X|zz?|ZZ?|LTS|LT|LL?L?L?|l{1,4}|.", RegexOptions.Singleline)]
    private static partial Regex Tokens();
}
