using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>
/// Reads numbers, lengths of time and clock times the way speech recognition writes them: "forty", "40%", "an hour and a half",
/// "half past five", "5 p.m.". Everything returns null when it is not sure.
/// </summary>
internal static partial class Spoken
{
    private static readonly string[] Ones =
        ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen",
         "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
    private static readonly string[] Tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    /// <summary>Lower-case words and digits, without any punctuation.</summary>
    public static string[] Tokens(string s) =>
        NotWord().Replace(s.ToLowerInvariant().Replace("'", "").Replace("’", ""), " ").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>All letters and digits in one piece, so that "you tube" and "YouTube" are the same.</summary>
    public static string Compact(string s) => string.Concat(Tokens(s));

    public static int? Digit(string word) => word.Length == 1 && char.IsAsciiDigit(word[0]) ? word[0] - '0' : Array.IndexOf(Ones, word, 0, 10) is >= 0 and var n ? n : null;

    /// <summary>
    /// The owner's sentence without what is only politeness: "hey, can you ... please". Keeps the case of the words, for
    /// searches and names.
    /// </summary>
    public static string Clean(string raw)
    {
        var s = Space().Replace(raw.Replace('’', '\'').Replace('‘', '\'').Replace('“', '"').Replace('”', '"'), " ").Trim();
        s = s.TrimEnd('.', '!', '?', ',', ';', ' ');
        string before;
        do { before = s; s = Opening().Replace(s, ""); s = Ending().Replace(s, "").TrimEnd('.', '!', '?', ',', ';', ' '); } while (s != before);
        return s;
    }

    /// <summary>For exact phrases: also without a trailing "now", "thanks" or "for me".</summary>
    public static string Phrase(string clean)
    {
        var s = Space().Replace(NotPhrase().Replace(clean.ToLowerInvariant(), " "), " ").Trim();
        string before;
        do { before = s; s = Thanks().Replace(s, ""); } while (s != before);
        return s;
    }

    /// <summary>Words ready for reading numbers: "1,200" is "1200", "40%" is "40 percent", "5:30pm" is "5:30 pm", "forty-two" is two words.</summary>
    public static string[] Parts(string s)
    {
        s = s.ToLowerInvariant();
        s = AmPm().Replace(s, m => m.Groups[1].Value + "m");
        s = Thousands().Replace(s, "");
        s = s.Replace("%", " percent ").Replace("×", " times ").Replace("÷", " divided by ").Replace("o'clock", " oclock ").Replace("o clock", " oclock ");
        s = Stuck().Replace(s, "$1 $2");
        s = Hyphen().Replace(s, " ");
        return s.Split([' ', ',', '?', '!'], StringSplitOptions.RemoveEmptyEntries).Select(w => w.Length > 1 ? w.TrimEnd('.') : w).ToArray();
    }

