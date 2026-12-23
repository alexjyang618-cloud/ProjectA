using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Voice;

/// <summary>
/// Turns text that was written to be read into text that sounds right: no Markdown, symbols and numbers as words, web
/// addresses and paths by their name. Both voices get the same text, so neither has to guess.
/// </summary>
public static partial class SpokenText
{
    public static string For(string text)
    {
        var s = text.Replace('\u00A0', ' ').Replace('\u202F', ' ').Replace('’', '\'').Replace('‘', '\'').Replace("\r", "");
        s = CodeBlock().Replace(s, " ");
        s = MdLink().Replace(s, "$1");
        s = Email().Replace(s, m => Address(m.Groups[1].Value) + " at " + Address(m.Groups[2].Value));
        s = Web().Replace(s, m => Address(m.Groups["host"].Value) + (m.Value.Length > 0 && m.Value[^1] is '.' or ',' ? m.Value[^1] : ""));
        s = PathLike().Replace(s, m => m.Groups["name"].Value);
        s = Bullet().Replace(s, "");
        s = MdMarks().Replace(s, "");
        // Every line is its own sentence, so a list does not run together.
        s = string.Join(' ', s.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(l => ".!?:;,".Contains(l[^1]) ? l : l + "."));
        s = Dates(s);
        s = Times(s);
        s = Money(s);
        s = Units(s);
        s = Numbers(s);
        s = Short(s);
        s = Symbols(s);
        s = Unspoken(s);
        s = LoosePoint().Replace(Space().Replace(s, " "), "$1").Trim();
        return s.Any(char.IsLetterOrDigit) ? s : "";
    }

    /// <summary>
    /// Pieces for a voice that makes sound piece by piece: whole sentences, but the first one short, so the voice starts
    /// at once, and no piece so long that stopping or starting it takes time.
    /// </summary>
    public static IReadOnlyList<string> Pieces(string spoken, int first = 60, int most = 220)
    {
        var pieces = new List<string>();
        foreach (var sentence in Sentence().Split(spoken).Select(p => p.Trim()).Where(p => p.Length > 0))
        {
            var rest = sentence;
            while (true)
            {
                var limit = pieces.Count == 0 ? first : most;
                if (rest.Length <= limit * 5 / 4) break;
                // At a comma if there is one near, else between words.
                var cut = rest.LastIndexOfAny([',', ';', ':'], limit - 1);
                if (cut < limit / 3) cut = pieces.Count == 0 && rest.Length <= most ? -1 : rest.LastIndexOf(' ', limit);
                if (cut <= 0) break;
                pieces.Add(rest[..(cut + 1)].Trim());
                rest = rest[(cut + 1)..].Trim();
            }
            // Tiny sentences ("Yes.") join the next one: a voice needs a few words for a natural melody.
            if (pieces.Count > 1 && pieces[^1].Length < 25 && pieces[^1].Length + rest.Length < most) pieces[^1] += " " + rest;
            else if (rest.Length > 0) pieces.Add(rest);
        }
        return pieces;
    }

    // ---- the parts ------------------------------------------------------------------------------------------------

    private static string Address(string host)
    {
        var h = host.Trim('.').ToLowerInvariant();
        if (h.StartsWith("www.", StringComparison.Ordinal)) h = h[4..];
        return h.Replace(".", " dot ").Replace("_", " underscore ").Replace("-", " dash ").Replace("+", " plus ");
    }

    private static string Dates(string s)
    {
        s = IsoDate().Replace(s, m => Date(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) ?? m.Value);
        // "June 5" and "June 5th, 2026"
        return MonthDay().Replace(s, m => m.Groups[1].Value + " " + NumberWords.Ordinal(int.Parse(m.Groups[2].Value))
            + (m.Groups[3].Success ? ", " + NumberWords.Year(int.Parse(m.Groups[3].Value)) : ""));
    }

    private static string? Date(int y, int m, int d) =>
        m is < 1 or > 12 || d is < 1 or > 31 ? null : $"{CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(m)} {NumberWords.Ordinal(d)}, {NumberWords.Year(y)}";

