using Cue.Core.Pc;
using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>Plain questions about the weather at home, answered out of the forecast. The clock stands at December 23, 2026.</summary>
public class WeatherQuestionTests
{
    private readonly VirtualTime time = new();
    private readonly RecentTalk recent;
    private readonly Router router;
    public WeatherQuestionTests() { recent = new RecentTalk(time); router = new Router(() => ["Spotify", "Weather"], new FakeScenes(), recent, time); }

    /// <summary>As <see cref="WeatherText"/> writes it.</summary>
    private static string Text(string now = "cloudy", string today = "cloudy, 29 to 38°F", string tomorrow = "rain, 30 to 41°F, 90% chance of rain (0.4 in)", string time = "08:15", string day = "23 December", string rest = "Today up to 38°F.") =>
        $"In short: 34°F and {now} in Boston now. {rest}\nWeather for Boston, Massachusetts, Wednesday {day} {time} there.\nNow: 34°F, feels like 27°F, {now}, wind 12 mph (gusts 25), humidity 71%\nNext hours: 09:00 32° cloudy\nToday (23 Dec): {today}, sunrise 07:10, sunset 16:15\nTomorrow (24 Dec): {tomorrow}\nFriday (25 Dec): sunny, 25 to 39°F";

    private static string? Say(WeatherWish wish, string text) => WeatherAnswer.For(wish, text, new DateTime(2026, 12, 23, 14, 0, 0));

    [Theory]
    [InlineData("what's the weather today", WeatherWish.Today)] [InlineData("How's the weather?", WeatherWish.Today)] [InlineData("what's the weather like", WeatherWish.Today)] [InlineData("what's the weather like today", WeatherWish.Today)] [InlineData("tell me the weather", WeatherWish.Today)]
    [InlineData("What's the weather tomorrow?", WeatherWish.Tomorrow)] [InlineData("what's the weather going to be like tomorrow", WeatherWish.Tomorrow)] [InlineData("what will the weather be like tomorrow", WeatherWish.Tomorrow)] [InlineData("what's tomorrow's forecast", WeatherWish.Tomorrow)]
    [InlineData("will it rain today", WeatherWish.RainToday)] [InlineData("do I need an umbrella today", WeatherWish.RainToday)] [InlineData("Is it going to rain tomorrow?", WeatherWish.RainTomorrow)] [InlineData("will it rain tomorrow", WeatherWish.RainTomorrow)] [InlineData("Do I need an umbrella tomorrow?", WeatherWish.RainTomorrow)]
    [InlineData("how cold is it outside", WeatherWish.Warm)] [InlineData("What's the temperature outside?", WeatherWish.Warm)]
    public void Plain_questions(string words, WeatherWish wish) => Assert.Equal((InstantAct.Weather, wish), router.Match(words, Screens.Editor()) is { } i ? (i.Act, i.Weather) : default);

    [Theory]
    [InlineData("what is the weather")] [InlineData("what's the weather")] [InlineData("look up the weather")] [InlineData("what's the weather in Paris")] [InlineData("what's the weather in Paris tomorrow")] [InlineData("will it rain in Boston tomorrow")] [InlineData("what's the weather on Friday")] [InlineData("what's the weather this weekend")]
    [InlineData("will it rain")] [InlineData("will it rain at 5")] [InlineData("will it rain tonight")] [InlineData("will it rain tomorrow morning")] [InlineData("will it snow tomorrow")] [InlineData("do I need an umbrella")] [InlineData("do I need a jacket tomorrow")] [InlineData("should I take an umbrella tomorrow")] [InlineData("what's the temperature")] [InlineData("how cold is it")]
    [InlineData("how cold is it in the freezer")] [InlineData("what's the weather tomorrow and do I have meetings")] [InlineData("if it rains tomorrow remind me to take an umbrella")] [InlineData("text Sam that it will rain tomorrow")] [InlineData("open the weather")] [InlineData("what was the weather yesterday")] [InlineData("how's the weather app")] [InlineData("write what's the weather tomorrow")]
    public void Not_a_plain_question(string words) => Assert.NotEqual(InstantAct.Weather, router.Match(words, Screens.Editor())?.Act);

    [Theory]
    [InlineData("What's the weather in Paris?", false)] [InlineData("book a hotel in Rome", false)] [InlineData("find flights to Denver", false)] [InlineData("and in Paris?", false)] [InlineData("what about Rome", false)] [InlineData("how's the weather today", true)] [InlineData("will it rain today?", true)] [InlineData("open Spotify", true)]
    public void After_talk_of_another_place_it_may_be_about_that(string before, bool fine)
    {
        recent.Add(before, "done", "", "");
        Assert.Equal(fine, router.Match("what's the weather tomorrow", Screens.Editor()) is not null);
        time.Advance(TimeSpan.FromMinutes(40));
        Assert.NotNull(router.Match("what's the weather tomorrow", Screens.Editor()));
    }

