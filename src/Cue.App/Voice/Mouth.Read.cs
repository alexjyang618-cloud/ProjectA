using System.Diagnostics;
using Cue.Core;
using Cue.Core.Voice;

namespace Cue.App.Voice;

/// <summary>
/// Reads a long text: the same voices and the same player as for an answer, but the pieces are made while others are heard, two ahead at the
/// most. So twenty minutes of text need no more memory than half a minute of sound. Where the text stands, and what "skip" means, is decided
/// in Cue.Core (<see cref="Narrator"/>).
/// </summary>
public sealed partial class Mouth : IReadsAloud
{
    private const int Ahead = 2;
    /// <summary>The longest piece, read slowly, is over long before this. Then the speakers do not take any sound.</summary>
    private static readonly TimeSpan Jammed = TimeSpan.FromSeconds(90);

    public void Read(IReadOnlyList<ReadPiece> pieces, int from, double speed, Action<int> began, Action<ReadEnd> ended)
    {
        var mine = Hush();
        var s = settings();
        s = s with { VoiceSpeed = Math.Clamp(s.VoiceSpeed * speed, 0.5, 3) };
        _ = Task.Run(async () =>
        {
            var how = ReadEnd.Failed;
            try { how = await ReadOn(pieces, from, s, mine, began); }
            catch (Exception e) { Log.Error("voice", e); }
            ended(Mine(mine) ? how : ReadEnd.Cut);
        });
    }

    private async Task<ReadEnd> ReadOn(IReadOnlyList<ReadPiece> pieces, int from, Settings s, int mine, Action<int> began)
    {
        var clock = Stopwatch.StartNew();
        NaturalVoice? voice;
        lock (gate) voice = natural;
        var speaker = Speaker(s.Voice);
        if (speaker is null) voice = null;
        Player? player = null;
        var (rate, silent, heard) = (0, 0, 0);
        try
        {
            for (var i = Math.Max(0, from); i < pieces.Count; i++)
            {
                if (!Mine(mine)) return ReadEnd.Cut;
                (float[] Samples, int Rate)? made = null;
                if (voice is not null)
                {
                    var natural = voice.Make(pieces[i].Text, speaker!.Value, (float)s.VoiceSpeed);
                    if (natural.Length > 0) made = (natural, voice.Rate);
                }
                if (!Mine(mine)) return ReadEnd.Cut;
                // The natural voice was taken away in the middle, by a change in the settings or a new download: Windows goes on.
                if (made is null) made = await WindowsPiece(pieces[i].Text, s);
                if (!Mine(mine)) return ReadEnd.Cut;
                if (made is not { Samples.Length: > 0 } sound)
                {
                    // One piece may hold nothing that can be said. Three in a row, and there is no voice.
                    if (++silent >= 3) return ReadEnd.Failed;
                    continue;
                }
                silent = 0;
                // The two voices come at different rates, and a player has one.
                if (player is not null && rate != sound.Rate) { player.Complete(); await Finish(player); player = null; }
                if (player is null)
                {
                    if (!Mine(mine)) return ReadEnd.Cut;
                    Log.Info("voice", $"reading aloud, first sound made in {clock.ElapsedMilliseconds} ms");
                    rate = sound.Rate;
                    if ((player = Open(rate, mine)) is null) return ReadEnd.Cut;
                }
                var piece = i;
                var said = Wav.Trim(sound.Samples, rate, i == from ? 5 : 40, 170);
                // A breath between two paragraphs: a quarter of a second more.
                if (said.Length > 0 && i + 1 < pieces.Count && pieces[i + 1].Begins) Array.Resize(ref said, said.Length + rate / 4);
                player.Add(said, () => { Interlocked.Increment(ref heard); began(piece); });
                var waiting = Stopwatch.StartNew();
                while (player.Waiting >= Ahead)
                {
                    if (!Mine(mine)) return ReadEnd.Cut;
                    if (player.Over.IsCompleted) break;
                    if (waiting.Elapsed > Jammed) { player.Stop(); return Gone(); }
                    await Task.Delay(40);
                }
                // The headphones were pulled out: whoever wore them does not want the rest through the loudspeakers.
                if (player.Over.IsCompleted) return Mine(mine) ? Gone() : ReadEnd.Cut;
            }
            if (player is null) return ReadEnd.Failed;
            player.Complete();
            await Finish(player);
            return Volatile.Read(ref heard) > 0 ? ReadEnd.Done : ReadEnd.Failed;
        }
        finally { player?.Complete(); }

        ReadEnd Gone() => Volatile.Read(ref heard) > 0 ? ReadEnd.Lost : ReadEnd.Failed;
    }

    /// <summary>Until everything that was given to it has been heard, or it was stopped.</summary>
    private static async Task Finish(Player player)
    {
        if (await Task.WhenAny(player.Over, Task.Delay(Jammed * (Ahead + 1))) != player.Over) player.Stop();
    }

    private async Task<(float[] Samples, int Rate)?> WindowsPiece(string text, Settings s)
    {
        try { return await WindowsSound(text, s); }
        catch (Exception e) { Log.Error("voice", e); return null; }
    }
}
