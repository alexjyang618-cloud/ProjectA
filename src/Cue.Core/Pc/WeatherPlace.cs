using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cue.Core.Pc;

/// <summary>A place on the map, as the lookup gave it.</summary>
public sealed record Spot(string Name, string Region, string Country, double Lat, double Lon)
{
    /// <summary>"Boston, Massachusetts" at home, "Paris, France" elsewhere.</summary>
    public string Label => string.Join(", ", new[] { Name, Country is "United States" or "Canada" or "Australia" ? Region : Country }.Where(p => p.Length > 0).Distinct());
}

/// <summary>What people say for a place, and choosing among places of the same name.</summary>
public static partial class WeatherPlace
{
    [GeneratedRegex(@"\b(?:right now|now|today|tonight|tomorrow(?: (?:morning|afternoon|evening|night))?|this (?:week|weekend|morning|afternoon|evening)|next week|the week|the weekend|(?:on )?(?:mon|tues|wednes|thurs|fri|satur|sun)day(?=\s*$|\s+(?:in|at|for)\s)|weather|forecast)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TimeWords();
    [GeneratedRegex(@"^(?:here|home|near me|nearby|my place|my city|my town|outside|local|current location|my location|where i live)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HomeWords();

    /// <summary>The place without time words ("Boston tomorrow" is Boston). Empty means the owner's own place.</summary>
    public static string Clean(string said)
    {
        var s = TimeWords().Replace(said, " ");
        s = string.Join(' ', s.Split([' ', '"'], StringSplitOptions.RemoveEmptyEntries)).Trim(' ', ',', '.');
        s = Regex.Replace(s, @"^(?:in|at|for|near)\s+|^(?:in|at|for|near)$|\s+(?:in|at|for|on)$", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Trim(' ', ',');
        return HomeWords().IsMatch(s) ? "" : s;
    }

    /// <summary>The lookups to try, the whole text first. The service does not know "Paris Texas", but it knows Paris and we know Texas.</summary>
    public static IEnumerable<(string Name, string Hint)> Tries(string place)
    {
        yield return (place, "");
        var comma = place.IndexOf(',');
        if (comma > 0) { yield return (place[..comma].Trim(), place[(comma + 1)..].Trim()); yield break; }
        var words = place.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int hint = 1; hint <= Math.Min(3, words.Length - 1); hint++)
            yield return (string.Join(' ', words[..^hint]), string.Join(' ', words[^hint..]));
    }

    public static string LookupUrl(string name) => "https://geocoding-api.open-meteo.com/v1/search?count=10&language=en&format=json&name=" + Uri.EscapeDataString(name);

    /// <summary>The place that fits best in the lookup's answer, or null. A hint such as "MA" or "France" must fit.</summary>
    /// <param name="homeCountry">Two letters. Only used to choose between places of the same name and size.</param>
    public static Spot? Choose(string json, string hint, string homeCountry = "")
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return null;
        (Spot Spot, double Score)? best = null;
        double order = 0;
        foreach (var r in results.EnumerateArray())
        {
            if (Text(r, "name") is not { Length: > 0 } name || Number(r, "latitude") is not { } lat || Number(r, "longitude") is not { } lon) continue;
            string region = Text(r, "admin1"), country = Text(r, "country"), code = Text(r, "country_code"), feature = Text(r, "feature_code");
            if (hint.Length > 0 && !Fits(hint, region, Text(r, "admin2"), country, code)) continue;
            // The service puts the likeliest first. Towns beat airports and mountains.
            var score = -0.4 * order++ + (feature.StartsWith("PPL", StringComparison.Ordinal) ? 3 : feature.StartsWith("ADM", StringComparison.Ordinal) ? 1 : 0)
                + Math.Log10(1 + (Number(r, "population") ?? 0)) * 0.5 + (code.Equals(homeCountry, StringComparison.OrdinalIgnoreCase) ? 0.5 : 0);
            if (best is null || score > best.Value.Score) best = (new(name, region, country, lat, lon), score);
        }
        return best?.Spot;
    }

    private static bool Fits(string hint, string region, string county, string country, string code)
    {
        // "Austin, TX, USA": every part must fit something.
        foreach (var part in hint.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var h = Words.Squash(part);
            if (h.Length == 0) continue;
            var full = States.TryGetValue(h, out var state) && code is "US" or "CA" ? state ?? h : h;
            var ok = Words.Squash(region) == full || Words.Squash(county) == h || Words.Squash(country) == h || Words.Squash(code) == h
                || (h is "usa" or "us" or "america" && code == "US") || (h is "uk" or "england" or "britain" or "greatbritain" && code == "GB");
            if (!ok) return false;
        }
        return true;
    }

    private static readonly Dictionary<string, string> States = """
        al Alabama ak Alaska az Arizona ar Arkansas ca California co Colorado ct Connecticut de Delaware fl Florida ga Georgia hi Hawaii id Idaho il Illinois in Indiana ia Iowa
        ks Kansas ky Kentucky la Louisiana me Maine md Maryland ma Massachusetts mi Michigan mn Minnesota ms Mississippi mo Missouri mt Montana ne Nebraska nv Nevada nh NewHampshire
        nj NewJersey nm NewMexico ny NewYork nc NorthCarolina nd NorthDakota oh Ohio ok Oklahoma or Oregon pa Pennsylvania ri RhodeIsland sc SouthCarolina sd SouthDakota
        tn Tennessee tx Texas ut Utah vt Vermont va Virginia wa Washington wv WestVirginia wi Wisconsin wy Wyoming dc DistrictofColumbia
        on Ontario qc Quebec bc BritishColumbia ab Alberta mb Manitoba sk Saskatchewan ns NovaScotia nb NewBrunswick
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Chunk(2).ToDictionary(p => p[0], p => p[1].ToLowerInvariant());

    private static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    private static double? Number(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}

/// <summary>How the owner reads weather, from the region set in Windows.</summary>
public sealed record WeatherUnits(bool Fahrenheit, bool Miles, bool Inches)
{
    public static WeatherUnits Metric { get; } = new(false, false, false);
    public static WeatherUnits American { get; } = new(true, true, true);

    public static WeatherUnits For(string countryCode) => countryCode.ToUpperInvariant() switch
    {
        "US" or "PR" or "GU" or "VI" or "LR" or "BS" or "BZ" or "KY" or "PW" or "FM" or "MH" => American,
        // Britain measures the wind in miles and the heat in Celsius.
        "GB" => new(false, true, false),
        _ => Metric,
    };

    public string Degree => Fahrenheit ? "°F" : "°C";
    public string Wind => Miles ? "mph" : "km/h";
    public string Rain => Inches ? "in" : "mm";
}
