using System.Runtime.CompilerServices;
using System.Text;

namespace Cue.Core.Claude;

/// <summary>One request's conversation, on a process borrowed from the brain. One turn at a time.</summary>
internal sealed class ClaudeTalk(ClaudeBrain brain, Lane lane, Task<ClaudeProcess> process, TimeSpan startLimit) : IBrainTalk, IBrainActivity, IEarlyTalk
{
    private readonly List<(string Text, string Answer)> past = [];
    private Task<ClaudeProcess> process = process;
    /// <summary>The process that knows 'past'.</summary>
    private ClaudeProcess? knows;
    private LiveTurn? last;
    private bool counted;
    private int disposed;
    private readonly Lock billing = new();
    private bool ahead;
    /// <summary>The bills that came while nobody knew whether this is a request.</summary>
    private List<TurnUsage> unsure = [];

    public Tier Tier => lane.Tier;
    public TurnUsage? LastUsage { get; private set; }
    public event Action<BrainActivity>? Activity;

    public async IAsyncEnumerable<string> SendAsync(BrainTurn turn, [EnumeratorCancellation] CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        ct.ThrowIfCancellationRequested();
        LastUsage = null;
        for (var second = false; ; second = true)
        {
            Failure? why = null;
            LiveTurn? live = null;
            ClaudeProcess? with = null;
            try
            {
                with = await ReadyAsync(ct).ConfigureAwait(false);
                var text = past.Count > 0 && knows != with ? Recap() + turn.Text : turn.Text;
                live = last = with.Send(turn with { Text = text }, brain.Times.Limits(Tier, turn.Picture is not null), Busy, Bill);
                knows = with;
            }
            catch (TurnFailed e) { why = e.Why; }
            catch (Exception e) when (e is not OperationCanceledException) { Log.Error("claude talk", e); why = Failure.Stopped with { Again = false }; }

            if (live is not null)
            {
                try
                {
                    while (true)
                    {
                        string? line = null;
                        try { line = await live.NextAsync(ct).ConfigureAwait(false); }
                        catch (TurnFailed e) { why = e.Why; }
                        if (line is null) break;
                        yield return line;
                    }
                }
                finally
                {
                    // Also when the caller was cancelled or read enough: Claude stops, and nobody waits for that.
                    _ = with!.SettleAsync(live, ct.IsCancellationRequested || why is not null ? 0 : 120);
                    if (why is null || live.AnyLine) past.Add((turn.Text, live.Said));
                }
            }
            if (why is null)
            {
                brain.Worked();
                yield break;
            }
            if (why.Again && !second && live is not { AnyLine: true })
            {
                Log.Info("claude", $"{lane}: {why.State}, trying a fresh process");
                process = brain.Instead(lane, process.IsCompletedSuccessfully ? process.Result : null);
                // That turn was on the process that is gone. The new one has nothing to settle, and is not to be judged by it.
                last = null;
                continue;
            }
            brain.Failed(Tier, why);
            throw why.ToException();
        }
    }

    /// <summary>The process, loaded and free for a turn. Every wait here ends at once when cancelled.</summary>
    private async Task<ClaudeProcess> ReadyAsync(CancellationToken ct)
    {
        var with = await process.WaitAsync(ct).ConfigureAwait(false);
        if (last is not null && knows == with) await with.SettleAsync(last).WaitAsync(ct).ConfigureAwait(false);
        Failure? why;
        try { why = await with.Ready.WaitAsync(startLimit, ct).ConfigureAwait(false); }
        catch (TimeoutException) { with.Kill(why = Failure.NoStart); }
        if (why is null && !with.Alive) why = Failure.Stopped;
        return why is null ? with : throw new TurnFailed(why);
    }

    /// <summary>A replacement process has not seen the earlier turns of this request.</summary>
    private string Recap()
    {
        var sb = new StringBuilder("Earlier in this request (repeated because the connection was lost):\n");
        foreach (var (text, answer) in past) sb.Append(text).Append("\nYour answer was:\n").Append(answer).Append('\n');
        return sb.Append("\nNow:\n").ToString();
    }

    private void Busy(BrainActivity what)
    {
        try { Activity?.Invoke(what); } catch (Exception e) { Log.Error("claude activity", e); }
        brain.Busy(what);
    }

    public bool Ahead
    {
        get { lock (billing) return ahead; }
        set { lock (billing) ahead = value; if (!value) Settle(); }
    }

    private void Bill(TurnUsage usage)
    {
        LastUsage = usage;
        bool asked;
        lock (billing)
        {
            if (ahead && Volatile.Read(ref disposed) == 0) { unsure.Add(usage); return; }
            // A search is a part of the request that asked for it. A head start that was given back was none, but it was paid for.
            asked = !counted && !lane.Web && !ahead;
            counted = true;
        }
        brain.Bill(Tier, usage, asked);
    }

    /// <summary>It is known now what those turns were for.</summary>
    private void Settle()
    {
        List<TurnUsage> had;
        lock (billing) (had, unsure) = (unsure, []);
        foreach (var usage in had) Bill(usage);
    }

    /// <summary>Gives the process back. Never waits.</summary>
    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0) { Settle(); brain.Return(lane, process, last); }
        return ValueTask.CompletedTask;
    }
}
