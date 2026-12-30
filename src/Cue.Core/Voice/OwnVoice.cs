namespace Cue.Core.Voice;

/// <summary>The speaker model, loaded: one voice gives numbers that are near each other, two voices do not.</summary>
public interface IVoiceModel : IDisposable
{
    /// <summary>16 kHz mono sound to numbers, or null when it is too short. One call at a time.</summary>
    float[]? Describe(float[] sound);
}

/// <summary>Where the speaker model comes from. Called one at a time, on worker threads.</summary>
public interface IVoiceModelSource
{
    /// <summary>Names the model in the file with the numbers.</summary>
    string Id { get; }
    string SizeText { get; }
    /// <summary>Downloads it unless it is there. False when that did not work.</summary>
    Task<bool> GetAsync(CancellationToken ct);
    /// <summary>Null when it does not work on this PC.</summary>
    IVoiceModel? Load();
    /// <summary>Deletes what is on the disk of it, if anything is.</summary>
    Task RemoveAsync();
}

/// <summary>
/// "Only my voice": learns what the owner sounds like from the requests spoken with the talk key held, and says how near a voice in the
/// open microphone is to that. With the switch off there is nothing of it: no model in memory or on the disk, and no numbers.
/// </summary>
/// <remarks>
/// The numbers are in one small file on this PC, so that they outlive a restart, and that file goes when the switch does. Whenever
/// something is missing (the model, or enough of the owner's voice) <see cref="Ask"/> is null and the open microphone goes by loudness alone.
/// </remarks>
/// <param name="file">Where the numbers are kept.</param>
/// <param name="on">Whether the owner wants this now. <see cref="Settle"/> has to be called when that changes.</param>
public sealed class OwnVoice(string file, Func<bool> on, IVoiceModelSource source, TimeProvider? time = null) : IDisposable
{
    /// <summary>After a download or a start that did not work: not at every request.</summary>
    internal static readonly TimeSpan TryAgain = TimeSpan.FromMinutes(10);

    /// <summary>The switch counts where Cue listens without a key: after an answer, and for the wake word.</summary>
    public static bool Wanted(Settings s) => s.OnlyMyVoice && (s.OpenMic || s.WakeWord);

    private enum State { Off, Getting, Failed, On }

    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly Lock gate = new();
    private Voiceprint print = new();
    private IVoiceModel? model;
    private State state;
    private bool busy, again, disposed;
    private long failedAt;
    private Task work = Task.CompletedTask;
    private CancellationTokenSource? getting;

    /// <summary><see cref="Status"/> is different now. On a worker thread.</summary>
    public event Action? Changed;

    /// <summary>For the settings, beside the switch. Empty when it is off.</summary>
    public string Status
    {
        get
        {
            const string meanwhile = " Until then it goes by how loud a voice is, as without this.";
            lock (gate)
            {
                var more = Voiceprint.Enough - print.Agreeing;
                return state switch
                {
                    State.Off => "",
                    State.Getting => $"Cue is getting what it needs for this ({source.SizeText})." + meanwhile,
                    State.Failed => "Cue could not get what it needs for this. Check the internet connection. Cue tries again by itself." + meanwhile,
                    _ when more > 0 => $"Cue is still getting to know your voice. Hold the talk key for {(more == 1 ? "one more request" : $"{more} more requests")} of a few words." + meanwhile,
                    _ => "Cue knows your voice.",
                };
            }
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
            catch (Exception e) { Log.Error("own voice", e); Turn(State.Failed); }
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
        var kept = Read();
        lock (gate)
        {
            if (!disposed) { (model, print) = (made, kept); made = null; }
        }
        made?.Dispose();
        Turn(State.On);
        Log.Info("own voice", $"ready, {kept.Agreeing} of {kept.Count} takes agree");
    }

    private async Task DownAsync()
    {
        IVoiceModel? old;
        lock (gate)
        {
            (old, model, print) = (model, null, new());
            Forget();
        }
        old?.Dispose();
        await source.RemoveAsync();
        Turn(State.Off);
    }

    private void Turn(State to)
    {
        lock (gate)
        {
            if (to == State.Failed) failedAt = time.GetTimestamp();
            if (state == to) return;
            state = to;
        }
        Tell();
    }

    // ---- learning ----

    /// <summary>
    /// A request for which the owner held the key is over. In the background: nobody waits for it. What was said without a key never
    /// comes here, or a stranger who got in once would become part of the owner.
    /// </summary>
    public Task Learn(float[]? said)
    {
        if (said is null || !on()) return Task.CompletedTask;
        IVoiceModel? m;
        bool late;
        lock (gate) (m, late) = (model, state == State.Failed && time.GetElapsedTime(failedAt) >= TryAgain);
        if (m is null) return late ? Settle() : Task.CompletedTask;
        return Task.Run(() =>
        {
            try
            {
                if (m.Describe(said) is not { } numbers) return;
                lock (gate)
                {
                    // Under the lock that putting away takes: a request that was still running when the switch went off is not written after it.
                    if (disposed || !on() || model != m || !print.Add(numbers)) return;
                    Write();
                }
                Tell();
            }
            catch (Exception e) { Log.Error("own voice", e); }
        });
    }

    // ---- asking ----

    /// <summary>
    /// For one window: how near the voice in a sound is to the owner's, worked out on another thread. The answer is null when it cannot
    /// be told. Null instead of a question while the owner's voice is not known.
    /// </summary>
    public Func<float[], Task<float?>>? Ask()
    {
        if (!on()) return null;
        lock (gate)
        {
            if (model is not { } m || !print.Known) return null;
            var p = print;
            return sound => Task.Run(() =>
            {
                try
                {
                    if (m.Describe(sound) is not { } numbers) return null;
                    lock (gate) return p.Near(numbers);
                }
                catch (Exception e) { Log.Error("own voice", e); return null; }
            });
        }
    }

    // ---- the file. Under the gate, but for Read. ----

    private Voiceprint Read()
    {
        try { return File.Exists(file) ? Voiceprint.From(File.ReadAllBytes(file), source.Id) : new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("own voice", e); return new(); }
    }

    private void Write()
    {
        try
        {
            if (Path.GetDirectoryName(file) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
            File.WriteAllBytes(file + ".tmp", print.ToBytes(source.Id));
            File.Move(file + ".tmp", file, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("own voice", e); }
    }

    private void Forget()
    {
        foreach (var f in new[] { file, file + ".tmp" })
            try { if (File.Exists(f)) File.Delete(f); }
            // The next start with the switch off tries again.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("own voice", e); }
    }

    private void Tell() { try { Changed?.Invoke(); } catch (Exception e) { Log.Error("own voice", e); } }

    public void Dispose()
    {
        IVoiceModel? old;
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
