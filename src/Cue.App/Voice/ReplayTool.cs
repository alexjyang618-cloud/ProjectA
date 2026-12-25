using System.IO;
using System.Text;
using Cue.Core.Voice;

namespace Cue.App.Voice;

/// <summary>
/// Plays kept takes, or any recordings, through the real recogniser again and prints what came out. No Windows calls in this
/// file: Cue.exe --replay uses it on the owner's PC, and tests/Cue.Replay anywhere else.
/// </summary>
internal static class ReplayTool
{
    /// <param name="models">Where the speech model is when --models does not say.</param>
    /// <param name="outFile">Where the table goes when --out does not say, or null for nowhere.</param>
    /// <returns>0 when something was played.</returns>
    public static async Task<int> RunAsync(ReplayOptions o, string? models, string? outFile, Action<string> print)
    {
        var text = new StringBuilder();
        void Say(string s) { text.Append(s); print(s); }
        var code = 1;
        try
        {
            var takes = Replay.Load(o.Path);
            if (takes.Count == 0) Say("There is no .wav file in that folder.\n");
            else if (Folder(o.Models ?? models) is not { } folder) Say("The speech model was not found. Set speech up in Cue, or say where it is with --models.\n");
            else if (o.Hotwords is { } names && HotVocabulary.Unknown(names, File.ReadLines(Path.Combine(folder, Parakeet.Files[3]))) is { Length: > 0 } unknown) Say($"The speech model cannot write these signs, so they cannot be in hotwords: {unknown}\n");
            else
            {
                var threads = o.Threads ?? Parakeet.Threads(Environment.ProcessorCount);
                Say($"{takes.Count} {(takes.Count == 1 ? "take" : "takes")}, {threads} threads for the recogniser, {Environment.ProcessorCount} processors.\n");
                using var recognizer = new Parakeet(folder, threads, o.Beam ? o.HotScore : null);
                string Decode(float[] sound) => recognizer.Decode(sound, o.Hotwords);
                using var voices = new SileroGate(Path.Combine(folder, ModelFiles.Gate));
                // The first run of a model is slow, and would be counted against the first take.
                for (var i = 0; i < 3; i++) Decode(new float[4 * Sound.Rate]);
                if (o.Cuttings.Count > 1) return Written(await SweepAsync(o, takes, Decode, voices, Say).ConfigureAwait(false));
                Say(ReplayTable.Head(o.Whole, o.Decoding));
                var all = new List<Replayed>();
                foreach (var take in takes)
                {
                    var r = take.Trouble is not null ? new Replayed(take, "", TakeEnd.Failed, 0, false, null, null, 0, 0) : await Replay.PlayAsync(take, Decode, voices).ConfigureAwait(false);
                    if (o.Whole && take.Trouble is null) r = Replay.WithWhole(r, Decode);
                    all.Add(r);
                    Say(ReplayTable.Row(r));
                }
                Say(ReplayTable.Foot(all));
                code = all.Any(r => r.Take.Trouble is null) ? 0 : 1;
            }
        }
        catch (Exception e) { Say($"The replay stopped: {e.Message}\n"); code = 1; }
        return Written(code);

        int Written(int result)
        {
            try { if ((o.Out ?? outFile) is { } to) File.WriteAllText(to, text.ToString()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { print($"The table could not be written: {e.Message}\n"); return 1; }
            return result;
        }
    }

    /// <summary>Every take with every setting. The words come out take by take, because it can be long; the settings side by side at the end.</summary>
    private static async Task<int> SweepAsync(ReplayOptions o, IReadOnlyList<Recording> takes, Func<float[], string> decode, IVoiceGate voices, Action<string> say)
    {
        var all = o.Cuttings.Select(_ => new List<Replayed>()).ToList();
        foreach (var take in takes)
        {
            var one = new List<Replayed>();
            foreach (var cutting in o.Cuttings)
                one.Add(take.Trouble is not null ? new Replayed(take, "", TakeEnd.Failed, 0, false, null, null, 0, 0) : await Replay.PlayAsync(take, decode, voices, cutting).ConfigureAwait(false));
            if (o.Whole && take.Trouble is null) one[0] = Replay.WithWhole(one[0], decode);
            for (var i = 0; i < one.Count; i++) all[i].Add(one[i]);
            say(ReplaySweep.Words(one));
        }
        say("\n" + ReplaySweep.Settings(o.Decoding, o.Cuttings, all));
        return takes.Any(t => t.Trouble is null) ? 0 : 1;
    }

    /// <summary>The folder of the model itself, or the one above it.</summary>
    private static string? Folder(string? models) =>
        models is null ? null : new[] { models, Path.Combine(models, "hearing") }.FirstOrDefault(f => File.Exists(Path.Combine(f, Parakeet.Files[0])));
}
