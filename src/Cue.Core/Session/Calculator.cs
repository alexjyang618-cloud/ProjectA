using System.Globalization;

namespace Cue.Core.Session;

/// <summary>
/// The calc step: "(1200 + 1850 + 600) / 3", "sum(12.50, 8, 3.20) * 1.2", "avg(4, 8)". The quick model adds up five numbers from a
/// screen wrongly now and then; this does not. Null when it is no sum.
/// </summary>
internal static class Calculator
{
    public static string? Solve(string text)
    {
        // Thousands: 1,200 is one number, but sum(1, 200) has two.
        var s = System.Text.RegularExpressions.Regex.Replace(text, @"(?<=\d),(?=\d{3}(?!\d))", "").Replace('×', '*').Replace('÷', '/').Replace('−', '-').Replace("$", "").Replace("€", "").Replace("£", "").Replace("=", "");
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
