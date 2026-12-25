using System.Text.RegularExpressions;

namespace Cue.Core.Voice;

/// <summary>Written forms that a voice would get wrong because one sign means several things: "/", "-", "St", "v", a double quote.</summary>
public static partial class SpokenText
{
    /// <summary>Signs that carry meaning and would vanish or run together: "½ cup", "5 m²", "2+2=4", a 27" screen, 120/80.</summary>
    private static string Signs(string s)
    {
        s = Fraction().Replace(s, m => (m.Groups["whole"].Success ? m.Groups["whole"].Value + " and " : "") + m.Groups["part"].Value switch
        {
            "½" => "a half", "¼" => "a quarter", "¾" => "three quarters", "⅓" => "a third", "⅔" => "two thirds", _ => "an eighth",
        });
        s = Area().Replace(s, m => UnitNames[m.Groups[2].Value] is var name && m.Groups[3].Value == "²"
            ? $"{m.Groups[1].Value} square {(m.Groups[1].Value == "1" ? name.One : name.Many)}" : $"{m.Groups[1].Value} cubic {(m.Groups[1].Value == "1" ? name.One : name.Many)}");
        s = s.Replace("²", " squared").Replace("³", " cubed").Replace("±", " plus or minus ");
        s = Added().Replace(s, " plus ");
        s = Equal().Replace(s, " equals ");
        s = LessUnknown().Replace(s, "$1 minus ");
        s = Tall().Replace(s, " feet");
        s = Compared().Replace(s, m => m.Value.Contains('<') ? " is less than " : " is more than ");
        // "Settings > Display": a way through menus.
        s = MenuStep().Replace(s, ", ");
        // A quote that closes nothing stands for inches: a 27" screen, but not "take 10".
        s = Inches().Replace(s, m => s.AsSpan(0, m.Index).Count('"') % 2 == 1 ? m.Value : m.Groups[1].Value + (InchOf().IsMatch(s[(m.Index + m.Length)..]) ? " inch" : m.Groups[1].Value == "1" ? " inch" : " inches"));
        return Pressure().Replace(s, "$1 over $2");
    }

    private static readonly Dictionary<string, string> PerWhat = new(StringComparer.Ordinal)
    {
        ["mo"] = "month", ["yr"] = "year", ["wk"] = "week", ["hr"] = "hour", ["h"] = "hour", ["min"] = "minute", ["sec"] = "second", ["s"] = "second",
        ["kg"] = "kilogram", ["g"] = "gram", ["lb"] = "pound", ["oz"] = "ounce", ["gal"] = "gallon", ["L"] = "liter", ["dL"] = "deciliter", ["mL"] = "milliliter", ["ml"] = "milliliter",
    };

    /// <summary>"$5/month", "10 GB/day".</summary>
    private static string Per(string s) => PerUnit().Replace(s, m => " per " + (PerWhat.TryGetValue(m.Groups[1].Value, out var full) ? full : m.Groups[1].Value));

    /// <summary>"v2.1" is a version, a V8 is an engine. The parts of a version are numbers of their own: 3.12 is the twelfth.</summary>
    private static string Versions(string s) => Versioned().Replace(s, m =>
    {
        var word = m.Groups["word"]; var v = m.Groups["v"]; var number = m.Groups["n"].Value;
        if (!word.Success && !v.Success || !number.Contains('.') && v.Value != "v") return m.Value;
        var before = !word.Success ? "version " : v.Success && !word.Value.EndsWith("ersion", StringComparison.Ordinal) ? word.Value + " version " : word.Value + " ";
        return before + string.Join(" point ", number.Split('.').Select(NumberWords.Say));
    });

    private static string FullStreet(string s) => s switch { "St" => "Street", "Ave" => "Avenue", "Blvd" => "Boulevard", "Rd" => "Road", "Ln" => "Lane", "Pkwy" => "Parkway", _ => "Drive" };

    /// <summary>
    /// "12 Main St Springfield" and "Main St Springfield", but East St Louis and Mount St Helens. Whether St is a street or a saint
    /// shows in the words on both sides; "Dr" before a name is a doctor unless a house number leads.
    /// </summary>
    private static string Streets(string s)
    {
        s = Highway().Replace(s, "Highway");
        s = SureStreet().Replace(s, m => m.Groups[1].Value + " " + FullStreet(m.Groups[2].Value) + Stop(m));
        s = HouseStreet().Replace(s, m => m.Groups[2].Value == "St" && IsSaint(m.Groups["next"].Value) ? m.Value : m.Groups[1].Value + " " + FullStreet(m.Groups[2].Value) + Stop(m));
        return NamedStreet().Replace(s, m => NoStreet.Contains(m.Groups[1].Value) || IsSaint(m.Groups["next"].Value)
            ? m.Value : m.Groups[1].Value + " Street" + Stop(m));

        static bool IsSaint(string next) => Saints.Contains(next) || Saints.Contains(next.TrimEnd('s'));
        // The full stop may be the end of the sentence as well. A pause is right in both cases.
        static string Stop(Match m) => m.Groups["stop"].Success ? "." : "";
    }

