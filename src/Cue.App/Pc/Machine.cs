using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using Cue.Core;
using Cue.Core.Pc;
using Microsoft.Win32;
using static Cue.App.Pc.PcNative;

namespace Cue.App.Pc;

/// <summary>Lock, sleep, screenshots, dark mode, the Recycle Bin and the brightness of the laptop's screen.</summary>
internal static class Machine
{
    public static async Task<StepResult> DoAsync(string what, CancellationToken ct) => string.Concat(Words.Split(what)) switch
    {
        "lock" => LockWorkStation() ? StepResult.Did("locked the PC") : StepResult.Miss("Windows did not lock the PC"),
        "sleep" or "suspend" => Sleep(),
        "screenshot" or "screenshots" => Screenshot(),
        "darkmode" or "dark" => await ThemeAsync(true, ct),
        "lightmode" or "light" => await ThemeAsync(false, ct),
        "emptybin" or "emptyrecyclebin" or "recyclebin" => await EmptyBinAsync(ct),
        "showdesktop" or "desktop" => await Desk.ClearAsync(true, ct),
        _ => StepResult.Miss($"Cue has no system command called {Words.Short(what, 30)}"),
    };

    [DllImport("user32.dll", SetLastError = true)] private static extern bool LockWorkStation();

    // ---- sleep ----

    [DllImport("powrprof.dll", SetLastError = true)] private static extern bool SetSuspendState(bool hibernate, bool force, bool disableWakeEvents);

    /// <summary>The answer comes first and the PC sleeps a second later, or nobody would hear it.</summary>
    private static StepResult Sleep()
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(1200);
            try
            {
                // Laptops with Modern Standby know no classic sleep and refuse. They sleep when the screen goes off.
                if (!SetSuspendState(false, false, false)) PostMessageW(HWND_BROADCAST, WM_SYSCOMMAND, SC_MONITORPOWER, 2);
            }
            catch (Exception e) { Log.Error("sleep", e); }
        });
        return StepResult.Did("sent the PC to sleep");
    }

    // ---- screenshot ----

    private static StepResult Screenshot()
    {
        int x = GetSystemMetrics(76), y = GetSystemMetrics(77), w = GetSystemMetrics(78), h = GetSystemMetrics(79);
        if (w <= 0 || h <= 0) return StepResult.Miss("there is no screen to take a picture of");
        try
        {
            using var picture = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(w, h));
            var folder = Folders.Screenshots;
            Directory.CreateDirectory(folder);
            var name = "Screenshot " + DateTime.Now.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture);
            var path = Path.Combine(folder, name + ".png");
            for (int n = 2; File.Exists(path); n++) path = Path.Combine(folder, $"{name} ({n}).png");
            picture.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            return StepResult.Did("saved a screenshot in Pictures, Screenshots", path);
        }
        catch (Win32Exception) { return StepResult.Miss("Windows does not allow a screenshot right now; the PC may be locked"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ExternalException) { Log.Error("screenshot", e); return StepResult.Miss("the screenshot could not be saved in Pictures, Screenshots"); }
    }

    // ---- dark mode ----

    private const string Themes = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>True when apps are dark now.</summary>
    public static bool IsDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Themes);
        return key?.GetValue("AppsUseLightTheme") is 0;
    }

    private static async Task<StepResult> ThemeAsync(bool dark, CancellationToken ct)
    {
        var word = dark ? "dark" : "light";
        using (var key = Registry.CurrentUser.CreateSubKey(Themes))
        {
            var light = dark ? 0 : 1;
            if (key.GetValue("AppsUseLightTheme") is int a && a == light && key.GetValue("SystemUsesLightTheme") is int s && s == light) return StepResult.Did($"{word} mode was already on");
            key.SetValue("AppsUseLightTheme", light, RegistryValueKind.DWord);
            key.SetValue("SystemUsesLightTheme", light, RegistryValueKind.DWord);
        }
        // Running apps change when they are told. A window that hangs is skipped, and the slow ones are not waited for.
        var told = Task.Run(() => { foreach (var what in new[] { "ImmersiveColorSet", "WindowsThemeElement" }) SendMessageTimeoutW(HWND_BROADCAST, WM_SETTINGCHANGE, 0, what, SMTO_ABORTIFHUNG, 150, out _); }, CancellationToken.None);
        await Task.WhenAny(told, Task.Delay(1200, ct));
        ct.ThrowIfCancellationRequested();
        return StepResult.Did($"switched to {word} mode");
    }

    // ---- Recycle Bin ----

    [StructLayout(LayoutKind.Sequential)] private struct SHQUERYRBINFO { public uint cbSize; public long i64Size, i64NumItems; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHQueryRecycleBinW(string? root, ref SHQUERYRBINFO info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHEmptyRecycleBinW(nint owner, string? root, uint flags);

    private static async Task<StepResult> EmptyBinAsync(CancellationToken ct)
    {
        var work = Sta.Run("bin", () =>
        {
            var info = new SHQUERYRBINFO { cbSize = (uint)Marshal.SizeOf<SHQUERYRBINFO>() };
            var known = SHQueryRecycleBinW(null, ref info) == 0;
            if (known && info.i64NumItems == 0) return StepResult.Did("the Recycle Bin was already empty");
            // No question, no progress window, no sound: Cue has asked already.
            if (SHEmptyRecycleBinW(0, null, 7) != 0) return StepResult.Miss("Windows could not empty the Recycle Bin");
            return StepResult.Did(known ? $"emptied the Recycle Bin ({info.i64NumItems} {(info.i64NumItems == 1 ? "item" : "items")}, {FindRank.Size(info.i64Size)})" : "emptied the Recycle Bin");
        });
        try { return await work.WaitAsync(TimeSpan.FromSeconds(15), ct); }
        catch (TimeoutException) { return StepResult.Did("started emptying the Recycle Bin; it is large, so it goes on for a while"); }
    }

    // ---- brightness ----

    public static StepResult Brightness(int level)
    {
        var to = Math.Clamp(level, 0, 100);
        try
        {
            using var search = new ManagementObjectSearcher(new ManagementScope(@"\\.\root\wmi"), new ObjectQuery("SELECT * FROM WmiMonitorBrightnessMethods"));
            search.Options.Timeout = TimeSpan.FromSeconds(3);
            search.Options.ReturnImmediately = false;
            var any = false;
            using var found = search.Get();
            foreach (var o in found)
                using (o)
                    if (o is ManagementObject m && m["Active"] is not false) { m.InvokeMethod("WmiSetBrightness", [1u, (byte)to]); any = true; }
            if (any) return StepResult.Did($"set the brightness to {to}%");
        }
        // "Not supported" is how Windows says that no connected screen can do this.
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException) { Log.Error("brightness", e); }
        return StepResult.Miss("Windows cannot change this screen's brightness; external monitors have buttons for it");
    }
}
