using System.Text.RegularExpressions;

namespace Cue.Core.Voice;

/// <summary>Tidies what the recogniser wrote. Only repairs that are safe for any request: it never guesses at meaning.</summary>
public static partial class HeardText
{
    /// <param name="sure">False when hardly any voice was heard. Then a lone "Yeah." or "Okay." is the model filling silence, not the owner.</param>
    public static string Clean(string raw, bool sure = true)
    {
        var s = Space().Replace(Bracketed().Replace(raw, " "), " ").Trim();
        if (s.Length == 0) return "";
        s = Fillers().Replace(s, m => m.Groups["end"].Value is "." or "?" or "!" && m.Index > 0 ? m.Groups["end"].Value + " " : " ");
        s = Stutter().Replace(s, "$1");
        s = s.Replace("per cent", "percent", StringComparison.OrdinalIgnoreCase);
        s = SplitDay().Replace(s, "$1$2");
        s = GluedSign().Replace(s, " $0");
        s = DottedTime().Replace(s, "$1:$2");
        s = SpaceBefore().Replace(s, "$1");
        s = Doubled().Replace(s, "$1");
        s = Space().Replace(s, " ").Trim(' ', ',', ';', '-');
        if (!s.Any(char.IsLetterOrDigit)) return "";
        if (!sure && Empty().IsMatch(s)) return "";
        return char.ToUpperInvariant(s[0]) + s[1..];
    }

    /// <param name="voicedMs">How long a voice was heard. Less than 200 ms is no sentence, but a quick "no" to a question of Cue is that short.</param>
    public static string Clean(string raw, double voicedMs) => Clean(raw, voicedMs >= 200 || voicedMs >= 90 && Quick().IsMatch(raw.Trim()));

    /// <summary>A lone "Yeah." or "Okay.": what the recogniser makes of a cough, and what people say to each other all day.</summary>
    public static bool SaysNothing(string words) => !words.Any(char.IsLetterOrDigit) || Empty().IsMatch(words.Trim());

    /// <summary>Puts the parts of a long take together. A full stop that only marks the cut goes away when the sentence goes on.</summary>
    public static string Join(string a, string b)
    {
        if (a.Length == 0) return b;
        if (b.Length == 0) return a;
        var first = b.Split(' ', 2)[0].Trim(',', '.', '?', '!');
        var goesOn = GoesOn.Contains(first);
        if (a[^1] == '.' && goesOn) a = a[..^1];
        // Every part begins with a capital letter, also in the middle of a sentence. Names keep theirs.
        if (a[^1] is not ('.' or '!' or '?') && (goesOn || Small.Contains(first))) b = char.ToLowerInvariant(b[0]) + b[1..];
        return a + " " + b;
    }

    /// <summary>A word that is written small in the middle of a sentence, whatever it is about.</summary>
    internal static bool InSentence(string word) => GoesOn.Contains(word) || Small.Contains(word);

    /// <summary>The words want more to come: "what's the weather in", "open Spotify and". Hands-free waits longer then.</summary>
    public static bool Unfinished(string words)
    {
        var s = words.AsSpan().TrimEnd(" .,?!…-");
        if (s.IsEmpty) return false;
        var last = s[(s.LastIndexOf(' ') + 1)..].ToString();
        return WantsMore.Contains(last) && !Whole().IsMatch(s);
    }

    private static readonly HashSet<string> GoesOn = new(StringComparer.OrdinalIgnoreCase)
    {
        "and", "or", "but", "to", "of", "in", "on", "at", "for", "with", "from", "that", "which", "who", "because", "so", "then", "until", "when", "where", "as", "than", "by", "into",
    };

    /// <summary>These also begin a sentence, so a full stop before them stays.</summary>
    private static readonly HashSet<string> Small = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "a", "an", "my", "your", "his", "her", "its", "our", "their", "this", "these", "those", "it", "we", "you", "he", "she", "they", "is", "are", "was", "were", "not", "if", "after", "before", "while", "about",
    };

    // Not here: words that also end a request, such as "summarize this", "close that" and "please".
    private static readonly HashSet<string> WantsMore = new(StringComparer.OrdinalIgnoreCase)
    {
        "and", "or", "but", "to", "of", "in", "at", "for", "with", "from", "the", "a", "an", "my", "your", "his", "her", "their", "our", "is", "are",
        "which", "because", "then", "until", "as", "than", "by", "into", "about", "called", "named", "says", "saying", "uh", "um",
        "what's", "it's", "i'm", "between", "if", "some", "very",
    };

    [GeneratedRegex(@"\b(?:zoom|sign|log|come|fill|plug|turn|tune) in$", RegexOptions.IgnoreCase)] private static partial Regex Whole();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();
    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\)|<[^>]*>|\*[^*]*\*|♪")] private static partial Regex Bracketed();
    // "Um, open Spotify", "open, uh, Spotify". Mm-hmm in the middle of a request is never meant.
    [GeneratedRegex(@"(?<![\w'-])(?:u+m+|u+h+m*|e+r+m+|h+m+|m+h*m+(?:-?h+m+)*|mhm|mm-hmm|uh-huh)(?![\w'-])\s*(?<end>[,.!?…-]*)\s*", RegexOptions.IgnoreCase)] private static partial Regex Fillers();
    // Only small words: "bye bye", "very very" and "Duran Duran" are real.
    [GeneratedRegex(@"\b(the|a|an|to|in|on|and|my|is|i|it|of|for|with|open|can you|what's)(?:,? \1\b)+", RegexOptions.IgnoreCase)] private static partial Regex Stutter();
    [GeneratedRegex(@"\b(to) (morrow|night)\b", RegexOptions.IgnoreCase)] private static partial Regex SplitDay();
    // "It costs$20" is how the recogniser writes amounts.
    [GeneratedRegex(@"(?<=\p{L})[$€£](?=\d)")] private static partial Regex GluedSign();
    // "Remind me at 5.30": a time when "at" or "until" stands before it or am/pm behind.
    [GeneratedRegex(@"(?<=\b(?:at|until|till|by|before|after|around|from) )(\d{1,2})\.([0-5]\d)(?![\d%]|\.\d)|(?<![\d.])(?<1>\d{1,2})\.(?<2>[0-5]\d)(?= ?[ap]\.?m\b)", RegexOptions.IgnoreCase)] private static partial Regex DottedTime();
    [GeneratedRegex(@"^(?:yes|yep|no|nope|nah|stop)[\s.,!]*$", RegexOptions.IgnoreCase)] private static partial Regex Quick();
    [GeneratedRegex(@"\s+([,.!?;:])")] private static partial Regex SpaceBefore();
    [GeneratedRegex(@"([,.!?])(?:\s*[,.])+(?=\s|$)")] private static partial Regex Doubled();
    [GeneratedRegex(@"^(?:yeah|yep|yes|okay|ok|oh|ah|no|so|right|you|thank you|thanks|bye|hi|hey|hello|the|i|and|it|what|huh|well)[\s.,!?]*$", RegexOptions.IgnoreCase)] private static partial Regex Empty();
}
