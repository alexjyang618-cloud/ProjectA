using System.Runtime.InteropServices;
using Cue.Core;
using Cue.Core.Pc;
using NAudio.CoreAudioApi;

namespace Cue.App.Pc;

/// <summary>The volume of the speakers or headphones in use, the same number the taskbar shows.</summary>
internal static class Sound
{
    public static StepResult Volume(int? level, VolumeMove move)
    {
        try
        {
            using var all = new MMDeviceEnumerator();
            if (!all.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out var device) || device is null) return StepResult.Miss("no speakers or headphones are connected");
            using (device)
            {
                var sound = device.AudioEndpointVolume;
                var now = (int)Math.Round(sound.MasterVolumeLevelScalar * 100);
                if (move is VolumeMove.Mute) { sound.Mute = true; return StepResult.Did("muted the sound"); }
                if (move is VolumeMove.Unmute) { sound.Mute = false; return StepResult.Did($"turned the sound back on, at {now}%"); }
                if (move is VolumeMove.Set && level is null) return StepResult.Did(sound.Mute ? $"the sound is muted; the volume is at {now}%" : $"the volume is at {now}%");
                var next = VolumeMath.Next(now, level, move);
                sound.MasterVolumeLevelScalar = next / 100f;
                // Asking for a volume means wanting to hear something.
                if (sound.Mute && next > 0 && move != VolumeMove.Down) sound.Mute = false;
                return StepResult.Did(next == now && move != VolumeMove.Set ? $"the volume is already at {now}%" : $"set the volume to {next}%");
            }
        }
        catch (COMException e) { Log.Error("volume", e); return StepResult.Miss("Windows did not let Cue change the volume; the sound device may have just been unplugged"); }
    }
}
