namespace Cue.Core;

public interface ISceneRunner
{
    IReadOnlyList<string> Names { get; }
    string? Current { get; }
    Task<StepResult> OpenAsync(string name, CancellationToken ct);
    Task<StepResult> SaveAsync(string name, CancellationToken ct);
    Task<StepResult> WrapAsync(string name, CancellationToken ct);
    Task<StepResult> DeleteAsync(string name, CancellationToken ct);
    void Stage(string name);
    void Put(Step.Put put);
    Task<StepResult> CurtainAsync(string text, CancellationToken ct);
    void Abandon();
}