    private static string Times(string s) => Clock().Replace(s, m =>
    {
        int h = int.Parse(m.Groups[1].Value), min = int.Parse(m.Groups[2].Value);
        var half = m.Groups[3].Success ? (char.ToLowerInvariant(m.Groups[3].Value[0]) == 'a' ? " A M" : " P M") : "";
        if (h > 24) return m.Value;
        var said = NumberWords.Whole(h) + (min == 0 ? (half.Length > 0 ? "" : h > 12 ? " hundred" : " o'clock") : " " + (min < 10 ? "oh " : "") + NumberWords.Whole(min)) + half;
        return said + (m.Value.EndsWith('.') && s.Length == m.Index + m.Length ? "." : "");
    });

    private static string Money(string s) => Cash().Replace(s, m =>
    {
        var (one, many, cent) = m.Groups["sign"].Value switch { "$" => ("dollar", "dollars", "cent"), "€" => ("euro", "euros", "cent"), "£" => ("pound", "pounds", "penny"), _ => ("yen", "yen", "") };
        var whole = m.Groups["whole"].Value; var part = m.Groups["part"].Value; var size = m.Groups["size"].Value;
        if (size.Length > 0) return $"{NumberWords.Say(part.Length > 0 ? whole + "." + part : whole)} {Size(size)} {many}";
        var said = NumberWords.Say(whole) + " " + (whole == "1" ? one : many);
        if (part.Length != 2 || cent.Length == 0) return part.Length == 0 ? said : $"{NumberWords.Say(whole + "." + part)} {many}";
        var c = int.Parse(part);
        var cents = $"{NumberWords.Whole(c)} {(c == 1 ? cent : cent == "penny" ? "pence" : cent + "s")}";
        return c == 0 ? said : whole.Trim('0', ',').Length == 0 ? cents : said + " and " + cents;
    });

    private static string Size(string s) => s switch { "K" or "k" or "thousand" => "thousand", "M" or "million" => "million", "T" or "trillion" => "trillion", _ => "billion" };

    // One, many. Units that stand right behind a number.
    private static readonly Dictionary<string, (string One, string Many)> UnitNames = new(StringComparer.Ordinal)
    {
        ["B"] = ("byte", "bytes"), ["KB"] = ("kilobyte", "kilobytes"), ["kB"] = ("kilobyte", "kilobytes"), ["MB"] = ("megabyte", "megabytes"), ["GB"] = ("gigabyte", "gigabytes"), ["TB"] = ("terabyte", "terabytes"),
        ["Mbps"] = ("megabit per second", "megabits per second"), ["Gbps"] = ("gigabit per second", "gigabits per second"), ["MB/s"] = ("megabyte per second", "megabytes per second"), ["GB/s"] = ("gigabyte per second", "gigabytes per second"),
        ["Hz"] = ("hertz", "hertz"), ["kHz"] = ("kilohertz", "kilohertz"), ["MHz"] = ("megahertz", "megahertz"), ["GHz"] = ("gigahertz", "gigahertz"),
        ["mm"] = ("millimeter", "millimeters"), ["cm"] = ("centimeter", "centimeters"), ["m"] = ("meter", "meters"), ["km"] = ("kilometer", "kilometers"),
        ["ft"] = ("foot", "feet"), ["mi"] = ("mile", "miles"), ["yd"] = ("yard", "yards"), ["in"] = ("inch", "inches"),
        ["mph"] = ("mile per hour", "miles per hour"), ["km/h"] = ("kilometer per hour", "kilometers per hour"), ["kph"] = ("kilometer per hour", "kilometers per hour"), ["m/s"] = ("meter per second", "meters per second"),
        ["g"] = ("gram", "grams"), ["kg"] = ("kilogram", "kilograms"), ["mg"] = ("milligram", "milligrams"), ["lb"] = ("pound", "pounds"), ["lbs"] = ("pound", "pounds"), ["oz"] = ("ounce", "ounces"),
        ["ml"] = ("milliliter", "milliliters"), ["mL"] = ("milliliter", "milliliters"), ["L"] = ("liter", "liters"), ["l"] = ("liter", "liters"),
        ["ms"] = ("millisecond", "milliseconds"), ["s"] = ("second", "seconds"), ["sec"] = ("second", "seconds"), ["min"] = ("minute", "minutes"), ["mins"] = ("minute", "minutes"), ["h"] = ("hour", "hours"), ["hr"] = ("hour", "hours"), ["hrs"] = ("hour", "hours"),
        ["W"] = ("watt", "watts"), ["kW"] = ("kilowatt", "kilowatts"), ["kWh"] = ("kilowatt hour", "kilowatt hours"), ["Wh"] = ("watt hour", "watt hours"), ["V"] = ("volt", "volts"), ["mAh"] = ("milliamp hour", "milliamp hours"),
        ["px"] = ("pixel", "pixels"), ["fps"] = ("frame per second", "frames per second"), ["kcal"] = ("calorie", "calories"), ["dB"] = ("decibel", "decibels"), ["hPa"] = ("hectopascal", "hectopascals"),
        ["°F"] = ("degree", "degrees"), ["°C"] = ("degree Celsius", "degrees Celsius"), ["°"] = ("degree", "degrees"), ["%"] = ("percent", "percent"), ["x"] = ("times", "times"), ["×"] = ("times", "times"),
        ["K"] = ("thousand", "thousand"), ["k"] = ("thousand", "thousand"), ["M"] = ("million", "million"), ["bn"] = ("billion", "billion"),
        ["am"] = ("A M", "A M"), ["AM"] = ("A M", "A M"), ["a.m."] = ("A M", "A M"), ["pm"] = ("P M", "P M"), ["PM"] = ("P M", "P M"), ["p.m."] = ("P M", "P M"),
    };

