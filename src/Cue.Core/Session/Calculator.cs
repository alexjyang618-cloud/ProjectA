using System.Globalization;
using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>
/// The calc step: "(1200 + 1850 + 600) / 3", "sum(12.50, 8, 3.20) * 1.2", "avg(4, 8)". The quick model adds up five numbers from a
/// screen wrongly now and then; this does not. Null when it is no sum.
/// </summary>
internal static partial class Calculator
{
    public static string? Solve(string text)
    {
        var s = Joined(text).Replace('×', '*').Replace('÷', '/').Replace('−', '-').Replace("$", "").Replace("€", "").Replace("£", "").Replace("=", "");
        var at = 0;
        try
        {
            if (Sum(s, ref at) is not { } value || !End(s, ref at)) return null;
            var exact = Math.Round(value, 6);
            return (exact == value ? "" : "about ") + exact.ToString("#,##0.######", CultureInfo.InvariantCulture);
        }
        catch (OverflowException) { return null; }
        catch (DivideByZeroException) { return null; }
    }

    /// <summary>
    /// Thousands: "1,200 + 300" has two numbers, and so has "sum(450,300)", because in a list a comma stands between two numbers. Only
    /// where the other commas of a list are plainly different, as in "sum(1,200, 300)", does the narrow one belong to a number.
    /// </summary>
    private static string Joined(string text)
    {
        // The bracket each place is in: where it begins, and whether it holds a list.
        var open = new Stack<(int At, bool List)>();
        var inside = new (int At, bool List)[text.Length];
        var wide = new HashSet<int>();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '(') { open.Push((i, ListName().IsMatch(text.AsSpan(0, i)))); continue; }
            if (text[i] == ')') { open.TryPop(out _); continue; }
            inside[i] = open.TryPeek(out var now) ? now : (-1, false);
            if (text[i] == ';' || text[i] == ',' && i + 1 < text.Length && (char.IsWhiteSpace(text[i + 1]) || text[i + 1] is '$' or '€' or '£')) wide.Add(inside[i].At);
        }
        return Thousands().Replace(text, m => inside[m.Index] is (var at, true) && !wide.Contains(at) ? m.Value : m.Value.Replace(",", ""));
    }

    [GeneratedRegex(@"(?<![\d.,])\d{1,3}(?:,\d{3})+(?!\d)")] private static partial Regex Thousands();
    /// <summary>Those that take several numbers. A root has one, and nobody rounds to 200 places.</summary>
    [GeneratedRegex(@"\b(?:sum|avg|average|mean|min|max)\s*$", RegexOptions.IgnoreCase)] private static partial Regex ListName();

    private static void Skip(string s, ref int at) { while (at < s.Length && char.IsWhiteSpace(s[at])) at++; }
    private static bool End(string s, ref int at) { Skip(s, ref at); return at == s.Length; }
    private static bool Take(string s, ref int at, char c) { Skip(s, ref at); if (at < s.Length && s[at] == c) { at++; return true; } return false; }

    private static decimal? Sum(string s, ref int at)
    {
        if (Product(s, ref at) is not { } value) return null;
        while (true)
        {
            var minus = false;
            if (!Take(s, ref at, '+') && !(minus = Take(s, ref at, '-'))) return value;
            if (Product(s, ref at) is not { } next) return null;
            value += minus ? -next : next;
        }
    }

    private static decimal? Product(string s, ref int at)
    {
        if (Factor(s, ref at) is not { } value) return null;
        while (true)
        {
            var divide = false;
            if (!Take(s, ref at, '*') && !(divide = Take(s, ref at, '/'))) return value;
            if (Factor(s, ref at) is not { } next) return null;
            value = divide ? value / next : value * next;
        }
    }

    private static decimal? Factor(string s, ref int at)
    {
        if (Take(s, ref at, '-')) return -Factor(s, ref at);
        if (Value(s, ref at) is not { } value) return null;
        if (Take(s, ref at, '%')) value /= 100;
        if (!Take(s, ref at, '^')) return value;
        if (Factor(s, ref at) is not { } power || Math.Abs(power) > 60) return null;
        return (decimal)Math.Pow((double)value, (double)power);
    }

    private static decimal? Value(string s, ref int at)
    {
        if (Take(s, ref at, '(')) return Sum(s, ref at) is { } inside && Take(s, ref at, ')') ? inside : null;
        var start = at;
        while (at < s.Length && (char.IsAsciiDigit(s[at]) || s[at] == '.')) at++;
        if (at > start) return decimal.TryParse(s.AsSpan(start, at - start), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? n : null;
        while (at < s.Length && char.IsAsciiLetter(s[at])) at++;
        var name = s[start..at].ToLowerInvariant();
        if (name.Length == 0 || !Take(s, ref at, '(')) return null;
        var all = new List<decimal>();
        do { if (Sum(s, ref at) is not { } one) return null; all.Add(one); } while (Take(s, ref at, ',') || Take(s, ref at, ';'));
        if (!Take(s, ref at, ')')) return null;
        return name switch
        {
            "sum" => all.Sum(), "avg" or "average" or "mean" => all.Average(), "min" => all.Min(), "max" => all.Max(),
            "sqrt" when all is [>= 0] => (decimal)Math.Sqrt((double)all[0]), "round" when all is [_] or [_, >= 0 and <= 10] => Math.Round(all[0], all.Count > 1 ? (int)all[1] : 0, MidpointRounding.AwayFromZero),
            _ => null,
        };
    }
}
