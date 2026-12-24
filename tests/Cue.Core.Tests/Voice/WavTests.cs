using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class WavTests
{
    private static byte[] File(uint dataSize, short tag = 1, short bits = 16, bool extra = false)
    {
        using var s = new MemoryStream();
        using var w = new BinaryWriter(s);
        w.Write("RIFF"u8); w.Write(0); w.Write("WAVE"u8);
        if (extra) { w.Write("LIST"u8); w.Write(3); w.Write(new byte[4]); }     // an odd length has a filler byte
        w.Write("fmt "u8); w.Write(16); w.Write(tag); w.Write((short)1); w.Write(16000); w.Write(32000); w.Write((short)2); w.Write(bits);
        w.Write("data"u8); w.Write(dataSize);
        w.Write((short)16384); w.Write((short)-16384);
        return s.ToArray();
    }

    [Theory]
    [InlineData(4u, false)]
    [InlineData(4u, true)]
    [InlineData(0u, false)]             // written by a stream that never came back to fill it in
    [InlineData(uint.MaxValue, false)]
    public void Reads_samples(uint size, bool extra)
    {
        var (samples, rate) = Wav.Read(File(size, extra: extra))!.Value;
        Assert.Equal(16000, rate);
        Assert.Equal([0.5f, -0.5f], samples);
    }

    [Fact]
    public void Other_files_give_nothing()
    {
        Assert.Null(Wav.Read("hello"u8));
        Assert.Null(Wav.Read(new byte[100]));
        Assert.Null(Wav.Read(File(4, tag: 85)));
        Assert.Null(Wav.Read(File(4)[..40]));
    }

    [Fact]
    public void Writes_what_it_reads()
    {
        var (samples, rate) = Wav.Read(Wav.Write([0, 0.5f, -1, 1, 3, 0.1f], 16000))!.Value;
        Assert.Equal(16000, rate);
        Assert.Equal([0, 0.5f, -1, 32767 / 32768f, 32767 / 32768f, 3277 / 32768f], samples);
        Assert.Empty(Wav.Read(Wav.Write([], 16000))!.Value.Samples);
    }

    [Fact]
    public void Trims_silence_but_keeps_a_breath()
    {
        float[] x = [.. new float[1000], .. Enumerable.Repeat(0.5f, 500), .. new float[4000]];
        Assert.Equal(10 + 500 + 120, Wav.Trim(x, 1000).Length);
        Assert.Empty(Wav.Trim(new float[100], 1000));
    }
}
