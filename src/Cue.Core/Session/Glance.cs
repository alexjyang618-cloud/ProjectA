namespace Cue.Core.Session;

/// <summary>
/// Reads the screen while the owner talks, so that it is ready when the words are. It reads again every second or so, because
/// people click and scroll while they talk.
/// </summary>
internal sealed class Glance(IEyes eyes, TimeProvider time) : IDisposable
{
    /// <summary>Older than this, a read is only used when nothing newer can be had.</summary>
    private static readonly TimeSpan Fresh = TimeSpan.FromMilliseconds(1600);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);

    private readonly CancellationTokenSource stop = new();
    private readonly object gate = new();
    private (ScreenState Screen, long At)? newest;
    private Task<ScreenState?>? reading;

    public ScreenState? Latest { get { lock (gate) return newest?.Screen; } }

    /// <summary>Starts at once and returns. 'again': keep it fresh until it is taken.</summary>
    public void Start(bool again)
    {
        var first = Read();
        if (again) _ = Loop(first);
    }

    private async Task Loop(Task<ScreenState?> first)
    {
        try
        {
            await first.ConfigureAwait(false);
            for (var n = 0; n < 30; n++)
            {
                // Slower after a while: a long dictation does not need thirty reads.
                await Task.Delay(TimeSpan.FromMilliseconds(n < 5 ? 900 : 1300), time, stop.Token).ConfigureAwait(false);
                await Read().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error("glance", e); }
    }

    private Task<ScreenState?> Read()
    {
        lock (gate) return reading = Task.Run(Look);
    }

    private async Task<ScreenState?> Look()
    {
        try
        {
            // What the owner looks at, also while a job works in another window.
            var screen = await eyes.GlanceAsync(stop.Token).WaitAsync(Limit, time, stop.Token).ConfigureAwait(false);
            lock (gate) newest = (screen, time.GetTimestamp());
            return screen;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception e) { Log.Error("glance", e); return null; }
    }

    /// <summary>The newest look, waiting for one only when there is none that is fresh. Never throws except for 'ct'.</summary>
    public async Task<ScreenState> TakeAsync(CancellationToken ct)
    {
        (ScreenState Screen, long At)? have; Task<ScreenState?>? running;
        lock (gate) { have = newest; running = reading; }
        if (have is { } h && time.GetElapsedTime(h.At) <= Fresh) { stop.Cancel(); return h.Screen; }
        if (running is null || running.IsCompleted) running = Read();
        var screen = await running.WaitAsync(ct).ConfigureAwait(false);
        stop.Cancel();
        return screen ?? Latest ?? ScreenState.None;
    }

    public void Dispose() => stop.Cancel();
}
