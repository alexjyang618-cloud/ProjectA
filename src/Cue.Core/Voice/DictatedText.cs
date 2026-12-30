using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Voice;

/// <summary>
/// What is written for words that were dictated. The recogniser writes punctuation and capitals by itself. A line break has to be said:
/// "new line", "new paragraph". Where that is part of a sentence ("a new line of shoes") it stays words. Signs that were said all the same
/// are for <see cref="SpokenMarks"/>, and slips of the tongue for <see cref="Fumbles"/>.
/// </summary>
public static partial class DictatedText
{
    /// <summary>How many characters before the cursor <see cref="Fit"/> is worth asking for.</summary>
    public const int Before = 40;

    /// <summary>The text for what was heard, with \n for each line break. Empty when there is nothing to write.</summary>
    public static string From(string heard)
    {
        heard = SpokenMarks.Write(Fumbles.Clean(heard));
        var all = new StringBuilder();
        var at = 0;
        foreach (Match m in Mark().Matches(heard))
        {
            var (left, right) = (heard[at..m.Index].TrimEnd(), heard[(m.Index + m.Length)..].TrimStart());
            if (!IsMark(left, right)) continue;
            Add(all, left, ends: true);
            all.Append(m.Groups["p"].Success ? "\n\n" : "\n");
            // The full stop or comma that the recogniser put after the mark belongs to the mark.
            at = heard.Length - right.TrimStart(Marks).Length;
            // The sign or the point of a number is not the mark's: "new line, -3 degrees".
            if (at < heard.Length && char.IsAsciiDigit(heard[at]) && heard[at - 1] is '-' or '.' && heard[at - 2] == ' ') at--;
        }
        Add(all, heard[at..].TrimEnd(), ends: false);
        var text = all.ToString();
        return text.Any(c => char.IsLetterOrDigit(c) || c == '\n') ? text : "";
    }

    /// <summary>
    /// The same text for the place where it goes: with a space in front where the character before the cursor needs one, and with
    /// a small first letter in the middle of a sentence when it is a word such as "the".
    /// </summary>
    /// <param name="before">The characters right before the cursor. "" at the very beginning. Null: not known, and then nothing is changed.</param>
    public static string Fit(string? before, string text)
    {
        if (before is null || text.Length == 0) return text;
        if (before.Length == 0) return Bare(text);
        if (text[0] == '\n') return text;
        var line = before[(before.LastIndexOfAny(['\n', '\r', '\v', '\f', '\u2028', '\u2029']) + 1)..].TrimEnd();
        if (line.Length > 0 && (char.IsLetter(line[^1]) || line[^1] is ',' or ';') && HeardText.InSentence(First().Match(text).Value)) text = char.ToLowerInvariant(text[0]) + text[1..];
        return NeedsSpace(before[^1]) ? " " + text : text;
    }

    /// <summary>Two or three words in an empty field are a name, a search or a quick reply. The full stop that the recogniser puts behind them would be wrong there.</summary>
    private static string Bare(string text) => Short().IsMatch(text) ? text[..^1] : text;

    private static bool NeedsSpace(char c) => char.IsLetterOrDigit(c) ? !Unspaced(c) : ".,!?;:)]}%…”’".Contains(c);

    /// <summary>Thai, Khmer, Chinese and Japanese are written without spaces.</summary>
    private static bool Unspaced(char c) => c is >= '\u0E00' and <= '\u0EFF' or >= '\u1000' and <= '\u109F' or >= '\u1780' and <= '\u17FF' or >= '\u2E80' and < '\uAC00' or >= '\uF900';

    private static readonly char[] Marks = [' ', '.', ',', '!', '?', ';', ':', '…', '-', '–', '—'];

    private static bool IsMark(string left, string right)
    {
        var (begins, ends) = (left.Length == 0 || Marks.Contains(left[^1]), right.Length == 0 || Marks.Contains(right[0]));
        // Said with a pause on both sides, it is a mark whatever stands around it.
        if (begins && ends) return true;
        return (begins || !WordsBefore().IsMatch(left)) && (ends || !WordsAfter().IsMatch(right));
    }

    private static void Add(StringBuilder all, string part, bool ends)
    {
        part = part.TrimStart();
        // "Milk, new line, eggs": the comma is only the pause. After "Dear Sam" it is meant.
        if (ends && !Greeting().IsMatch(part)) part = part.TrimEnd(' ', ',', ';', '-', '–', '—');
        if (part.Length == 0) return;
        // The owner's own words keep their letters: "iPhone", "eBay".
        var first = First().Match(part).Value;
        all.Append(first.Any(char.IsUpper) ? part : char.ToUpperInvariant(part[0]) + part[1..]);
    }

    [GeneratedRegex(@"(?<![\p{L}\p{N}'’-])new[ -]?(?:line|(?<p>paragraph))(?![\p{L}\p{N}'’-])", RegexOptions.IgnoreCase)] private static partial Regex Mark();
    [GeneratedRegex(@"\b(?:an?|the|this|that|each|every|another|one|any|no|some|our|my|your|his|her|their|its|first|second|next|last|whole|entire|brand|per|add|insert|start|begin|open|launch|type|press|create|make|say|says|said|word|words)$", RegexOptions.IgnoreCase)] private static partial Regex WordsBefore();
    [GeneratedRegex(@"^(?:of|is|was|will|has|had|items?|managers?|breaks?|characters?)\b", RegexOptions.IgnoreCase)] private static partial Regex WordsAfter();
    [GeneratedRegex(@"^(?:(?:dear|hi|hello|hey|good (?:morning|afternoon|evening))(?: [\w.'’-]+){0,3}|(?:(?:kind|best|warm) )?(?:regards|wishes)|best|sincerely|yours(?: (?:truly|sincerely))?|thanks|thank you|cheers|love),$", RegexOptions.IgnoreCase)] private static partial Regex Greeting();
    [GeneratedRegex(@"^[\p{L}\p{N}'’]+")] private static partial Regex First();
    // Not "9 a.m." and nothing with a line break or a second sentence.
    [GeneratedRegex(@"^[^\s.!?]+(?: [^\s.!?]+){0,2}\.\z")] private static partial Regex Short();
}
