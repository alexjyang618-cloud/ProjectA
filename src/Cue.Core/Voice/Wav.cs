using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Cue.Core.Voice;

/// <summary>Reads the wave files that Windows voices make, and writes those of kept takes.</summary>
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

    /// <summary>A mono file with 16 bits per sample. <see cref="Read"/> gives the same samples back to within one step of 32768.</summary>
    public static byte[] Write(ReadOnlySpan<float> samples, int rate)
    {
        var file = new byte[44 + samples.Length * 2];
        var b = file.AsSpan();
        "RIFF"u8.CopyTo(b); "WAVEfmt "u8.CopyTo(b[8..]); "data"u8.CopyTo(b[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(b[4..], file.Length - 8);
        BinaryPrimitives.WriteInt32LittleEndian(b[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(b[20..], 1);            // PCM
        BinaryPrimitives.WriteInt16LittleEndian(b[22..], 1);            // mono
        BinaryPrimitives.WriteInt32LittleEndian(b[24..], rate);
        BinaryPrimitives.WriteInt32LittleEndian(b[28..], rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(b[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(b[34..], 16);
        BinaryPrimitives.WriteInt32LittleEndian(b[40..], samples.Length * 2);
        for (var i = 0; i < samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(b[(44 + i * 2)..], (short)Math.Clamp(MathF.Round(samples[i] * 32768f), short.MinValue, short.MaxValue));
        return file;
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
