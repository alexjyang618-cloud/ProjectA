namespace Cue.Core.Scenes;

/// <summary>What Cue's own host can do on top of ISceneHost. The director works without it.</summary>
public interface ISceneHostExtras
{
    /// <summary>How many monitors are connected now, at least 1.</summary>
    int Monitors { get; }
    /// <summary>Everything is in place: puts the windows in order, first item on top and ready to type in.</summary>
    Task FinishAsync(IReadOnlyList<SceneItem> items, CancellationToken ct);
    /// <summary>The windows that the scene which was set up last has now, also those that came late or show another page since.</summary>
    IReadOnlyCollection<long> Placed => [];
}
