using System.ComponentModel;
using System.Diagnostics;
using Cue.Core;
using Cue.Core.Scenes;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using Windows.Media.Control;
using static Cue.App.Staging.StagingNative;

namespace Cue.App.Staging;

/// <summary>Sound, dark mode and music of a scene. Each part is tried on its own; one that does not work never stops the others.</summary>
internal static class MoodSetter
{
    /// <summary>Starts the music of a scene. The rest of a mood goes through <see cref="PutAsync"/>.</summary>
    /// <param name="behind">Puts a window behind all others, so that the music's window does not cover the scene.</param>
    public static Task SetAsync(SceneMood mood, Action<nint> behind, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // Music may take long to start. It goes on after the scene is up, and the scene never waits for it.
        if (mood.Music.Length > 0) _ = Task.Run(async () =>
        {
            try { await MusicAsync(mood.Music, behind); }
            catch (Exception e) { Log.Error("scenes music", e); }
        }, CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <summary>How sound and dark mode are now. What does not answer in time is null.</summary>
    public static async Task<MoodNow> ReadAsync(string? output, CancellationToken ct)
    {
        var sound = Limited.Run("volume", TimeSpan.FromSeconds(1.5), new MoodNow { Output = output ?? "" }, () => Sound(output), ct);
        var dark = Limited.Run<(bool?, bool?)>("dark mode", TimeSpan.FromSeconds(1), (null, null), Dark, ct);
        var (apps, windows) = await dark;
        return await sound with { AppsDark = apps, WindowsDark = windows };
    }

    public static Task PutAsync(MoodNow values, CancellationToken ct) => Task.WhenAll(
        values.Volume is not null || values.Muted is not null ? Limited.Run("volume", TimeSpan.FromSeconds(2), false, () => Sound(values), ct) : Task.CompletedTask,
        values.AppsDark is not null || values.WindowsDark is not null ? Limited.Run("dark mode", TimeSpan.FromSeconds(3), false, () => Dark(values.AppsDark, values.WindowsDark), ct) : Task.CompletedTask);

    /// <summary>The device with this id, or the one that plays now. Null when it is not there: a PC without speakers has none.</summary>
    private static MMDevice? Device(MMDeviceEnumerator devices, string? output)
    {
        if (string.IsNullOrEmpty(output)) return devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia) ? devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia) : null;
        foreach (var d in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            if (d.ID == output) return d;
            d.Dispose();
        }
        return null;
    }

    private static MoodNow Sound(string? output)
    {
        using var devices = new MMDeviceEnumerator();
        using var device = Device(devices, output);
        if (device is null) return new() { Output = output ?? "" };
        var volume = device.AudioEndpointVolume;
        return new() { Output = device.ID, Volume = (int)Math.Round(volume.MasterVolumeLevelScalar * 100), Muted = volume.Mute };
    }

    private static bool Sound(MoodNow values)
    {
        using var devices = new MMDeviceEnumerator();
        using var device = Device(devices, values.Output);
        if (device is null) return false;
        var volume = device.AudioEndpointVolume;
        // Muted first and heard last, so that nothing is loud for a moment.
        if (values.Muted == true) volume.Mute = true;
        if (values.Volume is { } level) volume.MasterVolumeLevelScalar = Math.Clamp(level, 0, 100) / 100f;
        if (values.Muted == false) volume.Mute = false;
        return true;
    }

    private const string Colours = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>Windows is light where it says nothing.</summary>
    private static (bool? Apps, bool? Windows) Dark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Colours);
        return (key?.GetValue("AppsUseLightTheme") is 0, key?.GetValue("SystemUsesLightTheme") is 0);
    }

    private static bool Dark(bool? apps, bool? windows)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(Colours))
        {
            if (apps is { } a) key.SetValue("AppsUseLightTheme", a ? 0 : 1, RegistryValueKind.DWord);
            if (windows is { } w) key.SetValue("SystemUsesLightTheme", w ? 0 : 1, RegistryValueKind.DWord);
        }
        // Running apps and the taskbar repaint when they hear this. Hung ones are skipped.
        SendMessageTimeoutW(HWND_BROADCAST, WM_SETTINGCHANGE, 0, "ImmersiveColorSet", SMTO_ABORTIFHUNG, 150, out _);
        return true;
    }

    /// <summary>The address to open for the music of a scene: a Spotify link or a web address as it is, other words as a Spotify search.</summary>
    internal static string? MusicAddress(string music, bool spotify)
    {
        var m = music.Trim();
        if (m.StartsWith("spotify:", StringComparison.OrdinalIgnoreCase)) return spotify ? m : "https://open.spotify.com/" + m[8..].Replace(':', '/');
        if (m.Contains("://")) return Addresses.Web(m);
        return spotify ? "spotify:search:" + Uri.EscapeDataString(m) : "https://open.spotify.com/search/" + Uri.EscapeDataString(m);
    }

    private static async Task MusicAsync(string music, Action<nint> behind)
    {
        var installed = Installed();
        if (MusicAddress(music, installed) is not { } address) return;
        var before = Desk.Windows(untitled: true).Select(w => w.Handle).ToHashSet();
        AllowSetForegroundWindow(ASFW_ANY);
        try { using var p = Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }); }
        catch (Win32Exception e) { Log.Error("scenes music", e); return; }
        // Its window comes up in front of the scene; put it behind when it is there.
        var exe = address.StartsWith("spotify:", StringComparison.OrdinalIgnoreCase) ? "spotify.exe" : null;
        for (int n = 0; n < 40; n++)
        {
            await Task.Delay(200);
            var front = GetForegroundWindow();
            var w = Desk.Windows(untitled: true).FirstOrDefault(w => exe is null ? !before.Contains(w.Handle) && Titles.IsBrowser(w.Exe) : w.Exe == exe && (w.Handle == front || !before.Contains(w.Handle)));
            if (w is null) continue;
            await Task.Delay(400);
            behind(w.Handle);
            break;
        }
        if (exe is null || address.StartsWith("spotify:search:", StringComparison.OrdinalIgnoreCase)) return;
        // Spotify shows a playlist but does not always start it.
        await Task.Delay(2500);
        var sessions = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        var mine = sessions.GetSessions().FirstOrDefault(s => s.SourceAppUserModelId.Contains("spotify", StringComparison.OrdinalIgnoreCase));
        if (mine is not null && mine.GetPlaybackInfo().PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) await mine.TryPlayAsync();
    }

    private static bool Installed()
    {
        using var key = Registry.ClassesRoot.OpenSubKey("spotify");
        return key is not null;
    }
}
