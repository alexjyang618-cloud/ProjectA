using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Voice;

/// <summary>
/// "Hello comma world": the recogniser writes a mark that was said as the word it is. It becomes the sign only where the word cannot be
/// meant as a word. A comma that somebody talks about has an "a", a "the" or a "that" before it, a comma that is meant has none.
/// In doubt the word stays: a word too many is easier to see than one that is missing.
/// </summary>
/// <remarks>
/// "Dash" is left out: "run, dash, jump" and "a dash of salt" look the same as the sign. "Colon" counts only behind what announces a list,
/// and "period" only behind a word that no period is named after ("there period", but not "trial period").
/// </remarks>
internal static partial class SpokenMarks
{
    private sealed record Mark(int At, int End, string Name, bool Pause, bool Ends, string Before, string After);

    public static string Write(string heard)
    {
        var found = Name().Matches(heard);
        // "Two commas and a question mark", "a comma splice": then the marks are what it is about.
        if (found.Count == 0 || Talk().IsMatch(heard)) return heard;
        var marks = found.Select(m => Of(m, heard)).ToList();
        var signs = new Dictionary<Mark, string>();
        foreach (var m in marks) if (Sign(m) is { } sign) signs[m] = sign;
        Pair(marks, signs, "open quote", "close quote", "\"", "\"");
        Pair(marks, signs, "open paren", "close paren", "(", ")");
        // Whoever says one mark says the others too, and then "period" is hardly ever an age.
        var says = signs.Count > 0;
        foreach (var m in marks) if (m.Name is "period" or "full stop" && Stops(m, says)) signs[m] = ".";
        return signs.Count == 0 ? heard : Put(heard, [.. signs.OrderBy(s => s.Key.At).Select(s => (s.Key, s.Value))]);
    }

    private static Mark Of(Match m, string s)
    {
        var (before, after) = (s[..m.Index].TrimEnd(), s[(m.Index + m.Length)..]);
        var name = m.Value.ToLowerInvariant().Replace("semi-colon", "semicolon");
        if (name.StartsWith("open p", StringComparison.Ordinal)) name = "open paren";
        else if (name.StartsWith("close p", StringComparison.Ordinal)) name = "close paren";
        else name = name.Replace("quotes", "quote").Replace("exclamation point", "exclamation mark");
        var ends = after.TrimStart() is not [var first, ..] || ".,!?;:…".Contains(first) || NewLine().IsMatch(after);
        return new(m.Index, m.Index + m.Length, name, before.Length > 0 && ".,!?;:…".Contains(before[^1]), ends, before, after);
    }

    /// <summary>The sign for a mark that stands alone, or null when it may be a word.</summary>
    private static string? Sign(Mark m)
    {
        // There is nothing before it that it could belong to.
        if (!m.Before.Any(char.IsLetterOrDigit) || Listed().IsMatch(m.After) || ListedBefore().IsMatch(m.Before)) return null;
        // "He said comma open quote ..." is how a quotation is dictated.
        var named = Named().IsMatch(m.Before) && !(OpensQuote().IsMatch(m.After) && Said().IsMatch(m.Before));
        switch (m.Name)
        {
            case "comma" or "semicolon": return named || Thing().IsMatch(m.After) ? null : m.Name == "comma" ? "," : ";";
            // "Who is this for question mark": in a question any word may be the last, but "what is that question mark" is about one.
            case "question mark": return (m.Ends && Question().IsMatch(m.Before) ? One().IsMatch(m.Before) : named) || Thing().IsMatch(m.After) || Seen().IsMatch(m.After) ? null : "?";
            case "exclamation mark": return named || Thing().IsMatch(m.After) || Seen().IsMatch(m.After) ? null : "!";
            case "hyphen": return named || m.Ends && !Joined().IsMatch(m.After) || !char.IsLetterOrDigit(m.Before[^1]) && m.Before[^1] != ',' || !Joined().IsMatch(m.After) || Thing().IsMatch(m.After) || Between().IsMatch(m.After) ? null : "-";
            case "colon": return !Announces().IsMatch(m.Before) || Body().IsMatch(m.Before) || Body().IsMatch(m.After) || Of().IsMatch(m.Before) && !m.Ends ? null : ":";
            default: return null;
        }
    }

