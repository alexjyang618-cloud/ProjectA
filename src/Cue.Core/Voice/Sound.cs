// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Runtime.CompilerServices;

namespace Cue.Core.Voice;

/// <summary>Sample layouts a Windows capture device can hand over.</summary>
public enum SampleKind { Float32, Int16, Int24, Int32 }

/// <summary>Turns capture buffers into mono float audio. No Windows calls, so it is tested anywhere.</summary>
/// <remarks>
/// AggressiveOptimization on the loops of the sound path, here and elsewhere: .NET otherwise improves a running loop in
/// place, and the first time that stopped the playback loop for 1.5 seconds (measured). A microphone buffer holds 0.2.
/// </remarks>
public static class Sound
{
    /// <summary>What the speech models hear: 16 kHz mono.</summary>
    public const int Rate = 16000;

    public static int BytesPerSample(SampleKind kind) => kind switch { SampleKind.Int16 => 2, SampleKind.Int24 => 3, _ => 4 };

    /// <summary>
    /// Averages the channels of each frame into one sample in -1..1 and writes it to 'into'. A partial frame at the end is
    /// dropped. Only the first two channels count: further ones of a laptop's microphone array can be the loopback of the
    /// speakers or empty, and would bury the voice.
    /// </summary>
    /// <returns>How many samples were written.</returns>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static int ToMono(ReadOnlySpan<byte> data, SampleKind kind, int channels, Span<float> into)
    {
        channels = Math.Max(1, channels);
        var used = Math.Min(channels, 2);
        var size = BytesPerSample(kind);
        var frame = size * channels;
        var count = Math.Min(data.Length / frame, into.Length);
        for (var i = 0; i < count; i++)
        {
            var at = data.Slice(i * frame, frame);
            float sum = 0;
            for (var c = 0; c < used; c++) sum += Sample(at.Slice(c * size, size), kind);
            var v = sum / used;
            into[i] = float.IsFinite(v) ? Math.Clamp(v, -1f, 1f) : 0f;
        }
        return count;
    }

    private static float Sample(ReadOnlySpan<byte> b, SampleKind kind) => kind switch
    {
        SampleKind.Float32 => BitConverter.ToSingle(b),
        SampleKind.Int16 => BitConverter.ToInt16(b) / 32768f,
        SampleKind.Int24 => ((b[0] | (b[1] << 8) | (b[2] << 16)) << 8 >> 8) / 8388608f,
        _ => BitConverter.ToInt32(b) / 2147483648f,
    };

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static float Rms(ReadOnlySpan<float> x)
    {
        if (x.IsEmpty) return 0;
        double sum = 0;
        foreach (var v in x) sum += (double)v * v;
        return (float)Math.Sqrt(sum / x.Length);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static float Peak(ReadOnlySpan<float> x)
    {
        float peak = 0;
        foreach (var v in x) peak = Math.Max(peak, Math.Abs(v));
        return peak;
    }

    /// <summary>A loudness for the waveform: 0 at the room's quiet, 1 at a clear voice, even steps for the ear in between.</summary>
    public static double Meter(double rms, double quiet = 0.0008, double loud = 0.12)
    {
        if (rms <= quiet || quiet <= 0) return 0;
        return Math.Clamp(Math.Log(rms / quiet) / Math.Log(loud / quiet), 0, 1);
    }
}

/// <summary>
/// Band-limited resampling to 16 kHz with a Blackman-windowed sinc, a buffer at a time and without seams: the same samples
/// come out however the input was cut up. Going down, the filter cuts at 0.95 of the new Nyquist frequency, so sound above
/// 8 kHz in a 48 kHz recording does not fold back into the speech band.
/// </summary>
public sealed class Resampler
{
    private const int ZeroCrossings = 16;
    private readonly int from, to, up, down, reach;
    private readonly float[][] phases;
    private float[] held;
    private int count;       // samples in 'held'
    private long first;      // input position of held[0]
    private long next;       // output position to make next
    private long taken;      // input samples so far

    public Resampler(int fromRate, int toRate = Sound.Rate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fromRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(toRate);
        (from, to) = (fromRate, toRate);
        var g = Gcd(fromRate, toRate);
        up = toRate / g; down = fromRate / g;        // output i sits at input position i * down / up
        var cutoff = Math.Min(1.0, (double)toRate / fromRate) * 0.95;
        var half = ZeroCrossings / cutoff;
        reach = (int)Math.Ceiling(half);
        // The fractional position repeats every 'up' outputs (once for 48 to 16 kHz, 160 times for 44.1 kHz).
        phases = new float[up][];
        for (var p = 0; p < up; p++)
        {
            var w = new double[2 * reach + 1];
            double sum = 0;
            for (var t = 0; t < w.Length; t++)
            {
                var x = t - reach - (double)p / up;
                sum += w[t] = Sinc(cutoff * x) * Blackman(x / half);
            }
            phases[p] = Array.ConvertAll(w, v => (float)(v / sum));
        }
        held = new float[8192];
        Reset();
    }

    public void Reset()
    {
        // Silence before the first sample, so the first output has a full filter.
        Array.Clear(held);
        count = reach; first = -reach; next = 0; taken = 0;
    }

    /// <summary>Takes the next samples and appends what is ready to 'into'. About 1 ms stays inside until more comes.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Add(ReadOnlySpan<float> input, List<float> into)
    {
        taken += input.Length;
        if (from == to) { foreach (var v in input) into.Add(v); return; }
        if (count + input.Length > held.Length) Array.Resize(ref held, Math.Max(held.Length * 2, count + input.Length));
        input.CopyTo(held.AsSpan(count));
        count += input.Length;
        Make(into, long.MaxValue);
    }

    /// <summary>The last samples, filtered against silence. Call once at the end.</summary>
    public void Flush(List<float> into)
    {
        if (from == to) return;
        var total = (long)Math.Round(taken * (double)to / from);
        if (count + reach + 1 > held.Length) Array.Resize(ref held, count + reach + 1);
        held.AsSpan(count, reach + 1).Clear();
        count += reach + 1;
        Make(into, total);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Make(List<float> into, long until)
    {
        while (next < until)
        {
            var whole = next * down / up;
            var start = (int)(whole - reach - first);
            if (start + 2 * reach + 1 > count) break;
            var w = phases[next * down % up];
            float sum = 0;
            var x = held.AsSpan(start, w.Length);
            for (var t = 0; t < w.Length; t++) sum += x[t] * w[t];
            into.Add(sum);
            next++;
        }
        // Drop what no later output needs.
        var keep = (int)(next * down / up - reach - first);
        if (keep > 0)
        {
            keep = Math.Min(keep, count);
            held.AsSpan(keep, count - keep).CopyTo(held);
            count -= keep; first += keep;
        }
    }

    /// <summary>A whole recording at once.</summary>
    public static float[] All(ReadOnlySpan<float> input, int fromRate, int toRate = Sound.Rate)
    {
        var r = new Resampler(fromRate, toRate);
        var list = new List<float>((int)((long)input.Length * toRate / fromRate) + 2);
        r.Add(input, list);
        r.Flush(list);
        return [.. list];
    }

    private static int Gcd(int a, int b) { while (b != 0) (a, b) = (b, a % b); return a; }
    private static double Sinc(double x) => Math.Abs(x) < 1e-12 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x);
    private static double Blackman(double t) => Math.Abs(t) >= 1 ? 0 : 0.42 + 0.5 * Math.Cos(Math.PI * t) + 0.08 * Math.Cos(2 * Math.PI * t);
}
