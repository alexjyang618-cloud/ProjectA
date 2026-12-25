using System.Runtime.InteropServices;
using Cue.Core;
using Cue.Core.Pc;
using NAudio.CoreAudioApi;

namespace Cue.App.Pc;

/// <summary>
/// Which speakers or headphones Windows plays through. Reading them is documented. Choosing one is not: IPolicyConfig is what the sound
/// settings of Windows use themselves, unchanged since Windows 7, and what every tool for this uses. It stands in this file only, and when
/// it is gone one day the owner hears a sentence. The microphone is never touched.
/// </summary>
internal static class OutputSwitch
{
    public static StepResult Do(string said)
    {
        try
        {
            using var all = new MMDeviceEnumerator();
            var outputs = List(all);
            if (said.Length == 0) return StepResult.Did("looked up the sound outputs", SoundOutputs.Say(outputs));
            var choice = SoundOutputs.Pick(said, outputs);
            if (choice.Hit is not { } hit) return new(false, SoundOutputs.Missing(said, choice, outputs));
            var name = SoundOutputs.Short(hit.Name);
            // An app may use the device for calls and not the one for music, so "in use" is looked at for both.
            var music = IdOf(all, Role.Multimedia);
            if (hit.Id == music && hit.Id == IdOf(all, Role.Console)) return StepResult.Did($"the sound comes from {name} already");
            // Somebody who has chosen another device for calls keeps it.
            var calls = IdOf(all, Role.Communications) == music;
            Set(hit.Id, calls);
            return IdOf(all, Role.Multimedia) == hit.Id ? StepResult.Did($"the sound comes from {name} now") : StepResult.Miss($"Windows did not switch the sound to {name}");
        }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException) { Log.Error("output", e); return StepResult.Miss("Windows did not let Cue switch the sound output; the speaker icon in the taskbar can do it"); }
    }

    internal static IReadOnlyList<SoundOutput> List(MMDeviceEnumerator all)
    {
        var now = IdOf(all, Role.Multimedia);
        var list = new List<SoundOutput>();
        foreach (var device in all.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            using (device)
                // One that is unplugged at this moment has no name any more.
                try { list.Add(new(device.ID, device.FriendlyName, Form(device), device.ID == now)); }
                catch (COMException e) { Log.Error("output", e); }
        return list;
    }

    private static string IdOf(MMDeviceEnumerator all, Role role)
    {
        if (!all.TryGetDefaultAudioEndpoint(DataFlow.Render, role, out var device) || device is null) return "";
        using (device) return device.ID;
    }

    /// <summary>EndpointFormFactor: 1 speakers, 3 headphones, 5 headset, 9 a screen over HDMI or DisplayPort.</summary>
    private static OutputForm Form(MMDevice device)
    {
        try
        {
            var key = PropertyKeys.PKEY_AudioEndpoint_FormFactor;
            return !device.Properties.Contains(key) ? OutputForm.Other : Convert.ToInt32(device.Properties[key].Value, System.Globalization.CultureInfo.InvariantCulture) switch
            {
                1 => OutputForm.Speakers, 3 or 5 => OutputForm.Headphones, 9 => OutputForm.Screen, _ => OutputForm.Other,
            };
        }
        catch (Exception e) when (e is COMException or InvalidCastException or FormatException or OverflowException or NotImplementedException) { return OutputForm.Other; }
    }

    // ---- the undocumented part ----

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] private class PolicyConfigClient;

    /// <summary>Only the eleventh function is used. The ones before it stand here for their place in the table, and are never called.</summary>
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void GetMixFormat(); void GetDeviceFormat(); void ResetDeviceFormat(); void SetDeviceFormat(); void GetProcessingPeriod(); void SetProcessingPeriod();
        void GetShareMode(); void SetShareMode(); void GetPropertyValue(); void SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }

    /// <summary>Windows still has it. For the checks: nothing is called.</summary>
    internal static bool Knows()
    {
        var client = new PolicyConfigClient();
        try { return client is IPolicyConfig; } finally { Marshal.FinalReleaseComObject(client); }
    }

    private static void Set(string id, bool calls)
    {
        var client = new PolicyConfigClient();
        try
        {
            var policy = (IPolicyConfig)client;
            // 0 console, 1 multimedia, 2 communications.
            foreach (var role in calls ? new[] { 0, 1, 2 } : [0, 1]) Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, role));
        }
        finally { Marshal.FinalReleaseComObject(client); }
    }
}
