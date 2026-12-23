using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Cue.Core.Pc;

/// <summary>Turns a forecast from Open-Meteo into a few lines that hold everything a person asks about: now, today, tomorrow, the week.</summary>
public static class WeatherText
{
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    public static string ForecastUrl(Spot at, WeatherUnits units) => string.Create(Plain,
        $"https://api.open-meteo.com/v1/forecast?latitude={at.Lat:0.####}&longitude={at.Lon:0.####}")
        + "&current=temperature_2m,apparent_temperature,relative_humidity_2m,precipitation,weather_code,wind_speed_10m,wind_gusts_10m,is_day"
        + "&hourly=temperature_2m,precipitation_probability,weather_code"
        + "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,precipitation_sum,snowfall_sum,wind_speed_10m_max,sunrise,sunset"
        + "&forecast_days=8&timezone=auto"
        + (units.Fahrenheit ? "&temperature_unit=fahrenheit" : "") + (units.Miles ? "&wind_speed_unit=mph" : "") + (units.Inches ? "&precipitation_unit=inch" : "");

    /// <summary>The weather codes of the World Meteorological Organization in plain words.</summary>
    public static string Sky(int code, bool night = false) => code switch
    {
        0 => night ? "clear" : "sunny", 1 => night ? "mostly clear" : "mostly sunny", 2 => "partly cloudy", 3 => "cloudy", 45 or 48 => "fog",
        51 or 53 or 55 => "drizzle", 56 or 57 => "freezing drizzle", 61 => "light rain", 63 => "rain", 65 => "heavy rain", 66 or 67 => "freezing rain",
        71 => "light snow", 73 => "snow", 75 => "heavy snow", 77 => "snow grains", 80 => "light showers", 81 => "showers", 82 => "heavy showers",
        85 or 86 => "snow showers", 95 => "thunderstorms", 96 or 99 => "thunderstorms with hail", _ => "mixed weather",
    };

    private static bool Snowy(int code) => code is >= 71 and <= 77 or 85 or 86;

