using System.Runtime.InteropServices;
using System.Text;
using Cue.Core;
using Cue.Core.Pc;

namespace Cue.App.Pc;

/// <summary>The short names under which Windows starts packaged apps, and the packaged app behind an address.</summary>
internal static class PackagedAlias
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] private static extern int AssocQueryStringW(uint flags, uint what, string assoc, string? extra, StringBuilder? output, ref uint size);
    private const uint IsProtocol = 0x1000, AppId = 21;

    /// <summary>The whole path of "dia.exe" in the owner's WindowsApps folder, or null. Listed and not opened: these files are links that cannot be read.</summary>
    public static string? Of(string exe)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps");
        try { return exe.Length == 0 || exe.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? null : Directory.EnumerateFiles(folder, exe).FirstOrDefault(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The packaged browser that opens addresses of this scheme, as a path that starts it, or null when a normal program does.</summary>
    public static string? HandlerOf(string scheme, string? program)
    {
        if (!PackagedBrowsers.Helper(Path.GetFileName(program ?? "")) && program?.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) != true) return null;
        uint size = 512;
        var id = new StringBuilder((int)size);
        return AssocQueryStringW(IsProtocol, AppId, scheme, null, id, ref size) == 0 && PackagedBrowsers.ExeOf(id.ToString()) is { } exe ? Of(exe) : null;
    }
}
