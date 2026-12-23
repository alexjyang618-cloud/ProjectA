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
    /// <param name="behind">Puts a window behind all others, so that the music's window does not cover the scene.</param>
    public static async Task SetAsync(SceneMood mood, Action<nint> behind, CancellationToken ct)
    {
        await Task.WhenAll(
            mood.Volume is { } level ? Limited.Run("volume", TimeSpan.FromSeconds(2), false, () => Volume(level), ct) : Task.CompletedTask,
            mood.Dark is { } dark ? Limited.Run("dark mode", TimeSpan.FromSeconds(3), false, () => Dark(dark), ct) : Task.CompletedTask);
        // Music may take long to start. It goes on after the scene is up, and the scene never waits for it.
        if (mood.Music.Length > 0) _ = Task.Run(async () =>
        {
            try { await MusicAsync(mood.Music, behind); }
            catch (Exception e) { Log.Error("scenes music", e); }
        }, CancellationToken.None);
    }

    private static bool Volume(int level)
    {
        using var devices = new MMDeviceEnumerator();
        // A PC without speakers has none.
        if (!devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return false;
        using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        var volume = device.AudioEndpointVolume;
        volume.MasterVolumeLevelScalar = Math.Clamp(level, 0, 100) / 100f;
        // A PC that the owner muted stays silent, in a lecture above all. Only the silence of another scene ends here.
        if (level <= 0) volume.Mute = silenced = true;
        else if (silenced) volume.Mute = silenced = false;
        return true;
    }

    private static volatile bool silenced;

    private static bool Dark(bool dark)
    {
        const string path = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        var light = dark ? 0 : 1;
        using (var key = Registry.CurrentUser.CreateSubKey(path))
        {
            if (key.GetValue("AppsUseLightTheme") is int a && a == light && key.GetValue("SystemUsesLightTheme") is int s && s == light) return true;
            key.SetValue("AppsUseLightTheme", light, RegistryValueKind.DWord);
            key.SetValue("SystemUsesLightTheme", light, RegistryValueKind.DWord);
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
