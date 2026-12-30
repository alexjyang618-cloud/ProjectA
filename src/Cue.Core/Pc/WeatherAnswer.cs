using System.Globalization;
using System.Text.RegularExpressions;

namespace Cue.Core.Pc;

/// <summary>What the owner wants to know of the weather at home. Nothing else is answered without Claude.</summary>
public enum WeatherWish { Today, Tomorrow, RainToday, RainTomorrow, Warm }

/// <summary>
/// The spoken answer to a plain question, out of the lines of <see cref="WeatherText"/>. Null when they do not say it for sure: an old forecast,
/// snow where rain was asked about, or a chance of rain for a day that is half over, which may have been this morning's.
/// </summary>
internal static partial class WeatherAnswer
{
    /// <param name="today">The owner's own day. A home place where it is another day already is for Claude.</param>
    public static string? For(WeatherWish wish, string text, DateTime today)
    {
        var lines = text.Split('\n');
        if (lines.Length < 4 || Short().Match(lines[0]) is not { Success: true } s || Head().Match(lines[1]) is not { Success: true } head || Now().Match(lines[2]) is not { Success: true } now) return null;
        if (!DateTime.TryParseExact($"{head.Groups["day"].Value} {today.Year}", "d MMMM yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var there) || there != today.Date) return null;
        var hour = int.Parse(head.Groups["hour"].Value, CultureInfo.InvariantCulture);
        var (place, deg) = (s.Groups["place"].Value, now.Groups["deg"].Value);
        var day = lines.Select(l => Line().Match(l)).FirstOrDefault(m => m.Success && m.Groups["day"].Value == (wish is WeatherWish.Tomorrow or WeatherWish.RainTomorrow ? "Tomorrow" : "Today"));
        switch (wish)
        {
            case WeatherWish.Warm: return $"It is {now.Groups["temp"].Value}{deg} in {place} now" + (now.Groups["feels"].Value == now.Groups["temp"].Value ? "." : $" and feels like {now.Groups["feels"].Value}{deg}.");
            // In the evening the rest of that line is about tomorrow.
            case WeatherWish.Today: return $"It is {s.Groups["now"].Value}." + (s.Groups["rest"].Value.StartsWith("Today ", StringComparison.Ordinal) ? " " + s.Groups["rest"].Value : "");
        }
        if (day is null) return null;
        var (sky, chance, snow) = (day.Groups["sky"].Value, day.Groups["chance"].Success ? int.Parse(day.Groups["chance"].Value, CultureInfo.InvariantCulture) : 0, day.Groups["what"].Value == "snow");
        var a = chance is 11 or 18 or >= 80 and < 90 ? "an" : "a";
        if (wish == WeatherWish.Tomorrow) return $"Tomorrow in {place}: {sky}, {day.Groups["low"].Value} to {day.Groups["high"].Value}{deg}" + (chance > 0 ? $", with {a} {chance}% chance of {day.Groups["what"].Value}." : ".");
        var name = wish == WeatherWish.RainToday ? "today" : "tomorrow";
        if (snow || Frozen().IsMatch(sky)) return null;
        if (wish == WeatherWish.RainToday && (Wet().IsMatch(now.Groups["sky"].Value) || Frozen().IsMatch(now.Groups["sky"].Value) || hour >= 12 && chance > 0)) return null;
        // The sky says rain and the chance is missing: one of the two is wrong.
        if (chance == 0) return Wet().IsMatch(sky) || sky == "mixed weather" ? null : $"No, no rain is expected {name} in {place}.";
        return chance >= 60 ? $"Yes, probably. There is {a} {chance}% chance of rain {name} in {place}." : chance >= 30 ? $"Maybe. There is {a} {chance}% chance of rain {name} in {place}." : $"Probably not. There is only a {chance}% chance of rain {name} in {place}.";
    }

    [GeneratedRegex(@"^In short: (?<now>-?\d+°[FC] and .+ in (?<place>.+) now)\. (?<rest>.+)$", RegexOptions.ExplicitCapture)] private static partial Regex Short();
    [GeneratedRegex(@"^Weather for .+, \w+ (?<day>\d{1,2} \w+) (?<hour>\d\d):\d\d there\.$", RegexOptions.ExplicitCapture)] private static partial Regex Head();
    [GeneratedRegex(@"^Now: (?<temp>-?\d+)(?<deg>°[FC]), feels like (?<feels>-?\d+)°[FC], (?<sky>[^,]+), wind ", RegexOptions.ExplicitCapture)] private static partial Regex Now();
    [GeneratedRegex(@"^(?<day>Today|Tomorrow) \(\d{1,2} \w{3}\): (?<sky>[^,]+), (?<low>-?\d+) to (?<high>-?\d+)°[FC](, (?<chance>\d+)% chance of (?<what>rain|snow))?", RegexOptions.ExplicitCapture)] private static partial Regex Line();
    [GeneratedRegex("rain|drizzle|shower|thunder")] private static partial Regex Wet();
    [GeneratedRegex("snow|freezing|hail")] private static partial Regex Frozen();
}
