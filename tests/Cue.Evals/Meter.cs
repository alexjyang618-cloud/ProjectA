using System.Runtime.CompilerServices;
using Cue.Core;

namespace Cue.Evals;

/// <summary>Counts what one scenario uses of a brain that all scenarios share. The web it searches is a pretend one: always the same, and free.</summary>
internal sealed class Meter(IBrain brain, World world) : IBrain, IWebSearch
{
    public Task<string> SearchAsync(string words, CancellationToken ct) { lock (world.Searches) world.Searches.Add(words); return Task.FromResult(world.Web(words)); }
    public void WarmSearch() { }

    private int open;
    public int Turns;
    public double Dollars;
    public int Input, CacheRead, CacheWrite, Output;
    public List<Tier> Tiers { get; } = [];
    /// <summary>Milliseconds from each turn's start to its first line.</summary>
    public List<double> FirstLines { get; } = [];
    /// <summary>What was sent and answered, for --verbose.</summary>
    public List<string> Talked { get; } = [];

    public BrainHealth Health => brain.Health;
    public event Action<BrainHealth>? HealthChanged { add => brain.HealthChanged += value; remove => brain.HealthChanged -= value; }
    public event Action<TurnUsage>? Used { add => brain.Used += value; remove => brain.Used -= value; }
    public void Warm(Tier tier) => brain.Warm(tier);
    public IBrainTalk Begin(Tier tier) { lock (Tiers) Tiers.Add(tier); return new Talk(this, brain.Begin(tier)); }

    /// <summary>Waits until every answer was read to its end, so that its cost is known.</summary>
    public async Task QuietAsync(TimeSpan atMost)
    {
        var limit = DateTime.UtcNow + atMost;
        while (Volatile.Read(ref open) > 0 && DateTime.UtcNow < limit) await Task.Delay(20);
    }

    private sealed class Talk(Meter meter, IBrainTalk talk) : IBrainTalk
    {
        public Tier Tier => talk.Tier;
        public TurnUsage? LastUsage => talk.LastUsage;
        public ValueTask DisposeAsync() => talk.DisposeAsync();

        public async IAsyncEnumerable<string> SendAsync(BrainTurn turn, [EnumeratorCancellation] CancellationToken ct)
        {
            Interlocked.Increment(ref meter.Turns); Interlocked.Increment(ref meter.open);
            var clock = System.Diagnostics.Stopwatch.StartNew(); var first = true; var before = talk.LastUsage;
            lock (meter.Talked) meter.Talked.Add($">>> {talk.Tier}\n{turn.Text}\n<<<");
            try
            {
                await foreach (var line in talk.SendAsync(turn, ct).WithCancellation(ct))
                {
                    if (first) { first = false; lock (meter.FirstLines) meter.FirstLines.Add(clock.Elapsed.TotalMilliseconds); }
                    lock (meter.Talked) meter.Talked.Add(line);
                    yield return line;
                }
            }
            finally
            {
                if (talk.LastUsage is { } u && !ReferenceEquals(u, before))
                    lock (meter.Tiers) { meter.Dollars += u.ApiDollars; meter.Input += u.Input; meter.CacheRead += u.CacheRead; meter.CacheWrite += u.CacheWrite; meter.Output += u.Output; }
                Interlocked.Decrement(ref meter.open);
            }
        }
    }
}

/// <summary>--tier: every request starts on one model. Escalation stays as it is.</summary>
internal sealed class StartsOn(ITierPolicy policy, Tier tier) : ITierPolicy
{
    public Tier Start(string request, ScreenState screen, bool way = false) => tier;
    public Tier? Escalate(Tier from) => policy.Escalate(from);
}
