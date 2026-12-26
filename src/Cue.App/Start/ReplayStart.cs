using System.Runtime.InteropServices;
using Cue.App.Voice;
using Cue.Core;
using Cue.Core.Voice;

namespace Cue.App.Start;

/// <summary>
/// "Cue.exe --replay FOLDER-OR-WAV": plays kept takes through the installed speech model again, beside a Cue that may be running.
/// Cue has no console of its own, and PowerShell does not wait for such a program: so the table also goes into a file, beside the takes
/// when --out names no other.
/// </summary>
internal static class ReplayStart
{
    [DllImport("kernel32.dll")] private static extern bool AttachConsole(int process);

    public static int Run(string[] args)
    {
        // The console it was started from, if any.
        if (!Console.IsOutputRedirected) AttachConsole(-1);
        void Print(string s) { try { Console.Write(s); } catch (IOException) { } }
        if (ReplayOptions.Parse(args) is not { } o) { Print(ReplayOptions.Usage + "\n"); return 2; }
        Win32.FullSpeed();          // as Ears does, or the times would be those of the slow cores
        // Only the path: SpeechModels itself tidies up, and may get in the way of a download that the running Cue is at.
        var model = Path.Combine(DataFolders.Default.Models, ModelFiles.For(ModelKind.Hearing).Id);
        var beside = Directory.Exists(o.Path) ? o.Path : Path.GetDirectoryName(Path.GetFullPath(o.Path));
        return ReplayTool.RunAsync(o, model, Directory.Exists(beside) ? Path.Combine(beside, TakeStore.ReplayFile) : null, Print).GetAwaiter().GetResult();
    }
}
