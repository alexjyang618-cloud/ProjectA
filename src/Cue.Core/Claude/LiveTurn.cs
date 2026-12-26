using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Threading.Channels;

namespace Cue.Core.Claude;

/// <summary>How long a turn may be quiet before we stop waiting. Start: a program that is still loading. First: until the first sign of an answer.</summary>
internal sealed record TurnLimits(TimeSpan Start, TimeSpan First, TimeSpan Silence, TimeSpan Tool, TimeSpan Whole)
{
    /// <summary>Normally the first sign comes after 0.2 to 0.7 s. A picture has to be sent first, perhaps over slow Wi-Fi.</summary>
    public static TurnLimits For(Tier tier, bool picture)
    {
        static TimeSpan S(double s) => TimeSpan.FromSeconds(s);
        var first = (tier switch { Tier.Quick => 8, Tier.Smart => 12, _ => 20 }) + (picture ? 12 : 0);
        return tier switch
        {
            Tier.Quick => new(S(45), S(first), S(15), S(45), S(120)),
            Tier.Smart => new(S(45), S(first), S(30), S(60), S(300)),
            _ => new(S(45), S(first), S(75), S(90), S(600)),
        };
    }
}

/// <summary>Carries a Failure out of an await.</summary>
internal sealed class TurnFailed(Failure why) : Exception(why.Message) { public Failure Why { get; } = why; }

/// <summary>One turn on one process, from the moment it is sent until Claude Code reports the result.</summary>
internal sealed class LiveTurn
{
    /// <summary>After Claude's last word, how long to wait for the bill before the caller goes on without it.</summary>
    private const int BillMs = 250;

    private readonly Channel<string> lines = Channel.CreateUnbounded<string>(new() { SingleReader = true, SingleWriter = true });
    private readonly TaskCompletionSource<Failure?> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource over = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly long began = Stopwatch.GetTimestamp();
    private readonly TurnLimits limits;
    private readonly Action<TurnUsage>? used;
    private readonly TurnReader reader;
    private Task<bool>? waiting;
    private long lastSign = Environment.TickCount64, answeredAt;
    private double firstText;
    private bool lookedAtNetwork;

    /// <param name="search">What a search finds is the answer; what Claude would write about it is not waited for.</param>
    public LiveTurn(TurnLimits limits, Action<BrainActivity>? activity, Action<TurnUsage>? used, bool search = false)
    {
        (this.limits, this.used) = (limits, used);
        BrainActivity? last = null;
        reader = new(l => lines.Writer.TryWrite(l), a => { if (last != a) { last = a; activity?.Invoke(a); } }, search ? found => { lines.Writer.TryWrite(found); End(null); } : null);
    }

    /// <summary>Completes when nothing more will come for this turn and the process may take the next one.</summary>
    public Task Over => over.Task;
    public bool Answered => reader.Answered;
    public bool AnyLine => reader.AnyLine;
    public bool AnyTool => reader.AnyTool;
    public bool Streamed => reader.Streamed;
    public string Said => reader.Said;
    public int Context => reader.Context;
    public Failure? Failure => reader.Failure;
    /// <summary>Set by the process, so that a turn is interrupted once.</summary>
    public Task<bool>? Settling { get; set; }

    /// <summary>On the process's reading thread.</summary>
    public void Read(JsonElement e, Func<double> total)
    {
        Volatile.Write(ref lastSign, Environment.TickCount64);
        var had = reader.AnyText;
        reader.Read(e);
        if (!had && reader.AnyText) firstText = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        if (reader.Answered && answeredAt == 0) Volatile.Write(ref answeredAt, Environment.TickCount64);
        if (reader.Unreachable && !lookedAtNetwork)
        {
            lookedAtNetwork = true;
            if (!Network.Up) End(Failure.Offline);
        }
        if (reader.Failure is { } why && !reader.Over) End(why);
        if (!reader.Over) return;
        if (reader.Spent is { } s)
            used?.Invoke(new(s.Model, s.Input, s.CacheRead, s.CacheWrite, s.Output, s.Dollars >= 0 ? s.Dollars : total(), firstText, Stopwatch.GetElapsedTime(began).TotalMilliseconds));
        End(reader.Failure);
        over.TrySetResult();
    }

    /// <summary>The process ended, or the turn never reached it.</summary>
    public void Break(Failure why)
    {
        End(why);
        over.TrySetResult();
    }

    private void End(Failure? why)
    {
        done.TrySetResult(why);
        lines.Writer.TryComplete();
    }

    /// <summary>The next line, or null after the last. Throws TurnFailed when there will be none, and at once when cancelled.</summary>
    public async ValueTask<string?> NextAsync(CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var ended = done.Task.IsCompleted;
            if (lines.Reader.TryRead(out var line)) return line;
            if (ended) return done.Task.Result is { } why ? throw new TurnFailed(why) : null;

            var (left, late) = Left();
            if (left <= 0) return late is null ? null : throw new TurnFailed(late);
            waiting ??= lines.Reader.WaitToReadAsync(CancellationToken.None).AsTask();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            await Task.WhenAny(waiting, Task.Delay((int)Math.Min(left, int.MaxValue), stop.Token)).ConfigureAwait(false);
            await stop.CancelAsync().ConfigureAwait(false);
            if (waiting.IsCompleted) waiting = null;
        }
    }

    /// <summary>Milliseconds until we give up, and with what: null means the answer is complete.</summary>
    private (long Left, Failure? Late) Left()
    {
        var now = Environment.TickCount64;
        if (Volatile.Read(ref answeredAt) is > 0 and var at) return (at + BillMs - now, null);
        var whole = (long)(limits.Whole - Stopwatch.GetElapsedTime(began)).TotalMilliseconds;
        var most = reader.UsingTool ? limits.Tool : reader.Started ? limits.Silence : limits.First;
        var quiet = Volatile.Read(ref lastSign) + (long)most.TotalMilliseconds - now;
        return whole < quiet ? (whole, Failure.TooSlow) : (quiet, Failure.Silent);
    }
}

internal static class Network
{
    /// <summary>False only when this PC has no connection at all. Tests replace it.</summary>
    public static Func<bool>? Pretend { get; set; }

    public static bool Up
    {
        get
        {
            if (Pretend is { } p) return p();
            try { return NetworkInterface.GetIsNetworkAvailable(); }
            catch (NetworkInformationException) { return true; }
        }
    }
}
