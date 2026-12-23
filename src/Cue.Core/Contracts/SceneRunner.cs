namespace Cue.Core;

/// <summary>Opens, saves, wraps and builds scenes. The conductor calls it; Scenes/ implements it. Never throws for a scene that is not there: it returns a miss.</summary>
public interface ISceneRunner
{
    IReadOnlyList<string> Names { get; }
    string? Current { get; }
    Task<StepResult> OpenAsync(string name, CancellationToken ct);
    Task<StepResult> SaveAsync(string name, CancellationToken ct);
    Task<StepResult> WrapAsync(string name, CancellationToken ct);
    /// <param name="close">The owner said "close" and yes to it: the scene's own windows are asked to close, not only minimised.</param>
    Task<StepResult> WrapAsync(string name, bool close, CancellationToken ct) => WrapAsync(name, ct);
    Task<StepResult> DeleteAsync(string name, CancellationToken ct);
    void Stage(string name);
    void Put(Step.Put put);
    Task<StepResult> CurtainAsync(string text, CancellationToken ct);
    void Abandon();
    /// <summary>What the owner was doing in a scene and when, as a sentence for them, from the saved notes. An empty name means the scene used last. Empty when there is nothing to tell.</summary>
    string Recall(string name) => "";
    /// <summary>The same for all scenes, one line of Markdown each, last used first.</summary>
    string RecallAll() => "";
}
