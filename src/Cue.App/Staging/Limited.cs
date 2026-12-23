using System.Collections.Concurrent;
using Cue.Core;

namespace Cue.App.Staging;

/// <summary>Runs calls that another app can hold up (COM, UI Automation, the disk) with a time limit, off the caller's thread.</summary>
internal static class Limited
{
    /// <summary>Calls per kind that are still stuck. When an app hangs, the third one is not even tried, so threads never pile up.</summary>
    private static readonly ConcurrentDictionary<string, int> Stuck = new();

    public static Task<T> Run<T>(string what, TimeSpan most, T late, Func<T> work, CancellationToken ct) => Go(what, most, late, work, ApartmentState.MTA, ct);

    /// <summary>The same on a thread of the kind that Explorer and Office objects expect.</summary>
    public static Task<T> Sta<T>(string what, TimeSpan most, T late, Func<T> work, CancellationToken ct) => Go(what, most, late, work, ApartmentState.STA, ct);

    private static async Task<T> Go<T>(string what, TimeSpan most, T late, Func<T> work, ApartmentState kind, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Stuck.GetValueOrDefault(what) >= 3) return late;
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = 1;
        var thread = new Thread(() =>
        {
            try { done.TrySetResult(work()); }
            catch (Exception e) { Log.Error("scenes " + what, e); done.TrySetResult(late); }
            // Nobody waited to the end: it was counted as stuck, and now it is not any more.
            if (Interlocked.Exchange(ref waiting, 0) == 0) Stuck.AddOrUpdate(what, 0, (_, n) => Math.Max(0, n - 1));
        }) { IsBackground = true, Name = "Cue scenes " + what };
        thread.SetApartmentState(kind);
        thread.Start();
        try { return await done.Task.WaitAsync(most, ct).ConfigureAwait(false); }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException)
        {
            if (Interlocked.Exchange(ref waiting, 0) == 1) Stuck.AddOrUpdate(what, 1, (_, n) => n + 1);
            if (e is OperationCanceledException) throw;
            Log.Info("scenes " + what, "took too long");
            return late;
        }
    }
}
