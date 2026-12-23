using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Cue.Core;
using Cue.Core.Pc;

namespace Cue.App.Pc;

/// <summary>Weather from Open-Meteo, which needs no key and gets nothing but the place.</summary>
internal sealed class Forecast(Func<Settings> settings) : IDisposable
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(15);
    private readonly HttpClient http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), ConnectTimeout = TimeSpan.FromSeconds(3), AutomaticDecompression = DecompressionMethods.All })
    {
        Timeout = TimeSpan.FromSeconds(10), DefaultRequestHeaders = { { "User-Agent", "Cue" } }, MaxResponseContentBufferSize = 2_000_000,
    };
    private readonly ConcurrentDictionary<string, Spot> spots = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (DateTime At, string Text)> texts = new(StringComparer.OrdinalIgnoreCase);

    public async Task<StepResult> DoAsync(string said, CancellationToken ct)
    {
        var place = WeatherPlace.Clean(said);
        if (place.Length == 0) place = settings().HomePlace.Trim();
        if (place.Length == 0) return new(false, "no home place is known for the weather", "Ask the owner which town they live in, then use weather with that town. They can also set it as the home place in Cue's settings.");

        string country = Country();
        var units = WeatherUnits.For(country);
        if (texts.TryGetValue(place, out var kept) && DateTime.UtcNow - kept.At < Fresh) return StepResult.Did(Fact(place), kept.Text);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            if (!spots.TryGetValue(place, out var spot))
            {
                foreach (var (name, hint) in WeatherPlace.Tries(place))
                {
                    if (name.Length < 2) continue;
                    spot = WeatherPlace.Choose(await GetAsync(WeatherPlace.LookupUrl(name), limit.Token), hint, country);
                    if (spot is not null) break;
                }
                if (spot is null) return StepResult.Miss($"the weather service knows no place called {Words.Short(place, 40)}");
                spots[place] = spot;
            }
            if (WeatherText.Compose(await GetAsync(WeatherText.ForecastUrl(spot, units), limit.Token), spot.Label, units) is not { } text) return Trouble(kept);
            texts[place] = (DateTime.UtcNow, text);
            return StepResult.Did(Fact(place), text);
        }
        catch (OperationCanceledException) { ct.ThrowIfCancellationRequested(); return Trouble(kept); }
        catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.TooManyRequests && kept.Text is null) { return StepResult.Miss("the weather service has had too many requests from this connection; a web search still works"); }
        catch (Exception e) when (e is HttpRequestException or JsonException or IOException) { Log.Error("weather", e); return Trouble(kept); }
    }

    private static string Fact(string place) => $"looked up the weather for {Words.Short(place, 40)}";

    /// <summary>An older forecast is better than none, when it says that it is old.</summary>
    private static StepResult Trouble((DateTime At, string? Text) old) => old.Text is not null && DateTime.UtcNow - old.At < TimeSpan.FromHours(6)
        ? StepResult.Did("the weather service did not answer; used the last forecast", $"Forecast from {old.At.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)}:\n{old.Text}")
        : StepResult.Miss("the weather service did not answer; the internet connection may be down");

    private async Task<string> GetAsync(string url, CancellationToken ct)
    {
        using var answer = await http.GetAsync(url, ct);
        answer.EnsureSuccessStatusCode();
        return await answer.Content.ReadAsStringAsync(ct);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetUserDefaultGeoName(StringBuilder name, int size);

    /// <summary>The country set in Windows, as two letters. It decides between °F and °C.</summary>
    internal static string Country()
    {
        try { var sb = new StringBuilder(16); if (GetUserDefaultGeoName(sb, sb.Capacity) > 0 && sb.Length == 2) return sb.ToString(); }
        catch (EntryPointNotFoundException) { }
        try { return RegionInfo.CurrentRegion.TwoLetterISORegionName; } catch (ArgumentException) { return ""; }
    }

    public void Dispose() => http.Dispose();
}
