using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class SoundTests
{
    private static float[] Tone(double hz, int rate, double seconds, double amp = 0.5) =>
        [.. Enumerable.Range(0, (int)(rate * seconds)).Select(i => (float)(amp * Math.Sin(2 * Math.PI * hz * i / rate)))];

    [Theory]
    [InlineData(48000)]
    [InlineData(44100)]
    [InlineData(96000)]
    [InlineData(32000)]
    [InlineData(8000)]
    [InlineData(16000)]
    public void Resampling_keeps_length_pitch_and_level(int rate)
    {
        var y = Resampler.All(Tone(1000, rate, 1), rate);
        Assert.InRange(y.Length, 15999, 16001);
        var want = Tone(1000, 16000, 1);
        for (var i = 200; i < 15800; i++) Assert.Equal(want[i], y[i], 0.01);
    }

    [Fact]
    public void Sound_above_the_speech_band_does_not_fold_back()
    {
        var y = Resampler.All(Tone(11000, 48000, 0.5), 48000);
        Assert.True(Sound.Rms(y.AsSpan(200, 7000)) < 0.002f);
    }

    [Theory]
    [InlineData(48000, 480)]
    [InlineData(44100, 441)]
    [InlineData(44100, 1)]
    [InlineData(22050, 777)]
    public void Pieces_give_the_same_as_the_whole(int rate, int piece)
    {
        var x = Tone(440, rate, 0.4);
        var whole = Resampler.All(x, rate);
        var r = new Resampler(rate);
        var y = new List<float>();
        for (var i = 0; i < x.Length; i += piece) r.Add(x.AsSpan(i, Math.Min(piece, x.Length - i)), y);
        r.Flush(y);
        Assert.Equal(whole, y);
    }

    [Fact]
    public void A_resampler_can_be_used_again()
    {
        var x = Tone(300, 48000, 0.1);
        var r = new Resampler(48000);
        var a = new List<float>(); r.Add(x, a); r.Flush(a);
        r.Reset();
        var b = new List<float>(); r.Add(x, b); r.Flush(b);
        Assert.Equal(a, b);
    }

    [Fact]
    public void Reads_every_sample_layout()
    {
        var mono = new float[4];
        Assert.Equal(1, Sound.ToMono([0x00, 0x40, 0x00, 0xC0], SampleKind.Int16, 2, mono));
        Assert.Equal(0f, mono[0], 0.0001);
        Assert.Equal(1, Sound.ToMono([0, 0, 0x40], SampleKind.Int24, 1, mono));
        Assert.Equal(0.5f, mono[0], 0.0001);
        Assert.Equal(1, Sound.ToMono([0, 0, 0xC0], SampleKind.Int24, 1, mono));
        Assert.Equal(-0.5f, mono[0], 0.0001);
        Assert.Equal(1, Sound.ToMono(BitConverter.GetBytes(int.MinValue), SampleKind.Int32, 1, mono));
        Assert.Equal(-1f, mono[0], 0.0001);
        Assert.Equal(2, Sound.ToMono([.. BitConverter.GetBytes(0.25f), .. BitConverter.GetBytes(float.NaN), 1, 2], SampleKind.Float32, 1, mono));
        Assert.Equal([0.25f, 0f], mono[..2]);
    }

    [Fact]
    public void A_four_channel_array_uses_its_microphones_only()
    {
        float[] frame = [0.5f, 0.5f, 0f, -1f];
        var mono = new float[1];
        Sound.ToMono([.. frame.SelectMany(BitConverter.GetBytes)], SampleKind.Float32, 4, mono);
        Assert.Equal(0.5f, mono[0]);
    }

    [Fact]
    public void The_meter_runs_from_0_to_1()
    {
        Assert.Equal(0, Sound.Meter(0));
        Assert.Equal(1, Sound.Meter(0.5));
        Assert.InRange(Sound.Meter(0.01), 0.4, 0.6);
    }
}