    /// <summary>Reads one number at 'at' and moves past it. Null: there is no number there, and 'at' stays.</summary>
    public static decimal? Number(string[] w, ref int at)
    {
        if (at >= w.Length) return null;
        if (Plain().IsMatch(w[at]) && decimal.TryParse(w[at], NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var digits))
        {
            at++;
            // "2 million", "3 hundred"
            var whole = !w[at - 1].Contains('.');
            while (at < w.Length && Scale(w[at]) is { } big) { digits *= big; at++; whole = false; }
            // "2 point 5", as it is written now and then for 2.5.
            if (whole && at + 1 < w.Length && w[at] == "point" && (Digit(w[at + 1]) is not null || w[at + 1].All(char.IsAsciiDigit)))
            {
                at++;
                if (Digit(w[at]) is null) digits += decimal.Parse("0." + w[at++], CultureInfo.InvariantCulture);
                else for (var place = 0.1m; at < w.Length && Digit(w[at]) is { } d; at++, place /= 10) digits += d * place;
            }
            return digits;
        }
        var i = at;
        decimal total = 0, group = 0;
        var last = Piece.None;
        for (; i < w.Length; i++)
        {
            var word = w[i];
            if (word is "a" or "an" && last == Piece.None && i + 1 < w.Length && Scale(w[i + 1]) is not null) { group = 1; last = Piece.One; continue; }
            if (word == "and" && last == Piece.Big && i + 1 < w.Length && (Array.IndexOf(Ones, w[i + 1]) > 0 || Array.IndexOf(Tens, w[i + 1], 2) >= 0)) continue;
            var one = Array.IndexOf(Ones, word);
            if (one >= 0)
            {
                if (last == Piece.One || (last == Piece.Ten && one is 0 or > 9)) break;
                group += one; last = Piece.One; continue;
            }
            var ten = Array.IndexOf(Tens, word, 2);
            if (ten >= 0)
            {
                if (last is Piece.One or Piece.Ten) break;
                group += ten * 10; last = Piece.Ten; continue;
            }
            if (Scale(word) is { } scale && last != Piece.None)
            {
                if (scale == 100) { if (group is 0 or >= 100) break; group *= 100; }
                else { total += (group == 0 ? 1 : group) * scale; group = 0; }
                last = Piece.Big; continue;
            }
            break;
        }
        if (last == Piece.None) return null;
        var value = total + group;
        if (i + 1 < w.Length && w[i] == "point" && Digit(w[i + 1]) is not null)
        {
            i++;
            for (var place = 0.1m; i < w.Length && Digit(w[i]) is { } d; i++, place /= 10) value += d * place;
        }
        at = i;
        return value;
    }

    /// <summary>The whole text is one number.</summary>
    public static decimal? Whole(string text)
    {
        var w = Parts(text); var at = 0;
        return Number(w, ref at) is { } n && at == w.Length ? n : null;
    }

    private enum Piece { None, One, Ten, Big }

    private static decimal? Scale(string w) => w switch { "hundred" => 100, "thousand" => 1000, "million" => 1_000_000, _ => null };

    // ---- lengths of time ----

    /// <summary>"10 minutes", "an hour and a half", "half an hour", "2 hours and 30 minutes", "90 seconds".</summary>
    public static TimeSpan? Length(string text)
    {
        var w = Parts(text); var at = 0;
        return Length(w, ref at) is { } t && at == w.Length ? t : null;
    }

    public static TimeSpan? Length(string[] w, ref int at)
    {
        var i = at;
        double seconds = 0; var found = false;
        while (i < w.Length)
        {
            var start = i;
            if (found && w[i] == "and") i++;
            decimal amount;
            if (i < w.Length && w[i] == "half" && i + 2 < w.Length && w[i + 1] is "a" or "an" && Unit(w[i + 2]) is not null) { amount = 0.5m; i += 2; }
            else if (Share(w, ref i) is { } share) amount = share;
            else if (i + 1 < w.Length && w[i] is "a" or "an" or "one" && Unit(w[i + 1]) is not null) { amount = 1; i++; }
            else if (i + 3 < w.Length && w[i] == "a" && w[i + 1] == "quarter" && w[i + 2] == "of" ) { i = start; break; }
            else if (Number(w, ref i) is { } n)
            {
                amount = n;
                if (i + 3 < w.Length && w[i] == "and" && w[i + 1] == "a" && w[i + 2] == "half" && Unit(w[i + 3]) is not null) { amount += 0.5m; i += 3; }
            }
            else { i = start; break; }
            if (i >= w.Length || Unit(w[i]) is not { } unit) { i = start; break; }
            i++;
            if (i + 2 < w.Length && w[i] == "and" && w[i + 1] == "a" && w[i + 2] == "half" && (i + 3 == w.Length || Unit(w[i + 3]) is null)) { amount += 0.5m; i += 3; }
            seconds += (double)amount * unit; found = true;
        }
        if (!found || seconds <= 0 || seconds > 366 * 86400.0) return null;
        at = i;
        return TimeSpan.FromSeconds(Math.Round(seconds));
    }