    /// <summary>The whole text for Claude. Null when the answer is not a forecast.</summary>
    public static string? Compose(string json, string label, WeatherUnits u)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("current", out var now) || !root.TryGetProperty("daily", out var daily)) return null;
        var days = Days(daily);
        if (days.Count == 0 || Number(now, "temperature_2m") is not { } temp) return null;
        var at = Time(now.TryGetProperty("time", out var t) ? t.GetString() : null) ?? days[0].Date;
        var night = Number(now, "is_day") == 0;
        var code = (int)(Number(now, "weather_code") ?? -1);
        string sky = Sky(code, night), deg = u.Degree;
        var today = days.FirstOrDefault(d => d.Date == at.Date) ?? days[0];

        var sb = new StringBuilder();
        // The first line answers most questions by itself, short enough to be spoken.
        sb.Append(Plain, $"In short: {Round(temp)}{deg} and {sky} in {label.Split(',')[0]} now. ");
        // In the evening the day's high has been, and tomorrow is what people ask for.
        if (at.Hour >= 18 && days.FirstOrDefault(d => d.Date > today.Date) is { } next) sb.Append(Plain, $"Tomorrow {Sky(next.Code)}, up to {Round(next.High)}{deg}{Chance(next, " with ")}.\n");
        else sb.Append(Plain, $"Today up to {Round(today.High)}{deg}{Chance(today, " with ")}.\n");
        sb.Append(Plain, $"Weather for {label}, {at.ToString("dddd d MMMM HH:mm", Plain)} there.\n");
        sb.Append(Plain, $"Now: {Round(temp)}{deg}, feels like {Round(Number(now, "apparent_temperature") ?? temp)}{deg}, {sky}, wind {Round(Number(now, "wind_speed_10m") ?? 0)} {u.Wind}");
        if (Number(now, "wind_gusts_10m") is { } gust && gust > 1.5 * (Number(now, "wind_speed_10m") ?? 0) && gust > 20) sb.Append(Plain, $" (gusts {Round(gust)})");
        if (Number(now, "relative_humidity_2m") is { } wet) sb.Append(Plain, $", humidity {Round(wet)}%");
        sb.Append('\n');
        if (Hours(root, at, days) is { Length: > 0 } hours) sb.Append("Next hours: ").Append(hours).Append('\n');
        foreach (var d in days.Where(d => d.Date >= today.Date).Take(8))
        {
            var gone = (d.Date - today.Date).Days;
            sb.Append(gone switch { 0 => "Today", 1 => "Tomorrow", _ => d.Date.ToString("dddd", Plain) }).Append(d.Date.ToString(" (d MMM)", Plain));
            sb.Append(Plain, $": {Sky(d.Code)}, {Round(d.Low)} to {Round(d.High)}{deg}{Chance(d, ", ")}");
            if (d.Rain >= (u.Inches ? 0.05 : 1)) sb.Append(Plain, $" ({d.Rain:0.##} {u.Rain})");
            // The service gives snow in inches when rain is in inches, else in centimetres.
            if (d.Snow >= (u.Inches ? 0.2 : 0.5)) sb.Append(Plain, $", {d.Snow:0.#} {(u.Inches ? "in" : "cm")} of snow");
            if (d.Wind >= (u.Miles ? 20 : 32)) sb.Append(Plain, $", wind up to {Round(d.Wind)} {u.Wind}");
            if (gone == 0 && d.Sunset is { } set) sb.Append(Plain, $", sunrise {d.Sunrise?.ToString("HH:mm", Plain)}, sunset {set.ToString("HH:mm", Plain)}");
            sb.Append('\n');
        }
        return sb.ToString().TrimEnd();
    }

    private sealed record Daily(DateTime Date, int Code, double High, double Low, double? Chance, double Rain, double Snow, double Wind, DateTime? Sunrise, DateTime? Sunset);

    private static string Chance(Daily d, string lead) => d.Chance is { } c && c >= 10 ? string.Create(Plain, $"{lead}{Round(c)}% chance of {(Snowy(d.Code) ? "snow" : "rain")}") : "";

    private static List<Daily> Days(JsonElement daily)
    {
        var list = new List<Daily>();
        if (!daily.TryGetProperty("time", out var times) || times.ValueKind != JsonValueKind.Array) return list;
        for (int i = 0; i < times.GetArrayLength(); i++)
        {
            // The last day can have gaps; a day without temperatures is left out.
            if (Time(times[i].GetString()) is not { } date || At(daily, "temperature_2m_max", i) is not { } high || At(daily, "temperature_2m_min", i) is not { } low) continue;
            list.Add(new(date, (int)(At(daily, "weather_code", i) ?? -1), high, low, At(daily, "precipitation_probability_max", i), At(daily, "precipitation_sum", i) ?? 0,
                At(daily, "snowfall_sum", i) ?? 0, At(daily, "wind_speed_10m_max", i) ?? 0, TimeAt(daily, "sunrise", i), TimeAt(daily, "sunset", i)));
        }
        return list;
    }

    /// <summary>Every third hour of the next fifteen: "15:00 38° cloudy 20%".</summary>
    private static string Hours(JsonElement root, DateTime now, List<Daily> days)
    {
        if (!root.TryGetProperty("hourly", out var h) || !h.TryGetProperty("time", out var times) || times.ValueKind != JsonValueKind.Array) return "";
        var parts = new List<string>();
        for (int i = 0; i < times.GetArrayLength() && parts.Count < 5; i++)
        {
            if (Time(times[i].GetString()) is not { } at || at <= now || (at - now).TotalHours > 16) continue;
            if (parts.Count > 0 && at.Hour % 3 != 0 || At(h, "temperature_2m", i) is not { } temp) continue;
            var night = days.FirstOrDefault(d => d.Date == at.Date) is { Sunrise: { } rise, Sunset: { } set } ? at < rise || at >= set : at.Hour is < 6 or > 19;
            var text = string.Create(Plain, $"{at.ToString("HH:mm", Plain)} {Round(temp)}° {Sky((int)(At(h, "weather_code", i) ?? -1), night)}");
            if (At(h, "precipitation_probability", i) is { } p && p >= 10) text += string.Create(Plain, $" {Round(p)}%");
            parts.Add(text);
        }
        return string.Join("; ", parts);
    }

    private static string Round(double v) => Math.Round(v, MidpointRounding.AwayFromZero) is var r && r == 0 ? "0" : r.ToString("0", Plain);
    private static double? Number(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
    private static double? At(JsonElement e, string name, int i) => Item(e, name, i) is { ValueKind: JsonValueKind.Number } v ? v.GetDouble() : null;
    private static DateTime? TimeAt(JsonElement e, string name, int i) => Item(e, name, i) is { ValueKind: JsonValueKind.String } v ? Time(v.GetString()) : null;
    private static JsonElement? Item(JsonElement e, string name, int i) => e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array && i < a.GetArrayLength() ? a[i] : null;
    private static DateTime? Time(string? s) => DateTime.TryParse(s, Plain, DateTimeStyles.None, out var t) ? t : null;
}
