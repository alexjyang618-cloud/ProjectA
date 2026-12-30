using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>
/// "What time is it in Tokyo": from the time zones that Windows knows. Only places with one time zone and one meaning. "The US" and
/// "Australia" have several, "Birmingham" and "Georgia" are two places, and countries that changed their clocks lately may be wrong on an
/// older Windows: all of those are for Claude.
/// </summary>
internal static partial class WorldClock
{
    // Zone, then every place in it. The first letters are as they are written in the answer.
    private const string Places = """
        Asia/Tokyo|Tokyo|Japan|Osaka|Kyoto|Yokohama|Nagoya|Sapporo|Fukuoka|Hiroshima
        Asia/Seoul|Seoul|South Korea|Korea|Busan
        Asia/Shanghai|Beijing|Shanghai|China|Shenzhen|Guangzhou|Chengdu|Wuhan
        Asia/Hong_Kong|Hong Kong
        Asia/Taipei|Taipei|Taiwan
        Asia/Singapore|Singapore
        Asia/Kuala_Lumpur|Kuala Lumpur|Malaysia
        Asia/Manila|Manila|the Philippines
        Asia/Bangkok|Bangkok|Thailand|Phuket
        Asia/Ho_Chi_Minh|Ho Chi Minh City|Vietnam|Hanoi|Saigon
        Asia/Jakarta|Jakarta
        Asia/Makassar|Bali
        Asia/Kolkata|Mumbai|India|Delhi|New Delhi|Bangalore|Bengaluru|Chennai|Kolkata
        Asia/Karachi|Karachi|Pakistan|Lahore|Islamabad
        Asia/Dhaka|Dhaka|Bangladesh
        Asia/Colombo|Colombo|Sri Lanka
        Asia/Kathmandu|Kathmandu|Nepal
        Asia/Dubai|Dubai|the UAE|the United Arab Emirates|Abu Dhabi
        Asia/Riyadh|Riyadh|Saudi Arabia|Jeddah
        Asia/Qatar|Doha|Qatar
        Asia/Kuwait|Kuwait|Kuwait City
        Asia/Jerusalem|Israel|Tel Aviv|Jerusalem
        Europe/Istanbul|Istanbul|Turkey|Ankara
        Europe/London|London|the UK|the United Kingdom|England|Scotland|Wales|Britain|Great Britain|Edinburgh|Glasgow|Liverpool|Oxford|Belfast|Cardiff
        Europe/Dublin|Dublin|Ireland
        Atlantic/Reykjavik|Reykjavik|Iceland
        Europe/Paris|Paris|France|Marseille|Bordeaux|Toulouse|Strasbourg
        Europe/Berlin|Berlin|Germany|Munich|Hamburg|Frankfurt|Cologne|Stuttgart|Düsseldorf|Leipzig
        Europe/Madrid|Madrid|Barcelona|Seville
        Europe/Lisbon|Lisbon|Porto
        Europe/Rome|Rome|Italy|Milan|Venice|Turin|Bologna
        Europe/Zurich|Zurich|Switzerland|Bern|Basel
        Europe/Vienna|Vienna|Austria|Salzburg
        Europe/Amsterdam|Amsterdam|the Netherlands|Holland|Rotterdam|The Hague
        Europe/Brussels|Brussels|Belgium|Antwerp
        Europe/Luxembourg|Luxembourg
        Europe/Copenhagen|Copenhagen|Denmark
        Europe/Stockholm|Stockholm|Sweden|Gothenburg|Malmö
        Europe/Oslo|Oslo|Norway
        Europe/Helsinki|Helsinki|Finland
        Europe/Warsaw|Warsaw|Poland|Krakow
        Europe/Prague|Prague|the Czech Republic|Czechia
        Europe/Bratislava|Bratislava|Slovakia
        Europe/Budapest|Budapest|Hungary
        Europe/Bucharest|Bucharest|Romania
        Europe/Sofia|Sofia|Bulgaria
        Europe/Athens|Athens|Greece
        Europe/Zagreb|Zagreb|Croatia
        Europe/Belgrade|Belgrade|Serbia
        Europe/Ljubljana|Ljubljana|Slovenia
        Europe/Kyiv|Kyiv|Ukraine|Kiev
        Europe/Tallinn|Tallinn|Estonia
        Europe/Riga|Riga|Latvia
        Europe/Vilnius|Vilnius|Lithuania
        Europe/Moscow|Moscow
        Africa/Cairo|Cairo|Egypt
        Africa/Nairobi|Nairobi|Kenya
        Africa/Lagos|Lagos|Nigeria
        Africa/Accra|Accra|Ghana
        Africa/Addis_Ababa|Addis Ababa|Ethiopia
        Africa/Johannesburg|Johannesburg|South Africa|Cape Town|Pretoria
        America/New_York|New York|New York City|Boston|Philadelphia|Washington DC|Miami|Atlanta|Orlando|Tampa|Detroit|Pittsburgh|Baltimore|Cleveland|Cincinnati|Charlotte|Buffalo|Connecticut|Delaware|Maine|Maryland|Massachusetts|New Hampshire|New Jersey|North Carolina|Ohio|Pennsylvania|Rhode Island|South Carolina|Vermont|Virginia|West Virginia
        America/Chicago|Chicago|Houston|Dallas|Austin|San Antonio|Fort Worth|New Orleans|Minneapolis|Milwaukee|St Louis|Saint Louis|Nashville|Memphis|Kansas City|Oklahoma City|Omaha|Alabama|Arkansas|Illinois|Iowa|Louisiana|Minnesota|Mississippi|Missouri|Oklahoma|Wisconsin
        America/Denver|Denver|Salt Lake City|Albuquerque|Boise|Colorado|Montana|New Mexico|Utah|Wyoming
        America/Phoenix|Phoenix|Tucson|Scottsdale
        America/Los_Angeles|Los Angeles|LA|San Francisco|Seattle|San Diego|Las Vegas|Sacramento|Oakland|California|Washington state|Silicon Valley
        America/Anchorage|Anchorage|Juneau
        Pacific/Honolulu|Hawaii|Honolulu|Maui
        America/Toronto|Toronto|Ottawa|Montreal|Quebec City
        America/Winnipeg|Winnipeg|Manitoba
        America/Edmonton|Calgary|Edmonton|Alberta
        America/Halifax|Halifax|Nova Scotia
        America/St_Johns|Newfoundland
        America/Mexico_City|Mexico City|Guadalajara|Monterrey
        America/Cancun|Cancun
        America/Puerto_Rico|Puerto Rico|San Juan
        America/Jamaica|Jamaica
        America/Costa_Rica|Costa Rica
        America/Panama|Panama
        America/Bogota|Bogota|Colombia|Medellin
        America/Lima|Lima|Peru
        America/Argentina/Buenos_Aires|Buenos Aires|Argentina
        America/Sao_Paulo|Sao Paulo|Rio de Janeiro|Rio|Brasilia
        America/Santiago|Santiago
        Australia/Sydney|Sydney|Canberra|New South Wales
        Australia/Melbourne|Melbourne
        Australia/Brisbane|Brisbane|Queensland
        Australia/Adelaide|Adelaide
        Australia/Perth|Perth|Western Australia
        Pacific/Auckland|Auckland|Wellington|Christchurch
        Etc/UTC|UTC|GMT|Greenwich
        """;

