using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>
/// "All 13 people are saved", and it were 12: Claude counts in its head, Cue counts what the form took. Only a sentence that is nothing but
/// a count is touched, only when it is the only one, and only when nothing beside it speaks of trouble. In every other case it stands:
/// a wrong correction would take away something true.
/// </summary>
internal static partial class Claims
{
    /// <summary>There is one sentence that says how many were entered, and nothing that speaks against touching it.</summary>
    public static bool Says(string text) => Only(Sentences(text)) >= 0;

    /// <summary>The text with the true count in the place of a wrong one, or the text as it is.</summary>
    /// <param name="counts">What may be said: all items, and those of this request alone.</param>
    /// <param name="truth">The sentence that takes the place of the wrong one.</param>
    public static string Put(string text, IReadOnlyCollection<int> counts, string truth)
    {
        var sentences = Sentences(text);
        if (Only(sentences) is not (>= 0 and var at) || counts.Contains(Entered(sentences[at])!.Value)) return text;
        sentences[at] = truth;
        return string.Join(' ', sentences);
    }

    private static string[] Sentences(string text) => [.. Sentence().Split(text.Trim()).Where(s => s.Length > 0)];

    private static int Only(string[] sentences)
    {
        if (sentences.Any(s => Trouble().IsMatch(s))) return -1;
        var counts = Enumerable.Range(0, sentences.Length).Where(i => Verb().IsMatch(sentences[i]) && Numbers(sentences[i]).Count > 0).ToList();
        return counts is [var one] && Entered(sentences[one]) is not null ? one : -1;
    }

    /// <summary>How many the sentence says were entered. Null: it does not say, or it says something else as well.</summary>
    internal static int? Entered(string sentence)
    {
        var plain = string.Join(' ', Spoken.Tokens(sentence));
        if (sentence.IndexOfAny(['%', '$', '€', '£', '#', ':', '/', '"', '“', '(', ',', ';']) >= 0 || Part().IsMatch(plain) || Numbers(sentence) is not [var n and > 0]) return null;
        // The number as one word, so that the pattern can say where it stands.
        var words = Spoken.Tokens(sentence);
        for (var at = 0; at < words.Length; at++)
        {
            var end = at;
            if (words[at] != "one" && Spoken.Number(words, ref end) is not null && end > at) { plain = string.Join(' ', [.. words[..at], "N", .. words[end..]]); break; }
        }
        return Passive().IsMatch(plain) || Active().IsMatch(plain) ? n : null;
    }

    private static List<int> Numbers(string sentence)
    {
        List<int> all = [];
        var words = Spoken.Tokens(sentence);
        for (var at = 0; at < words.Length;)
        {
            var from = at;
            // "One" is most often no number: "each one is saved".
            if (words[at] != "one" && Spoken.Number(words, ref at) is { } n && at > from) { all.Add(n is >= 0 and <= 100_000 && n == decimal.Truncate(n) ? (int)n : -1); continue; }
            // "M3" or "2nd": there is a number in it, and it is no count.
            if (words[from].Any(char.IsAsciiDigit)) all.Add(-1);
            at = from + 1;
        }
        return all;
    }

    private const string Did = "(?:entered|added|saved|submitted|created|recorded|registered|filled in|put in)";

    [GeneratedRegex(@"(?<=[.!?])\s+")] private static partial Regex Sentence();
    [GeneratedRegex(@"\b(?:entered|added|saved|submitted|created|recorded|registered|filled in|put in|(?:is|are) (?:all |now )*in|done)\b", RegexOptions.IgnoreCase)] private static partial Regex Verb();
    /// <summary>"All 13 people from the roster are entered and saved in the new hire form."</summary>
    [GeneratedRegex($@"^(?:done )?(?:all )?(?:the )?N(?: (?!and\b)[a-z]+)*? (?:are|were|have been) (?:all |now )*(?:{Did}(?: and {Did})?(?: (?:in|into|to) the(?: (?!and\b)[a-z]+)+)?|in(?: the(?: (?!and\b)[a-z]+)+)?)$")] private static partial Regex Passive();
    /// <summary>"I have entered all 13 people from the list into the form."</summary>
    [GeneratedRegex($@"^(?:done )?i(?:ve| have)? {Did}(?: and {Did})? (?:all )?(?:the )?N(?: (?!and\b)[a-z]+)*$")] private static partial Regex Active();
    /// <summary>It speaks of a part, or the number belongs to something that is no item.</summary>
    [GeneratedRegex(@"\b(?:first|last|other|others|remaining|rest|more|another|before|earlier|previous(?:ly)?|never|still|only|of|each|every|per|if|would|should|will|can|could|about|around|almost|nearly|least|than|total|who|which|that|where|for|by|with|out|so|minutes?|seconds?|hours?|days?|weeks?|months?|years?|times?|steps?|pages?|columns?|fields?|rows?|lines?|cells?|boxes|tabs?|dollars?|euros?|percent|version|values?)\b")] private static partial Regex Part();
    [GeneratedRegex(@"n['’]t\b|\b(?:not|no|without|fail\w*|error\w*|wrong\w*|incorrect\w*|duplicat\w*|twice|left out|missing|skip\w*|already|except|unsure|problem\w*|refus\w*|reject\w*)\b", RegexOptions.IgnoreCase)] private static partial Regex Trouble();
}
