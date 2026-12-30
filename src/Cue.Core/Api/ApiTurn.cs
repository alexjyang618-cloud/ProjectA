using System.Diagnostics;
using Anthropic;
using Anthropic.Helpers;
using Anthropic.Models.Messages;
using Cue.Core.Claude;

namespace Cue.Core.Api;

/// <summary>One request and its streamed answer. No wait in here is without a limit, and each ends at once when the caller stops.</summary>
internal sealed class ApiTurn : IAsyncDisposable
{
    private readonly CancellationTokenSource limit;
    private readonly CancellationToken ct;
    private readonly TurnLimits limits;
    private readonly MessageContentAggregator whole = new();
    private readonly ApiReader reader;
    private readonly ApiConnection.Note note = new();
    private readonly IAsyncEnumerator<RawMessageStreamEvent> events;
    private readonly string model;
    private readonly long began;
    private double firstText;

    /// <param name="began">When the owner's request was first sent: a second try does not make the wait shorter.</param>
    public ApiTurn(AnthropicClient client, MessageCreateParams ask, string model, TurnLimits limits, long began, Action<BrainActivity>? activity, CancellationToken ct)
    {
        (this.limits, this.ct, this.model, this.began) = (limits, ct, model, began);
        reader = new(activity);
        limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                events = client.Messages.CreateStreaming(ask, limit.Token).CollectAsync(whole).GetAsyncEnumerator(limit.Token);
    }

    public bool AnyLine => reader.AnyLine;
    public string Said => reader.Said;
    public StopReason? Why => reader.Why;
    public TimeSpan? RetryAfter => note.RetryAfter;
    /// <summary>The whole answer, once NextAsync gave null.</summary>
    public Message Answer => whole.Message();

    /// <summary>The next line, or null after the last. Throws TurnFailed when there will be none, and at once when cancelled.</summary>
    public async ValueTask<string?> NextAsync()
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (reader.Next(out var line)) return line;
            if (reader.Over) return Ended() is { } why ? throw new TurnFailed(why) : null;

            var (left, late) = Left();
            if (left <= TimeSpan.Zero) throw new TurnFailed(late);
            limit.CancelAfter(left);
            bool more;
            // What stands in an exception can quote the request, so only its kind goes further.
            ApiConnection.Listen(note);
            try { more = await events.MoveNextAsync().ConfigureAwait(false); }
            catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
            catch (Exception) when (limit.IsCancellationRequested) { throw new TurnFailed(Broke(late)); }
            catch (Exception e) { Log.Error("api", e); throw new TurnFailed(Broke(ApiFailure.From(e, model, note.RetryAfter, DateTimeOffset.Now))); }
            // The caller may take its time with a line. That is not Claude's silence.
            limit.CancelAfter(Timeout.InfiniteTimeSpan);
            if (!more) throw new TurnFailed(Broke(ApiFailure.Dropped));
            reader.Read(events.Current);
            if (firstText == 0 && reader.AnyText) firstText = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        }
    }

    /// <summary>Lines may already have run, so then the request must not start over.</summary>
    private Failure Broke(Failure why) => AnyLine && why != Failure.TooSlow && why.State is (BrainState.Broken or BrainState.Offline) ? Failure.BrokeOff : why;

    private Failure? Ended() => reader.Why switch
    {
        StopReason.Refusal => Failure.Declined,
        StopReason.MaxTokens or StopReason.ModelContextWindowExceeded => Failure.TooLong,
        _ => null,
    };

    /// <summary>How long the next sign may take, and what it means when none comes.</summary>
    private (TimeSpan Left, Failure Late) Left()
    {
        var quiet = reader.UsingTool ? limits.Tool : reader.Started ? limits.Silence : limits.First;
        var all = limits.Whole - Stopwatch.GetElapsedTime(began);
        return all < quiet ? (all, Failure.TooSlow) : (quiet, Failure.Silent);
    }

    public TurnUsage? Bill() => reader.Bill(model, firstText, Stopwatch.GetElapsedTime(began).TotalMilliseconds);

    /// <summary>Hangs up when the answer is not over: Claude stops writing, and what it would have written is not billed.</summary>
    public async ValueTask DisposeAsync()
    {
        if (!reader.Over) await limit.CancelAsync().ConfigureAwait(false);
        try { await events.DisposeAsync().ConfigureAwait(false); }
        catch (Exception e) { Log.Error("api end", e); }
        limit.Dispose();
    }
}
