using System.Text.RegularExpressions;

namespace Cue.Core.Voice;

/// <summary>
/// What a mouth does by itself: "er", and a word said twice while thinking of the next. <see cref="HeardText"/> takes out most of it for
/// every take. Here is the rest, which only a dictation needs, because there every word is seen. It never guesses at what was meant:
/// "at five, no, six" stays.
/// </summary>
internal static partial class Fumbles
{
    /// <summary>For a dictation, after <see cref="HeardText.Clean(string, bool)"/>.</summary>
    public static string Clean(string heard)
    {
        var s = Er().Replace(heard, m =>
        {
            if (Named(heard, m.Index)) return m.Value;
            var first = m.Index == 0 || heard[..m.Index].TrimEnd() is [.., '.' or '!' or '?'];
            // "Er" with a capital in the middle of a sentence is a name.
            if (!first && m.Groups["w"].Value == "Er") return m.Value;
            var (next, comma, end) = (m.Groups["n"].Value, m.Groups["b"].Value, m.Groups["end"].Value);
            if (end is "." or "!" or "?") return next.Length == 0 && first ? "" : end + (next.Length > 0 ? " " + next : "");
            if (next.Length == 0) return "";
            if (first) return (m.Index == 0 ? "" : " ") + char.ToUpperInvariant(next[0]);
            // "Milk, er, eggs" keeps one of the two commas, "if you, er, have time" none.
            return (comma.Length > 0 && !Joins().IsMatch(heard[..m.Index]) ? ", " : " ") + next;
        });
        // Only that was said, so it was meant.
        if (!s.Any(char.IsLetterOrDigit)) return heard;
        // "The, er, the report" is a stutter only now.
        if (s != heard) s = HeardText.Unstutter(s);
        return Twice().Replace(s, m => Meant(m, s) ? m.Value : m.Groups[1].Value);
    }

    /// <summary>Before <see cref="HeardText"/> takes a filler out: the commas around it go too where none can stand ("so, um, I think"), and a sentence that began with it begins with a capital.</summary>
    public static string Ease(string s)
    {
        s = Beginning().Replace(s, m => m.Groups["n"].Value.Any(char.IsUpper) ? m.Value : char.ToUpperInvariant(m.Groups["n"].Value[0]) + m.Groups["n"].Value[1..]);
        return Pausing().Replace(s, " ");
    }

    /// <summary>The sound is what the sentence is about: "the word um".</summary>
    public static bool Named(string s, int at) => About().IsMatch(s[..at]) || at > 0 && s[at - 1] is '"' or '“';

    /// <summary>"I told you you should", "what it was was a mistake", "it was, was it": said twice and meant twice.</summary>
    private static bool Meant(Match m, string s)
    {
        var before = s[..m.Index];
        before = before[(before.LastIndexOfAny(['.', '!', '?', ';']) + 1)..].TrimStart();
        var comma = m.Value.Contains(',');
        return m.Groups[1].Value.ToLowerInvariant() switch
        {
            "you" => comma || !Begins().IsMatch(before),
            "we" or "he" or "she" or "they" => !Begins().IsMatch(before),
            "was" or "were" => comma || Asks().IsMatch(s[(m.Index + m.Length)..]) || Wondering().IsMatch(before) || !Subject().IsMatch(before),
            "would" or "should" or "could" => comma || Asks().IsMatch(s[(m.Index + m.Length)..]) || Wondering().IsMatch(before),
            _ => false,
        };
    }

    // In small letters: "the ER doctor" is no hesitation, nor is "-er".
    [GeneratedRegex(@"(?<b>,?) ?(?<![\p{L}\p{N}'’-])(?<w>er|Er)(?![\p{L}\p{N}'’-])(?<end>[,.!?…]*)(?: +(?<n>\S))?")] private static partial Regex Er();
    // Only these: "no no", "very very", "had had", "that that", "so so", "bye bye" and "five five five" are all said and meant. The recogniser
    // was seen to write "can we we meet", "he he said" and "that was was".
    [GeneratedRegex(@"(?<![\p{L}\p{N}'’-])(we|he|she|they|you|was|were|would|should|could|our|your|their|but|or|if|because|i['’](?:m|ve|ll|d)|(?:it|that|there|he|she|let)['’]s|(?:we|you|they)['’](?:re|ve|ll))(?:,? (?-i:(?=[a-z]|I['’]))\1(?![\p{L}\p{N}'’-]))+", RegexOptions.IgnoreCase)] private static partial Regex Twice();
    /// <summary>What stands before somebody who does something. After "told" or "to" the first "you" ends a thought of its own.</summary>
    [GeneratedRegex(@"(?:^|, |\b(?:and|if|that|when|because|then|can|could|will|would|should|did|do|think|know|hope|guess|maybe|what|how|where|why|though|although) )$", RegexOptions.IgnoreCase)] private static partial Regex Begins();
    [GeneratedRegex(@"(?:^|, |\b(?:and|but|so|because|then|think|know|said) )(?:it|that|this|he|she|i|there|we|they|you|everything|(?:the|my|our|your|his|her|their|this|that|these|those) \p{L}+) $", RegexOptions.IgnoreCase)] private static partial Regex Subject();
    [GeneratedRegex(@"\b(?:what\w*|who\w*|where\w*|when\w*|why|how\w*|which\w*|all|things?|way)\b", RegexOptions.IgnoreCase)] private static partial Regex Wondering();
    [GeneratedRegex(@"^ (?:it|he|she|they|we|you|i|there|that|this)\b", RegexOptions.IgnoreCase)] private static partial Regex Asks();
    [GeneratedRegex(@"\b(?:an?|the|your|every|each|this|that) (?:\p{L}+ )?(?:words?|sounds?|fillers?|suffix|ending|syllable|letters|expression),? ?[""“]?$", RegexOptions.IgnoreCase)] private static partial Regex About();

    private const string Small = @"\b(?:so|but|or|that|because|if|the|an?|my|your|our|his|her|their|to|of|for|with|from|in|at|i|you|we|he|she|they|it|is|are|was|were|be|can|will|would|should|could|have|has|very)";
    private const string Sounds = @"(?:u+m+|u+h+m*|e+r+m+|h+m+)";
    [GeneratedRegex(Small + "$", RegexOptions.IgnoreCase)] private static partial Regex Joins();
    // Not after "and": there it has always stayed, for requests too.
    [GeneratedRegex(@"(?<=" + Small + @"), (?=(?-i:(?![A-Z]{2}))" + Sounds + @"[,…])", RegexOptions.IgnoreCase)] private static partial Regex Pausing();
    [GeneratedRegex(@"(?<=[.!?] )(?-i:(?=[A-Z]?[a-z]))" + Sounds + @"[,…]* (?<n>(?-i:[a-z])[\p{L}'’]*)", RegexOptions.IgnoreCase)] private static partial Regex Beginning();
}
