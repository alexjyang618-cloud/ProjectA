using System.Globalization;

namespace Cue.Core.Voice;

/// <summary>Numbers as English words, for reading aloud.</summary>
public static class NumberWords
{
    private static readonly string[] Small =
    [
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen",
        "fifteen", "sixteen", "seventeen", "eighteen", "nineteen",
    ];
    private static readonly string[] Tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];
    private static readonly (long Size, string Name)[] Big = [(1_000_000_000_000, "trillion"), (1_000_000_000, "billion"), (1_000_000, "million"), (1000, "thousand")];

    public static string Whole(long n)
    {
        if (n < 0) return "minus " + Whole(n == long.MinValue ? long.MaxValue : -n);
        if (n < 20) return Small[n];
        if (n < 100) return Tens[n / 10] + (n % 10 == 0 ? "" : "-" + Small[n % 10]);
        if (n < 1000) return Small[n / 100] + " hundred" + (n % 100 == 0 ? "" : " " + Whole(n % 100));
        foreach (var (size, name) in Big)
            if (n >= size) return Whole(n / size) + " " + name + (n % size == 0 ? "" : " " + Whole(n % size));
        return n.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>"1,234.5" or "007": commas are allowed, digits behind the point are read one by one, and so are leading zeros and very long numbers.</summary>
    public static string Say(string number)
    {
        var s = number.Replace(",", "");
        var minus = s.StartsWith('-') || s.StartsWith('−');
        if (minus) s = s[1..];
        var parts = s.Split('.', 2);
        var whole = parts[0].Length == 0 ? "zero"
            : parts[0].Length > 15 || (parts[0].Length > 1 && parts[0][0] == '0') ? Digits(parts[0])
            : Whole(long.Parse(parts[0], CultureInfo.InvariantCulture));
        var said = parts.Length > 1 && parts[1].Length > 0 ? whole + " point " + Digits(parts[1]) : whole;
        return minus ? "minus " + said : said;
    }

    public static string Digits(string digits) => string.Join(' ', digits.Where(char.IsAsciiDigit).Select(d => Small[d - '0']));

    /// <summary>1984: "nineteen eighty-four". 2005: "two thousand five". 1900: "nineteen hundred".</summary>
    public static string Year(int y)
    {
        if (y is < 1100 or > 2999 || y is >= 2000 and < 2010) return Whole(y);
        var (first, last) = (y / 100, y % 100);
        return last == 0 ? (first % 10 == 0 ? Whole(y) : Whole(first) + " hundred") : Whole(first) + " " + (last < 10 ? "oh " + Small[last] : Whole(last));
    }

    public static string Ordinal(long n)
    {
        var words = Whole(n);
        var cut = words.LastIndexOfAny([' ', '-']) + 1;
        var last = words[cut..];
        var said = last switch
        {
            "one" => "first", "two" => "second", "three" => "third", "five" => "fifth", "eight" => "eighth", "nine" => "ninth", "twelve" => "twelfth",
            _ when last.EndsWith('y') => last[..^1] + "ieth",
            _ => last + "th",
        };
        return words[..cut] + said;
    }
}
