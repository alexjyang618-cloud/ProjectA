using System.Security;
using Cue.Core;
using Cue.Core.Pc;
using Microsoft.Win32;

namespace Cue.App.Start;

/// <summary>Starting with Windows, through the owner's own Run key. Windows shows it in Task Manager, where it can be switched off as well.</summary>
internal static class Autostart
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string Name = "Cue";
    public const string Switch = "--startup";

    private static string Line => $"\"{Place.Home}\" {Switch}";

    /// <summary>Null when it worked, else why not.</summary>
    public static string? Set(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Run);
            if (!on) { key.DeleteValue(Name, false); return null; }
            key.SetValue(Name, Line);
            // Switched off in Task Manager earlier: the owner just asked for the opposite.
            using var approved = Registry.CurrentUser.OpenSubKey(Approved, true);
            approved?.DeleteValue(Name, false);
            return null;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException)
        {
            Log.Error("autostart", e);
            return "Windows did not allow the change.";
        }
    }

    /// <summary>Whether Windows really starts Cue, as its own lists say it: the switch may be off in Task Manager, or gone with an uninstall. Null when Windows does not tell.</summary>
    public static bool? On()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Run);
            using var approved = Registry.CurrentUser.OpenSubKey(Approved);
            return StartupEntry.Works(key?.GetValue(Name) as string, approved?.GetValue(Name) as byte[], File.Exists);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException) { Log.Error("autostart", e); return null; }
    }

    /// <summary>Cue may have been moved to another folder since it was switched on.</summary>
    public static void Refresh()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Run, true);
            if (key?.GetValue(Name) is string line && line != Line) key.SetValue(Name, Line);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException) { Log.Error("autostart", e); }
    }
}
