using System.Globalization;

namespace Cue.Core.Session;

/// <summary>Simple sums, said or written: "12 times 8", "15 percent of 80", "half of 90", "3 + 4 * 2". Null when it is anything else.</summary>
internal static class Sums
{
    public static (string Question, string Answer)? Solve(string text, bool asked)
    {
        var w = Spoken.Parts(text.Replace("*", " * ").Replace("/", " / ").Replace("+", " + "));
        if (w.Length is < 2 or > 24) return null;
        try
        {
            var at = 0;
            var signs = false;
            if (Expression(w, ref at, ref signs) is not { } value || at != w.Length) return null;
            // "24/7" or "7-11" is only a sum when it was asked as one.
            if (signs && !asked) return null;
            var exact = Math.Round(value, 4);
            var answer = exact.ToString("#,##0.####", CultureInfo.InvariantCulture);
            return (string.Join(' ', w), exact == value ? answer : "about " + answer);
        }
        catch (OverflowException) { return null; }
        catch (DivideByZeroException) { return null; }
    }

    /// <summary>Times and divided by bind tighter than plus and minus.</summary>
    private static decimal? Expression(string[] w, ref int at, ref bool signs)
    {
        if (Special(w, ref at) is { } special) return special;
        var any = false;
        if (Raised(w, ref at, ref any) is not { } first) return null;
        decimal sum = 0, term = first;
        while (at < w.Length)
        {
            var op = Operator(w, ref at, ref signs);
            if (op == ' ' || Raised(w, ref at, ref any) is not { } next) return null;
            any = true;
            switch (op)
            {
                case '+': sum += term; term = next; break;
                case '-': sum += term; term = -next; break;
                case '*': term *= next; break;
                case '/': term /= next; break;
            }
        }
        return any ? sum + term : null;
    }

    /// <summary>A number with its power, which binds tighter than all else: "10 minus 3 to the power of 2" is 1.</summary>
    private static decimal? Raised(string[] w, ref int at, ref bool any)
    {
        if (Spoken.Number(w, ref at) is not { } value) return null;
        if (at + 3 >= w.Length || (w[at], w[at + 1], w[at + 2], w[at + 3]) is not ("to", "the", "power", "of")) return value;
        at += 4;
        any = true;
        return Raised(w, ref at, ref any) is { } power ? Power(value, power) : null;
    }

    private static decimal? Special(string[] w, ref int at)
    {
        var i = at;
        if (i < w.Length && w[i] == "the") i++;
        if (i + 2 < w.Length && w[i] == "square" && w[i + 1] == "root" && w[i + 2] == "of")
        {
            i += 3;
            if (Spoken.Number(w, ref i) is not { } n || i != w.Length || n < 0) return null;
            at = i;
            return Math.Round((decimal)Math.Sqrt((double)n), 10);
        }
        if (i + 1 < w.Length && w[i] == "half" && w[i + 1] == "of")
        {
            i += 2;
            if (Spoken.Number(w, ref i) is not { } n || i != w.Length) return null;
            at = i;
            return n / 2;
        }
        i = at;
        if (Spoken.Number(w, ref i) is not { } first || i >= w.Length) return null;
        if (w[i] == "percent" && i + 1 < w.Length && w[i + 1] == "of")
        {
            i += 2;
            if (Spoken.Number(w, ref i) is not { } n || i != w.Length) return null;
            at = i;
            return first * n / 100;
        }
        // "20 percent off 50", with "off of" too.
        if (w[i] == "percent" && i + 1 < w.Length && w[i + 1] == "off")
        {
            i += 2;
            if (i < w.Length && w[i] == "of") i++;
            if (first > 100 || Spoken.Number(w, ref i) is not { } n || i != w.Length) return null;
            at = i;
            return n - first * n / 100;
        }
        if (w[i] is "squared" or "cubed" && i + 1 == w.Length) { at = i + 1; return w[i] == "squared" ? first * first : first * first * first; }
        return null;
    }

    private static char Operator(string[] w, ref int at, ref bool signs)
    {
        bool Next(int ahead, string word, int i) => i + ahead < w.Length && w[i + ahead] == word;
        switch (w[at])
        {
            case "plus": at++; return '+';
            case "+": at++; return '+';
            case "minus": at++; return '-';
            case "-": case "–": signs = true; at++; return '-';
            case "times": at++; return '*';
            case "x": case "*": at++; return '*';
            case "multiplied" when Next(1, "by", at): at += 2; return '*';
            case "divided" when Next(1, "by", at): at += 2; return '/';
            case "/": signs = true; at++; return '/';
            case "over": signs = true; at++; return '/';
            default: return ' ';
        }
    }

    private static decimal? Power(decimal a, decimal b)
    {
        if (b != Math.Floor(b) || b is < 0 or > 60) return null;
        decimal r = 1;
        for (var i = 0; i < b; i++) r *= a;
        return r;
    }
}