    private static readonly HashSet<string> NoStreet = new(StringComparer.Ordinal)
    {
        "The", "A", "At", "In", "On", "To", "From", "Near", "By", "For", "Of", "And", "Or", "With", "Is", "Visit", "See", "Open", "Show", "Find", "Call", "Play", "Go", "Take", "Try", "Your", "My", "Our", "This", "That", "No", "Yes",
        "East", "West", "North", "South", "Mount", "Fort", "Port", "Lake", "Old", "New", "Saint", "Hotel", "Hospital", "Church", "Café", "Cafe", "Islands", "Isle", "River", "Bay", "University",
    };

    private static readonly HashSet<string> Saints = new(StringComparer.Ordinal)
    {
        "Louis", "Paul", "Petersburg", "Helen", "Helena", "Helier", "Regis", "Pancras", "John", "Patrick", "Mary", "Peter", "Pete", "James", "George", "Joseph", "Thomas", "Andrew", "Nicholas", "Nick", "Michael", "Francis", "Anthony", "Augustine",
        "Bernard", "Bart", "Kitts", "Lucia", "Vincent", "Moritz", "Tropez", "Martin", "Maarten", "Croix", "Cloud", "Charles", "Clair", "Clare", "Catharine", "Catherine", "Alban", "Ives", "Austell", "Jude", "Luke", "Mark", "Matthew", "Elizabeth",
        "Anne", "Ann", "Agnes", "Cecilia", "Laurent", "Lawrence", "Germain", "Etienne", "Gallen", "Pauli", "Denis", "Pierre", "Mirren", "Olaf", "Simon", "Monica", "Rita", "Stephen", "David", "Margaret", "Benedict", "Dominic", "Brendan", "Kilda",
        "Valentine", "Elmo", "Ignatius", "Xavier", "Teresa", "Therese", "Basil", "Christopher", "Edward", "Emilion", "Bonaventure", "Barth",
    };

    /// <summary>"December 24-26", "Dec 24 - Jan 3", "24-26 December", "12/24-12/26".</summary>
    private static string DateRanges(string s)
    {
        s = MonthDays().Replace(s, m => $"{m.Groups[1].Value} {Nth(m, 2)} to {Nth(m, 3)}");
        s = DaysOfMonth().Replace(s, m => $"{Nth(m, 1)} to {Nth(m, 2)} {m.Groups[3].Value}");
        s = MonthToMonth().Replace(s, " to ");
        return SlashedDays().Replace(s, m =>
        {
            int Get(int g) => int.Parse(m.Groups[g].Value);
            if (Get(1) is < 1 or > 12 || Get(3) is < 1 or > 12 || Get(2) is < 1 or > 31 || Get(4) is < 1 or > 31 || Parts.ContainsKey(Get(2)) && Parts.ContainsKey(Get(4))) return m.Value;
            return $"{MonthNames[Get(1) - 1]} {Nth(m, 2)} to {MonthNames[Get(3) - 1]} {Nth(m, 4)}";
        });

        static string Nth(Match m, int g) => NumberWords.Ordinal(int.Parse(m.Groups[g].Value));
    }

