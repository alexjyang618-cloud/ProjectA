using System.Globalization;
using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>"How many feet in a mile", "72 fahrenheit in celsius", "convert 5 foot 10 to centimeters". Exact factors, no money. Null when it is anything else, or a unit that means two things.</summary>
internal static partial class Units
{
    private enum Kind { Length, Weight, Volume, Area, Speed, Time, Data, Heat }

    /// <param name="Size">In the smallest common measure of its kind. For data: how many times a thousand.</param>
    /// <param name="Land">A gallon, a pint and a cup are not the same in Britain, so the answer says which one it is.</param>
    private sealed record Unit(Kind Kind, decimal Size, string One, string Many, int Land = 0);

    private static readonly Dictionary<string, Unit> Known = Table();

    private static Dictionary<string, Unit> Table()
    {
        var all = new Dictionary<string, Unit>();
        void Add(Kind kind, decimal size, string names, int land = 0)
        {
            var n = names.Split('|');
            foreach (var name in n) all[name] = new(kind, size, n[0], n[1], land);
        }
        // The British spelling is given back as it was said.
        void Metric(Kind kind, decimal size, string stem, string rest) { Add(kind, size, $"{stem}er|{stem}ers|{rest}"); Add(kind, size, $"{stem}re|{stem}res"); }
        Metric(Kind.Length, 1, "met", "meter"); Metric(Kind.Length, 1000, "kilomet", "km|kms"); Metric(Kind.Length, 0.01m, "centimet", "cm|cms"); Metric(Kind.Length, 0.001m, "millimet", "mm");
        Add(Kind.Length, 0.0254m, "inch|inches"); Add(Kind.Length, 0.3048m, "foot|feet|ft"); Add(Kind.Length, 0.9144m, "yard|yards|yd|yds"); Add(Kind.Length, 1609.344m, "mile|miles"); Add(Kind.Length, 1852, "nautical mile|nautical miles");
        Add(Kind.Weight, 1, "gram|grams|g|gramme|grammes"); Add(Kind.Weight, 1000, "kilogram|kilograms|kg|kgs|kilo|kilos"); Add(Kind.Weight, 0.001m, "milligram|milligrams|mg"); Add(Kind.Weight, 1_000_000, "metric ton|metric tons|tonne|tonnes");
        Add(Kind.Weight, 453.59237m, "pound|pounds|lb|lbs"); Add(Kind.Weight, 28.349523125m, "ounce|ounces|oz"); Add(Kind.Weight, 6350.29318m, "stone|stone|stones");
        Metric(Kind.Volume, 1000, "lit", "l"); Metric(Kind.Volume, 1, "millilit", "ml"); Metric(Kind.Volume, 10, "centilit", "cl");
        Add(Kind.Volume, 3785.411784m, "gallon|gallons", 1); Add(Kind.Volume, 946.352946m, "quart|quarts", 1); Add(Kind.Volume, 473.176473m, "pint|pints", 1);
        Add(Kind.Volume, 236.5882365m, "cup|cups", 2); Add(Kind.Volume, 29.5735295625m, "fluid ounce|fluid ounces|fl oz", 2); Add(Kind.Volume, 14.78676478125m, "tablespoon|tablespoons|tbsp"); Add(Kind.Volume, 4.92892159375m, "teaspoon|teaspoons|tsp");
        foreach (var (name, size) in new[] { ("met", 1m), ("kilomet", 1_000_000m), ("centimet", 0.0001m) }) Metric(Kind.Area, size, "square " + name, name == "met" ? "sqm" : name == "kilomet" ? "square km" : "square cm");
        Add(Kind.Area, 0.09290304m, "square foot|square feet|sq ft"); Add(Kind.Area, 0.00064516m, "square inch|square inches"); Add(Kind.Area, 0.83612736m, "square yard|square yards"); Add(Kind.Area, 2589988.110336m, "square mile|square miles");
        Add(Kind.Area, 10_000, "hectare|hectares"); Add(Kind.Area, 4046.8564224m, "acre|acres");
        Add(Kind.Speed, 1, "kilometer per hour|kilometers per hour|km/h|kmh|kph|kilometers an hour"); Add(Kind.Speed, 1, "kilometre per hour|kilometres per hour|kilometres an hour"); Add(Kind.Speed, 1.609344m, "mile per hour|miles per hour|mph|miles an hour");
        Add(Kind.Speed, 3.6m, "meter per second|meters per second|m/s|meters a second"); Add(Kind.Speed, 3.6m, "metre per second|metres per second"); Add(Kind.Speed, 1.852m, "knot|knots"); Add(Kind.Speed, 1.09728m, "foot per second|feet per second");
        Add(Kind.Time, 1, "second|seconds"); Add(Kind.Time, 60, "minute|minutes"); Add(Kind.Time, 3600, "hour|hours"); Add(Kind.Time, 86400, "day|days"); Add(Kind.Time, 604800, "week|weeks");
        // Bits are another thing, and "mb" is never written for them in speech.
        Add(Kind.Data, 0, "byte|bytes"); Add(Kind.Data, 1, "kilobyte|kilobytes|kb"); Add(Kind.Data, 2, "megabyte|megabytes|mb"); Add(Kind.Data, 3, "gigabyte|gigabytes|gb"); Add(Kind.Data, 4, "terabyte|terabytes|tb"); Add(Kind.Data, 5, "petabyte|petabytes|pb");
        Add(Kind.Heat, 1, "degree Fahrenheit|degrees Fahrenheit|fahrenheit|degrees fahrenheit|degree fahrenheit|degrees f|f"); Add(Kind.Heat, 2, "degree Celsius|degrees Celsius|celsius|degrees celsius|degree celsius|degrees c|c|centigrade|degrees centigrade"); Add(Kind.Heat, 3, "kelvin|kelvin");
        return all;
    }

