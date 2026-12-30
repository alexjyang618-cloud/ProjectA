namespace Cue.Core.Voice;

/// <summary>Where the small model of the wake word comes from. Called one at a time, on worker threads.</summary>
public interface IPhraseSource
{
    string SizeText { get; }
    /// <summary>Downloads it unless it is there. False when that did not work.</summary>
    Task<bool> GetAsync(CancellationToken ct);
    /// <summary>Null when it does not work on this PC.</summary>
    IPhraseModel? Load();
    /// <summary>Deletes what is on the disk of it, if anything is.</summary>
    Task RemoveAsync();
}

/// <summary>
/// The model of the wake word: there while the owner has that switched on, and otherwise neither in memory nor on the disk.
/// </summary>
/// <param name="on">Whether the owner wants this now. <see cref="Settle"/> has to be called when that changes.</param>
public sealed class WakeWord(Func<bool> on, IPhraseSource source, TimeProvider? time = null) : IDisposable
{
    /// <summary>After a download or a start that did not work.</summary>
    internal static readonly TimeSpan TryAgain = TimeSpan.FromMinutes(10);

    private enum State { Off, Getting, Failed, On }

    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly Lock gate = new();
    private IPhraseModel? model;
    private State state;
    private bool busy, again, disposed;
    private long failedAt;
    private Task work = Task.CompletedTask;
    private CancellationTokenSource? getting;

    /// <summary><see cref="Model"/> or <see cref="Status"/> is different now. On a worker thread.</summary>
    public event Action? Changed;

    public bool On => on();
    /// <summary>Null until it is there, and while the switch is off.</summary>
    public IPhraseModel? Model { get { lock (gate) return model; } }

    /// <summary>For the settings, under the switch. Empty when it is off, or when there is nothing to say.</summary>
    public string Status
    {
        get
        {
            lock (gate)
                return state switch
                {
                    State.Getting => $"Cue is getting what it needs for this ({source.SizeText}). Until then use the talk key.",
                    State.Failed => "Cue could not get what it needs for this. Check the internet connection. Cue tries again by itself. Until then use the talk key.",
                    _ => "",
                };
        }
    }

    /// <summary>Brings everything in line with the switch, in the background. The task is over when that is done.</summary>
    public Task Settle()
    {
        lock (gate)
        {
            if (disposed) return work;
            again = true;
            // A download that nobody wants any more stops at once and not when it is over.
            if (!on()) getting?.Cancel();
            if (busy) return work;
            busy = true;
            return work = Task.Run(WorkAsync);
        }
    }

    /// <summary>Called now and then: tries once more when the last time did not work and is long enough ago.</summary>
    public void Retry()
    {
        lock (gate) if (state != State.Failed || time.GetElapsedTime(failedAt) < TryAgain) return;
        _ = Settle();
    }

    private async Task WorkAsync()
    {
        while (true)
        {
            CancellationTokenSource cancel;
            lock (gate)
            {
                if (disposed || !again) { busy = false; return; }
                again = false;
                cancel = getting = new();
            }
            try { if (on()) await UpAsync(cancel.Token); else await DownAsync(); }
            catch (Exception e) { Log.Error("wake", e); Turn(State.Failed); }
            finally { lock (gate) { getting = null; cancel.Dispose(); } }
        }
    }

    private async Task UpAsync(CancellationToken ct)
    {
        lock (gate) if (model is not null) return;
        Turn(State.Getting);
        var there = await source.GetAsync(ct);
        if (ct.IsCancellationRequested || !on()) return;            // the next round of the loop puts it away
        var made = there ? source.Load() : null;
        if (made is null) { Turn(State.Failed); return; }
        lock (gate) if (!disposed) (model, made) = (made, null);
        made?.Dispose();
        Turn(State.On);
        Log.Info("wake", "ready");
    }

    private async Task DownAsync()
    {
        IPhraseModel? old;
        lock (gate) (old, model) = (model, null);
        // First whoever listens lets go of it.
        Turn(State.Off);
        old?.Dispose();
        await source.RemoveAsync();
    }

    private void Turn(State to)
    {
        lock (gate)
        {
            if (to == State.Failed) failedAt = time.GetTimestamp();
            if (state == to) return;
            state = to;
        }
        try { Changed?.Invoke(); } catch (Exception e) { Log.Error("wake", e); }
    }

    public void Dispose()
    {
        IPhraseModel? old;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            getting?.Cancel();
            (old, model) = (model, null);
        }
        old?.Dispose();
    }
}
