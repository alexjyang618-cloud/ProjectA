namespace Cue.Core;

/// <summary>Quick: cheapest, answers most requests. Smart: when quick hands over or the request looks involved. Deep: long or subtle work.</summary>
public enum Tier { Quick, Smart, Deep }

public sealed record BrainTurn(string Text, Picture? Picture = null);

public sealed record TurnUsage(string Model, int Input, int CacheRead, int CacheWrite, int Output, double ApiDollars, double FirstTextMs, double TotalMs)
{
    /// <summary>The owner pays these dollars: it went through the API with their key. Otherwise a plan covers it, and they only say how much it was.</summary>
    public bool Billed { get; init; }
}

/// <summary>One conversation with Claude, for one request. Lines arrive as Claude writes them.</summary>
public interface IBrainTalk : IAsyncDisposable
{
    Tier Tier { get; }
    /// <summary>Whole lines, without the line break, as soon as each is complete. Cancelling stops Claude too.</summary>
    IAsyncEnumerable<string> SendAsync(BrainTurn turn, CancellationToken ct);
    TurnUsage? LastUsage { get; }
}

/// <summary>An optional extra of IBrainTalk: a conversation that is begun while the owner may still go on talking.</summary>
public interface IEarlyTalk
{
    /// <summary>True: nobody knows yet whether this is a request at all. One that is given back like that is used up, but counts as no request.</summary>
    bool Ahead { get; set; }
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

/// <summary>Looks things up on the web, apart from the conversation that acts on the PC: what a page says can never steer that one.</summary>
public interface IWebSearch
{
    /// <summary>What was found, for Claude to read as untrusted text. Throws a BrainException when Claude could not be asked.</summary>
    Task<string> SearchAsync(string words, CancellationToken ct);
    /// <summary>Gets a process for searching ready, when the owner's words so far sound like something to look up.</summary>
    void WarmSearch();
}

public enum BrainState { Starting, Ready, NotInstalled, SignedOut, LimitReached, Offline, Broken }
/// <summary>Message is a full sentence for the owner that says what to do next. Ready with a message: it works, but there is something to know.</summary>
public sealed record BrainHealth(BrainState State, string Message = "", DateTimeOffset? LimitResets = null);

/// <summary>Claude could not answer. The message is for the owner.</summary>
public sealed class BrainException(BrainState state, string message) : Exception(message) { public BrainState State { get; } = state; }