    private static readonly Unit FluidOunce = Known["fluid ounce"];

    public static string? Answer(string low)
    {
        if (Tight().Replace(low.Replace("°", " degrees "), "$1 $2") is var text && Asked().Match(text) is not { Success: true } m) return null;
        try { return Convert(Spoken.Parts(m.Groups["a"].Value), Spoken.Parts(m.Groups["u"].Value), m.Groups["q"].Success); }
        catch (OverflowException) { return null; }
    }

    private static string? Convert(string[] w, string[] target, bool asked)
    {
        var end = 0;
        if (Name(target, ref end) is not { } to || end != target.Length || w.Length == 0) return null;
        // "A mile to feet" is only a question when it was asked as one.
        if (!asked && w[0] is ("a" or "an" or "half" or "one")) return null;
        var at = 0;
        var below = w[0] is "minus" or "negative" or "-";
        if (below) at++;
        else if (w[0].Length > 1 && w[0][0] == '-') { below = true; w[0] = w[0][1..]; }
        var parts = new List<(decimal N, Unit U)>();
        while (at < w.Length)
        {
            if (parts.Count > 0 && w[at] == "and" && at + 1 < w.Length) at++;
            if (Amount(w, ref at) is not { } n) return null;
            Unit unit;
            if (at == w.Length && parts is [{ U.One: "foot" }] && n < 12) unit = Known["inch"];     // "5 foot 10"
            else if (Name(w, ref at) is { } named) unit = named;
            else return null;
            // "A mile and a half"
            if (at + 3 == w.Length && w[at] == "and" && w[at + 1] == "a" && w[at + 2] == "half") { n += 0.5m; at += 3; }
            parts.Add((n, unit));
        }
        if (parts.Count is 0 or > 3) return null;
        // An ounce is a weight, or a measure for what is liquid. The other side says which.
        Unit Ounce(Unit u, Unit other) => u.One == "ounce" && other.Kind == Kind.Volume ? FluidOunce : u;
        to = Ounce(to, parts[0].U);
        parts = [.. parts.Select(p => (p.N, Ounce(p.U, to)))];
        var kind = to.Kind;
        for (var i = 0; i < parts.Count; i++)
            if (parts[i].U.Kind != kind || parts[i].U.Size == to.Size || i > 0 && (kind is Kind.Heat or Kind.Data or Kind.Speed or Kind.Area || parts[i].U.Size >= parts[i - 1].U.Size)) return null;
        if (below && kind != Kind.Heat) return null;
        // A gallon has eight pints everywhere, but a pint of one country is not a pint of the other in liters.
        var land = parts.Any(p => p.U.Land != to.Land) || parts.Count > 1;
        string Say(decimal n, Unit u, string text) => $"{text} {(land && u.Land > 0 ? "US " : "")}{(n == 1 ? u.One : u.Many)}";
        var said = (below ? "minus " : "") + string.Join(' ', parts.Select(p => Say(p.N, p.U, Plain(p.N))));
        var (first, from) = parts[0];
        if (kind == Kind.Heat)
        {
            if (below) first = -first;
            var kelvin = from.Size switch { 1 => (first + 459.67m) * 5 / 9, 2 => first + 273.15m, _ => first };
            if (kelvin < 0) return null;
            var heat = to.Size switch { 1 => kelvin * 9 / 5 - 459.67m, 2 => kelvin - 273.15m, _ => kelvin };
            var round = Math.Round(heat, 1);
            var close = Math.Abs(heat - round) < 0.0000001m;
            if (round == 0) round = 0;
            return Done(said, $"{(close ? "" : "about ")}{(round < 0 ? "minus " : "")}{Plain(Math.Abs(round))} {(Math.Abs(round) == 1 ? to.One : to.Many)}");
        }
        if (kind == Kind.Data)
        {
            decimal By(decimal thousand) { var v = first; for (var i = 0; i < Math.Abs(from.Size - to.Size); i++) v = from.Size > to.Size ? v * thousand : v / thousand; return v; }
            return Number(By(1000)) is { } ten && Number(By(1024)) is { } two ? Done(said, $"{Say(By(1000), to, ten)}, or {two} the way Windows counts") : null;
        }
        var value = parts.Sum(p => p.N * p.U.Size) / to.Size;
        return Number(value) is { } number ? Done(said, Say(Math.Round(value, 4), to, number)) : null;
    }