    private static string Units(string s)
    {
        s = Range().Replace(s, "$1 to $2");
        // "5' 10"": feet and inches.
        s = Feet().Replace(s, m => $"{NumberWords.Say(m.Groups[1].Value)} feet {NumberWords.Say(m.Groups[2].Value)}");
        return WithUnit().Replace(s, m =>
        {
            var number = m.Groups[1].Value; var unit = m.Groups[2].Value;
            if (!UnitNames.TryGetValue(unit, out var name)) return m.Value;
            // "5 in the morning", "3 m" but not "I have 5 s": loose one-letter and doubtful units need to touch the number.
            var apart = char.IsWhiteSpace(m.Value[number.Length]);
            if (apart && unit is "in" or "s" or "B" or "x" or "K" or "k" or "M" or "h" or "l" or "V" or "W") return m.Value;
            return NumberWords.Say(number) + " " + (number is "1" or "-1" ? name.One : name.Many) + (unit.EndsWith('.') && m.Index + m.Length == s.Length ? "." : "");
        });
    }

    private static string Numbers(string s)
    {
        s = Phone().Replace(s, m => string.Join(", ", m.Value.Split(['-', '.', ' ', '(', ')'], StringSplitOptions.RemoveEmptyEntries).Select(p => (p[0] == '+' ? "plus " : "") + NumberWords.Digits(p))));
        s = Version().Replace(s, m => string.Join(" point ", m.Value.TrimStart('v', 'V').Split('.').Select(NumberWords.Say)));
        s = Nth().Replace(s, m => NumberWords.Ordinal(long.Parse(m.Groups[1].Value)));
        s = Hash().Replace(s, "number $1");
        s = Decade().Replace(s, m => { var y = NumberWords.Year(int.Parse(m.Groups[1].Value)); return y.EndsWith('y') ? y[..^1] + "ies" : y + "s"; });
        s = LoneYear().Replace(s, m => NumberWords.Year(int.Parse(m.Value)));
        // A letter glued to a number is a name: "F5", "Windows11", "4K".
        return Number().Replace(s, m => (m.Index > 0 && char.IsLetter(s[m.Index - 1]) ? " " : "") + NumberWords.Say(m.Value) + (m.Index + m.Length < s.Length && char.IsLetter(s[m.Index + m.Length]) ? " " : ""));
    }

    private static string Short(string s)
    {
        foreach (var (from, to) in Shorts) s = from.Replace(s, to);
        return s;
    }

