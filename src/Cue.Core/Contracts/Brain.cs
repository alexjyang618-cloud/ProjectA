namespace Cue.Core;

/// <summary>Quick: cheapest, answers most requests. Smart: when quick hands over or the request looks involved. Deep: long or subtle work.</summary>
public enum Tier { Quick, Smart, Deep }

public sealed record BrainTurn(string Text, Picture? Picture = null);

public sealed record TurnUsage(string Model, int Input, int CacheRead, int CacheWrite, int Output, double ApiDollars, double FirstTextMs, double TotalMs);

/// <summary>One conversation with Claude, for one request. Lines arrive as Claude writes them.</summary>
public interface IBrainTalk : IAsyncDisposable
{
    Tier Tier { get; }
    /// <summary>Whole lines, without the line break, as soon as each is complete. Cancelling stops Claude too.</summary>
    IAsyncEnumerable<string> SendAsync(BrainTurn turn, CancellationToken ct);
    TurnUsage? LastUsage { get; }
}

/// <summary>Hands out warm conversations. A talk is ready at once when one is warm.</summary>
public interface IBrain
{
    IBrainTalk Begin(Tier tier);
    /// <summary>Gets processes ready, for example when the owner touches the hotkey.</summary>
    void Warm(Tier tier);
    BrainHealth Health { get; }
    event Action<BrainHealth>? HealthChanged;
    event Action<TurnUsage>? Used;
}

public enum BrainState { Starting, Ready, NotInstalled, SignedOut, LimitReached, Offline, Broken }
/// <summary>Message is a full sentence for the owner that says what to do next.</summary>
public sealed record BrainHealth(BrainState State, string Message = "", DateTimeOffset? LimitResets = null);

/// <summary>Claude could not answer. The message is for the owner.</summary>
public sealed class BrainException(BrainState state, string message) : Exception(message) { public BrainState State { get; } = state; }