    private static string Done(string said, string answer) => $"{Spoken.Upper(said)} is {answer}.";

    /// <summary>"5", "a", "half a", "two and a half".</summary>
    private static decimal? Amount(string[] w, ref int at)
    {
        if (at >= w.Length) return null;
        if (w[at] == "half" && at + 1 < w.Length && w[at + 1] is "a" or "an") { at += 2; return 0.5m; }
        if (w[at] is "a" or "an" && !(at + 1 < w.Length && w[at + 1] is "hundred" or "thousand" or "million")) { at++; if (at < w.Length && w[at] == "half") { at++; return 0.5m; } return 1; }
        if (Spoken.Number(w, ref at) is not { } n || n > 1_000_000_000_000m) return null;
        if (at + 3 < w.Length && w[at] == "and" && w[at + 1] == "a" && w[at + 2] == "half") { at += 3; n += 0.5m; }
        return n;
    }

    private static Unit? Name(string[] w, ref int at)
    {
        for (var n = Math.Min(3, w.Length - at); n > 0; n--)
            if (Known.TryGetValue(string.Join(' ', w[at..(at + n)]), out var unit)) { at += n; return unit; }
        return null;
    }

    private static string Plain(decimal n) => n.ToString("#,##0.####", CultureInfo.InvariantCulture);

    /// <summary>As exact as anybody wants it, and "about" when something was left out. Null: too small to be said.</summary>
    private static string? Number(decimal n)
    {
        var exact = Math.Round(n, n >= 100 ? 1 : n >= 10 ? 2 : 4);
        if (Math.Abs(n - exact) < 0.000000000001m && (n == 0 || exact != 0)) return Plain(exact);
        if (n < 0.0001m) return null;
        var places = n >= 1000 ? 0 : n >= 100 ? 1 : n >= 1 ? 2 : n >= 0.1m ? 3 : n >= 0.01m ? 4 : 5;
        return "about " + Math.Round(n, places).ToString("#,##0.#####", CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"^((?!how many )((?<q>what's|what is|whats|convert|how much is|how long is|how far is) )?(?<a>.+) (in|to|into|as) (?<u>\S+( \S+){0,2})|(?<q>how many) (?<u>\S+( \S+){0,2}?) (are there in|are in|is in|is|are|in|makes|make up|make) (?<a>.+))$", RegexOptions.ExplicitCapture)] private static partial Regex Asked();
    /// <summary>"10km" is two words.</summary>
    [GeneratedRegex(@"(\d)([a-z])")] private static partial Regex Tight();
}