    /// <summary>"I will be there at six period" ends a sentence. "We are in the trial period" and "I won't go, period." do not.</summary>
    /// <param name="says">Other marks were said in this dictation.</param>
    private static bool Stops(Mark m, bool says)
    {
        if (!m.Before.Any(char.IsLetterOrDigit) || Listed().IsMatch(m.After) || ListedBefore().IsMatch(m.Before)) return false;
        if (m.Pause && !says) return false;
        if (m.Name == "full stop") return !Named().IsMatch(m.Before) && !Halts().IsMatch(m.Before) && !Thing().IsMatch(m.After);
        if (!m.Ends && !Capital().IsMatch(m.After)) return false;
        return Closed().IsMatch(m.Before) || says && !Named().IsMatch(m.Before) && !Determined().IsMatch(m.Before) && !Spell().IsMatch(m.Before);
    }

    /// <summary>One without the other is no quotation: "open quote 1234 in Salesforce".</summary>
    private static void Pair(List<Mark> marks, Dictionary<Mark, string> signs, string opens, string closes, string open, string close)
    {
        Mark? first = null;
        foreach (var m in marks)
        {
            if (m.Name == opens) first = Thing(m) ? null : m;
            else if (m.Name == closes && first is { } f)
            {
                first = null;
                if (Thing(m) || m.At <= f.End || !m.Before[f.End..].Any(char.IsLetterOrDigit)) continue;
                (signs[f], signs[m]) = (open, close);
            }
        }
        // "An open quote", and "open quote for Miller", which is an order at work.
        static bool Thing(Mark m) => One().IsMatch(m.Before) || m.Name.EndsWith("quote", StringComparison.Ordinal) && Asked().IsMatch(m.After);
    }

    private static string Put(string s, List<(Mark Mark, string Sign)> signs)
    {
        var all = new StringBuilder();
        var at = 0;
        var (space, upper, lower) = (false, false, false);
        void Add(string part)
        {
            if (part.Length == 0) return;
            if (space && part[0] != ' ') all.Append(' ');
            var first = First().Match(part).Value;
            if (upper && first.Length > 0 && !first.Any(char.IsUpper)) part = char.ToUpperInvariant(part[0]) + part[1..];
            // The recogniser began a sentence there, because of the pause.
            if (lower && first.Length > 1 && !first.Skip(1).Any(char.IsUpper) && HeardText.InSentence(first)) part = char.ToLowerInvariant(part[0]) + part[1..];
            all.Append(part);
            space = upper = lower = false;
        }
        foreach (var (mark, sign) in signs)
        {
            Add(s[at..mark.At].TrimEnd());
            at = mark.End;
            if (sign is "(" || sign is "\"" && mark.Name == "open quote")
            {
                if (sign == "(") Trim(" ,");
                if (all.Length > 0 && all[^1] is not ('(' or '"')) all.Append(' ');
                all.Append(sign);
                space = false;
                at = Past(s, at, " ,");
                continue;
            }
            if (sign is ")" or "\"")
            {
                Trim(" ,");
                all.Append(sign);
                at = Past(s, at, " ,");
                space = at < s.Length && !".!?;:".Contains(s[at]);
                continue;
            }
            Trim(" ,;:-–—");
            // The full stop of "5 p.m." belongs to it.
            var letters = Letters().IsMatch(all.ToString());
            if (sign == "." && all.Length > 0 && (letters || all[^1] is '?' or '!')) { }
            else { if (!letters) Trim(".!?"); all.Append(sign); }
            at = Past(s, at, " .,!?;:…");
            (space, upper, lower) = (sign != "-", sign is "." or "?" or "!", sign is "," or ";");
        }
        Add(s[at..]);
        return all.ToString();

        void Trim(string signs) { while (all.Length > 0 && signs.Contains(all[^1])) all.Length--; }
    }

