using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Cue.Core;
using Cue.Core.Voice;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using System.Runtime.CompilerServices;

namespace Cue.App.Voice;

/// <summary>
/// Plays one utterance through the default speakers, piece by piece as the pieces are made. The device is opened while the
/// first piece is still in the making. Stop silences it within 10 ms.
/// </summary>
internal sealed class Player : IDisposable
{
    private readonly BlockingCollection<float[]> pieces = [];
    private readonly ManualResetEvent stop = new(false);
    private readonly int rate;
    private readonly Action<double> level;
    private readonly Action<bool> speaking;
    private readonly TaskCompletionSource over = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private float gain;
    /// <summary>One for each piece: what to do when it begins to be heard.</summary>
    private readonly ConcurrentQueue<Action?> starts = new();

    /// <summary>Pieces that nobody has heard any of yet.</summary>
    public int Waiting => pieces.Count;

    /// <summary>Done when the last sound has been heard, after a stop, or when there are no speakers.</summary>
    public Task Over => over.Task;

    public Player(int rate, Action<double> level, Action<bool> speaking)
    {
        (this.rate, this.level, this.speaking) = (rate, level, speaking);
        new Thread(Run) { IsBackground = true, Name = "Cue voice", Priority = ThreadPriority.Highest }.Start();
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Add(float[] samples, Action? begins = null)
    {
        if (samples.Length == 0 || pieces.IsAddingCompleted) return;
        // All voices about equally loud; one gain for the whole utterance, so sentences keep their relation.
        if (gain == 0) gain = Math.Clamp(Math.Min(0.095f / Math.Max(Sound.Rms(samples), 1e-4f), 0.9f / Math.Max(Sound.Peak(samples), 1e-4f)), 0.3f, 3f);
        for (var i = 0; i < samples.Length; i++) samples[i] = Math.Clamp(samples[i] * gain, -0.98f, 0.98f);
        starts.Enqueue(begins);
        try { pieces.Add(samples); } catch (InvalidOperationException) { }
    }

    /// <summary>No more pieces come: ends after the last one.</summary>
    public void Complete() => pieces.CompleteAdding();

    public void Stop()
    {
        stop.Set();
        pieces.CompleteAdding();
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private unsafe void Run()
    {
        AudioClient? client = null;
        var began = false;
        try
        {
            using var devices = new MMDeviceEnumerator();
            if (!devices.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Console, out var found)) return;
            using var device = found;
            using var ready = new AutoResetEvent(false);
            client = device.CreateAudioClient();
            var format = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2);
            // Windows converts to what the speakers use. 80 ms are enough to be safe from hiccups.
            client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality, 800_000, 0, format, Guid.Empty);
            client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle());
            var room = client.BufferSize;
            var output = client.AudioRenderClient;
            // A Bluetooth headset swallows the first moment while it wakes up.
            var hush = Mic.IsBluetooth(device) ? rate / 4 : 0;

            if (Next(-1) is not { } now) return;
            var at = 0;
            var step = rate / 30;
            float sum = 0;
            var counted = 0;
            var waits = new WaitHandle[] { stop, ready };
            while (true)
            {
                var free = room - client.CurrentPadding;
                if (free > 0)
                {
                    var written = 0;
                    var to = new Span<float>((void*)output.GetBuffer(free), free * 2);
                    try
                    {
                        while (written < free)
                        {
                            if (hush > 0) { hush--; to[written * 2] = to[written * 2 + 1] = 0; written++; continue; }
                            if (now is not null && at >= now.Length) { now = Next(0); at = 0; }
                            if (now is null) { if (pieces.IsCompleted) break; now = Next(0); if (now is null) break; at = 0; }
                            var v = now[at++];
                            to[written * 2] = to[written * 2 + 1] = v;
                            written++;
                            sum += v * v;
                            if (++counted < step) continue;
                            level(Sound.Meter(Math.Sqrt(sum / counted), 0.004, 0.2));
                            (sum, counted) = (0, 0);
                        }
                    }
                    finally { output.ReleaseBuffer(written, AudioClientBufferFlags.None); }
                    if (!began && written > 0) { client.Start(); began = true; speaking(true); }
                }
                // Everything is written: wait until it has been heard.
                if (now is null && pieces.IsCompleted && client.CurrentPadding == 0) return;
                if (now is null && !pieces.IsCompleted && client.CurrentPadding == 0) { now = Next(-1); at = 0; if (now is null) return; continue; }
                if (WaitHandle.WaitAny(waits, 200) == 0) return;
            }
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or OutOfMemoryException or ArgumentException or NotSupportedException) { Log.Error("voice", e); }
        finally
        {
            try { client?.Stop(); } catch (Exception e) when (e is COMException or InvalidOperationException) { }
            try { client?.Dispose(); } catch (Exception e) { Log.Error("voice", e); }
            pieces.CompleteAdding();
            if (began) { level(0); speaking(false); }
            over.TrySetResult();
        }
    }

    /// <summary>The next piece, or null when there is none (wait 0) or none will come (wait -1).</summary>
    private float[]? Next(int wait)
    {
        if (stop.WaitOne(0)) return null;
        if (!pieces.TryTake(out var next, wait) || stop.WaitOne(0)) return null;
        // This thread feeds the speakers and does nothing else.
        if (starts.TryDequeue(out var begins) && begins is not null) _ = Task.Run(begins);
        return next;
    }

    public void Dispose() => Stop();
}
