using System.Text;

namespace Cue.Core.Voice;

/// <summary>
/// What the owner's voice is like, as the speaker model puts it: a row of numbers for each of the last requests spoken with the talk
/// key held, and the middle of those that agree. No sound and no words, and neither can be made from it.
/// </summary>
/// <remarks>
/// One odd take does no harm: somebody else who held the key once, or a video over the owner's words, is near none of the others and
/// stays out of the middle. When most of the takes are of a new voice, or of a new microphone, the middle moves there by itself.
/// Not for two threads at once: <see cref="OwnVoice"/> sees to that.
/// </remarks>
public sealed class Voiceprint
{
    /// <summary>So many takes are kept, and so many of them have to agree before the voice counts as known.</summary>
    public const int Most = 12, Enough = 4;
    /// <summary>From the first word to the last. A shorter request says too little about who it was.</summary>
    public const int LeastMs = 1500;
    /// <summary>
    /// Two takes this near each other are one voice. Lower than the bar for a stranger who wants in, because a single take is a rougher
    /// picture than the middle of several. Measured (docs/MEASUREMENTS.md).
    /// </summary>
    internal const float Agree = 0.35f;

    private readonly List<float[]> takes = [];          // each of length 1, oldest first
    private float[]? middle;

    /// <summary>How many takes agree about who the owner is.</summary>
    public int Agreeing { get; private set; }
    public bool Known => Agreeing >= Enough;
    public int Count => takes.Count;

    /// <summary>One more request of the owner's. False when the numbers are none.</summary>
    public bool Add(float[] described)
    {
        if (Unit(described) is not { } take) return false;
        if (takes.Count > 0 && takes[0].Length != take.Length) takes.Clear();
        if (takes.Count == Most) takes.RemoveAt(0);
        takes.Add(take);
        Settle();
        return true;
    }

    /// <summary>How near a voice is to the owner's: 1 is the same, about 0 a stranger. Null while the owner's is not known, or for numbers that are none.</summary>
    public float? Near(float[] described) => Known && middle is { } m && Unit(described) is { } voice && voice.Length == m.Length ? Dot(voice, m) : null;

    /// <summary>The take that the most others agree with, and those: the later one when two have as many.</summary>
    private void Settle()
    {
        List<float[]> best = [];
        foreach (var take in takes)
        {
            var near = takes.FindAll(t => Dot(t, take) >= Agree);
            if (near.Count >= best.Count) best = near;
        }
        Agreeing = best.Count;
        middle = Unit([.. Enumerable.Range(0, best.Count == 0 ? 0 : best[0].Length).Select(i => best.Sum(t => t[i]))]);
    }

    private static float[]? Unit(float[] v)
    {
        double sum = 0;
        foreach (var x in v) sum += (double)x * x;
        var length = Math.Sqrt(sum);
        return double.IsFinite(length) && length > 1e-6 ? Array.ConvertAll(v, x => (float)(x / length)) : null;
    }

    private static float Dot(float[] a, float[] b)
    {
        double sum = 0;
        for (var i = 0; i < a.Length; i++) sum += (double)a[i] * b[i];
        return (float)sum;
    }

    // ---- on the disk ----

    private const string Head = "Cue voice 1";
    private const int MostNumbers = 4096;

    /// <param name="model">Which model made the numbers. Those of another one mean something else.</param>
    public byte[] ToBytes(string model)
    {
        using var all = new MemoryStream();
        using (var w = new BinaryWriter(all, Encoding.UTF8))
        {
            w.Write(Head); w.Write(model); w.Write(takes.Count); w.Write(takes.Count == 0 ? 0 : takes[0].Length);
            foreach (var t in takes) foreach (var x in t) w.Write(x);
        }
        return all.ToArray();
    }

    /// <summary>Empty when the bytes are damaged or of another model: then the voice is learned again.</summary>
    public static Voiceprint From(byte[] bytes, string model)
    {
        var made = new Voiceprint();
        try
        {
            using var r = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
            if (r.ReadString() != Head || r.ReadString() != model) return made;
            var (count, length) = (r.ReadInt32(), r.ReadInt32());
            if (count is < 0 or > Most || length is < 0 or > MostNumbers) return made;
            var read = new Voiceprint();
            for (var i = 0; i < count; i++)
            {
                var take = new float[length];
                for (var k = 0; k < length; k++) take[k] = r.ReadSingle();
                if (!read.Add(take)) return made;
            }
            return read;
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException) { return made; }
    }
}

/// <summary>The sound of one request while the key is held, so that the voice in it can be learned: the first seconds, in memory, until the words are out.</summary>
public sealed class VoiceSample
{
    /// <summary>More does not make the numbers better.</summary>
    public const int MostMs = 10_000;
    private readonly float[] sound = new float[MostMs * (Sound.Rate / 1000)];
    private volatile int count;

    /// <summary>On the microphone thread.</summary>
    public void Hear(ReadOnlySpan<float> samples)
    {
        var n = Math.Min(samples.Length, sound.Length - count);
        samples[..n].CopyTo(sound.AsSpan(count));
        count += n;
    }

    /// <summary>What was said between the first voice and the last (<see cref="Listener.Voiced"/>), or null when that is too little to learn from.</summary>
    public float[]? Said((int First, int Last)? voiced)
    {
        if (voiced is not { } v) return null;
        var (from, to) = (Math.Max(0, v.First), Math.Min(count, v.Last));
        return to - from >= Voiceprint.LeastMs * (Sound.Rate / 1000) ? sound[from..to] : null;
    }
}