    [Fact]
    public void Answers()
    {
        Assert.Equal("It is 34°F and cloudy in Boston now. Today up to 38°F.", Say(WeatherWish.Today, Text()));
        Assert.Equal("It is 34°F and cloudy in Boston now.", Say(WeatherWish.Today, Text(time: "20:15", rest: "Tomorrow sunny, up to 41°F.")));
        Assert.Equal("Tomorrow in Boston: rain, 30 to 41°F, with a 90% chance of rain.", Say(WeatherWish.Tomorrow, Text()));
        Assert.Equal("Tomorrow in Boston: sunny, 30 to 41°F.", Say(WeatherWish.Tomorrow, Text(tomorrow: "sunny, 30 to 41°F")));
        Assert.Equal("It is 34°F in Boston now and feels like 27°F.", Say(WeatherWish.Warm, Text()));
        Assert.Equal("Yes, probably. There is a 90% chance of rain tomorrow in Boston.", Say(WeatherWish.RainTomorrow, Text()));
        Assert.Equal("Maybe. There is a 40% chance of rain tomorrow in Boston.", Say(WeatherWish.RainTomorrow, Text(tomorrow: "drizzle, 30 to 41°F, 40% chance of rain")));
        Assert.Equal("Probably not. There is only a 10% chance of rain tomorrow in Boston.", Say(WeatherWish.RainTomorrow, Text(tomorrow: "cloudy, 30 to 41°F, 10% chance of rain")));
        Assert.Equal("No, no rain is expected tomorrow in Boston.", Say(WeatherWish.RainTomorrow, Text(tomorrow: "sunny, 30 to 41°F, wind up to 25 mph")));
        Assert.Equal("No, no rain is expected today in Boston.", Say(WeatherWish.RainToday, Text(time: "17:15")));
        Assert.Equal("Yes, probably. There is an 80% chance of rain today in Boston.", Say(WeatherWish.RainToday, Text(today: "showers, 29 to 38°F, 80% chance of rain")));
    }

    [Fact]
    public void What_the_forecast_does_not_say_for_sure_is_left_to_claude()
    {
        // This morning's rain, or rain that falls already.
        Assert.Null(Say(WeatherWish.RainToday, Text(today: "showers, 29 to 38°F, 80% chance of rain", time: "15:15")));
        Assert.Null(Say(WeatherWish.RainToday, Text(now: "light rain")));
        // Snow, and a sky that does not fit the chance.
        Assert.Null(Say(WeatherWish.RainTomorrow, Text(tomorrow: "snow, 20 to 30°F, 80% chance of snow")));
        Assert.Null(Say(WeatherWish.RainTomorrow, Text(tomorrow: "freezing rain, 20 to 33°F, 80% chance of rain")));
        Assert.Null(Say(WeatherWish.RainTomorrow, Text(tomorrow: "rain, 30 to 41°F")));
        foreach (var wish in Enum.GetValues<WeatherWish>())
        {
            Assert.Null(Say(wish, "Forecast from 09:10:\n" + Text()));
            Assert.Null(Say(wish, Text(day: "24 December")));
            Assert.Null(Say(wish, "Boston: today 4 °C, cloudy. Tomorrow rain."));
            Assert.Null(Say(wish, ""));
        }
    }

    [Fact]
    public async Task It_is_answered_with_one_look_at_the_forecast_and_no_turn()
    {
        using var rig = new Rig(real: true);
        rig.Pc.OnStep = (step, _) => step is Step.Weather ? StepResult.Did("looked up the weather for Boston", Text()) : StepResult.Did("done");
        await rig.Ask("do I need an umbrella tomorrow");
        Assert.Equal([new Step.Weather("")], rig.Pc.Steps);
        Assert.Empty(rig.Prompt.Turns);
        Assert.Equal("Yes, probably. There is a 90% chance of rain tomorrow in Boston.", rig.Conductor.Recent.All[^1].Answer);
    }

    [Fact]
    public async Task Claude_goes_on_with_the_forecast_that_is_there()
    {
        using var rig = new Rig(real: true);
        rig.Pc.OnStep = (step, _) => step is Step.Weather ? StepResult.Did("looked up the weather for Boston", Text(tomorrow: "snow, 20 to 30°F, 80% chance of snow")) : StepResult.Did("done");
        rig.Brain.Then(new Step.Say("No rain, but it will snow."));
        await rig.Ask("will it rain tomorrow");
        Assert.Single(rig.Pc.Steps);
        Assert.Contains(rig.Prompt.Turns[0].Results, r => r.Data.Contains("80% chance of snow"));
    }

    [Fact]
    public async Task No_home_place_or_no_answer_from_the_service_is_for_claude()
    {
        using var rig = new Rig(real: true);
        rig.Pc.OnStep = (step, _) => step is Step.Weather ? new StepResult(false, "no home place is known for the weather", "Ask the owner which town they live in.") : StepResult.Did("done");
        rig.Brain.Then(new Step.Say("Which town do you live in?"));
        await rig.Ask("what's the weather tomorrow");
        Assert.Single(rig.Prompt.Turns);
    }

    [Fact]
    public async Task What_the_owner_told_about_where_they_are_is_read_by_claude()
    {
        using var rig = new Rig(real: true);
        rig.Conductor.Facts.Remember("I am staying in Paris until Friday");
        rig.Brain.Then(new Step.Say("Rain in Paris."));
        await rig.Ask("what's the weather tomorrow");
        Assert.Empty(rig.Pc.Steps);
        Assert.Single(rig.Prompt.Turns);
    }
}
