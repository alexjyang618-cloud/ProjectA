namespace Cue.Core;

/// <summary>
/// The one log. Never the owner's words, screen text, file names or typed text: only what happened, where and how long.
/// The app sets Sink; tests read it.
/// </summary>
public static class Log
{
    public static Action<string>? Sink { get; set; }
    public static void Info(string where, string what) => Sink?.Invoke($"{DateTime.Now:HH:mm:ss.fff} {where}: {what}");
    public static void Error(string where, Exception e) => Sink?.Invoke($"{DateTime.Now:HH:mm:ss.fff} {where}: {e.GetType().Name} 0x{e.HResult:X8} at {e.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}");
}
