using System.Diagnostics;
using System.Runtime.InteropServices;
using Cue.Core;
using Cue.Core.Pc;

namespace Cue.App.Start;

/// <summary>
/// Where Cue lives: the owner's own programs folder, as other apps for one user do. CueSetup.exe (setup/Cue.iss) puts it there. A
/// Cue that was built or unzipped by hand and runs from Downloads or a temporary folder puts a copy there by itself, or "start
/// with Windows" would break the day that folder is cleaned up. The Start menu points there either way.
/// </summary>
internal static class Place
{
    private const string Exe = "Cue.exe";

    private static string Here => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
    private static string Programs => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Cue");
    private static string Shortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Cue.lnk");

    /// <summary>This copy runs from Downloads, from a temporary folder or straight from a zip.</summary>
    public static bool Temporary { get; } = Passing(Here);

    /// <summary>This Cue beside the settled one, as it was at the start. Only asked of a copy in a passing place; what runs from anywhere else changes nothing there.</summary>
    public static Standing Standing { get; } = Temporary ? Builds.Compare(CueApp.Version, VersionOf(Path.Combine(Programs, Exe))) : Standing.Same;

    /// <summary>The number of the settled Cue, such as 0.2.65, or null.</summary>
    public static string? Settled => VersionOf(Path.Combine(Programs, Exe)) is { } v ? string.Join('.', v.Split('.').Take(3)) : null;

    internal static string? VersionOf(string exe)
    {
        try { return File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).FileVersion : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("place", e); return null; }
    }

    /// <summary>The Cue that Windows should start: the settled copy when there is one, else this one.</summary>
    public static string Home => Temporary && File.Exists(Path.Combine(Programs, Exe)) ? Path.Combine(Programs, Exe) : Environment.ProcessPath ?? Path.Combine(Here, Exe);

    internal static bool Passing(string folder)
    {
        string[] passing = [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"), Path.GetTempPath()];
        return passing.Any(p => (folder + "\\").StartsWith(Path.TrimEndingDirectorySeparator(p) + "\\", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Copies Cue to its home when it runs from a passing place, and puts it into the Start menu. Takes a few seconds. True when both are in order.</summary>
    public static bool Settle()
    {
        static bool Try(Action work)
        {
            try { work(); return true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or InvalidOperationException) { Log.Error("place", e); return false; }
        }
        // Without room for a copy the Start menu still gets the Cue that is there.
        // An older copy than the settled one stays a guest.
        var copied = !Temporary || Standing != Standing.Newer || Try(() => Copy(Here, Programs));
        var linked = Try(() => Link(Shortcut, Home));
        // "Start with Windows" may have been switched on before there was a copy.
        Autostart.Refresh();
        if (copied && linked) Log.Info("place", Temporary && Standing == Standing.Newer ? "settled in the programs folder" : "in the Start menu");
        return copied && linked;
    }

    /// <summary>First beside the old copy, then in its place, so a full disk or a pulled plug never leaves half a Cue.</summary>
    internal static void Copy(string from, string to)
    {
        string fresh = to + ".new", old = to + ".old";
        if (Directory.Exists(fresh)) Directory.Delete(fresh, true);
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(fresh, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            // This takes along the "came from the internet" note that Windows keeps beside a download. Whether Windows should stop
            // warning about Cue is for the owner to decide; the README says how.
            File.Copy(file, target);
        }
        // What the installer needs to take Cue away again. Without it, Windows would list a program that cannot be removed.
        if (Directory.Exists(to)) foreach (var file in Directory.EnumerateFiles(to, "unins*")) File.Copy(file, Path.Combine(fresh, Path.GetFileName(file)), true);
        if (Directory.Exists(old)) Directory.Delete(old, true);
        if (Directory.Exists(to)) Move(to, old);
        try { Move(fresh, to); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The Start menu points there: the older Cue is better than none.
            if (!Directory.Exists(to) && Directory.Exists(old)) Directory.Move(old, to);
            throw;
        }
        try { if (Directory.Exists(old)) Directory.Delete(old, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("place", e); }
    }

    /// <summary>A virus scanner looks into new files right away, and the Cue that was asked to leave takes a moment: Windows refuses for as long. So it tries for ten seconds.</summary>
    private static void Move(string from, string to)
    {
        for (var left = 20; ; left--)
            try { Directory.Move(from, to); return; }
            catch (Exception e) when (left > 0 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(500); }
    }

    internal static void Link(string shortcut, string exe)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("no shell object");
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic link = shell.CreateShortcut(shortcut);
            link.TargetPath = exe;
            link.WorkingDirectory = Path.GetDirectoryName(exe);
            link.Description = "Hold a key, say what you want";
            link.Save();
            Marshal.FinalReleaseComObject(link);
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }
}
