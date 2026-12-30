using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>The time somewhere else: places with one time zone and one meaning, and nothing else.</summary>
public class WorldClockTests
{
    /// <summary>The owner sits in New York, where it is 9 in the morning on December 23, 2026.</summary>
    private sealed class Here(DateTime utc, string zone = "America/New_York", bool hours24 = false) : IClock
    {
        public DateTime UtcNow => utc;
        public TimeZoneInfo Zone { get; } = TimeZoneInfo.FindSystemTimeZoneById(zone);
        public DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);
        public bool Hours24 => hours24;
    }

    private static readonly DateTime Winter = new(2026, 12, 23, 14, 0, 0, DateTimeKind.Utc), Summer = new(2026, 7, 1, 14, 0, 0, DateTimeKind.Utc);
    private static Router With(IClock clock) => new(() => ["Spotify", "Clock"], new FakeScenes(), new RecentTalk(clock), clock);
    private static string? Say(string words, IClock? clock = null) => (With(clock ?? new Here(Winter)).Match(words, Screens.Editor())?.Steps.SingleOrDefault() as Step.Say)?.Text;

    [Theory]
    [InlineData("what time is it in tokyo", "It is 11:00 PM in Tokyo.")]
    [InlineData("What time is it in Tokyo?", "It is 11:00 PM in Tokyo.")]
    [InlineData("what's the time in London", "It is 2:00 PM in London.")]
    [InlineData("time in Los Angeles", "It is 6:00 AM in Los Angeles.")]
    [InlineData("what time is it in LA right now", "It is 6:00 AM in LA.")]
    [InlineData("what time is it right now in Paris", "It is 3:00 PM in Paris.")]
    [InlineData("what's the current time in New Delhi", "It is 7:30 PM in New Delhi.")]
    [InlineData("do you know what time it is in Germany", "It is 3:00 PM in Germany.")]
    [InlineData("tell me the time in the UK", "It is 2:00 PM in the UK.")]
    [InlineData("what time is it in Sydney", "It is 1:00 AM in Sydney, tomorrow.")]
    [InlineData("what time is it in Auckland", "It is 3:00 AM in Auckland, tomorrow.")]
    [InlineData("what time is it in California", "It is 6:00 AM in California.")]
    [InlineData("what time is it in Paris, France", "It is 3:00 PM in Paris.")]
    [InlineData("what time is it in São Paulo", "It is 11:00 AM in Sao Paulo.")]
    [InlineData("what time is it over in Hawaii", "It is 4:00 AM in Hawaii.")]
    [InlineData("what's the time difference to Tokyo", "Tokyo is 14 hours ahead.")]
    [InlineData("what is the time difference between here and London", "London is 5 hours ahead.")]
    [InlineData("how many hours behind is Los Angeles", "Los Angeles is 3 hours behind.")]
    [InlineData("time difference with India", "India is 10 hours 30 minutes ahead.")]
    [InlineData("what's the time difference with Boston", "Boston has the same time as here.")]
    public void The_time_there(string words, string answer) => Assert.Equal(answer, Say(words));

    [Fact]
    public void Summer_time_yesterday_and_the_clock_of_24_hours()
    {
        Assert.Equal("It is 3:00 PM in London.", Say("what time is it in London", new Here(Summer)));
        Assert.Equal("It is 7:00 AM in Phoenix.", Say("what time is it in Phoenix", new Here(Summer)));
        Assert.Equal("It is 07:00 in Los Angeles.", Say("what time is it in Los Angeles", new Here(Summer, hours24: true)));
        Assert.Equal("It is 4:00 AM in Hawaii, yesterday.", Say("what time is it in Hawaii", new Here(Winter, "Pacific/Auckland")));
    }

    [Theory]
    // More than one time zone.
    [InlineData("what time is it in the US")] [InlineData("what time is it in America")] [InlineData("what time is it in Russia")] [InlineData("what time is it in Australia")] [InlineData("what time is it in Canada")] [InlineData("what time is it in Brazil")] [InlineData("what time is it in Mexico")]
    [InlineData("what time is it in Indonesia")] [InlineData("what time is it in Texas")] [InlineData("what time is it in Florida")] [InlineData("what time is it in Tennessee")] [InlineData("what time is it in Europe")] [InlineData("what time is it in Spain")] [InlineData("what time is it in Arizona")]
    // Two places of that name, or one that the table does not know.
    [InlineData("what time is it in Georgia")] [InlineData("what time is it in Washington")] [InlineData("what time is it in Birmingham")] [InlineData("what time is it in Portland")] [InlineData("what time is it in Springfield")] [InlineData("what time is it in San Jose")]
    [InlineData("what time is it in London Ontario")] [InlineData("what time is it in Paris, Texas")] [InlineData("what time is it in Melbourne Florida")] [InlineData("what time is it in Perth Scotland")] [InlineData("what time is it in Athens Georgia")] [InlineData("what time is it in Atlantis")] [InlineData("what time is it in Smallville")]
    // British Columbia has given up changing its clocks, and not every system knows it yet: Claude looks it up.
    [InlineData("what time is it in Vancouver")]
    // Not a place on the map.
    [InlineData("what time is it in the meeting")] [InlineData("what time is it in the video")] [InlineData("what time is it there")] [InlineData("what time is it in the kitchen")] [InlineData("what time is it in Sam's city")] [InlineData("what time is it in my calendar")] [InlineData("what time is it in space")]
    // More than one thing, or another moment.
    [InlineData("what time is it in Tokyo and London")] [InlineData("what time is it in Tokyo and is Sam awake")] [InlineData("what time is it in Tokyo when it is 5 pm here")] [InlineData("what time will it be in Tokyo at 5")] [InlineData("what time is the meeting in Tokyo")] [InlineData("what time does the sun set in Tokyo")]
    [InlineData("what time is it in Tokyo tomorrow at noon")] [InlineData("what's the time difference between Tokyo and London")] [InlineData("what time is it in Tokyo, then call Sam")] [InlineData("set the time in Tokyo")] [InlineData("I had a great time in Paris")] [InlineData("what's the best time in Paris")] [InlineData("how many hours is the flight to Tokyo")] [InlineData("change the time zone to Tokyo")]
    public void Not_one_place_with_one_time(string words) => Assert.Null(With(new Here(Winter)).Match(words, Screens.Editor()));

    [Fact]
    public void Windows_knows_every_zone_of_the_table()
    {
        Assert.All(WorldClock.Zones, z => Assert.True(WorldClock.Finds(z), z));
        Assert.InRange(WorldClock.Count, 200, 400);
    }

    /// <summary>Known by heart, in winter, in minutes from Greenwich: a wrong line of the table shows here.</summary>
    [Theory]
    [InlineData("Seoul", 540)] [InlineData("Beijing", 480)] [InlineData("Bangkok", 420)] [InlineData("Bali", 480)] [InlineData("Jakarta", 420)] [InlineData("Nepal", 345)] [InlineData("Karachi", 300)] [InlineData("Dubai", 240)] [InlineData("Istanbul", 180)] [InlineData("Moscow", 180)] [InlineData("Nairobi", 180)]
    [InlineData("Cairo", 120)] [InlineData("Athens", 120)] [InlineData("Kyiv", 120)] [InlineData("Johannesburg", 120)] [InlineData("Lagos", 60)] [InlineData("Zurich", 60)] [InlineData("Iceland", 0)] [InlineData("Lisbon", 0)] [InlineData("Buenos Aires", -180)] [InlineData("Newfoundland", -210)] [InlineData("Halifax", -240)] [InlineData("Puerto Rico", -240)]
    [InlineData("Lima", -300)] [InlineData("Cancun", -300)] [InlineData("Mexico City", -360)] [InlineData("Chicago", -360)] [InlineData("Boise", -420)] [InlineData("Phoenix", -420)] [InlineData("Anchorage", -540)] [InlineData("Brisbane", 600)] [InlineData("Adelaide", 630)] [InlineData("Perth", 480)] [InlineData("Santiago", -180)]
    public void Offsets(string place, int minutes)
    {
        var there = Winter.AddMinutes(minutes);
        Assert.StartsWith($"It is {there.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture)} in {place}", Say($"what time is it in {place}", new Here(Winter, "Etc/UTC")));
    }

    [Fact]
    public async Task It_is_answered_without_a_turn()
    {
        using var rig = new Rig(real: true);
        await rig.Ask("What time is it in Tokyo?");
        Assert.Empty(rig.Prompt.Turns);
        Assert.Equal("It is 11:00 PM in Tokyo.", rig.Conductor.Recent.All.Single().Answer);
    }
}