    /// <summary>"A half hour", "a quarter of an hour", "three quarters of an hour", "a couple of minutes". Moves to the unit. A couple of days can be three.</summary>
    private static decimal? Share(string[] w, ref int at)
    {
        var i = at;
        if (i < w.Length && w[i] == "a") i++;
        if (i + 1 >= w.Length) return null;
        bool Short(int n) => n < w.Length && Unit(w[n]) is <= 3600;
        decimal? amount = w[i] switch { "half" => 0.5m, "quarter" => 0.25m, "couple" => 2, "three" or "3" when w[i + 1] is "quarters" => 0.75m, _ => null };
        if (amount is null) return null;
        i += amount == 0.75m ? 2 : 1;
        if (amount == 2) { if (i < w.Length && w[i] == "of") i++; }
        else if (amount != 0.5m && i + 1 < w.Length && w[i] == "of" && w[i + 1] is "an" or "a") i += 2;
        if (!Short(i)) return null;
        at = i;
        return amount;
    }

    private static double? Unit(string w) => w switch
    {
        "second" or "seconds" or "sec" or "secs" => 1,
        "minute" or "minutes" or "min" or "mins" => 60,
        "hour" or "hours" or "hr" or "hrs" => 3600,
        "day" or "days" => 86400,
        _ => null,
    };

    // ---- moments ----

    /// <summary>
    /// "in 20 minutes", "at 5 pm", "tomorrow at 9", "at half past five", "friday at noon". A clock time without am or pm only
    /// counts when just one reading makes sense.
    /// </summary>
    public static DateTime? When(string text, DateTime now)
    {
        var w = Parts(text); var at = 0;
        if (w.Length == 0) return null;
        // "In the morning at nine" is no length of time.
        if (w[0] is "in" or "after" && !(w.Length > 1 && w[1] == "the"))
        {
            at = 1;
            return Length(w, ref at) is { } length && at == w.Length ? now + length : null;
        }
        DateTime? day = null; Clock? clock = null; string? part = null;
        while (at < w.Length)
        {
            var word = w[at];
            // "This morning at seven" is today, also when it is over.
            if (word == "this" && at + 1 < w.Length && w[at + 1] is "morning" or "afternoon" or "evening") { day ??= now.Date; at++; continue; }
            if (word is "at" or "on" or "by" or "around" or "this" or "the") { at++; continue; }
            if (word is "in" && at + 1 < w.Length && w[at + 1] == "the") { at += 2; continue; }
            if (day is null && Day(word, now) is { } d) { day = d; if (word == "tonight") part ??= "evening"; at++; continue; }
            if (part is null && word is "morning" or "afternoon" or "evening" or "night") { part = word; at++; continue; }
            if (clock is null && Time(w, ref at) is { } c) { clock = c; continue; }
            return null;
        }
        if (clock is not { } t) return null;
        var hour = t.Hour;
        var sure = t.Sure;
        // "Tonight at twelve" is no noon, and "tonight at one" is no afternoon. Which day that is, the words leave open.
        // Only "tonight at midnight" says it: the day that begins then.
        if (part is "evening" or "night" && hour == 0) return w.Contains("tonight") && w.Contains("midnight") && day == now.Date ? now.Date.AddDays(1) : null;
        if (part is "evening" or "night" && (hour == 12 || !sure && hour < 5)) return null;
        if (!sure && part is not null)
        {
            if (hour > 12) return null;
            hour = part == "morning" ? hour % 12 : hour % 12 + 12;
            sure = true;
        }
        var date = (day ?? now).Date;
        if (sure)
        {
            var when = date.AddHours(hour).AddMinutes(t.Minute);
            return when > now ? when : day is null ? when.AddDays(1) : null;
        }
        // "at five": the next five o'clock that people mean. Early morning needs an "am".
        if (day is null)
        {
            foreach (var when in new[] { date.AddHours(hour % 12), date.AddHours(hour % 12 + 12) }.Select(x => x.AddMinutes(t.Minute)))
                if (when > now) return when.Hour is >= 7 and <= 22 ? when : null;
            return null;
        }
        // "tomorrow at nine" is the morning, "tomorrow at three" is not.
        if (hour is >= 8 and <= 11) return date.AddHours(hour).AddMinutes(t.Minute) is var m && m > now ? m : null;
        return hour is 12 or (>= 1 and <= 6) && date.AddHours(hour % 12 + 12).AddMinutes(t.Minute) is var a && a > now ? a : null;
    }

