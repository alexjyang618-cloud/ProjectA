using Anthropic;
using Cue.Core.Claude;

namespace Cue.Core.Api;

/// <summary>
/// Claude through the API, with the owner's own key. Nothing has to be loaded first, so there is little to keep ready: one open line.
/// Every request is billed to the key's account, so nothing here ever asks Claude something that the owner did not ask for.
///
/// Health is information, not a gate, as in ClaudeBrain: Begin always tries. The key is never logged and never part of a message.
/// </summary>
public sealed class ApiBrain : IBrain, IWebSearch, IBrainActivity, IDisposable
{
    private readonly Func<Settings> settings;
    private readonly Func<string?> key;
    private readonly Func<string> systemPrompt;
    private readonly UsageLedger ledger;
    private readonly ApiConnection connection;
    private readonly Timer timer;

    private readonly Lock gate = new();
    private readonly CancellationTokenSource closing = new();
    private BrainHealth health = new(BrainState.Starting);
    private string lastPrompt = "";
    private long lastUse = long.MinValue;
    private bool disposed;

    public ApiBrain(Func<Settings> settings, Func<string?> key, Func<string> systemPrompt, UsageLedger ledger)
        : this(settings, key, systemPrompt, ledger, ApiConnection.Address, new()) { }

    internal ApiBrain(Func<Settings> settings, Func<string?> key, Func<string> systemPrompt, UsageLedger ledger, string address, ApiTimes times)
    {
        (this.settings, this.key, this.systemPrompt, this.ledger, Times) = (settings, key, systemPrompt, ledger, times);
        connection = new(address);
        timer = new(_ => Safely(LookAgainAsync), null, Timeout.Infinite, Timeout.Infinite);
    }

    internal ApiTimes Times { get; }
    public event Action<BrainHealth>? HealthChanged;
    public event Action<TurnUsage>? Used;
    public event Action<BrainActivity>? Activity;

    public BrainHealth Health { get { lock (gate) return health; } }

    // ---- Asking ----

    // The prompt is made on a worker: it looks at the owner's files. One text for the whole request, or the cache would not know it.
    public IBrainTalk Begin(Tier tier) => new ApiTalk(this, tier, Task.Run(Prompt));

    private string Prompt()
    {
        try { return lastPrompt = systemPrompt(); }
        catch (Exception e) { Log.Error("api prompt", e); return lastPrompt; }
    }

    internal ApiModel Model(Tier tier) => ApiModel.For(tier, settings());

    /// <summary>Null as the reason when there is a key, and with it a client.</summary>
    internal Failure? Client(out AnthropicClient? client)
    {
        client = null;
        string? now;
        try { now = key(); } catch (Exception e) { Log.Error("api key", e); now = null; }
        if (string.IsNullOrWhiteSpace(now)) return ApiFailure.NoKey;
        // Such a key cannot stand in a request at all, and the error about it would quote it.
        if (!ApiKeyFile.Sound(now = now.Trim())) return ApiFailure.Refused;
        client = connection.With(now);
        return null;
    }

