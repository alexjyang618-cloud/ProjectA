using Cue.Core;

namespace Cue.App.Start;

/// <summary>The settings in force. A change counts at once everywhere; the file follows on a worker thread. How, and what happens to a file that is broken or held, is in <see cref="SettingsKeeper"/>.</summary>
internal sealed class SettingsHome(string folder)
{
    private readonly SettingsKeeper keeper = new(folder);

    public Settings Now => keeper.Now;
    /// <summary>What was wrong with the settings file at this start, for the owner, or null.</summary>
    public string? Trouble => keeper.Trouble;

    /// <summary>The settings before and after. On the thread that made the change.</summary>
    public event Action<Settings, Settings>? Changed { add => keeper.Changed += value; remove => keeper.Changed -= value; }

    public void Change(Func<Settings, Settings> change) => keeper.Change(change);

    /// <summary>Writes the newest settings. Called once more at the end, for a change made just before.</summary>
    public void Save() => keeper.Save();
}
