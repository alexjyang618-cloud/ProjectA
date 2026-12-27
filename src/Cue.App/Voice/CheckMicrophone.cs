using Cue.Core;
using Cue.Core.Voice;

namespace Cue.App.Voice;

/// <summary>The microphone for the check of its three sounds: a <see cref="Mic"/> for each, all on the same device.</summary>
internal sealed class CheckMicrophone(Func<string?> chosen) : ICheckMicrophone
{
    /// <summary>A stream that gives no sound for this long is not there. A microphone that fails says so itself, mostly sooner.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(6);

    private sealed record Stream(string Mode, Mic Mic, TaskCompletionSource<string?> First);

    private readonly Lock gate = new();
    private IReadOnlyList<Stream> streams = [];         // under the gate
    private bool disposed;

    public event Action<string, ReadOnlySpan<float>>? Heard;
    public event Action<string>? Broke;

    public async Task<CheckOpened> OpenAsync(IReadOnlyList<string> modes, CancellationToken stop)
    {
        // Some drivers give one stream at a time, so the old ones have to be gone first.
        await LetGo().WaitAsync(stop).ConfigureAwait(false);
        IReadOnlyList<Stream> made;
        lock (gate)
        {
            if (disposed || stop.IsCancellationRequested) throw new OperationCanceledException();
            made = streams = [.. modes.Select(m => new Stream(m, new Mic(chosen, () => m), new(TaskCreationOptions.RunContinuationsAsynchronously)))];
            foreach (var s in made)
                s.Mic.Start(sound => { s.First.TrySetResult(null); Heard?.Invoke(s.Mode, sound); }, why =>
                {
                    // Before the first sound it is an answer to the question whether it opens; after it, trouble.
                    if (s.First.TrySetResult(why)) return;
                    bool mine;
                    lock (gate) mine = streams.Contains(s);
                    if (mine) Broke?.Invoke(why);
                });
        }
        try { await Task.WhenAll(made.Select(s => s.First.Task)).WaitAsync(Longest, stop).ConfigureAwait(false); }
        catch (TimeoutException) { }

        var works = made.Where(s => s.First.Task is { IsCompletedSuccessfully: true, Result: null } && !s.Mic.Refuses(s.Mode)).ToList();
        var problem = made.Except(works).Select(s => s.First.Task.IsCompletedSuccessfully ? s.First.Task.Result : null).FirstOrDefault(p => p is not null)
            ?? (works.Count == 0 && made.All(s => !s.First.Task.IsCompleted) ? "No sound comes from this microphone. Choose another one in Cue's settings." : null);
        // One that was refused records in the usual way instead, which would only be in the way of the others.
        lock (gate) streams = [.. streams.Where(works.Contains)];
        await Task.WhenAll(made.Except(works).Select(End)).ConfigureAwait(false);
        return new([.. works.Select(s => s.Mode)], problem, made.Any(s => s.Mic.Facts.Bluetooth));
    }

    public void Close() => _ = LetGo();

    private Task LetGo()
    {
        IReadOnlyList<Stream> old;
        lock (gate) (old, streams) = (streams, []);
        return Task.WhenAll(old.Select(End));
    }

    /// <summary>Disposing waits for the microphone's thread, up to 1.5 seconds when a driver hangs.</summary>
    private static Task End(Stream s)
    {
        s.Mic.Stop();
        return Task.Run(() => { try { s.Mic.Dispose(); } catch (Exception e) { Log.Error("sound check", e); } });
    }

    public void Dispose()
    {
        lock (gate) disposed = true;
        Close();
    }
}
