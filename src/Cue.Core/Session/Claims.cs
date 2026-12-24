using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>
/// "All 13 people are saved", and it were 12: Claude counts in its head, Cue counts what the form took. Only a sentence that plainly says
/// how many were entered is looked at. A number can be so many other things that every doubt leaves the sentence alone.
/// </summary>
internal static partial class Claims
{
    /// <summary>There is a sentence that says how many were entered.</summary>
    public static bool Says(string text) => Sentence().Split(text.Trim()).Any(s => Entered(s) is not null);

    /// <summary>
    /// The text with the true count in the place of a wrong one, or the text as it is.
    /// </summary>
    /// <param name="counts">What may be said: all items, and those of this request alone.</param>
    /// <param name="truth">The sentence that takes the place of the wrong one.</param>
    public static string Put(string text, IReadOnlyCollection<int> counts, string truth)
    {
        var sentences = Sentence().Split(text.Trim()).Where(s => s.Length > 0).ToList();
        if (!sentences.Any(s => Entered(s) is { } n && !counts.Contains(n))) return text;
        // What it says beside that is kept, without the sentences that reason about the wrong number.
        var rest = sentences.Where(s => Entered(s) is null && Numbers(s).Count == 0);
        return string.Join(' ', [truth, .. rest]);
    }

    /// <summary>How many the sentence says were entered. Null: it does not say, or it may mean something else.</summary>
    internal static int? Entered(string sentence)
    {
        if (!Verb().IsMatch(sentence) || Part().IsMatch(sentence)) return null;
        return Numbers(sentence) is [var one] && one > 0 && !Measure().IsMatch(sentence) ? one : null;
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

    [GeneratedRegex(@"(?<=[.!?])\s+")] private static partial Regex Sentence();
    [GeneratedRegex(@"\b(?:entered|added|saved|submitted|created|recorded|registered|filled in|put in|(?:is|are) (?:all )?in|done)\b", RegexOptions.IgnoreCase)] private static partial Regex Verb();
    /// <summary>It speaks of a part, of what is missing, or of somebody else's count.</summary>
    [GeneratedRegex(@"n['’]t\b|\b(?:first|last|other|others|remaining|rest|more|another|already|before|earlier|previous(?:ly)?|skipped|not|no|never|except|left|missing|still|only|of|to go|each|every|per|says?|said|shows?|reports?|if|would|should|will|can|could|about|around|almost|nearly|at least|than|total)\b(?! the (?:list|roster|sheet|table)\b)", RegexOptions.IgnoreCase)] private static partial Regex Part();
    /// <summary>The number belongs to something that is no item: a time, a date, a price, a place in a list, a name.</summary>
    [GeneratedRegex(@"[%$€£#:/""“”]|\b(?:minutes?|seconds?|hours?|days?|weeks?|months?|years?|times?|steps?|pages?|columns?|fields?|rows?|lines?|cells?|boxes|tabs?|dollars?|euros?|percent|version|number|january|february|march|april|may|june|july|august|september|october|november|december|monday|tuesday|wednesday|thursday|friday|saturday|sunday|today|tomorrow)\b", RegexOptions.IgnoreCase)] private static partial Regex Measure();
}
