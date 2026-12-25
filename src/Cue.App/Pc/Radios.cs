using System.Diagnostics;
using System.Runtime.InteropServices;
using Cue.Core;
using Cue.Core.Pc;
using Windows.Devices.Radios;

namespace Cue.App.Pc;

/// <summary>Wi-Fi and Bluetooth through Windows.Devices.Radios, which programs outside the Store may use too. Needs no internet and no administrator.</summary>
internal static class Radios
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(6);

    public static async Task<StepResult> DoAsync(SystemWord word, CancellationToken ct)
    {
        var kind = word.Kind == SystemKind.Wifi ? RadioKind.WiFi : RadioKind.Bluetooth;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(Limit);
        // The calls go to a service of Windows. When that hangs, only the wait ends.
        try { return await Task.Run(() => SwitchAsync(word, kind, stop.Token), stop.Token).WaitAsync(stop.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return StepResult.Miss($"Windows did not answer in time, so check {word.Title} yourself"); }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or InvalidOperationException) { Log.Error("radio", e); return StepResult.Miss($"Windows did not let Cue at {word.Title}"); }
    }

    private static async Task<StepResult> SwitchAsync(SystemWord word, RadioKind kind, CancellationToken ct)
    {
        var mine = (await Radio.GetRadiosAsync().AsTask(ct)).Where(r => r.Kind == kind).ToList();
        if (mine.Count == 0) return StepResult.Miss($"Windows shows no {word.Title} on this PC. It may have none, or it is switched off in the Device Manager");
        if (word.On is not { } on) return StepResult.Did(word.State(mine.Any(r => r.State == RadioState.On)));
        var wanted = on ? RadioState.On : RadioState.Off;
        // "Disabled" is a hardware switch or the owner's company. It cannot be turned on, and is as good as off.
        bool Stands(Radio r) => r.State == wanted || !on && r.State == RadioState.Disabled;
        if (mine.All(Stands)) return StepResult.Did(word.State(on, already: true));
        if (mine.All(r => r.State == RadioState.Disabled)) return StepResult.Miss($"{word.Title} is blocked, by a switch on this PC or by its administrator");
        if (await Radio.RequestAccessAsync().AsTask(ct) != RadioAccessStatus.Allowed) return StepResult.Miss($"Windows does not let Cue switch {word.Title}. Allow it in Settings, Privacy and security, Radios");
        foreach (var r in mine.Where(r => !Stands(r) && r.State != RadioState.Disabled))
            if (await r.SetStateAsync(wanted).AsTask(ct) != RadioAccessStatus.Allowed) return StepResult.Miss($"Windows did not let Cue turn {word.Title} {(on ? "on" : "off")}");
        // The answer comes before the radio has changed.
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 4000)
        {
            if (mine.Where(r => r.State != RadioState.Disabled).All(Stands)) return StepResult.Did(word.State(on));
            await Task.Delay(60, ct);
        }
        return StepResult.Miss($"Cue told {word.Title} to go {(on ? "on" : "off")}, but it did not change");
    }
}