    public async Task<string> SearchAsync(string words, CancellationToken ct)
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        var patience = Times.Patience();
        while (true)
        {
            var note = new ApiConnection.Note();
            var why = Client(out var client);
            if (client is not null)
            {
                try
                {
                    // A search is a part of the request that asked for it, so it does not count as one.
                    var found = await ApiSearch.RunAsync(client, ApiModel.ForSearch(settings()), words, Times.Limits(Tier.Quick, false), note, Busy, u => Bill(Tier.Quick, u, false), ct).ConfigureAwait(false);
                    Worked();
                    return found;
                }
                catch (TurnFailed e) { why = e.Why; }
            }
            if (why is null || patience.Next(why, note.RetryAfter) is not { } wait)
            {
                why ??= ApiFailure.Odd;
                Failed(Tier.Quick, why);
                throw why.ToException();
            }
            Busy(BrainActivity.Retrying);
            await Task.Delay(wait, ct).ConfigureAwait(false);
        }
    }

    // ---- The line and the key ----

    /// <summary>Opens the line, if it may have closed, with a question that costs nothing. The first word then comes about 100 ms sooner.</summary>
    public void Warm(Tier tier) => Safely(async () =>
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        var used = Volatile.Read(ref lastUse);
        var now = Health;
        if (used != long.MinValue && Environment.TickCount64 - used < Times.WarmFor.TotalMilliseconds && now.State == BrainState.Ready) return;
        // Two touches of the key in a row are one.
        Touch();
        // A limit has its own end; the free call says nothing about it.
        if (now is { State: BrainState.LimitReached, LimitResets: { } at } && at > DateTimeOffset.Now) return;
        await CheckAsync(closing.Token).ConfigureAwait(false);
    });

    public void WarmSearch() => Warm(Tier.Quick);

    /// <summary>Asks the API about the quick model, which is free, and so finds out whether the key works. For "Check" and at the start.</summary>
    public async Task<BrainHealth> CheckAsync(CancellationToken ct = default)
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        var why = Client(out var client);
        if (client is not null) why = await TryAsync(client, ct).ConfigureAwait(false);
        return why is null ? SetHealth(new BrainHealth(BrainState.Ready)) : SetHealth(why);
    }

    /// <summary>The same for a key that is not kept yet. Health stays as it is: a slip must not cost the owner a key that works.</summary>
    public async Task<BrainHealth> TryKeyAsync(string candidate, CancellationToken ct = default)
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        candidate = candidate.Trim();
        var why = candidate.Length == 0 ? ApiFailure.NoKey : !ApiKeyFile.Sound(candidate) ? ApiFailure.Refused : await TryAsync(connection.With(candidate), ct).ConfigureAwait(false);
        return why is null ? new(BrainState.Ready) : Of(why);
    }

    private async Task<Failure?> TryAsync(AnthropicClient client, CancellationToken ct)
    {
        var model = ApiModel.For(Tier.Quick, settings()).Id;
        var note = new ApiConnection.Note();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Times.Check);
        ApiConnection.Listen(note);
        try
        {
            await client.Models.Retrieve(model, cancellationToken: limit.Token).ConfigureAwait(false);
            Touch();
            return null;
        }
        catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (Exception e)
        {
            Log.Error("api check", e);
            return ApiFailure.From(e, model, note.RetryAfter, DateTimeOffset.Now);
        }
    }

    private void Touch() => Volatile.Write(ref lastUse, Environment.TickCount64);

    // ---- Health ----

    internal void Worked() { Touch(); SetHealth(new BrainHealth(BrainState.Ready)); }

    internal void Failed(Tier tier, Failure why)
    {
        Log.Info("api", $"{tier} failed: {why.State}");
        if (!ApiFailure.OfOneRequest(why)) SetHealth(why);
    }

    private BrainHealth SetHealth(Failure why) => SetHealth(Of(why));
    private static BrainHealth Of(Failure why) => new(why.State, why.Message, why.Resets);

    private BrainHealth SetHealth(BrainHealth next)
    {
        lock (gate)
        {
            if (disposed) return health;
            // Trouble that passes by itself is looked at again without anybody asking: the icon by the clock shows it.
            var wait = next switch
            {
                { State: BrainState.LimitReached } => next.LimitResets - DateTimeOffset.Now ?? TimeSpan.FromMinutes(5),
                { State: BrainState.Offline } => Times.Look,
                _ => Timeout.InfiniteTimeSpan,
            };
            if (wait != Timeout.InfiniteTimeSpan) wait = TimeSpan.FromMilliseconds(Math.Clamp(wait.TotalMilliseconds, 50, TimeSpan.FromDays(1).TotalMilliseconds));
            timer.Change(wait, Timeout.InfiniteTimeSpan);
            if (health == next) return health;
            health = next;
        }
        Log.Info("api", $"health: {next.State}");
        try { HealthChanged?.Invoke(next); } catch (Exception e) { Log.Error("api health", e); }
        return next;
    }

    private async Task LookAgainAsync()
    {
        var now = Health;
        if (now.State == BrainState.LimitReached) { SetHealth(new BrainHealth(BrainState.Ready)); return; }
        if (now.State != BrainState.Offline) return;
        if (Network.Up) await CheckAsync(closing.Token).ConfigureAwait(false);
        else SetHealth(now);
    }

    internal void Busy(BrainActivity what)
    {
        try { Activity?.Invoke(what); } catch (Exception e) { Log.Error("api activity", e); }
    }

    internal void Bill(Tier tier, TurnUsage usage, bool newRequest)
    {
        ledger.Add(tier, usage, newRequest);
        Log.Info("api", $"{tier}: first word {usage.FirstTextMs:0} ms, whole {usage.TotalMs:0} ms, {usage.Input + usage.CacheRead + usage.CacheWrite} in ({usage.CacheRead} from the cache), {usage.Output} out");
        _ = Task.Run(() => { try { Used?.Invoke(usage); } catch (Exception e) { Log.Error("api used", e); } });
    }

    private static async void Safely(Func<Task> work)
    {
        try { await work().ConfigureAwait(false); }
        catch (Exception e) when (e is ObjectDisposedException or OperationCanceledException) { }
        catch (Exception e) { Log.Error("api", e); }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
        }
        closing.Cancel();
        timer.Dispose();
        connection.Dispose();
        ledger.Flush();
    }
}
