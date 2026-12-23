using System.Text.Json;
using Cue.Core.Pc;

namespace Cue.Core.Tests.Pc;

public class WeatherTests
{
    [Theory]
    [InlineData("Boston", "Boston")]
    [InlineData("Boston tomorrow", "Boston")]
    [InlineData("in Boston this weekend", "Boston")]
    [InlineData("tomorrow in New York", "New York")]
    [InlineData("tomorrow", "")]
    [InlineData("here", "")]
    [InlineData("home", "")]
    [InlineData("", "")]
    [InlineData("Paris, France", "Paris, France")]
    [InlineData("Nowhere", "Nowhere")]
    [InlineData("friday in Boston", "Boston")]
    [InlineData("Sunday River on saturday", "Sunday River")]
    public void Takes_the_place_out_of_the_words(string said, string place) => Assert.Equal(place, WeatherPlace.Clean(said));

    private const string Two = """
        {"results":[
          {"name":"Boston Hill","latitude":42.6,"longitude":-71.1,"feature_code":"MT","country_code":"US","country":"United States","admin1":"Massachusetts"},
          {"name":"Boston","latitude":42.35843,"longitude":-71.05977,"feature_code":"PPLA","country_code":"US","population":653833,"country":"United States","admin1":"Massachusetts"},
          {"name":"Boston","latitude":52.97,"longitude":-0.02,"feature_code":"PPL","country_code":"GB","population":41340,"country":"United Kingdom","admin1":"England"}]}
        """;

    [Fact]
    public void Chooses_the_town_that_is_meant()
    {
        Assert.Equal("Boston, Massachusetts", WeatherPlace.Choose(Two, "")!.Label);
        Assert.Equal("Boston, Massachusetts", WeatherPlace.Choose(Two, "MA, USA")!.Label);
        Assert.Equal("Boston, United Kingdom", WeatherPlace.Choose(Two, "UK")!.Label);
        Assert.Null(WeatherPlace.Choose(Two, "Texas"));
        Assert.Null(WeatherPlace.Choose("{\"generationtime_ms\":0.5}", ""));
        Assert.Null(WeatherPlace.Choose("{\"results\":[{\"name\":\"x\"}]}", ""));
    }

    [Fact]
    public void Splits_a_place_the_service_does_not_know()
    {
        Assert.Equal([("Paris Texas", ""), ("Paris", "Texas")], WeatherPlace.Tries("Paris Texas"));
        Assert.Equal([("Boston, MA", ""), ("Boston", "MA")], WeatherPlace.Tries("Boston, MA"));
        Assert.Equal([("Boston", "")], WeatherPlace.Tries("Boston"));
        Assert.Contains("name=S%C3%A3o%20Paulo", WeatherPlace.LookupUrl("São Paulo"));
    }

    private static string Forecast(double now = 34.2, int code = 71, string time = "08:15", int hours = 3)
    {
        var start = new DateTime(2026, 12, 23);
        return JsonSerializer.Serialize(new
        {
            current = new { time = "2026-12-23T" + time, temperature_2m = now, apparent_temperature = 26.7, relative_humidity_2m = 71, precipitation = 0.01, weather_code = code, wind_speed_10m = 12.4, wind_gusts_10m = 25.1, is_day = 1 },
            hourly = new
            {
                time = Enumerable.Range(0, 48).Select(h => start.AddHours(h).ToString("yyyy-MM-ddTHH:mm")),
                temperature_2m = Enumerable.Range(0, 48).Select(h => 30 + h / 4.0), precipitation_probability = Enumerable.Range(0, 48).Select(h => h), weather_code = Enumerable.Repeat(hours, 48),
            },
            daily = new
            {
                time = Enumerable.Range(0, 8).Select(d => start.AddDays(d).ToString("yyyy-MM-dd")),
                weather_code = new int?[] { 73, 0, 3, 61, 95, 2, 45, null }, temperature_2m_max = new double?[] { 38.4, 41, 39, 44, 50, 51, 48, null }, temperature_2m_min = new double?[] { 28.6, 30, 25, 33, 40, 41, 38, null },
                precipitation_probability_max = new int?[] { 60, 0, 5, 80, 90, null, 10, null }, precipitation_sum = new double?[] { 0.12, 0, 0, 0.4, 1, 0, 0, null }, snowfall_sum = new double?[] { 1.2, 0, 0, 0, 0, 0, 0, null },
                wind_speed_10m_max = new double?[] { 18, 9, 8, 25, 30, 5, 5, null }, sunrise = Enumerable.Range(0, 8).Select(d => start.AddDays(d).ToString("yyyy-MM-dd") + "T07:10"), sunset = Enumerable.Range(0, 8).Select(d => start.AddDays(d).ToString("yyyy-MM-dd") + "T16:15"),
            },
        });
    }

