namespace Cue.Core.Pc;

/// <summary>The battery in one sentence, which answers "how much is left?" as well as "is it charging?".</summary>
public static class BatteryText
{
    /// <param name="percent">Null: Windows does not know.</param>
    /// <param name="secondsLeft">Below 0, or not known yet right after the plug was pulled: left out.</param>
    public static string Say(bool there, int? percent, bool plugged, bool charging, int secondsLeft)
    {
        if (!there) return "This PC has no battery";
        if (percent >= 100 && plugged) return "The battery is full, and the PC is plugged in";
        if (percent is null) return $"Windows does not say how full the battery is, but it is {(charging ? "charging" : plugged ? "plugged in" : "not charging")}";
        var level = $"The battery is at {Math.Clamp(percent.Value, 0, 100)} percent";
        if (charging) return level + " and charging";
        if (plugged) return level + ", plugged in but not charging";
        return level + " and not charging" + (Left(secondsLeft) is { Length: > 0 } left ? $", with about {left} left" : "");
    }

    private static string Left(int seconds)
    {
        // A day and more is what Windows says when it has not measured yet.
        if (seconds is < 60 or > 86_400) return "";
        var minutes = seconds / 60;
        if (minutes < 60) return minutes == 1 ? "1 minute" : $"{minutes} minutes";
        // Nobody needs "3 hours and 17 minutes" from an estimate.
        var halves = (int)Math.Round(minutes / 30.0);
        return halves == 2 ? "1 hour" : halves % 2 == 0 ? $"{halves / 2} hours" : $"{halves / 2} and a half hours";
    }
}
