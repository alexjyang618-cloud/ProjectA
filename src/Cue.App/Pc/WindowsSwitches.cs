using Cue.Core;
using Cue.Core.Pc;

namespace Cue.App.Pc;

/// <summary>Carries out what <see cref="SystemWord"/> names. Each part is in a file of its own.</summary>
internal static class WindowsSwitches
{
    public static async Task<StepResult> DoAsync(SystemWord word, Action? ownSettings, CancellationToken ct) => word.Kind switch
    {
        SystemKind.Wifi or SystemKind.Bluetooth => await Radios.DoAsync(word, ct),
        SystemKind.Airplane or SystemKind.NightLight or SystemKind.DoNotDisturb => await SettingsSwitch.DoAsync(word, ct),
        SystemKind.Output => await OutputsAsync(word, ct),
        SystemKind.Battery => Battery(),
        SystemKind.CallOff => await Power.CallOffAsync(ct),
        SystemKind.CueSettings => Own(ownSettings),
        _ => Power.Begin(word.Kind),
    };

    /// <summary>A sound driver that hangs must not take the step with it.</summary>
    private static async Task<StepResult> OutputsAsync(SystemWord word, CancellationToken ct)
    {
        try { return await Sta.Run("outputs", () => OutputSwitch.Do(word.Name)).WaitAsync(TimeSpan.FromSeconds(5), ct); }
        catch (TimeoutException) { return StepResult.Miss("Windows did not answer about its sound outputs"); }
    }

    private static StepResult Battery()
    {
        // Documented, and a plain call into the kernel: nothing to wait for.
        var s = System.Windows.Forms.SystemInformation.PowerStatus;
        var status = (int)s.BatteryChargeStatus;
        // 128: there is none. 255: Windows does not know, which is no "none".
        var known = status != 255;
        int? percent = s.BatteryLifePercent is >= 0 and <= 1 ? (int)Math.Round(s.BatteryLifePercent * 100) : null;
        return StepResult.Did(BatteryText.Say(!known || (status & 128) == 0, percent, s.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online, known && (status & 8) != 0, s.BatteryLifeRemaining));
    }

    private static StepResult Own(Action? show)
    {
        if (show is null) return StepResult.Miss("Cue's settings cannot be opened from here; right-click the icon by the clock");
        show();
        return StepResult.Did("opened Cue's settings");
    }
}