    /// <summary>Over the signs the recogniser put behind the word. The point of ".5" is none of them.</summary>
    private static int Past(string s, int at, string signs)
    {
        while (at < s.Length && signs.Contains(s[at]) && (s[at] == ' ' || at + 1 == s.Length || !char.IsLetterOrDigit(s[at + 1]))) at++;
        return at;
    }

    private const string Names = @"(?:comma|semi-?colon|colon|period|full stop|hyphen|dash|question mark|exclamation (?:mark|point))";
    private const string Ones = @"an?|the|this|that|these|those|each|every|another|any|no|some|our|my|your|his|her|their|its|first|second|third|next|last|extra|missing|single|double|trailing|leading|whole|one|two";

    [GeneratedRegex(@"(?<![\p{L}\p{N}'’-])(?:comma|semi-?colon|colon|period|full stop|hyphen|question mark|exclamation (?:mark|point)|(?:open|close) (?:quotes?|paren(?:thes[ie]s)?))(?![\p{L}\p{N}'’-])", RegexOptions.IgnoreCase)] private static partial Regex Name();
    [GeneratedRegex(@"\b(?:punctuat\w*|splices?|separated|separators?|delimit\w*|symbols?|characters?|keyboards?|grammar\w*|typos?|syntax|apostrophes?|brackets?|commas|periods|colons|semi-?colons|hyphens|hyphenat\w*|full stops|dashes|question marks|exclamation (?:marks|points))\b", RegexOptions.IgnoreCase)] private static partial Regex Talk();
    /// <summary>Another mark right behind it, "a period, comma or semicolon": a list of them.</summary>
    [GeneratedRegex(@"^[ ,]*(?:(?:and|or|not) )?(?:(?:an?|the) )?" + Names + @"\b", RegexOptions.IgnoreCase)] private static partial Regex Listed();
    [GeneratedRegex(@"\b" + Names + @",?(?: (?:and|or|not))?(?: (?:an?|the))?$", RegexOptions.IgnoreCase)] private static partial Regex ListedBefore();
    /// <summary>What stands before the name of a mark when it is a word. Some of these can also end a phrase ("I did this comma and"), and then the word stays too.</summary>
    [GeneratedRegex(@"\b(?:" + Ones + @"|small|little|big|huge|large|giant|red|bold|inverted|upside[- ]down|oxford|serial|with|without|by|of|for|as|like|is|was|are|were|be|has|have|had|needs?|needed|uses?|used|using|add|added|puts?|insert|inserted|types?|typed|press|pressed|hit|says?|said|saying|writes?|wrote|deleted?|removed?|forgot|forget|replaced?|changed?|called|named|words?|and|or|not|than|versus|vs|plus|to|in|into|on|from|between|before|after)$", RegexOptions.IgnoreCase)] private static partial Regex Named();
    [GeneratedRegex(@"\b(?:" + Ones + @")(?: (?:small|little|big|huge|large|giant|red|blue|black|white|bold|inverted|whole))?$", RegexOptions.IgnoreCase)] private static partial Regex One();
    [GeneratedRegex(@"\b(?:says?|said|asks?|asked|wrote|writes|replied|shouted|added)$", RegexOptions.IgnoreCase)] private static partial Regex Said();
    [GeneratedRegex(@"^[ ,]*open quotes?\b", RegexOptions.IgnoreCase)] private static partial Regex OpensQuote();
    [GeneratedRegex(@"^ (?:keys?|signs?|splices?|buttons?|icons?|emojis?|shaped|placement|usage|operator|rules?|butterfly|is|was|goes|means)\b", RegexOptions.IgnoreCase)] private static partial Regex Thing();
    [GeneratedRegex(@"^ (?:over|on|at|in|next|above|beside|behind|under|hang\w*|appears?|pops?|shows?)\b", RegexOptions.IgnoreCase)] private static partial Regex Seen();
    [GeneratedRegex(@"(?:^|[.!?;,] |\b(?:and|but|so|or) )(?:who|whom|whose|what|when|where|why|how|which|is|are|am|was|were|do|does|did|can|could|will|would|should|shall|may|have|has|had)(?:['’]\w+)? [^.!?]*$", RegexOptions.IgnoreCase)] private static partial Regex Question();
    [GeneratedRegex(@"^,? [\p{L}\p{N}]")] private static partial Regex Joined();
    [GeneratedRegex(@"^,? (?:between|in|and|or|if|when)\b", RegexOptions.IgnoreCase)] private static partial Regex Between();
    // "Here is the list colon", "as follows colon".
    [GeneratedRegex(@"\b(?:follows|following|list|steps|items|note|notes|subject|agenda|examples?|reasons|options|ingredients|questions|points|topics|attention|reminder|summary|to-?do),?$", RegexOptions.IgnoreCase)] private static partial Regex Announces();
    // "The following colon surgery": only with a pause behind it.
    [GeneratedRegex(@"\b(?:following|examples?),?$", RegexOptions.IgnoreCase)] private static partial Regex Of();
    [GeneratedRegex(@"\b(?:cancers?|polyps?|cleans\w*|health|surger\w*|screenings?|resections?|tumou?rs?|biops\w*|infections?|lungs?|livers?|breasts?|rectum|rectal|stomach|bowels?|intestin\w*|kidneys?|prostate|patients?|doctors?|disease|organs?|colonoscop\w*)\b", RegexOptions.IgnoreCase)] private static partial Regex Body();
    [GeneratedRegex(@"\b(?:complete|dead|sudden|abrupt|grinding|absolute|final|near|full)$", RegexOptions.IgnoreCase)] private static partial Regex Halts();
    [GeneratedRegex(@"^ (?:\p{Lu}|I\b)")] private static partial Regex Capital();
    // No period is named after these.
    [GeneratedRegex(@"\b(?:it|him|them|me|us|you|there|here|again|too|together|well|done|gone|finished|ready|today|tomorrow|tonight|yesterday|soon|already|anymore|thanks|(?:at|by|until|till|before|after|around) (?:\d{1,2}(?::\d\d)?|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|noon|midnight)|(?:on|by|until|till|before|after) (?:mon|tues|wednes|thurs|fri|satur|sun)day)$", RegexOptions.IgnoreCase)] private static partial Regex Closed();
    // "The whole class", "your free trial": what comes next can be a period.
    [GeneratedRegex(@"\b(?:" + Ones + @")(?: (?!(?:at|by|until|till|on|in|to|is|are|was|were|for|with|and|or|but|will|has|have|had)\b)[\p{L}\p{N}'’-]+){1,3}$", RegexOptions.IgnoreCase)] private static partial Regex Determined();
    [GeneratedRegex(@"(?:\b(?:trial|grace|class|time|free|waiting|notice|rest|pay|payment|billing|reporting|lunch|study|cooling|transition|holding|probation\w*|exam|holiday|test|growth|warranty|return|refund|review|incubation|recovery|gestation|war|interim|quiet|peak|sales|contract|lease|menstrual|late|early|long|short|brief|later|\w+(?:an|ic|ous|al|ing|ary)|\p{N}+(?:st|nd|rd|th)|[a-z]+th)|(?-i:\p{Lu}\p{Ll}+))$", RegexOptions.IgnoreCase)] private static partial Regex Spell();
    [GeneratedRegex(@"^,? (?:for|from|number|to|of|on|in|requests?|\d+)\b", RegexOptions.IgnoreCase)] private static partial Regex Asked();
    [GeneratedRegex(@"^ *new[ -]?(?:line|paragraph)\b", RegexOptions.IgnoreCase)] private static partial Regex NewLine();
    [GeneratedRegex(@"^[\p{L}\p{N}'’]+")] private static partial Regex First();
    [GeneratedRegex(@"\.\p{L}\.$")] private static partial Regex Letters();
}
