namespace Cue.Core.Session;

/// <summary>Between the clock on the wall and the time that has really gone by.</summary>
internal static class ClockMath
{
    /// <summary>What the clock on the wall shows here at that moment.</summary>
    public static DateTime Local(this IClock clock, DateTime utc) =>
        DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), clock.Zone), DateTimeKind.Unspecified);

    /// <summary>
    /// The moment at which the clock on the wall shows this. A time that comes twice, when the clocks go back, is the first of the two;
    /// one that is left out, when they go forward, is as long after midnight as it would have been.
    /// </summary>
    public static DateTime Utc(this IClock clock, DateTime wall)
    {
        var zone = clock.Zone;
        var at = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        var offset = zone.IsAmbiguousTime(at) ? zone.GetAmbiguousTimeOffsets(at).Max()
            : zone.IsInvalidTime(at) ? zone.GetUtcOffset(at.AddHours(-3)) : zone.GetUtcOffset(at);
        var ticks = Math.Clamp(at.Ticks - offset.Ticks, DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks);
        return new DateTime(ticks, DateTimeKind.Utc);
    }

    /// <summary>Whether a short time pattern of Windows ("HH:mm", "h:mm tt") counts to 24. Words in quotes are no pattern.</summary>
    public static bool Hours24(string? pattern)
    {
        var quoted = false;
        foreach (var c in pattern ?? "") { if (c == '\'') quoted = !quoted; else if (!quoted && c is 'H' or 'k') return true; else if (!quoted && c == 'h') return false; }
        return false;
    }

    /// <summary>"5:30 PM" or "17:30", as the owner's Windows writes it.</summary>
    public static string Time(this IClock clock, DateTime at) => Spoken.Time(at, clock.Hours24);
}

/// <summary>For the app, which asks Windows for the pattern.</summary>
public static class TimePattern
{
    public static bool Hours24(string? pattern) => ClockMath.Hours24(pattern);
}