    [GeneratedRegex(@"(?:(?<whole>\d+) ?)?(?<part>[½¼¾⅓⅔⅛])")] private static partial Regex Fraction();
    [GeneratedRegex(@"(?<![\w.,])(\d[\d.,]*)\s?(km|cm|mm|m|ft|in|mi|yd)([²³])")] private static partial Regex Area();
    [GeneratedRegex(@"(?<=\d)\s?\+\s?(?=\d)|(?<![\w+])\+(?=\d)")] private static partial Regex Added();
    [GeneratedRegex(@"(?<![\w-])([xyzn])-(?=\d)")] private static partial Regex LessUnknown();
    [GeneratedRegex(@"(?<=\d)'(?= (?:tall|high|long|wide|deep)\b)")] private static partial Regex Tall();
    [GeneratedRegex(@"(?<=\d)=(?=\d)")] private static partial Regex Equal();
    [GeneratedRegex(@"(?<=\d)(?: [<>] |[<>])(?=\d)")] private static partial Regex Compared();
    [GeneratedRegex(@"(?<=\w) > (?=\w)")] private static partial Regex MenuStep();
    [GeneratedRegex(@"(?<![\w.'])(\d+(?:\.\d+)?)""(?![\w""])")] private static partial Regex Inches();
    [GeneratedRegex(@"^ (?!(?:and|or|by|x|is|was|are|wide|tall|long|deep|high|thick|from|to|of|in|on|at)\b)[a-z]")] private static partial Regex InchOf();
    [GeneratedRegex(@"(?<![\w/.,])(\d{3})/(\d{2,3})(?![\w/])")] private static partial Regex Pressure();
    // Not the units that the table has with their slash.
    [GeneratedRegex(@"(?<=\d|\d\s?(?!(?:km/h|m/s|MB/s|GB/s)\b)[A-Za-z%]{1,8})/(month|mo|year|yr|week|wk|day|hour|hr|h|minute|min|second|sec|s|night|person|user|seat|kg|g|lb|oz|gal|gallon|L|dL|mL|ml|serving|device|page|item)\b")] private static partial Regex PerUnit();
    [GeneratedRegex(@"(?<![\w.-])(?:(?<word>[Vv]ersion|Python|iOS|iPadOS|macOS|Android|Node|Java|Ubuntu|Firefox|Chrome) )?(?<v>[vV])?(?<n>\d+(?:\.\d+)*)(?![\w%]|[.:-]\d)")] private static partial Regex Versioned();
    [GeneratedRegex(@"\bHwy\b\.?(?= \d)")] private static partial Regex Highway();
    [GeneratedRegex(@"\b([A-Z][\w']*\.?|\d+(?:st|nd|rd|th)) (Ave|Blvd|Rd|Ln|Pkwy)\b(?:(?<stop>\.)(?=$|\s+[A-Z])|\.)?")] private static partial Regex SureStreet();
    [GeneratedRegex(@"(?<=(?<![\w.])\d+[A-Z]? (?:[NSEW]\.? )?(?:[A-Z][\w']* ){0,2})\b([A-Z][\w']*|\d+(?:st|nd|rd|th)) (St|Dr)\b(?:(?<stop>\.)(?=$|\s+[A-Z])|\.)?(?=(?:\s+(?<next>[A-Z]\w*))?)")] private static partial Regex HouseStreet();
    [GeneratedRegex(@"(?<!\w)([A-Z][\w']*|\d+(?:st|nd|rd|th)) St\b(?<stop>\.)?(?=\s+(?<next>[A-Z][\w]*))")] private static partial Regex NamedStreet();
    [GeneratedRegex(@"\b(" + Months + @") (\d{1,2})(?:st|nd|rd|th)?\s?[-–]\s?(\d{1,2})(?:st|nd|rd|th)?\b(?![:.]\d|[-–]\d)")] private static partial Regex MonthDays();
    [GeneratedRegex(@"(?<![\w/.:-])(\d{1,2})(?:st|nd|rd|th)?\s?[-–]\s?(\d{1,2})(?:st|nd|rd|th)? (" + Months + @")\b")] private static partial Regex DaysOfMonth();
    [GeneratedRegex(@"(?<=\b(?:" + Months + @") \d{1,2}(?:st|nd|rd|th)?)\s?[-–]\s?(?=(?:" + Months + @")\b)|(?<=\b(?:" + Months + @"))[-–](?=(?:" + Months + @")\b)")] private static partial Regex MonthToMonth();
    [GeneratedRegex(@"(?<![\w/.])(\d{1,2})/(\d{1,2})\s?[-–]\s?(\d{1,2})/(\d{1,2})(?![\w/])")] private static partial Regex SlashedDays();
    // "9am-5pm", "9:00-17:00", "9-10:30 AM": without it the dash stays and the voice runs over it.
    [GeneratedRegex(@"(?<![\w:.$€£/-])(\d{1,2}(?::\d{2})?(?:\s?[ap]\.?m\b\.?)?)\s?[-–]\s?(?=\d{1,2}(?::\d{2}\b|\s?[ap]\.?m\b))", RegexOptions.IgnoreCase)] private static partial Regex TimeRange();
    [GeneratedRegex(@"(?<!:)\b(\d{1,2}):(\d)\b(?![:\d])")] private static partial Regex Ratio();
    [GeneratedRegex(@"(?<=\d\s?h(?:rs?)?\s?)(\d+)\s?m\b")] private static partial Regex HourMinute();
    [GeneratedRegex(@"(?<=\d\s?(?:ft|feet|foot)\.? )(\d+) in\b(?! (?:the|a|an|my|your)\b)")] private static partial Regex FeetInches();
    [GeneratedRegex(@"(?<![\w-])[-−]\s?(?=[$€£¥]\d)|(?<=(?<![\w$€£¥])[$€£¥])[-−](?=\d)")] private static partial Regex Owed();
}
