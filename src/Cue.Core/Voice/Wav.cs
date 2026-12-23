using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Cue.Core.Voice;

/// <summary>Reads the wave files that Windows voices make.</summary>
public static class Wav
{
    /// <summary>Mono samples in -1..1 and their rate, or null when it is not a wave file with PCM or float samples.</summary>
    public static (float[] Samples, int Rate)? Read(ReadOnlySpan<byte> file)
    {
        if (file.Length < 12 || !file[..4].SequenceEqual("RIFF"u8) || !file[8..12].SequenceEqual("WAVE"u8)) return null;
        SampleKind? kind = null;
        int channels = 0, rate = 0;
        for (var at = 12; at + 8 <= file.Length;)
        {
            var name = file.Slice(at, 4);
            // A stream that was written without going back has 0 or all ones as the length of its data: then it is the rest.
            var size = BinaryPrimitives.ReadUInt32LittleEndian(file[(at + 4)..]);
            var rest = file[(at + 8)..];
            var body = rest[..(int)Math.Min(size, (uint)rest.Length)];
            if (name.SequenceEqual("fmt "u8) && body.Length >= 16)
            {
                int tag = BinaryPrimitives.ReadUInt16LittleEndian(body), bits = BinaryPrimitives.ReadUInt16LittleEndian(body[14..]);
                if (tag == 0xFFFE && body.Length >= 26) tag = BinaryPrimitives.ReadUInt16LittleEndian(body[24..]);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(body[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
                kind = (tag, bits) switch { (1, 16) => SampleKind.Int16, (1, 24) => SampleKind.Int24, (1, 32) => SampleKind.Int32, (3, 32) => SampleKind.Float32, _ => null };
            }
            else if (name.SequenceEqual("data"u8))
            {
                if (kind is not { } k || channels == 0 || rate <= 0) return null;
                if (size == 0) body = rest;
                var samples = new float[body.Length / (Sound.BytesPerSample(k) * channels)];
                Sound.ToMono(body, k, channels, samples);
                return (samples, rate);
            }
            at += 8 + body.Length + (body.Length & 1);
        }
        return null;
    }

    /// <summary>Cuts the silence at both ends down to what sounds natural, so a voice starts at once.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static float[] Trim(float[] x, int rate, int leadMs = 10, int tailMs = 120, float quiet = 0.004f)
    {
        int first = 0, last = x.Length - 1;
        while (first <= last && Math.Abs(x[first]) < quiet) first++;
        if (first > last) return [];
        while (Math.Abs(x[last]) < quiet) last--;
        first = Math.Max(0, first - rate * leadMs / 1000);
        last = Math.Min(x.Length, last + 1 + rate * tailMs / 1000);
        return x[first..last];
    }
}
