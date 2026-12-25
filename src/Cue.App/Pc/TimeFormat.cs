using System.Runtime.InteropServices;
using Cue.Core.Session;

namespace Cue.App.Pc;

/// <summary>How Windows is set to write a time of day. .NET remembers what it read first; this asks each time, which takes microseconds.</summary>
internal static class TimeFormat
{
    private const uint ShortTime = 0x79;    // LOCALE_SSHORTTIME, with the owner's own changes in it

    public static bool Hours24()
    {
        var text = new char[80];
        var length = GetLocaleInfoEx(null, ShortTime, text, text.Length);
        return length > 1 && TimePattern.Hours24(new string(text, 0, length - 1));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetLocaleInfoEx(string? locale, uint what, [Out] char[] text, int size);
}
