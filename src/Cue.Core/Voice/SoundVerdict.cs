namespace Cue.Core.Voice;

/// <summary>The three ways Windows can prepare the microphone's sound (Settings.MicMode), as the owner reads them.</summary>
public static class MicSounds
{
    public const string Usual = "default";
    public static readonly IReadOnlyList<string> All = [Usual, "speech", "raw"];

    /// <summary>A name that is in no list of ours is what the microphone makes of it: the usual one.</summary>
    public static string Known(string mode) => All.Contains(mode) ? mode : Usual;
    public static string Name(string mode) => Known(mode) switch { "speech" => "Speech", "raw" => "Raw", _ => "Default" };
    /// <summary>The words of the list in the settings.</summary>
    public static string About(string mode) => Known(mode) switch { "speech" => "Windows setting for speech", "raw" => "Without effects", _ => "As for every app" };
}

/// <summary>How well one sound was understood, over all sentences.</summary>
/// <param name="Wrong">Of the Words. A sentence counts at most as many as it has, so one that went astray does not decide alone.</param>
/// <param name="FirstWrong">Sentences that began with another word. A wrong first word is a wrong request.</param>
public sealed record SoundScore(string Mode, int Words, int Wrong, int FirstWrong)
{
    public int Right => Words - Wrong;

    public static SoundScore Of(string mode, IEnumerable<(string Sentence, string Heard)> readings)
    {
        int words = 0, wrong = 0, first = 0;
        foreach (var (sentence, heard) in readings)
        {
            var (want, got) = (WordScore.Words(sentence), WordScore.Words(heard));
            words += want.Count;
            wrong += Math.Min(want.Count, WordScore.Errors(want, got));
            if (want.Count > 0 && (got.Count == 0 || got[0] != want[0])) first++;
        }
        return new(mode, words, wrong, first);
    }
}

/// <summary>What the check found. Use is the sound to change to, or null to keep the one there is.</summary>
public sealed record SoundVerdict(string? Use, string Says, IReadOnlyList<SoundScore> Scores)
{
    /// <summary>
    /// So many words better than the one in use, or it is a tie. On a real voice single words come and go with a little more
    /// or less silence around them, so one word says nothing about the sound.
    /// </summary>
    public const int Margin = 2;

    /// <param name="current">Settings.MicMode. Where this microphone does not have it, Cue has been using the usual one.</param>
    public static SoundVerdict Of(IReadOnlyList<SoundScore> scores, string current)
    {
        if (scores.Count == 0 || scores[0].Words == 0) return new(null, "There is nothing to compare. Try it again.", scores);
        current = MicSounds.Known(current);
        var now = scores.FirstOrDefault(s => s.Mode == current) ?? scores.FirstOrDefault(s => s.Mode == MicSounds.Usual);
        // The one in use first, so that among equals it wins; then as they stand in the settings.
        var best = scores.OrderBy(s => s.Wrong).ThenBy(s => s.FirstWrong).ThenBy(s => s == now ? 0 : 1).First();
        if (best.Wrong * 2 > best.Words)
            return new(null, "Cue missed more than half of the words in each of them, so this says nothing. Try it again in a quieter room or closer to the microphone, or choose another microphone.", scores);
        if (now is null) return new(best.Mode, $"{MicSounds.Name(best.Mode)} is understood best.", scores);
        var name = MicSounds.Name(now.Mode);
        if (now.Wrong - best.Wrong >= Margin) return new(best.Mode, $"{MicSounds.Name(best.Mode)} is understood better than {name}, which you have now.", scores);
        if (scores.All(s => s.Wrong == now.Wrong)) return new(null, $"No difference. Keep {name}.", scores);
        return new(null, best == now ? $"{name}, which you have now, is understood best. Keep it." : $"The difference is too small to count. Keep {name}, which you have now.", scores);
    }
}