    private readonly record struct Clock(int Hour, int Minute, bool Sure);

    private static DateTime? Day(string word, DateTime now)
    {
        if (word is "today" or "tonight") return now.Date;
        if (word == "tomorrow") return now.Date.AddDays(1);
        for (var i = 1; i <= 6; i++)
            if (now.Date.AddDays(i) is var d && word == d.DayOfWeek.ToString().ToLowerInvariant()) return d;
        return null;
    }

    private static Clock? Time(string[] w, ref int at)
    {
        var i = at;
        if (w[i] == "noon" || w[i] == "midday") { at++; return new(12, 0, true); }
        if (w[i] == "midnight") { at++; return new(0, 0, true); }
        int hour, minute = 0;
        if (w[i] is "half" or "quarter" || (w[i] == "a" && i + 1 < w.Length && w[i + 1] == "quarter"))
        {
            if (w[i] == "a") i++;
            var amount = w[i] == "half" ? 30 : 15;
            if (i + 2 >= w.Length || w[i + 1] is not ("past" or "to" or "after" or "before")) return null;
            var to = w[i + 1] is "to" or "before";
            if (to && amount == 30) return null;
            i += 2;
            if (Hour(w, ref i) is not { } h || h is < 1 or > 12) return null;
            hour = to ? (h == 1 ? 12 : h - 1) : h;
            minute = to ? 60 - amount : amount;
        }
        else if (Digital().Match(w[i]) is { Success: true } m)
        {
            hour = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture); minute = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (hour > 23 || minute > 59) return null;
            i++;
        }
        else if (i + 1 < w.Length && w[i + 1] is "am" or "pm" && w[i].Length is 3 or 4 && w[i].All(char.IsAsciiDigit))
        {
            // "530 pm"
            var both = int.Parse(w[i], CultureInfo.InvariantCulture);
            (hour, minute) = (both / 100, both % 100);
            if (hour is < 1 or > 12 || minute > 59) return null;
            i++;
        }
        else if (Minutes(w, ref i) is { } off)
        {
            // "five to six", "ten minutes past four"
            if (Hour(w, ref i) is not { } h || h is < 1 or > 12) return null;
            hour = off < 0 ? (h == 1 ? 12 : h - 1) : h;
            minute = off < 0 ? 60 + off : off;
        }
        else
        {
            if (Hour(w, ref i) is not { } h || h is < 0 or > 23) return null;
            hour = h;
            // "five thirty", "five oh five"
            if (i + 1 < w.Length && w[i] is "oh" or "o" && Digit(w[i + 1]) is { } low) { minute = low; i += 2; }
            else { var j = i; if (Number(w, ref j) is { } n && n == Math.Floor(n) && n is >= 10 and <= 59) { minute = (int)n; i = j; } }
        }
        var sure = hour is > 12 or 0;
        if (i < w.Length && w[i] is "am" or "pm")
        {
            if (hour is < 1 or > 12) return null;
            hour = hour % 12 + (w[i] == "pm" ? 12 : 0); sure = true; i++;
        }
        else if (i < w.Length && w[i] == "oclock") i++;
        at = i;
        return new(hour, minute, sure);
    }

    /// <summary>Minutes before (negative) or after an hour: "five to", "20 past". Only when an hour follows.</summary>
    private static int? Minutes(string[] w, ref int at)
    {
        var i = at;
        if (Number(w, ref i) is not { } n || n != Math.Floor(n) || n is < 1 or > 29) return null;
        if (i < w.Length && w[i] is "minutes" or "minute") i++;
        if (i + 1 >= w.Length || w[i] is not ("to" or "past" or "before" or "after")) return null;
        var before = w[i] is "to" or "before";
        var hour = ++i;
        if (Hour(w, ref hour) is not (>= 1 and <= 12)) return null;
        at = i;
        return before ? -(int)n : (int)n;
    }

    private static int? Hour(string[] w, ref int i)
    {
        if (i >= w.Length) return null;
        // One word only, so that "five thirty" is not read as one number.
        var one = Array.IndexOf(Ones, w[i]);
        if (one is >= 1 and <= 12) { i++; return one; }
        if (w[i].Length <= 2 && int.TryParse(w[i], NumberStyles.None, CultureInfo.InvariantCulture, out var n)) { i++; return n; }
        return null;
    }

    // ---- writing them ----

    public static string Say(TimeSpan t)
    {
        static string N(int n, string unit) => n == 1 ? $"1 {unit}" : $"{n} {unit}s";
        var parts = new List<string>();
        if (t.Days > 0) parts.Add(N(t.Days, "day"));
        if (t.Hours > 0) parts.Add(N(t.Hours, "hour"));
        if (t.Minutes > 0) parts.Add(N(t.Minutes, "minute"));
        if (t.Seconds > 0 && t.TotalMinutes < 10) parts.Add(N(t.Seconds, "second"));
        return parts.Count == 0 ? "less than a second" : string.Join(" ", parts);
    }

    /// <summary>"5:30 PM" or "17:30".</summary>
    public static string Time(DateTime at, bool hours24) => at.ToString(hours24 ? "HH:mm" : "h:mm tt", CultureInfo.InvariantCulture);

    public static string Say(DateTime at, IClock clock) => Say(at, clock.Now, clock.Hours24);

    public static string Say(DateTime at, DateTime now, bool hours24 = false)
    {
        var time = Time(at, hours24);
        var days = (at.Date - now.Date).Days;
        return days switch { 0 => $"at {time}", 1 => $"tomorrow at {time}", < 7 and > 0 => $"on {at.DayOfWeek} at {time}", _ => $"on {at.ToString("MMMM d", CultureInfo.InvariantCulture)} at {time}" };
    }

    /// <summary>"every weekday", or nothing for a single time.</summary>
    public static string Say(Repeat every) => every switch { Repeat.Daily => "every day", Repeat.Weekdays => "every weekday", Repeat.Weekly => "every week", Repeat.Monthly => "every month", _ => "" };

    public static string Upper(string s) => s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.CurrentCulture) + s[1..];

    [GeneratedRegex(@"\s+")] private static partial Regex Space();
    [GeneratedRegex(@"[^\p{L}\p{M}\p{N}]+")] private static partial Regex NotWord();
    [GeneratedRegex(@",(?!\d{3}(?:\D|$))|;|(?<=\p{L})-(?=\p{L})")] private static partial Regex NotPhrase();
    [GeneratedRegex(@"^(?:(?:please|hey|hi|hello|okay|ok|alright|um+|uh+|er|hey cue|okay cue|cue|and|so|now|just|quickly|can you|could you|would you|will you|i want you to|i'd like you to|i need you to|i would like you to|go ahead and)\b[, ]+)+(?=\S)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Opening();
    [GeneratedRegex(@"(?:,? please|, (?:thanks|thank you|thanks a lot))$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Ending();
    [GeneratedRegex(@" (?:please|for me|thanks|thank you|now|right now|real quick|quickly|a second)$")] private static partial Regex Thanks();
    [GeneratedRegex(@"\b([ap])\.\s?m\b\.?")] private static partial Regex AmPm();
    [GeneratedRegex(@"(?<=\d),(?=\d{3}(?:\D|$))")] private static partial Regex Thousands();
    [GeneratedRegex(@"(\d)(am|pm|percent|min|mins|minutes?|h|hours?|s|seconds?)\b")] private static partial Regex Stuck();
    [GeneratedRegex(@"(?<=[a-z0-9])-(?=[a-z])")] private static partial Regex Hyphen();
    [GeneratedRegex(@"^\d+(\.\d+)?$|^\.\d+$")] private static partial Regex Plain();
    [GeneratedRegex(@"^(\d{1,2})[:.](\d{2})$")] private static partial Regex Digital();
}
