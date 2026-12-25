using Cue.Core;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Cue.App.Voice;

/// <summary>Whether the owner is in a call, as far as Windows' sound devices tell: only which programs take sound in and give sound out, never what.</summary>
internal static class CallWatch
{
    /// <summary>May take a while when a device sleeps, so never on the UI thread.</summary>
    public static bool InCall()
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            var listening = Active(devices, DataFlow.Capture);
            return listening.Count > 0 && Calls.InCall(listening, Active(devices, DataFlow.Render), (uint)Environment.ProcessId);
        }
        catch (Exception e) { Log.Error("call", e); return false; }
    }

    private static HashSet<uint> Active(MMDeviceEnumerator devices, DataFlow flow)
    {
        var found = new HashSet<uint>();
        using var all = devices.EnumerateAudioEndPoints(flow, DeviceState.Active);
        foreach (var device in all)
            using (device)
            {
                var sessions = device.AudioSessionManager.Sessions;
                for (var i = 0; i < sessions.Count; i++)
                {
                    using var s = sessions[i];
                    if (s.State == AudioSessionState.AudioSessionStateActive && !s.IsSystemSoundsSession) found.Add(s.GetProcessID);
                }
            }
        return found;
    }
}
