using System.Diagnostics;
using Cue.App.Voice;
using Cue.Core.Voice;

namespace Cue.App.Start;

/// <summary>The microphone for the level meter in the windows. Its sound is only measured, never kept.</summary>
internal sealed class MicMeter : IDisposable
{
    private readonly Lock gate = new();
    private Mic? mic;

    /// <summary>0 to 1, about 30 times a second, on the microphone thread.</summary>
    public event Action<double>? Level;

    /// <summary>Null once sound comes in, else why there is none.</summary>
    public Task<string?> StartAsync(string? device, string mode = "default") => Task.Run(async () =>
    {
        var made = new Mic(() => device, () => mode);
        var first = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        double loudest = 0;
        var last = Stopwatch.GetTimestamp();
        Swap(made, sound =>
        {
            loudest = Math.Max(loudest, Sound.Meter(Sound.Rms(sound)));
            first.TrySetResult(null);
            if (Stopwatch.GetElapsedTime(last).TotalMilliseconds < 30) return;
            last = Stopwatch.GetTimestamp();
            lock (gate) if (mic != made) return;
            Level?.Invoke(loudest);
            loudest = 0;
        }, why => first.TrySetResult(why));
        try { return await first.Task.WaitAsync(TimeSpan.FromSeconds(4)); }
        catch (TimeoutException) { return made.Problem ?? "No sound comes from this microphone."; }
    });

    public void Stop() => Swap(null, null, null);

    /// <summary>In one go: of two starts at the same moment, one must stop the other, or a microphone would stay open that nobody knows of.</summary>
    private void Swap(Mic? next, Action<ReadOnlySpan<float>>? hear, Action<string>? failed)
    {
        Mic? old;
        lock (gate)
        {
            (old, mic) = (mic, next);
            next?.Start(hear!, failed!);        // returns at once; the sound comes on a thread of its own
        }
        if (old is null) return;
        old.Stop();
        // Waits for its thread, which may hang in a driver.
        _ = Task.Run(old.Dispose);
    }

    public void Dispose() => Stop();
}
