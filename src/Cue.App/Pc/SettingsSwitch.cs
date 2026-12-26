using System.Diagnostics;
using Cue.App.Screen;
using Cue.Core;
using Cue.Core.Pc;
using Interop.UIAutomationClient;
using static Cue.App.Pc.PcNative;
using static Interop.UIAutomationClient.UIA_PropertyIds;

namespace Cue.App.Pc;

/// <summary>
/// Airplane mode, night light and do not disturb. Windows has no documented way for a program, so Cue does what the owner would do: opens
/// the page, flips the switch, looks whether it really changed, and closes the page if it was not open before. What could not be seen is
/// said and the page stays open.
/// </summary>
internal static class SettingsSwitch
{
    /// <summary>Below the limit of the step, so that the owner hears the better sentence.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);
    private const int FindMs = 4500, ChangeMs = 4000, SteadyMs = 350;

    public static async Task<StepResult> DoAsync(SystemWord word, CancellationToken ct)
    {
        var before = Launcher.SettingsWindow();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        StepResult? result = null;
        try
        {
            foreach (var page in SwitchPage.Pages(word.Kind))
            {
                var opened = await Launcher.SettingsAsync(page, "Settings", limit.Token);
                if (!opened.Ok) return opened;
                var token = limit.Token;
                result = await Worker.Run("switch", () => Flip(word, token)).WaitAsync(token);
                if (result is not null) break;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { result = StepResult.Miss($"Settings took too long, so check {word.Title} there yourself"); }
        catch (Exception e) when (Uia.Known(e)) { Log.Error("switch", e); }
        if (result is null) return StepResult.Miss($"I opened Settings, but could not see the switch for {word.Title}");
        if (result.Ok && before == 0 && Launcher.SettingsWindow() is not 0 and var mine) PostMessageW(mine, WM_CLOSE, 0, 0);
        return result;
    }

    private sealed record Found(IUIAutomationElement Element, bool On, bool Enabled);

    /// <summary>Null: the switch is not on this page.</summary>
    private static StepResult? Flip(SystemWord word, CancellationToken ct)
    {
        var uia = (IUIAutomation2)new CUIAutomation8Class();
        uia.ConnectionTimeout = Uia.ConnectMs;
        uia.TransactionTimeout = Uia.CallMs;
        if (Steady(uia, word.Kind, null, FindMs, ct) is not { } found) return null;
        if (word.On is not { } on) return StepResult.Did(word.State(found.On));
        if (found.On == on) return StepResult.Did(word.State(on, already: true));
        if (!found.Enabled) return StepResult.Miss($"Windows has the switch for {word.Title} greyed out right now");
        ct.ThrowIfCancellationRequested();
        if (Uia.Pattern<IUIAutomationTogglePattern>(found.Element, UIA_PatternIds.UIA_TogglePatternId) is { } toggle) toggle.Toggle();
        else if (Uia.Pattern<IUIAutomationInvokePattern>(found.Element, UIA_PatternIds.UIA_InvokePatternId) is { } press) press.Invoke();
        else return StepResult.Miss($"the switch for {word.Title} did not take a click");
        // Never pressed twice: a slow page would go back to where it was.
        return Steady(uia, word.Kind, on, ChangeMs, ct) is { } now && now.On == on ? StepResult.Did(word.State(on)) : StepResult.Miss($"I pressed the switch for {word.Title}, but could not see it go {(on ? "on" : "off")}");
    }

    /// <summary>
    /// The switch, once it has shown the same for a moment: Settings puts a page up first and fills in the true state a little later.
    /// </summary>
    /// <param name="wanted">Waits for this state. Null: any.</param>
    private static Found? Steady(IUIAutomation2 uia, SystemKind kind, bool? wanted, int most, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        Found? last = null;
        long since = 0;
        while (clock.ElapsedMilliseconds < most)
        {
            ct.ThrowIfCancellationRequested();
            var now = Look(uia, kind);
            if (now is null || last is null || now.On != last.On || now.Enabled != last.Enabled) since = clock.ElapsedMilliseconds;
            else if (clock.ElapsedMilliseconds - since >= SteadyMs && (wanted is null || now.On == wanted)) return now;
            last = now;
            Thread.Sleep(80);
        }
        return wanted is null ? null : last;
    }

    private static Found? Look(IUIAutomation2 uia, SystemKind kind)
    {
        try
        {
            if (Launcher.SettingsWindow() is not (not 0 and var window)) return null;
            var ask = uia.CreateCacheRequest();
            foreach (var p in new[] { UIA_NamePropertyId, UIA_AutomationIdPropertyId, UIA_IsEnabledPropertyId, UIA_IsTogglePatternAvailablePropertyId, UIA_ToggleToggleStatePropertyId }) ask.AddProperty(p);
            var root = uia.ElementFromHandle(window);
            var any = uia.CreateOrCondition(uia.CreatePropertyCondition(UIA_IsTogglePatternAvailablePropertyId, true), uia.CreatePropertyCondition(UIA_ControlTypePropertyId, UIA_ControlTypeIds.UIA_ButtonControlTypeId));
            var found = root.FindAllBuildCache(TreeScope.TreeScope_Descendants, any, ask);
            var elements = new List<IUIAutomationElement>();
            var seen = new List<SeenSwitch>();
            for (int i = 0, n = Math.Min(found?.Length ?? 0, 300); i < n; i++)
            {
                var e = found!.GetElement(i);
                bool? on = e.GetCachedPropertyValue(UIA_IsTogglePatternAvailablePropertyId) is true ? e.GetCachedPropertyValue(UIA_ToggleToggleStatePropertyId) is 1 : null;
                elements.Add(e);
                seen.Add(new(e.CachedName ?? "", e.CachedAutomationId ?? "", on, e.CachedIsEnabled != 0));
            }
            return SwitchPage.Pick(kind, seen) is { } hit ? new(elements[hit.At], hit.On, hit.Enabled) : null;
        }
        // The page is still being built, or has just been replaced.
        catch (Exception e) when (Uia.Known(e)) { return null; }
    }
}
