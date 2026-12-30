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
        s = Millimeters().Replace(s, " ");
        s = Fumbles.Ease(s);
        s = Fillers().Replace(s, m => Fumbles.Named(s, m.Index) ? m.Value : m.Groups["end"].Value is "." or "?" or "!" && m.Index > 0 ? m.Groups["end"].Value + " " : " ");
        s = SplitDay().Replace(s, "$1$2$3$4");
        s = Unstutter(s);
        s = PerCent().Replace(s, "percent");
        s = GluedSign().Replace(s, " $0");
        s = DottedTime().Replace(s, m => IsTime(m, s) ? m.Groups["h"].Value + ":" + m.Groups["m"].Value + (m.Groups["to"].Success ? m.Groups["to"].Value + m.Groups["h2"].Value + ":" + m.Groups["m2"].Value : "") : m.Value);
        s = SpaceBefore().Replace(s, "$1");
        s = Doubled().Replace(s, "$1");
        s = Space().Replace(s, " ").TrimEnd(' ', ',', ';', '-').TrimStart(' ', ',', ';');
        if (s.Length > 1 && s[0] == '-' && !char.IsAsciiDigit(s[1])) s = s.TrimStart('-', ' ', ',', ';');
        if (!s.Any(char.IsLetterOrDigit)) return "";
        if (!sure && Empty().IsMatch(s)) return "";
        // "iPhone" and "eBay" are written like that.
        return s.Length > 1 && char.IsUpper(s[1]) ? s : char.ToUpperInvariant(s[0]) + s[1..];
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
        // "IT", "US" and "OR" are names, not small words. And the full stop of "5 p.m." belongs to it.
        if (first.Length > 1 && first.All(char.IsUpper)) return a + " " + b;
        var abbreviated = Abbreviated().IsMatch(a);
        if (a[^1] == '.' && goesOn && !abbreviated) a = a.TrimEnd('.');
        if (a.Length == 0) return b;
        // Every part begins with a capital letter, also in the middle of a sentence. Names keep theirs.
        if (a[^1] is not ('.' or '!' or '?') && (goesOn || Small.Contains(first)) || goesOn && abbreviated) b = char.ToLowerInvariant(b[0]) + b[1..];
        return a + " " + b;
    }

    /// <summary>The part of the sentence before this place.</summary>
    private static string Before(string s, int at) => s[(SentenceEnd().Matches(s[..at]) is { Count: > 0 } ends ? ends[^1].Index + 1 : 0)..at];

    /// <summary>
    /// "At 5.30" is a time or a number, and only the words around it tell. Left alone in doubt: Claude understands "at 5.30" too, but
    /// a line spacing of "1:15" is wrong for good.
    /// </summary>
    private static bool IsTime(Match m, string s)
    {
        var after = s[(m.Index + m.Length)..];
        if (HalfDay().IsMatch(after)) return true;
        if (GoesOnFromTime().IsMatch(s[..m.Index])) return true;
        if (!m.Groups["word"].Success || CountedBehind().IsMatch(after)) return false;
        var before = Before(s, m.Index);
        if (Measured().IsMatch(before)) return false;
        return m.Groups["word"].Value.ToLowerInvariant() is "until" or "till" || Dated().IsMatch(before) || DayBehind().IsMatch(after);
    }

    /// <summary>"The the report": a small word that was said twice, once.</summary>
    internal static string Unstutter(string s) => Stutter().Replace(s, m => MeantTwice(m, s) ? m.Value : m.Groups[1].Value);

    /// <summary>"Turn it on on Friday", "log in in Chrome", "if you see it, it should be closed": said twice and meant twice.</summary>
    private static bool MeantTwice(Match m, string s)
    {
        var before = Before(s, m.Index);
        var comma = m.Value.Contains(',');
        return m.Groups[1].Value.ToLowerInvariant() switch
        {
            "in" or "on" => comma || Particle().IsMatch(before),
            "it" => before.Trim(' ', ',').Length > 0 && (comma || !Opens().IsMatch(before)),
            "is" => comma || AskedInside().IsMatch(before),
            // "Vitamin A a day".
            "a" => m.Value[0] == 'A' && before.Trim().Length > 0,
            _ => false,
        };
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
    // Signs of the recogniser, all with a word in them: "(617) 555-0123" and "5 * 3 * 2" are the owner's.
    [GeneratedRegex(@"\[[^\]]*\]|\((?=[^)]*\p{L})[^)]*\)|</?[\p{L}|][^>]*>|\*\p{L}[^*\d]*\*|♪")] private static partial Regex Bracketed();
    // "Um, open Spotify", "open, uh, Spotify". Mm-hmm in the middle of a request is never meant. In capitals it is a name: "the UM website".
    [GeneratedRegex(@"(?<![\w'-])(?!(?-i:[A-Z]{2,}\b))(?:u+m+|u+h+m*|e+r+m+|h+m+|m{3,}|m+h+m+(?:-?h+m+)*|mm(?:-?h+m+)+|uh-huh)(?![\w'-])\s*(?<end>[,.!?…-]*)\s*", RegexOptions.IgnoreCase)] private static partial Regex Fillers();
    // Two m's alone are millimeters as well: a filler only as a sentence of its own, at the start, or between two commas that part no units.
    [GeneratedRegex(@"(?:^|(?<=[.!?] ))(?:Mm|mm)(?:[,.!?…-]+(?:\s+|$)|$|\s+(?!to\b|in\b|is\b|or\b|and\b|into\b|per\b|of\b|on\b))|(?<=[\p{L}]{3,}, )(?<!\b(?:inch|inches|\w*met(?:er|re)s?|feet|yards?|units?), )mm,\s(?!and\b|or\b|cm\b|km\b|in\b|inch)")] private static partial Regex Millimeters();
    // Only small words: "bye bye", "very very" and "Duran Duran" are real. So are "The The" and "Open Open Table", and "add it to to-do".
    [GeneratedRegex(@"(?<![\w'-])(the|a|an|to|in|on|and|my|is|i|it|of|for|with|open|can you|what's)(?:,? (?-i:(?=[a-z]|I\b))\1(?![\w-]|'(?!m\b|ll\b|ve\b|d\b)))+", RegexOptions.IgnoreCase)] private static partial Regex Stutter();
    [GeneratedRegex(@"\b(?:turn|switch|put|keep|leav|mov|try)\w*(?: \S+){0,4} $|\b(?:log|sign|check|zoom|plug|tun|carry|hold)\w*(?: (?:it|me|him|her|them|us|that|this))? $", RegexOptions.IgnoreCase)] private static partial Regex Particle();
    [GeneratedRegex(@"\b(?:and|or|but|if|that|when|because|is|does|did|can|could|will|would|should|think|so|then)[ ,]*$", RegexOptions.IgnoreCase)] private static partial Regex Opens();
    // "Show me what the problem is is ...", but not "what is is the time".
    [GeneratedRegex(@"\b(?:what|who|where|when|why|how|which)\b,? \S.*\s$", RegexOptions.IgnoreCase)] private static partial Regex AskedInside();
    [GeneratedRegex(@"\bper cent\b", RegexOptions.IgnoreCase)] private static partial Regex PerCent();
    // "Morrow" is a name. "To night" is a day at the end of a phrase or before a word that goes on from a day, but "switch to night mode" and
    // "set the theme to night" are not about today.
    [GeneratedRegex(@"\b([Tt]o) (morrow)\b|(?<!\b(?i:set|switch|change|turn|go|skip|move|listen|compar\w*|from|day|dusk|evening|next|close|similar)\b[^.!?;]*)\b([Tt]o) (night)\b(?=[.,!?;]|$| (?:at (?:\d|noon|midnight|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|half|quarter)|in|after|before|around|until|till|please|to)\b)")] private static partial Regex SplitDay();
    // "It costs$20" is how the recogniser writes amounts.
    [GeneratedRegex(@"(?<=\p{L})[$€£](?=\d)")] private static partial Regex GluedSign();
    // "Remind me at 5.30", "from 5.30 to 6.15", "12.45 pm". Whether it is a time, IsTime decides.
    [GeneratedRegex(@"(?:(?<=\b(?<word>at|until|till|by|before|after|around|from|between) )|(?<![\w.$€£+-]))(?<h>[1-9]|0[1-9]|1\d|2[0-3]|00)\.(?<m>[0-5]\d)(?![\d%]|\.\d)(?:(?<to> (?:to|until|till|and|or) )(?<h2>[1-9]|0[1-9]|1\d|2[0-3]|00)\.(?<m2>[0-5]\d)(?![\d%]|\.\d))?", RegexOptions.IgnoreCase)] private static partial Regex DottedTime();
    [GeneratedRegex(@"^ ?[ap]\.?m\b", RegexOptions.IgnoreCase)] private static partial Regex HalfDay();
    // "5.30 pm to 6.15".
    [GeneratedRegex(@"\d[.:][0-5]\d ?[ap]\.?m\.? (?:to|until|till|and|or) $", RegexOptions.IgnoreCase)] private static partial Regex GoesOnFromTime();
    [GeneratedRegex(@"[.!?;](?=\s)")] private static partial Regex SentenceEnd();
    // A number that something counts: "at 1.25 times", "by 2.50 dollars".
    [GeneratedRegex(@"^ ?(?:x\b|times\b|percent|points?\b|pt\b|px\b|pixels?|inch|inches|in\.|cm\b|mm\b|centi|milli|met(?:er|re)|feet|foot|yards?\b|miles?\b|kilo|km\b|kg\b|pounds?\b|ounces?\b|dollars?\b|bucks\b|euros?\b|cents\b|degrees?\b|hours?\b|minutes?\b|seconds?\b|gigs?\b|giga|mega|liters?\b|cups?\b|(?:line )?spacing\b|speed\b|zoom\b|scale\b|a (?:share|piece|gallon|pound)\b|each\b|per\b|[=+*/])", RegexOptions.IgnoreCase)] private static partial Regex CountedBehind();
    // What takes a number, not a time.
    [GeneratedRegex(@"\b(?:multipl\w+|divid\w+|rais\w+|lower\w*|increas\w+|decreas\w+|reduc\w+|subtract\w*|scal\w+|grow\w*|grew|boost\w*|shrink\w*|shift(?:ed)? it|nudg\w+|turn\w* (?:\S+ ){0,3}(?:up|down)|(?:up|down|off|over|rises?|rose|falls?|fell|drops?|dropped|gain\w*) by|round\w*|(?:line )?spacing|margins?|padding|width|height|size|zoom\w*|speed\w*|playback|volume|brightness|opacity|ratio|rates?|interest|scores?|gpa|grades?|average|value\w*|pric\w+|costs?|shares?|stocks?|trad(?:e|es|ed|ing)|odds|version|weigh\w*|balance|total|factor|multiplier|number|cell|column|percent\w*|dollars?|euros?)\b", RegexOptions.IgnoreCase)] private static partial Regex Measured();
    // What has a time.
    [GeneratedRegex(@"\b(?:remind\w*|wake|alarm|meet(?:ing|ings|s)?|calls?|appointments?|schedul\w*|reschedul\w*|calendar|events?|invit\w+|reserv\w+|booking|book (?:a|an|the|me|us|my|dinner|lunch)|table for|breakfast|brunch|lunch|dinner|supper|leav(?:e|es|ing)|arriv\w+|departs?|flights?|trains?|bus|movies?|shows?|games?|match|concert|class(?:es)?|lessons?|lectures?|exam|part(?:y|ies)|gym|practice|church|school|interview|session|doctor|dentist|see you|pick (?:\S+ ){0,2}up|be (?:there|here|home|back|ready|done)|get (?:there|here|home|up|back)|come over|due|free|busy|available|opens|closes|send|sent|today|tomorrow|tonight|noon|midnight|morning|afternoon|evening|monday|tuesday|wednesday|thursday|friday|saturday|sunday|january|february|march|april|june|july|august|september|october|november|december|do not disturb|sleep|shut ?down|restart|sun(?:rise|set))\b", RegexOptions.IgnoreCase)] private static partial Regex Dated();
    [GeneratedRegex(@"^,? (?:today|tomorrow|tonight|sharp|in the (?:morning|afternoon|evening)|at night|(?:on |this |next )?(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday))\b", RegexOptions.IgnoreCase)] private static partial Regex DayBehind();
    [GeneratedRegex(@"^(?:yes|yep|no|nope|nah|stop)[\s.,!]*$", RegexOptions.IgnoreCase)] private static partial Regex Quick();
    // Not in ".env", ".NET" and ".5".
    [GeneratedRegex(@"\s+([,.!?;:]+)(?=\s|$|[""')])")] private static partial Regex SpaceBefore();
    // The comma in "at 5 p.m., call mom" stays.
    [GeneratedRegex(@"(?!(?<=\.\p{L}|\b(?:etc|inc|ltd|co|corp|jr|sr))\.,\s)([,.!?])(?:\s*[,.])+(?=\s|$)", RegexOptions.IgnoreCase)] private static partial Regex Doubled();
    [GeneratedRegex(@"\.\p{L}\.$|\b(?:etc|inc|jr|sr)\.$", RegexOptions.IgnoreCase)] private static partial Regex Abbreviated();
    [GeneratedRegex(@"^(?:yeah|yep|yes|okay|ok|oh|ah|no|so|right|you|thank you|thanks|bye|hi|hey|hello|the|i|and|it|what|huh|well)[\s.,!?]*$", RegexOptions.IgnoreCase)] private static partial Regex Empty();
}