    private static readonly (Regex, string)[] Shorts = new (string, string)[]
    {
        (@"\be\.g\.,?", "for example,"), (@"\bi\.e\.,?", "that is,"), (@"\betc\.", "and so on"), (@"\bvs\.?(?=\s)", "versus"), (@"\bapprox\.", "about"),
        (@"\bDr\.(?=\s[A-Z])", "Doctor"), (@"\bMr\.(?=\s)", "Mister"), (@"\bMrs\.(?=\s)", "Missus"), (@"\bMs\.(?=\s)", "Miz"), (@"\bSt\.(?=\s[A-Z])", "Saint"), (@"\bNo\.(?=\s(?:one|two|three|four|five|six|seven|eight|nine|ten)\b)", "number"),
        (@"\bw/o\b", "without"), (@"\bw/(?=\s|\w)", "with "), (@"\band/or\b", "and or"), (@"\b24/7\b", "around the clock"), (@"\bWi-?Fi\b", "WiFi"),
        (@"\bCtrl\b", "Control"), (@"(?<=\b(?:Control|Alt|Shift|Win|Windows))\s?\+\s?(?=\w)", " "),
        // The ending of a file name: "report.pdf" is "report P D F".
        (@"(?<=\w)\.pdf\b", " P D F"), (@"(?<=\w)\.docx?\b", " document"), (@"(?<=\w)\.xlsx?\b", " spreadsheet"), (@"(?<=\w)\.pptx?\b", " presentation"), (@"(?<=\w)\.txt\b", " text file"),
        (@"(?<=\w)\.(?:jpe?g|png|heic|webp|gif)\b", " picture"), (@"(?<=\w)\.(?:mp4|mov|mkv)\b", " video"), (@"(?<=\w)\.(?:mp3|wav|m4a|flac)\b", " audio"), (@"(?<=\w)\.exe\b", ""), (@"(?<=\w)\.zip\b", " zip"),
    }.Select(p => (new Regex(p.Item1, RegexOptions.CultureInvariant), p.Item2)).ToArray();

    private static string Symbols(string s)
    {
        s = s.Replace("&", " and ").Replace("→", " to ").Replace("->", " to ").Replace("=>", " to ").Replace("≈", " about ").Replace("~", " about ")
            .Replace(" + ", " plus ").Replace(" = ", " equals ").Replace("°", " degrees").Replace("%", " percent").Replace("≥", " at least ").Replace("≤", " at most ")
            .Replace("@", " at ").Replace("—", ", ").Replace(" – ", ", ").Replace("–", " to ").Replace(" - ", ", ").Replace("…", ".").Replace("...", ".").Replace("•", ", ").Replace("·", ", ");
        s = Slash().Replace(s, "$1 or $2");
        return s;
    }

