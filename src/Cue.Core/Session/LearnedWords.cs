using System.Text.RegularExpressions;
using Cue.Core.Language;
using Cue.Core.Voice;

namespace Cue.Core.Session;

/// <summary>
/// What a correction in the typing box teaches: "tell pre a I am late" that became "tell Priya I am late" gives Priya. Strict, because
/// a word that is learned changes what is heard from then on: only one that is no ordinary word, and only when it helps the next time.
/// </summary>
internal static partial class LearnedWords
{
    /// <summary>More new words than this are another text, not a correction.</summary>
    public const int Most = 2;
    private const int Shortest = 3, LongestLine = 200;

    /// <summary>The words to learn, as the owner wrote them.</summary>
    /// <param name="own">The words Cue knows already.</param>
    /// <param name="known">Says of a word that it is the name of an app: those have a book of their own.</param>
    public static IReadOnlyList<string> From(string heard, string sent, IReadOnlyList<string> own, Func<string, bool> known)
    {
        // Nothing is learned from a line that has a key or a password in it.
        if (AddressRules.Masked(heard) != heard || AddressRules.Masked(sent) != sent) return [];
        string[] was = Split(heard), now = Split(sent);
        if (was.Length is 0 or > LongestLine || now.Length is 0 or > LongestLine) return [];

        var learned = new List<string>();
        var other = 0;
        foreach (var (from, to) in Changes(was, now))
        {
            var pairs = to.Length == 1 && from.Length is 1 or 2 ? 1 : from.Length == to.Length ? to.Length : 0;
            // "Prea Raymon" and "Priya Raman": as many words as before, so each stands for one.
            var good = pairs == 0 ? [] : to.Where(w => IsNew(w, own, known) && Helps(heard, sent, w, own)).ToArray();
            learned.AddRange(good);
            other += good.Length > 0 && pairs == 1 ? 0 : Math.Max(from.Length, to.Length) - good.Length;
        }
        // Much else is different too, so it is another request that happens to have a name in it.
        if (4 * other > was.Length) return [];
        var words = learned.DistinctBy(Key).ToArray();
        return words.Length <= Most ? words : [];
    }

    private static bool IsNew(string word, IReadOnlyList<string> own, Func<string, bool> known) =>
        word.Count(char.IsLetter) >= Shortest && word.All(c => !char.IsDigit(c)) && word.Length <= OwnWords.Longest
        && !Ordinary(word) && !OwnWords.Has(word, own) && !known(word);

    /// <summary>An ordinary word, or one with a short ending on it, such as "they're" and "don't", which the list of words does not have.</summary>
    private static bool Ordinary(string word)
    {
        var parts = Key(word).Split('\'');
        return parts.Length > 1 && parts[^1].Length <= 2 || parts.All(p => p.Length < 2 || OwnWords.IsOrdinary(p));
    }

    /// <summary>With this word on the list, the same misheard line comes nearer to what the owner meant, and the word is nowhere it should not be.</summary>
    private static bool Helps(string heard, string sent, string word, IReadOnlyList<string> own)
    {
        var next = OwnWords.Fix(heard, [.. own, word]);
        int Times(string line) => Split(line).Count(w => Key(w) == Key(word));
        if (Times(next) is var n && (n == 0 || n > Times(sent))) return false;
        return Apart(next, sent) < Apart(heard, sent);
    }

    /// <summary>In letters, and with the spaces: "east gate" is not Eastgate yet.</summary>
    private static int Apart(string a, string b) => Scenes.SceneNames.Distance(string.Join(' ', Spoken.Tokens(a)), string.Join(' ', Spoken.Tokens(b)));

    /// <summary>The places where the two lines differ: the words that went, and the words that came for them.</summary>
    private static IEnumerable<(string[] From, string[] To)> Changes(string[] a, string[] b)
    {
        // The longest row of words that both have, counted from the end.
        var same = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
            for (var j = b.Length - 1; j >= 0; j--)
                same[i, j] = Key(a[i]) == Key(b[j]) ? same[i + 1, j + 1] + 1 : Math.Max(same[i + 1, j], same[i, j + 1]);
        int x = 0, y = 0, fromX = 0, fromY = 0;
        while (x < a.Length || y < b.Length)
        {
            if (x < a.Length && y < b.Length && Key(a[x]) == Key(b[y]))
            {
                if (x > fromX || y > fromY) yield return (a[fromX..x], b[fromY..y]);
                (fromX, fromY) = (++x, ++y);
            }
            else if (y == b.Length || x < a.Length && same[x + 1, y] >= same[x, y + 1]) x++;
            else y++;
        }
        if (x > fromX || y > fromY) yield return (a[fromX..], b[fromY..]);
    }

    /// <summary>The words without what stands around them. "Priya's" is Priya.</summary>
    private static string[] Split(string line) => [.. Word().Matches(line).Select(m => m.Groups["w"].Value)];
    private static string Key(string word) => word.Replace('’', '\'').ToLowerInvariant();

    [GeneratedRegex(@"(?<w>[\p{L}\p{M}\p{N}]+(?:['’](?!s\b)[\p{L}\p{M}]+)*)(?:['’]s\b)?")] private static partial Regex Word();
}
