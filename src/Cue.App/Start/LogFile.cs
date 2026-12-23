using System.Collections.Concurrent;
using Cue.Core;

namespace Cue.App.Start;

/// <summary>Writes the log on its own thread: one file a day, a week of files, and never more than a few megabytes a day.</summary>
internal sealed class LogFile : IDisposable
{
    private const int DaysKept = 7;
    private const long MostBytes = 4_000_000;

    private readonly string folder;
    private readonly BlockingCollection<string> lines = new(5000);
    private readonly Thread thread;

    public LogFile(string folder)
    {
        this.folder = folder;
        thread = new Thread(Write) { IsBackground = true, Name = "Cue log", Priority = ThreadPriority.BelowNormal };
        thread.Start();
        Log.Sink = Add;
    }

    public string Folder => folder;

    private void Add(string line)
    {
        // Full: the disk hangs. A lost line is better than a Cue that waits.
        try { lines.TryAdd(line); } catch (InvalidOperationException) { }
    }

    private void Write()
    {
        StreamWriter? file = null;
        var day = DateTime.MinValue;
        try
        {
            foreach (var line in lines.GetConsumingEnumerable())
            {
                try
                {
                    if (file is null || day != DateTime.Today)
                    {
                        file?.Dispose();
                        day = DateTime.Today;
                        Directory.CreateDirectory(folder);
                        foreach (var old in new DirectoryInfo(folder).GetFiles("cue-*.log").Where(f => f.LastWriteTime < day.AddDays(-DaysKept))) old.Delete();
                        file = new StreamWriter(new FileStream(Path.Combine(folder, $"cue-{day:yyyy-MM-dd}.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete));
                    }
                    if (file.BaseStream.Length > MostBytes) continue;
                    file.WriteLine(line);
                    if (lines.Count == 0) file.Flush();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { file = null; }
            }
        }
        finally { try { file?.Dispose(); } catch (IOException) { } }
    }

    public void Dispose()
    {
        Log.Sink = null;
        lines.CompleteAdding();
        thread.Join(1000);
    }
}
