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
        // What follows counts with 0 to 9. In a Japanese address "１２" is a number too.
        s = OtherDigit().Replace(s, m => ((char)('0' + CharUnicodeInfo.GetDecimalDigitValue(m.Value[0]))).ToString());
        s = CodeBlock().Replace(s, " ");
        s = MdLink().Replace(s, "$1");
        s = Email().Replace(s, m => Address(m.Groups[1].Value) + " at " + Address(m.Groups[2].Value));
        s = Web().Replace(s, m => Address(m.Groups["host"].Value) + (m.Value.Length > 0 && m.Value[^1] is '.' or ',' ? m.Value[^1] : ""));
        s = PathLike().Replace(s, m => m.Groups["name"].Value);
        s = TableLine().Replace(s, "").Replace("|", ", ");
        s = Bullet().Replace(s, "");
        s = MdMarks().Replace(s, "");
        // Every line is its own sentence, so a list does not run together.
        s = string.Join(' ', s.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(l => ".!?:;,".Contains(l[^1]) ? l : l + "."));
        s = Phone().Replace(s, m => string.Join(", ", m.Value.Split(['-', '.', ' ', '(', ')'], StringSplitOptions.RemoveEmptyEntries).Select(p => (p[0] == '+' ? "plus " : "") + NumberWords.Digits(p))));
        s = Long(s);
        s = Dates(s);
        s = Slashes(s);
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
                var early = pieces.Count == 0 && rest.Length <= most;
                // A long first sentence without a comma would mean seconds of silence. Before "because" or "with" a speaker takes a breath too.
                if (cut < limit / 3 && early && Breath().Matches(rest).LastOrDefault(m => m.Index >= limit / 3 && m.Index <= limit) is { } breath)
                {
                    pieces.Add(rest[..breath.Index] + ",");
                    rest = rest[(breath.Index + 1)..];
                    continue;
                }
                if (cut < limit / 3) cut = early ? -1 : rest.LastIndexOf(' ', limit);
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

    /// <summary>What is cut short in writing and said in full. Before the numbers become words, because those show what is meant.</summary>
    private static string Long(string s)
    {
        s = Month().Replace(s, m => Array.Find(MonthNames, n => n.StartsWith(m.Groups[1].Value[..3], StringComparison.Ordinal))! + " ");
        s = Weekday().Replace(s, m => m.Value[0] switch { 'M' => "Monday", 'W' => "Wednesday", 'F' => "Friday", 'T' => m.Value[1] == 'u' ? "Tuesday" : "Thursday", _ => m.Value[1] == 'a' ? "Saturday" : "Sunday" });
        s = Street().Replace(s, m => m.Groups[1].Value + " " + FullStreet(m.Groups[2].Value) + (m.Groups["end"].Success ? "." : ""));
        s = Streets(s);
        s = Apartment().Replace(s, "Apartment ");
        s = Code().Replace(s, m => NumberWords.Digits(m.Value));
        s = NoZero().Replace(s, "0.");
        s = Versions(s);
        s = Signs(s);
        s = Per(s);
        s = Power().Replace(s, m => m.Groups[1].Value switch { "2" => " squared", "3" => " cubed", var n => " to the power of " + n });
        s = Minus().Replace(s, "$1 minus $2");
        s = Across().Replace(s, m => m.Groups[1].Value + (m.Groups[3].Success ? " times " : " by ") + m.Groups[2].Value + m.Groups[3].Value);
        return s.Replace("C#", "C sharp").Replace("F#", "F sharp");
    }

    private static readonly string[] MonthNames = Months.Split('|');

    /// <summary>12/24 is a day, 3/4 of a cup a part and 8/10 a score.</summary>
    private static string Slashes(string s)
    {
        s = Fixed().Replace(s, m => m.Value switch { "24/7" => "around the clock", "50/50" => "fifty fifty", _ => "nine eleven" });
        s = Season().Replace(s, "$1 $2");
        return Slashed().Replace(s, m =>
        {
            int a = int.Parse(m.Groups[1].Value), b = int.Parse(m.Groups[2].Value);
            var day = a is >= 1 and <= 12 && b is >= 1 and <= 31;
            // Only the other order makes a day: 24/12/2026.
            if (m.Groups["year"].Success && !day && a is > 12 and <= 31 && b is >= 1 and <= 12) (a, b, day) = (b, a, true);
            string OnDay() => MonthNames[a - 1] + " " + NumberWords.Ordinal(b);
            if (m.Groups["year"].Success)
                return day ? OnDay() + ", " + NumberWords.Year(int.Parse(m.Groups["year"].Value) is < 100 and var y ? 2000 + y : int.Parse(m.Groups["year"].Value)) : m.Value;
            if (a < b && Parts.TryGetValue(b, out var part) && PartOf().IsMatch(s[(m.Index + m.Length)..]))
                return (m.Groups["whole"].Success ? m.Groups["whole"].Value + " and " : "") + (a == 1 ? b == 2 ? "a half" : "a " + part : NumberWords.Whole(a) + " " + part + "s");
            if (day && (OnThe().IsMatch(s[..m.Index]) || a > b)) return OnDay();
            return a <= b ? $"{NumberWords.Whole(a)} out of {NumberWords.Whole(b)}" : $"{NumberWords.Whole(a)} over {NumberWords.Whole(b)}";
        });
    }

    private static readonly Dictionary<int, string> Parts = new() { [2] = "half", [3] = "third", [4] = "quarter", [5] = "fifth", [8] = "eighth" };

    private static string Dates(string s)
    {
        s = IsoDate().Replace(s, m => Date(int.Parse(m.Groups["y"].Value), int.Parse(m.Groups["m"].Value), int.Parse(m.Groups["d"].Value)) ?? m.Value);
        s = DateRanges(s);
        s = DayMonth().Replace(s, m => NumberWords.Ordinal(int.Parse(m.Groups[1].Value)) + " " + m.Groups[2].Value + (m.Groups[3].Success ? ", " + NumberWords.Year(int.Parse(m.Groups[3].Value)) : ""));
        // "June 5" and "June 5th, 2026"
        return MonthDay().Replace(s, m => m.Groups[1].Value + " " + NumberWords.Ordinal(int.Parse(m.Groups[2].Value))
            + (m.Groups[3].Success ? ", " + NumberWords.Year(int.Parse(m.Groups[3].Value)) : ""));
    }

    private static string? Date(int y, int m, int d) =>
        m is < 1 or > 12 || d is < 1 or > 31 ? null : $"{CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(m)} {NumberWords.Ordinal(d)}, {NumberWords.Year(y)}";

    private static string Times(string s) => Ratio().Replace(Clock().Replace(s = TimeRange().Replace(s, "$1 to "), m =>
    {
        int h = int.Parse(m.Groups[1].Value), min = int.Parse(m.Groups[2].Value);
        var half = m.Groups[3].Success ? (char.ToLowerInvariant(m.Groups[3].Value[0]) == 'a' ? " A M" : " P M") : "";
        if (h > 24) return m.Value;
        var said = NumberWords.Whole(h) + (min == 0 ? (half.Length > 0 ? "" : h > 12 ? " hundred" : " o'clock") : " " + (min < 10 ? "oh " : "") + NumberWords.Whole(min)) + half;
        return said + (m.Value.EndsWith('.') && s.Length == m.Index + m.Length ? "." : "");
        // "16:9", but "Matthew 5:9".
    }), m => m.Groups[1].Value + (NameBefore().IsMatch(m.Result("$`")) ? " " : " to ") + m.Groups[2].Value);

    private static string Money(string s) => Cash().Replace(CashRange().Replace(CashBehind().Replace(Owed().Replace(s, m => m.Index > 0 && "$€£¥".Contains(s[m.Index - 1]) ? "" : "minus "), "$2$1"), m => NumberWords.Say(m.Groups["a"].Value) + (m.Groups["size"].Success ? " " + Size(m.Groups["size"].Value) : "") + " to " + m.Groups["sign"].Value + m.Groups["b"].Value), m =>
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
        ["Mb"] = ("megabit", "megabits"), ["Gb"] = ("gigabit", "gigabits"), ["Mbps"] = ("megabit per second", "megabits per second"), ["Gbps"] = ("gigabit per second", "gigabits per second"), ["MB/s"] = ("megabyte per second", "megabytes per second"), ["GB/s"] = ("gigabyte per second", "gigabytes per second"),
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
        // Before the seconds: "the 1990s", "the '90s".
        s = Decade().Replace(s, m => { var y = m.Groups[1].Value.Length == 4 ? NumberWords.Year(int.Parse(m.Groups[1].Value)) : NumberWords.Whole(int.Parse(m.Groups[1].Value)); return y.EndsWith('y') ? y[..^1] + "ies" : y + "s"; });
        s = Range().Replace(s, "$1 to $2");
        s = HourMinute().Replace(s, "$1 min");
        s = FeetInches().Replace(s, "$1 inches");
        // "5' 10"": feet and inches.
        s = Feet().Replace(s, m => $"{NumberWords.Say(m.Groups[1].Value)} feet {NumberWords.Say(m.Groups[2].Value)}");
        return WithUnit().Replace(s, m =>
        {
            var number = m.Groups[1].Value; var unit = m.Groups[2].Value;
            if (!UnitNames.TryGetValue(unit, out var name)) return m.Value;
            // "5 in the morning" and "7 V": doubtful units need to touch the number. A B that does is a part of a name: "Room 4B".
            var apart = char.IsWhiteSpace(m.Value[number.Length]);
            if (unit == "B" ? !apart : apart && unit is "in" or "x" or "K" or "k" or "M" or "V" or "W") return m.Value;
            if (unit == "K" && number is "4" or "8") return m.Value;
            // A race, not five thousand of them.
            if (unit is "K" or "k" && RaceOf().IsMatch(s[(m.Index + m.Length)..])) return m.Value;
            return NumberWords.Say(number) + " " + (number is "1" or "-1" ? name.One : name.Many) + (unit.EndsWith('.') && m.Index + m.Length == s.Length ? "." : "");
        });
    }

    private static string Numbers(string s)
    {
        s = Version().Replace(s, m => string.Join(" point ", m.Value.TrimStart('v', 'V').Split('.').Select(NumberWords.Say)));
        s = Nth().Replace(s, m => NumberWords.Ordinal(long.Parse(m.Groups[1].Value)));
        s = Hash().Replace(s, "number $1");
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
        (@"\be\.g\.,?", "for example,"), (@"\bi\.e\.,?", "that is,"), (@"\betc\.$", "and so on."), (@"\betc\.", "and so on"), (@"\bvs\.?(?=\s)", "versus"), (@"\bapprox\.", "about"),
        (@"\bDr\.?(?=\s[A-Z])", "Doctor"), (@"\bMr\.?(?=\s)", "Mister"), (@"\bMrs\.?(?=\s)", "Missus"), (@"\bMs\.?(?=\s)", "Miz"), (@"\bSt\.?(?=\s[A-Z])", "Saint"), (@"\bMt\.?(?=\s[A-Z])", "Mount"), (@"(?<=[\w,:;] )No\.(?=\s(?:one|two|three|four|five|six|seven|eight|nine|ten)\b)", "number"),
        (@"\bb/c\b", "because"), (@"\bc/o\b", "care of"), (@"\bw/o\b", "without"), (@"\bw/(?=\s|\w)", "with "), (@"\band/or\b", "and or"), (@"\bWi-?Fi\b", "WiFi"),
        (@"\bCtrl\b", "Control"), (@"(?<=\b(?:Control|Alt|Shift|Win|Windows))\s?\+\s?(?=\w)", " "),
        // The ending of a file name: "report.pdf" is "report P D F".
        (@"(?<=\w)\.(?i:pdf)\b", " P D F"), (@"(?<=\w)\.(?i:docx?)\b", " document"), (@"(?<=\w)\.(?i:xlsx?)\b", " spreadsheet"), (@"(?<=\w)\.(?i:pptx?)\b", " presentation"), (@"(?<=\w)\.(?i:txt)\b", " text file"),
        (@"(?<=\w)\.(?i:jpe?g|png|heic|webp|gif)\b", " picture"), (@"(?<=\w)\.(?i:mp4|mov|mkv)\b", " video"), (@"(?<=\w)\.(?i:mp3|wav|m4a|flac)\b", " audio"), (@"(?<=\w)\.(?i:exe)\b", ""), (@"(?<=\w)\.(?i:zip)\b", " zip"),
        (@"(?<=\w)\.(json|html?|css|jsx?|tsx?|py|cs|cpp|csv|md|xml|ya?ml|log|ini|bat|iso|msi|dll)\b", " dot $1"),
    }.Select(p => (new Regex(p.Item1, RegexOptions.CultureInvariant), p.Item2)).ToArray();

    private static string Symbols(string s)
    {
        s = s.Replace("&", " and ").Replace("→", " to ").Replace("->", " to ").Replace("=>", " to ").Replace("≈", " about ").Replace("~", " about ")
            .Replace(" + ", " plus ").Replace(" = ", " equals ").Replace("°", " degrees").Replace("%", " percent").Replace("≥", " at least ").Replace("≤", " at most ")
            .Replace("@", " at ").Replace("—", ", ").Replace(" – ", ", ").Replace("–", " to ").Replace(" - ", ", ").Replace("…", ".").Replace("...", ".").Replace("•", ", ").Replace("·", ", ");
        // "He/she" is a choice, "N/A", "A/C" and "TCP/IP" are names.
        s = Slash().Replace(s, m => m.Value.ToUpperInvariant() is "N/A" ? "N A" : m.Value.Any(char.IsLower) ? $"{m.Groups[1].Value} or {m.Groups[2].Value}" : $"{m.Groups[1].Value} {m.Groups[2].Value}");
        // "C++", "Disney+", an "A+".
        s = Plus().Replace(s, m => string.Concat(Enumerable.Repeat(" plus", m.Length)));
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

    [GeneratedRegex(@"[\d-[0-9]]")] private static partial Regex OtherDigit();
    [GeneratedRegex(@"```.*?(?:```|$)", RegexOptions.Singleline)] private static partial Regex CodeBlock();
    [GeneratedRegex(@"!?\[([^\]]*)\]\([^)]*\)")] private static partial Regex MdLink();
    [GeneratedRegex(@"(?m)^\s*(?:[-*•+]|\d+[.)])\s+|^\s*#{1,6}\s+|^\s*>\s?")] private static partial Regex Bullet();
    [GeneratedRegex(@"\*\*|__|`|(?<!\w)[*_](?=\w)|(?<=[\w.,!?])[*_](?!\w)|~~")] private static partial Regex MdMarks();
    [GeneratedRegex(@"\b([\w.+-]+)@([\w-]+(?:\.[\w-]+)+)\b")] private static partial Regex Email();
    [GeneratedRegex(@"\b(?:https?://(?<host>[\w.-]+)(?::\d+)?[^\s)]*|(?<host>(?:www\.)[\w-]+(?:\.[\w-]+)+|(?:[a-zA-Z][\w-]*\.)+(?:com|org|net|edu|gov|io|ai|dev|app|co|uk|de|tv|me))(?::\d+)?(?:/[^\s)]*)?)(?=$|[\s),.!?;:""'])")] private static partial Regex Web();
    [GeneratedRegex(@"(?:\b[A-Za-z]:\\|\\\\|(?<!\S)~?/(?=\w+/))(?:[^\\/:*?""<>|\n]+[\\/])*(?<name>[^\\/:*?""<>|\n\s]+(?: [^\\/:*?""<>|\n\s]+)*?\.\w{1,5}\b|[^\\/:*?""<>|\n\s]+)[\\/]?")] private static partial Regex PathLike();
    [GeneratedRegex(@"(?<![\d./-])(?<y>\d{4})(?<by>[-/])(?<m>\d{2})\k<by>(?<d>\d{2})(?![\d/-])")] private static partial Regex IsoDate();
    [GeneratedRegex(@"\b(" + Months + @") (\d{1,2})(?:st|nd|rd|th)?(?:,? (\d{4}))?\b(?![:.]\d)")] private static partial Regex MonthDay();
    [GeneratedRegex(@"\b(\d{1,2}):(\d{2})(?::\d{2})?(?:\s?([AaPp])\.?[Mm]\b\.?)?")] private static partial Regex Clock();
    [GeneratedRegex(@"(?<sign>[$€£¥])\s?(?<whole>\d{1,3}(?:,\d{3})+|\d+)(?:\.(?<part>\d+))?(?:(?<size>[KkMBT](?!\w))|\s(?<size>[KkMBT](?![\w&'/]| &|-\w|\.\s*\w))|\s?(?<size>bn\b|million\b|billion\b|trillion\b|thousand\b))?")] private static partial Regex Cash();
    [GeneratedRegex(@"(?<![\w-])(\d+(?:\.\d+)?)\s?[–-]\s?(\d+(?:\.\d+)?)(?=\s?(?:%|°|[a-zA-Z]|[.,!?)]|\s|$))(?!-\d)(?![\d-])")] private static partial Regex Range();
    [GeneratedRegex(@"\b(\d+)'\s?(\d{1,2})(?:""|''|”)")] private static partial Regex Feet();
    [GeneratedRegex(@"(?<![\w.,])(-?(?:" + Num + @"))\s?(°[FC]?|%|×|km/h|m/s|MB/s|GB/s|[ap]\.m\.|[A-Za-z]+)(?![\w/])")] private static partial Regex WithUnit();
    [GeneratedRegex(@"(?<![\w.])(?:\+\d{1,3}[ .-]?|1[ .-])?(?:\(\d{3}\) ?|\d{3}[ .-])\d{3}[ .-]\d{4}\b|(?<=\b(?:[Cc]all|[Dd]ial|[Tt]ext|[Pp]hone|[Nn]umber)\b[^.!?\d]{0,25})(?<![\d-])\d{3}-\d{4}\b(?!-)")] private static partial Regex Phone();
    [GeneratedRegex(@"\b[vV]?\d+(?:\.\d+){2,}\b")] private static partial Regex Version();
    [GeneratedRegex(@"\b(\d{1,6})(?:st|nd|rd|th)\b")] private static partial Regex Nth();
    [GeneratedRegex(@"#(?=\d)(\d+)")] private static partial Regex Hash();
    [GeneratedRegex(@"\b((?:1[1-9]|20)\d0)s\b|(?:'|(?<=\b(?:the|early|mid|late|his|her|my|their|your) ))(?<1>[2-9]0)s\b")] private static partial Regex Decade();
    // Four digits read as a year unless something counts them: "in 2025", but "2025 files" is caught by the word after it.
    [GeneratedRegex(@"(?<![\d.,$-])(?:1[5-9]\d\d|20\d\d)(?![\d%]|[.,]\d|\s(?:files?|items?|people|words|steps|photos|pictures|songs|results|emails|messages|times|points|calories|miles|meters|feet|pixels|rows|users|of)\b)")] private static partial Regex LoneYear();
    [GeneratedRegex(@"(?<![\d.])(?:(?<!\w)-)?(?:" + Num + ")")] private static partial Regex Number();
    [GeneratedRegex(@"\b(\p{L}+)/(\p{L}+)\b")] private static partial Regex Slash();
    [GeneratedRegex(@"(?m)^[ \t]*\|?[ \t]*:?-{2,}:?[ \t|:-]*$")] private static partial Regex TableLine();
    [GeneratedRegex(@"\b(Jan|Feb|Mar|Apr|Jun|Jul|Aug|Sept?|Oct|Nov|Dec)\b\.? (?=\d{1,2}\b|\d{4}\b)|(?<=\b\d{1,2} )(?<1>Jan|Feb|Mar|Apr|Jun|Jul|Aug|Sept?|Oct|Nov|Dec)\b\.?(?: |$|(?=[,.!?]))")] private static partial Regex Month();
    [GeneratedRegex(@"(?<!\b[Tt]he )\b(?:Mon|Tues?|Wed|Thu(?:rs?)?|Fri|Sat|Sun)\b(?:\.(?=[ ,]))?(?=,? (?:\d|at \d|" + Months + @")|, (?:and |or )?(?:Mon|Tue|Wed|Thu|Fri|Sat|Sun)|\s?[-–]\s?(?:Mon|Tue|Wed|Thu|Fri|Sat|Sun))|(?<=\b(?:Mon|Tues?|Wed|Thu(?:rs?)?|Fri|Sat|Sun|day)\s?[-–]\s?)(?:Mon|Tues?|Wed|Thu(?:rs?)?|Fri|Sat|Sun)\b|(?<=\b(?:[Oo]n|by|until|this|next|last|every|and|or) )(?:Mon|Tues?|Wed|Thu(?:rs?)?|Fri|Sat|Sun)\b(?=[,.!?]|$)")] private static partial Regex Weekday();
    [GeneratedRegex(@"\b([A-Z][\w']*|\d+(?:st|nd|rd|th)) (St|Ave|Blvd|Rd|Dr)\b(?:\.(?<end>$)|\.)?(?=[,;]|$|\s+[a-z(])")] private static partial Regex Street();
    [GeneratedRegex(@"\b[Aa]pt\.? (?=#?\d)")] private static partial Regex Apartment();
    // Read digit by digit: "your code is 482913", "MA 02139", and anything too long to be an amount.
    [GeneratedRegex(@"(?<=\b(?i:code|pin|id|passcode|password|zip|extension|ext\.?|(?:confirmation|order|ticket|tracking|case|invoice|reservation|account)(?: number| no\.|(?= #)))(?: is|:)? ?#?)\d{3,}\b(?![.,:/%-]\d)|(?<=\b[A-Z]{2} )\d{5}\b(?!\d)|(?<![\d.,$€£+-])\d{9,}\b(?![.,]\d)")] private static partial Regex Code();
    [GeneratedRegex(@"(?<![\w.])\.(?=\d)")] private static partial Regex NoZero();
    [GeneratedRegex(@"(?<=[\w)])\^\(?(\d+)\)?")] private static partial Regex Power();
    [GeneratedRegex(@"(\d|\bx)\s[-−–]\s(\d[\d.,]*)(?=\s*(?:=|is\b|equals\b))|(?<=\bx\s)(?<1>)[-−–]\s(?<2>\d+)")] private static partial Regex Minus();
    [GeneratedRegex(@"(?<![\w.])(\d+(?:\.\d+)?)\s?[x×]\s?(\d+(?:\.\d+)?)(?![\w.]*\d)(\s*(?:=|is\b|equals\b))?")] private static partial Regex Across();
    [GeneratedRegex(@"\b((?:19|20)\d\d)/(\d\d)\b(?!/)")] private static partial Regex Season();
    // Not in 9/11/2026.
    [GeneratedRegex(@"(?<![\d/])(?:24/7|50/50|9/11)(?![\d/])")] private static partial Regex Fixed();
    [GeneratedRegex(@"(?<![\w./])(?:(?<whole>\d+) )?(\d{1,2})/(\d{1,2})(?:/(?<year>(?:19|20)\d\d|\d\d))?(?![\w/])")] private static partial Regex Slashed();
    [GeneratedRegex(@"^\s?(?:of|off|full|empty|done|finished|complete|the|cups?|inch(?:es)?|in\b|tsp|tbsp|teaspoons?|tablespoons?|miles?|way|pounds?|lbs?|oz|hours?|price)\b")] private static partial Regex PartOf();
    // Words before a day: "due 12/24", "the exam is on 5/6".
    [GeneratedRegex(@"\b(?:on|by|due|until|till|before|after|since|from|through|to|for|starting|ending|starts|ends|begins|expires|dated|day,?|(?:deadline|date|birthday|exam|appointment|meeting|flight|trip|party|event|class|due) (?:is|was))\s$", RegexOptions.IgnoreCase)] private static partial Regex OnThe();
    [GeneratedRegex(@"(?<![\w/.])(\d{1,2})(?:st|nd|rd|th)? (" + Months + @")(?:,? (\d{4}))?\b(?! \d)")] private static partial Regex DayMonth();
    [GeneratedRegex(@"(?<![\w$€£¥.,])(" + Num + @")\s?([€£¥])(?!\d)")] private static partial Regex CashBehind();
    [GeneratedRegex(@"(?<sign>[$€£])(?<a>" + Num + @")(?<size>[KkMBT]|bn)?\s?[–-]\s?[$€£]?(?=\d)(?<b>" + Num + @")(?!\d)")] private static partial Regex CashRange();
    [GeneratedRegex(@"(?<=[A-Za-z])\++(?!\w)")] private static partial Regex Plus();
    [GeneratedRegex(@" (?=(?:and|but|because|so|which|that|who|with|while|when|if|unless|until|since|after|before|than|from|for|in|on|at|to|by|as|or) )")] private static partial Regex Breath();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();
    [GeneratedRegex(@"\s+([.,!?;:])")] private static partial Regex LoosePoint();
    [GeneratedRegex(@"(?:\s*[.,!?;:]){2,}\s*")] private static partial Regex PauseRow();
    [GeneratedRegex(@"(?<=[.!?])\s+(?=\S)")] private static partial Regex Sentence();
    [GeneratedRegex(@"\b[A-Z][a-z]+ $")] private static partial Regex NameBefore();
    [GeneratedRegex(@"^ (?:runs?|races?|walks?)\b")] private static partial Regex RaceOf();
}