    /// <summary>By the letters of the name. A two-letter name is only taken in capitals by the recogniser, so "LA" is safe after "in".</summary>
    private static readonly Dictionary<string, (string Name, string Zone)> Known = Places.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('|'))
        .SelectMany(l => l.Skip(1).Select(name => (Key: Key(name), Name: name, Zone: l[0]))).ToDictionary(p => p.Key, p => (p.Name, p.Zone));

    internal static IEnumerable<string> Zones => Known.Values.Select(v => v.Zone).Distinct();
    internal static int Count => Known.Count;

    public static string? Answer(string low, IClock clock)
    {
        if (Time().Match(low) is { Success: true } t && Find(t.Groups["x"].Value, clock) is { } p)
        {
            var there = TimeZoneInfo.ConvertTimeFromUtc(Utc(clock), p.Zone);
            var day = (there.Date - clock.Now.Date).Days switch { 0 => "", 1 => ", tomorrow", -1 => ", yesterday", _ => null };
            return day is null ? null : $"It is {clock.Time(there)} in {p.Name}{day}.";
        }
        if (Apart().Match(low) is { Success: true } a && Find(a.Groups["x"].Value, clock) is { } q)
        {
            var ahead = q.Zone.GetUtcOffset(Utc(clock)) - clock.Zone.GetUtcOffset(Utc(clock));
            return ahead == TimeSpan.Zero ? $"{Spoken.Upper(q.Name)} has the same time as here." : $"{Spoken.Upper(q.Name)} is {Spoken.Say(ahead.Duration())} {(ahead > TimeSpan.Zero ? "ahead" : "behind")}.";
        }
        return null;
    }

    private static DateTime Utc(IClock clock) => DateTime.SpecifyKind(clock.UtcNow, DateTimeKind.Utc);

    private static (string Name, TimeZoneInfo Zone)? Find(string said, IClock clock)
    {
        if (Known.TryGetValue(Key(said), out var one)) return Zone(one.Zone) is { } zone ? (one.Name, zone) : null;
        // "Paris France": both are known and have the same time. "Paris Texas" and "London Ontario" are other places.
        var w = said.Split(' ');
        for (var i = 1; i < w.Length; i++)
            if (Known.TryGetValue(Key(string.Join(' ', w[..i])), out var city) && Known.TryGetValue(Key(string.Join(' ', w[i..])), out var land) && Zone(city.Zone) is { } a && Zone(land.Zone) is { } b && a.GetUtcOffset(Utc(clock)) == b.GetUtcOffset(Utc(clock)))
                return (city.Name, a);
        return null;
    }

    /// <summary>
    /// Not every PC knows a zone by its newest name: Kyiv was Kiev until 2022, and one list has the one and another the other. Vancouver is not in the table at
    /// all: British Columbia has given up changing its clocks, and Windows and other systems do not agree yet on what time it is there.
    /// </summary>
    private static TimeZoneInfo? Zone(string id) => TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone
        : id == "Europe/Kyiv" && TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Kiev", out var old) ? old : null;

    /// <summary>This PC can tell the time there.</summary>
    internal static bool Finds(string id) => Zone(id) is not null;

    private static string Key(string name)
    {
        var flat = new StringBuilder();
        foreach (var c in Article().Replace(name.ToLowerInvariant(), "").Normalize(NormalizationForm.FormD)) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) flat.Append(c);
        return Spoken.Compact(flat.ToString());
    }

    [GeneratedRegex(@"^((what's|what is|whats|tell me|do you know) )?((what )?time (is it|it is)( now| right now| currently| at the moment)?|(the )?(current |local |exact )?time( now| right now)?( is it)?) (over )?in (?<x>.+?)( at the moment| currently| today)?$", RegexOptions.ExplicitCapture)] private static partial Regex Time();
    [GeneratedRegex(@"^((what's|what is|whats) )?(the )?time( zone)? difference (to|with|from here to|between here and|between me and|between us and) (?<x>.+)$|^how many hours (ahead|behind) is (?<x>.+)$", RegexOptions.ExplicitCapture)] private static partial Regex Apart();
    [GeneratedRegex("^the ")] private static partial Regex Article();
}