    [Fact]
    public void Says_now_today_tomorrow_and_the_week()
    {
        var text = WeatherText.Compose(Forecast(), "Boston, Massachusetts", WeatherUnits.American)!;
        var lines = text.Split('\n');
        Assert.Equal("In short: 34°F and light snow in Boston now. Today up to 38°F with 60% chance of snow.", lines[0]);
        Assert.Equal("Weather for Boston, Massachusetts, Wednesday 23 December 08:15 there.", lines[1]);
        Assert.Equal("Now: 34°F, feels like 27°F, light snow, wind 12 mph (gusts 25), humidity 71%", lines[2]);
        Assert.StartsWith("Next hours: 09:00 32° cloudy; 12:00 33° cloudy 12%; 15:00", lines[3]);
        Assert.Equal("Today (23 Dec): snow, 29 to 38°F, 60% chance of snow (0.12 in), 1.2 in of snow, sunrise 07:10, sunset 16:15", lines[4]);
        Assert.Equal("Tomorrow (24 Dec): sunny, 30 to 41°F", lines[5]);
        Assert.StartsWith("Saturday (26 Dec): light rain, 33 to 44°F, 80% chance of rain", lines[7]);
        Assert.Contains("wind up to 25 mph", lines[7]);
        Assert.Equal(11, lines.Length);
        Assert.True(text.Length < 1100, text.Length.ToString());
    }

    [Fact]
    public void The_sun_shines_only_between_sunrise_and_sunset()
    {
        // Sunrise is at 07:10 and sunset at 16:15 in these days.
        var text = WeatherText.Compose(Forecast(time: "05:00", hours: 0), "Boston, Massachusetts", WeatherUnits.American)!;
        Assert.Contains("Next hours: 06:00 32° clear; 09:00 32° sunny; 12:00 33° sunny 12%; 15:00 34° sunny 15%; 18:00 35° clear 18%", text);
    }

    [Fact]
    public void In_the_evening_it_is_about_tomorrow()
    {
        var text = WeatherText.Compose(Forecast(time: "20:30", code: 3), "Boston, Massachusetts", WeatherUnits.American)!;
        Assert.StartsWith("In short: 34°F and cloudy in Boston now. Tomorrow sunny, up to 41°F.\n", text);
    }

    [Fact]
    public void Survives_other_answers()
    {
        Assert.Null(WeatherText.Compose("{\"error\":true,\"reason\":\"x\"}", "x", WeatherUnits.Metric));
        Assert.Null(WeatherText.Compose("{\"current\":{},\"daily\":{}}", "x", WeatherUnits.Metric));
        Assert.Contains("0°C and sunny", WeatherText.Compose(Forecast(-0.3, 0), "Oslo, Norway", WeatherUnits.Metric));
    }

    [Fact]
    public void Units_follow_the_region()
    {
        Assert.Equal(WeatherUnits.American, WeatherUnits.For("us"));
        Assert.Equal(("°C", "mph", "mm"), (WeatherUnits.For("GB").Degree, WeatherUnits.For("GB").Wind, WeatherUnits.For("GB").Rain));
        Assert.Equal(WeatherUnits.Metric, WeatherUnits.For("DE"));
        var spot = new Spot("Boston", "Massachusetts", "United States", 42.35843, -71.05977);
        Assert.Contains("latitude=42.3584&longitude=-71.0598&current=", WeatherText.ForecastUrl(spot, WeatherUnits.American));
        Assert.Contains("temperature_unit=fahrenheit", WeatherText.ForecastUrl(spot, WeatherUnits.American));
        Assert.DoesNotContain("fahrenheit", WeatherText.ForecastUrl(spot, WeatherUnits.Metric));
    }
}
