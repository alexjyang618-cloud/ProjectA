using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Cue.Core.Language;

namespace Cue.Core.Session;

/// <summary>
/// One turn of Claude, as steps. It keeps reading on its own while earlier steps are carried out, and also after a turn is cut
/// short: a conversation can only go on when its last answer was read to the end.
/// </summary>
internal sealed class Feed
{
    private readonly Channel<Step> steps = Channel.CreateUnbounded<Step>(new() { SingleReader = true, SingleWriter = true });
    private readonly CancellationTokenSource stop;
    private readonly TimeProvider time;
    private readonly Task<bool> pump;
    private readonly List<string> dropped = [];
    private long lastLine;

    public Feed(IStepReader reader, Func<CancellationToken, IAsyncEnumerable<string>> send, TimeProvider time, CancellationToken ct)
    {
        this.time = time;
        lastLine = time.GetTimestamp();
        stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = stop.Token;
        pump = Task.Run(async () =>
        {
            try
            {
                await foreach (var step in reader.ReadAsync(Timed(send(token), token), Drop, token).WithCancellation(token).ConfigureAwait(false)) steps.Writer.TryWrite(step);
                steps.Writer.TryComplete();
                return true;
            }
            catch (Exception e) { steps.Writer.TryComplete(e); return false; }
        });
    }

    /// <summary>How many lines were no step. Their text is only looked at to tell an answer in prose from no answer.</summary>
    public int Dropped { get { lock (dropped) return dropped.Count; } }

    /// <summary>The first line that was meant to be a step and could not be read, once the turn is over.</summary>
    public string? Broken { get { lock (dropped) return dropped.FirstOrDefault(StepReader.Broken); } }

    /// <summary>The whole answer was prose, and this is what was made of it.</summary>
    public bool Prose(string said) { lock (dropped) return dropped.Count > 0 && dropped.Any(d => d.Contains(said[..Math.Min(24, said.Length)], StringComparison.Ordinal)); }

    private void Drop(string line) { lock (dropped) if (line.Trim().Length > 0) dropped.Add(line); }

    private async IAsyncEnumerable<string> Timed(IAsyncEnumerable<string> lines, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var line in lines.WithCancellation(ct).ConfigureAwait(false))
        {
            Volatile.Write(ref lastLine, time.GetTimestamp());
            yield return line;
        }
    }

    /// <summary>The next step, or null at the end of the turn. A long card counts as progress while its lines come in.</summary>
    /// <exception cref="TimeoutException">Claude sent nothing at all for 'idle'.</exception>
    public async Task<Step?> NextAsync(TimeSpan idle, CancellationToken ct)
    {
        // Carrying out the step before this one may have taken long. That is not Claude's silence.
        var asked = time.GetTimestamp();
        while (true)
        {
            if (steps.Reader.TryRead(out var step)) return step;
            var more = steps.Reader.WaitToReadAsync(ct).AsTask();
            if (!more.IsCompleted)
            {
                var wait = idle - time.GetElapsedTime(Math.Max(asked, Volatile.Read(ref lastLine)));
                if (wait <= TimeSpan.Zero) throw new TimeoutException();
                try { await more.WaitAsync(wait, time, ct).ConfigureAwait(false); }
                catch (TimeoutException) { continue; }
            }
            if (!await more.ConfigureAwait(false)) return null;
        }
    }

    /// <summary>Lets Claude finish the turn, or stops it when that takes too long. True: the conversation can go on.</summary>
    public async Task<bool> FinishAsync(TimeSpan limit)
    {
        try { return await pump.WaitAsync(limit, time).ConfigureAwait(false); }
        catch (TimeoutException) { stop.Cancel(); return false; }
    }

    public void Cancel() => stop.Cancel();
}