    /// <summary>Keeps what a voice can say. Emoji, arrows, quotes and brackets go; brackets become a short pause.</summary>
    private static string Unspoken(string s)
    {
        var to = new StringBuilder(s.Length);
        foreach (var rune in s.EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(rune) || Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark) to.Append(rune);
            else if (rune.Value is '.' or ',' or '!' or '?' or ';' or ':' or '\'' or '-' or ' ') to.Append(rune);
            else if (rune.Value is '(' or ')' or '[' or ']') to.Append(", ");
            else if (Rune.IsWhiteSpace(rune) || rune.Value is '/' or '\\' or '_' or '|') to.Append(' ');
        }
        s = to.ToString();
        s = PauseRow().Replace(Space().Replace(s, " "), m => m.Value.FirstOrDefault(c => c is '.' or '!' or '?', ',') + " ");
        return s.TrimStart(' ', ',', '.', ';', ':', '-');
    }

    private const string Num = @"\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?";
    private const string Months = "January|February|March|April|May|June|July|August|September|October|November|December";

    [GeneratedRegex(@"```.*?(?:```|$)", RegexOptions.Singleline)] private static partial Regex CodeBlock();
    [GeneratedRegex(@"!?\[([^\]]*)\]\([^)]*\)")] private static partial Regex MdLink();
    [GeneratedRegex(@"(?m)^\s*(?:[-*•+]|\d+[.)])\s+|^\s*#{1,6}\s+|^\s*>\s?")] private static partial Regex Bullet();
    [GeneratedRegex(@"\*\*|__|`|(?<!\w)[*_](?=\w)|(?<=[\w.,!?])[*_](?!\w)|~~")] private static partial Regex MdMarks();
    [GeneratedRegex(@"\b([\w.+-]+)@([\w-]+(?:\.[\w-]+)+)\b")] private static partial Regex Email();
    [GeneratedRegex(@"\b(?:https?://(?<host>[\w.-]+)(?::\d+)?[^\s)]*|(?<host>(?:www\.)[\w-]+(?:\.[\w-]+)+|(?:[a-zA-Z][\w-]*\.)+(?:com|org|net|edu|gov|io|ai|dev|app|co|uk|de|tv|me))(?::\d+)?(?:/[^\s)]*)?)(?=$|[\s),.!?;:""'])")] private static partial Regex Web();
    [GeneratedRegex(@"(?:\b[A-Za-z]:\\|\\\\|(?<!\S)~?/(?=\w+/))(?:[^\\/:*?""<>|\n]+[\\/])*(?<name>[^\\/:*?""<>|\n\s]+(?: [^\\/:*?""<>|\n\s]+)*?\.\w{1,5}\b|[^\\/:*?""<>|\n\s]+)[\\/]?")] private static partial Regex PathLike();
    [GeneratedRegex(@"\b(\d{4})-(\d{2})-(\d{2})\b")] private static partial Regex IsoDate();
    [GeneratedRegex(@"\b(" + Months + @") (\d{1,2})(?:st|nd|rd|th)?(?:,? (\d{4}))?\b(?![:.]\d)")] private static partial Regex MonthDay();
    [GeneratedRegex(@"\b(\d{1,2}):(\d{2})(?::\d{2})?(?:\s?([AaPp])\.?[Mm]\b\.?)?")] private static partial Regex Clock();
    [GeneratedRegex(@"(?<sign>[$€£¥])\s?(?<whole>\d{1,3}(?:,\d{3})+|\d+)(?:\.(?<part>\d+))?(?:\s?(?<size>[KkMBT](?![\w])|bn\b|million\b|billion\b|trillion\b|thousand\b))?")] private static partial Regex Cash();
    [GeneratedRegex(@"(?<![\d-])(\d+(?:\.\d+)?)\s?[–-]\s?(\d+(?:\.\d+)?)(?=\s?(?:%|°|[a-zA-Z]|[.,!?)]|\s|$))(?!-\d)(?![\d-])")] private static partial Regex Range();
    [GeneratedRegex(@"\b(\d+)'\s?(\d{1,2})(?:""|''|”)")] private static partial Regex Feet();
    [GeneratedRegex(@"(?<![\w.,])(-?(?:" + Num + @"))\s?(°[FC]?|%|×|km/h|m/s|MB/s|GB/s|[ap]\.m\.|[A-Za-z]+)(?![\w/])")] private static partial Regex WithUnit();
    [GeneratedRegex(@"(?<![\w.])(?:\+\d{1,3}[ .-]?)?(?:\(\d{3}\) ?|\d{3}[ .-])\d{3}[ .-]\d{4}\b")] private static partial Regex Phone();
    [GeneratedRegex(@"\b[vV]?\d+(?:\.\d+){2,}\b")] private static partial Regex Version();
    [GeneratedRegex(@"\b(\d{1,6})(?:st|nd|rd|th)\b")] private static partial Regex Nth();
    [GeneratedRegex(@"#(?=\d)(\d+)")] private static partial Regex Hash();
    [GeneratedRegex(@"\b((?:1[1-9]|20)\d0)s\b")] private static partial Regex Decade();
    // Four digits read as a year unless something counts them: "in 2025", but "2025 files" is caught by the word after it.
    [GeneratedRegex(@"(?<![\d.,$-])(?:1[5-9]\d\d|20\d\d)(?![\d%]|[.,]\d|\s(?:files?|items?|people|words|steps|photos|pictures|songs|results|emails|messages|times|points|calories|miles|meters|feet|pixels|rows|users|of)\b)")] private static partial Regex LoneYear();
    [GeneratedRegex(@"(?<![\d.])-?(?:" + Num + ")")] private static partial Regex Number();
    [GeneratedRegex(@"\b(\p{L}+)/(\p{L}+)\b")] private static partial Regex Slash();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();
    [GeneratedRegex(@"\s+([.,!?;:])")] private static partial Regex LoosePoint();
    [GeneratedRegex(@"(?:\s*[.,!?;:]){2,}\s*")] private static partial Regex PauseRow();
    [GeneratedRegex(@"(?<=[.!?])\s+(?=\S)")] private static partial Regex Sentence();
}
