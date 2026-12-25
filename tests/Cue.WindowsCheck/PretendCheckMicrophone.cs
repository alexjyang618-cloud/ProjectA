using Cue.Core.Voice;

namespace Cue.WindowsCheck;

/// <summary>
/// For the window that finds the best sound: a microphone that "reads" by itself as soon as a sentence is shown. How loud a mode
/// is tells the pretend recogniser which one it hears. Nothing of the PC's sound is touched.
/// </summary>
internal sealed class PretendCheckMicrophone : ICheckMicrophone
{
    private IReadOnlyList<string> now = [];
    private volatile string sentence = "";
    /// <summary>The mode that is understood; in the others the first word is wrong. Null: all are.</summary>
    public string? Best { get; init; }
    public string? Trouble { get; init; }
    public bool Open => now.Count > 0;

    public event Action<string, ReadOnlySpan<float>>? Heard;
    public event Action<string>? Broke { add { } remove { } }

    private static float Loud(string mode) => mode switch { "speech" => 0.2f, "raw" => 0.3f, _ => 0.1f };

    public Task<CheckOpened> OpenAsync(IReadOnlyList<string> modes, CancellationToken stop)
    {
        now = Trouble is null ? modes : [];
        return Task.FromResult(new CheckOpened(now, Trouble));
    }

    public void Close() => now = [];
    public void Dispose() => Close();

    public string Decode(float[] clip)
    {
        var peak = Sound.Peak(clip);
        var mode = MicSounds.All.MinBy(m => Math.Abs(Loud(m) - peak));
        return Best is null || mode == Best ? sentence : "Pose" + sentence[sentence.IndexOf(' ')..];
    }

    public SoundCheck Check(string current)
    {
        var check = new SoundCheck(this, Decode, new EnergyGate(), current);
        check.Stepped += step => { if (step.Stage == CheckStage.Reading) { sentence = step.Sentence; _ = Task.Run(Read); } };
        return check;
    }

    /// <summary>Half a second of quiet, a second of voice, two of quiet, four times as fast as it would be.</summary>
    private async Task Read()
    {
        await Task.Delay(100);
        for (var i = 0; i < 35; i++)
        {
            foreach (var mode in now)
            {
                var piece = new float[Sound.Rate / 10];
                if (i is >= 5 and < 15) for (var k = 0; k < piece.Length; k++) piece[k] = Loud(mode) * (float)Math.Sin(k * 0.2);
                Heard?.Invoke(mode, piece);
            }
            await Task.Delay(25);
        }
    }
}
