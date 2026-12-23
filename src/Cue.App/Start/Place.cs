using System.Runtime.InteropServices;
using Cue.Core;

namespace Cue.App.Start;

/// <summary>
/// Where Cue lives. It comes as a zip, and most people start a program right where the browser put it. Left there, "start
/// with Windows" breaks the day they clean up Downloads. So a Cue that runs from such a folder puts a copy into the
/// owner's own programs folder, as other apps for one user do, and the Start menu points there.
/// </summary>
internal static class Place
{
    private const string Exe = "Cue.exe";

    private static string Here => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
    private static string Programs => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Cue");
    private static string Shortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Cue.lnk");

    /// <summary>This copy runs from Downloads, from a temporary folder or straight from a zip.</summary>
    public static bool Temporary { get; } = Passing(Here);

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
        try
        {
            if (Temporary) Copy(Here, Programs);
            Link(Shortcut, Home);
            Log.Info("place", Temporary ? "settled in the programs folder" : "in the Start menu");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or InvalidOperationException) { Log.Error("place", e); return false; }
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
            File.Copy(file, target);
        }
        if (Directory.Exists(old)) Directory.Delete(old, true);
        if (Directory.Exists(to)) Directory.Move(to, old);
        Directory.Move(fresh, to);
        try { if (Directory.Exists(old)) Directory.Delete(old, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("place", e); }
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
