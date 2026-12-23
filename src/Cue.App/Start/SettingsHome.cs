using Cue.Core;

namespace Cue.App.Start;

/// <summary>The settings in force. A change counts at once everywhere; the file follows on a worker thread.</summary>
internal sealed class SettingsHome(string folder)
{
    private readonly Lock gate = new(), writing = new();
    private Settings now = Settings.Load(folder);

    public Settings Now => Volatile.Read(ref now);

    /// <summary>The settings before and after. On the thread that made the change.</summary>
    public event Action<Settings, Settings>? Changed;

    public void Change(Func<Settings, Settings> change)
    {
        Settings before, after;
        lock (gate) { before = now; after = change(before); Volatile.Write(ref now, after); }
        if (before == after) return;
        _ = Task.Run(Save);
        Changed?.Invoke(before, after);
    }

    /// <summary>Writes the newest settings. Called once more at the end, for a change made just before.</summary>
    public void Save()
    {
        lock (writing)
            try { Now.Save(folder); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("settings", e); }
    }
}
