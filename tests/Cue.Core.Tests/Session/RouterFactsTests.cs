using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>Units and dates: the answers that need no Claude, and the questions that are not among them. The clock stands at Wednesday, December 23, 2026.</summary>
public class RouterFactsTests
{
    private readonly VirtualTime time = new();
    private readonly Router router;
    public RouterFactsTests() => router = new Router(() => ["Spotify", "Settings"], new FakeScenes(), new RecentTalk(time), time);
    private string? Say(string words) => (router.Match(words, Screens.Editor())?.Steps.SingleOrDefault() as Step.Say)?.Text;

    // ---- units ----

    [Theory]
    [InlineData("how many feet in a mile", "1 mile is 5,280 feet.")]
    [InlineData("How many feet are in a mile?", "1 mile is 5,280 feet.")]
    [InlineData("how many feet are there in 2 miles", "2 miles is 10,560 feet.")]
    [InlineData("what's 10 kilometers in miles", "10 kilometers is about 6.21 miles.")]
    [InlineData("10 km to miles", "10 kilometers is about 6.21 miles.")]
    [InlineData("10km in miles", "10 kilometers is about 6.21 miles.")]
    [InlineData("what is 5 kilometres in miles", "5 kilometres is about 3.11 miles.")]
    [InlineData("convert 5 foot 10 to centimeters", "5 feet 10 inches is 177.8 centimeters.")]
    [InlineData("what's 5 feet 10 inches in meters", "5 feet 10 inches is 1.778 meters.")]
    [InlineData("how many centimeters is an inch", "1 inch is 2.54 centimeters.")]
    [InlineData("how many meters is half a mile", "0.5 miles is about 804.7 meters.")]
    [InlineData("how many feet is a mile and a half", "1.5 miles is 7,920 feet.")]
    [InlineData("what's two and a half miles in kilometers", "2.5 miles is about 4.02 kilometers.")]
    [InlineData("150 pounds in kilos", "150 pounds is about 68.04 kilograms.")]
    [InlineData("what is 70 kg in pounds", "70 kilograms is about 154.3 pounds.")]
    [InlineData("how many ounces in a pound", "1 pound is 16 ounces.")]
    [InlineData("how many grams are in 3 ounces", "3 ounces is about 85.05 grams.")]
    [InlineData("how many pounds is 11 stone", "11 stone is 154 pounds.")]
    [InlineData("how many ounces in a cup", "1 cup is 8 fluid ounces.")]
    [InlineData("how many cups in a gallon", "1 US gallon is 16 US cups.")]
    [InlineData("how many pints in a gallon", "1 gallon is 8 pints.")]
    [InlineData("what's 5 gallons in liters", "5 US gallons is about 18.93 liters.")]
    [InlineData("how many milliliters is 2 tablespoons", "2 tablespoons is about 29.57 milliliters.")]
    [InlineData("how many teaspoons in a tablespoon", "1 tablespoon is 3 teaspoons.")]
    [InlineData("how many acres in a square mile", "1 square mile is 640 acres.")]
    [InlineData("what's 1000 square feet in square meters", "1,000 square feet is about 92.9 square meters.")]
    [InlineData("what's 60 miles per hour in kilometers per hour", "60 miles per hour is about 96.56 kilometers per hour.")]
    [InlineData("100 km/h in mph", "100 kilometers per hour is about 62.14 miles per hour.")]
    [InlineData("how many minutes in 3 hours", "3 hours is 180 minutes.")]
    [InlineData("how many seconds are in a day", "1 day is 86,400 seconds.")]
    [InlineData("what's 90 minutes in hours", "90 minutes is 1.5 hours.")]
    [InlineData("how many hours in a week", "1 week is 168 hours.")]
    [InlineData("how many megabytes in a gigabyte", "1 gigabyte is 1,000 megabytes, or 1,024 the way Windows counts.")]
    [InlineData("what's 500 gb in tb", "500 gigabytes is 0.5 terabytes, or about 0.488 the way Windows counts.")]
    [InlineData("what's 72 degrees fahrenheit in celsius", "72 degrees Fahrenheit is about 22.2 degrees Celsius.")]
    [InlineData("What's 72°F in Celsius?", "72 degrees Fahrenheit is about 22.2 degrees Celsius.")]
    [InlineData("20 celsius to fahrenheit", "20 degrees Celsius is 68 degrees Fahrenheit.")]
    [InlineData("what is minus 40 celsius in fahrenheit", "Minus 40 degrees Celsius is minus 40 degrees Fahrenheit.")]
    [InlineData("what's -10 celsius in fahrenheit", "Minus 10 degrees Celsius is 14 degrees Fahrenheit.")]
    [InlineData("32 fahrenheit in celsius", "32 degrees Fahrenheit is 0 degrees Celsius.")]
    [InlineData("could you convert a hundred pounds to kilograms please", "100 pounds is about 45.36 kilograms.")]
    public void A_unit_in_another(string words, string answer) => Assert.Equal(answer, Say(words));

    [Theory]
    // Money, two meanings, or only one scale.
    [InlineData("20 dollars in euros")] [InlineData("how much is 5 pounds in dollars")] [InlineData("how many tons in a pound")] [InlineData("what's 72 degrees in celsius")] [InlineData("how many days in a month")] [InlineData("how many weeks in a year")] [InlineData("how many days in february")]
    // Different kinds of things.
    [InlineData("how many grams in a cup")] [InlineData("how many miles in an hour")] [InlineData("5 miles in minutes")] [InlineData("how many megabits in a megabyte")] [InlineData("how many calories in a pound")]
    // Not a question about units at all.
    [InlineData("how many feet does a spider have")] [InlineData("how many miles to boston")] [InlineData("how many hours in a workday")] [InlineData("how many minutes in the video")] [InlineData("a mile to feet")] [InlineData("20 minutes to 5")] [InlineData("change 5 miles to 5 kilometers")] [InlineData("add 5 minutes to 2 hours")]
    [InlineData("how many cups are in this recipe")] [InlineData("how many inches is this screen")] [InlineData("how many pounds did I lose")] [InlineData("convert this to celsius")] [InlineData("convert it to pdf")] [InlineData("convert 5 files to mp3")] [InlineData("what's 5 in feet")] [InlineData("how many feet in 5")]
    // More than one thing, or nonsense.
    [InlineData("how many feet in a mile and how many inches")] [InlineData("10 km in miles and feet")] [InlineData("how many feet and inches is 178 centimeters")] [InlineData("convert 5 miles to kilometers and type it")] [InlineData("minus 5 miles in feet")] [InlineData("what's minus 300 celsius in fahrenheit")]
    [InlineData("5 miles in miles")] [InlineData("5 inches 3 feet in cm")] [InlineData("write 5 miles in kilometers")] [InlineData("5 to 10 miles in kilometers")] [InlineData("what's 5 km 3 pounds in miles")]
    public void No_unit_or_not_sure_which(string words) => Assert.Null(Say(words));

    // ---- dates ----

    [Theory]
    [InlineData("how many days until christmas", "There are 2 days until Christmas.")]
    [InlineData("How many days are there until Christmas?", "There are 2 days until Christmas.")]
    [InlineData("how long until christmas", "There are 2 days until Christmas.")]
    [InlineData("days till new year's eve", "There are 8 days until New Year's Eve.")]
    [InlineData("how many days until christmas eve", "Christmas Eve is tomorrow.")]
    [InlineData("how many days until december 23rd", "December 23 is today.")]
    [InlineData("how many days until march 3rd", "There are 70 days until March 3, 2027.")]
    [InlineData("how many days until the third of march", "There are 70 days until March 3, 2027.")]
    [InlineData("how many days till March 3, 2027", "There are 70 days until March 3, 2027.")]
    [InlineData("how many weeks until june", "There are 22 weeks and 6 days until June 1, 2027.")]
    [InlineData("how many weeks until january 6th", "There are 2 weeks until January 6.")]
    [InlineData("how many weeks until new year's day", "There is 1 week and 2 days until New Year's Day.")]
    [InlineData("how many days until friday", "There are 2 days until Friday.")]
    [InlineData("how many days until the 30th", "There are 7 days until December 30.")]
    [InlineData("how many days until halloween", "There are 312 days until Halloween.")]
    [InlineData("what day is july 4th", "July 4, 2027 is a Sunday.")]
    [InlineData("What day of the week is July 4th?", "July 4, 2027 is a Sunday.")]
    [InlineData("what day is the fourth of july", "July 4, 2027 is a Sunday.")]
    [InlineData("what weekday is july 4 2026", "July 4 was a Saturday.")]
    [InlineData("what day was july 4 1976", "July 4, 1976 was a Sunday.")]
    [InlineData("what day was july 4th", "July 4 was a Saturday.")]
    [InlineData("what day is christmas", "Christmas is on Friday, December 25.")]
    [InlineData("what day is christmas on this year", "Christmas is on Friday, December 25.")]
    [InlineData("what day does christmas fall on next year", "Christmas is on Saturday, December 25, 2027.")]
    [InlineData("what day is valentine's day", "Valentine's Day is on Sunday, February 14.")]
    [InlineData("what day is the 15th", "January 15 is a Friday.")]
    [InlineData("what day is the 28th", "December 28 is a Monday.")]
    [InlineData("what day was the 15th", "December 15 was a Tuesday.")]
    [InlineData("what day is february 29th", "February 29, 2028 is a Tuesday.")]
    [InlineData("what's the date tomorrow", "Tomorrow is Thursday, December 24.")]
    [InlineData("What day is it tomorrow?", "Tomorrow is Thursday, December 24.")]
    [InlineData("what's tomorrow's date", "Tomorrow is Thursday, December 24.")]
    [InlineData("what day was yesterday", "Yesterday was Tuesday, December 22.")]
    [InlineData("what's the date next friday", "This Friday is December 25, and the one after is January 1.")]
    [InlineData("what date is next wednesday", "Next Wednesday is December 30.")]
    [InlineData("what's the date on friday", "Friday is December 25.")]
    [InlineData("what date is this saturday", "Saturday is December 26.")]
    [InlineData("what's the date in two weeks", "That is Wednesday, January 6.")]
    [InlineData("what day is it in 10 days", "That is Saturday, January 2.")]
    [InlineData("what day is 3 weeks from today", "That is Wednesday, January 13.")]
    public void A_date(string words, string answer) => Assert.Equal(answer, Say(words));

    [Theory]
    // Not on the same date every year, or not everywhere on the same.
    [InlineData("how many days until easter")] [InlineData("what day is thanksgiving")] [InlineData("how many days until mother's day")] [InlineData("how many days until independence day")] [InlineData("how many days until ramadan")] [InlineData("how many days until spring")]
    // Only the owner, the web or the screen knows.
    [InlineData("how many days until my birthday")] [InlineData("how long until the meeting")] [InlineData("how long until dinner")] [InlineData("how many days until the deadline")] [InlineData("what day is the meeting")] [InlineData("what's the date of the meeting")] [InlineData("what day is my flight")] [InlineData("how long until 5 pm")]
    [InlineData("what day is best for you")] [InlineData("what day is the second one")] [InlineData("what's the date on this letter")] [InlineData("what day is trash day")] [InlineData("what day is payday")] [InlineData("what day did the war end")] [InlineData("what day is the first meeting")]
    // It cannot be, or can be two things.
    [InlineData("what day is february 30th")] [InlineData("what day is february 29th 2027")] [InlineData("what day is july 32nd")] [InlineData("how many days until july 4 2020")] [InlineData("how many weeks until december")] [InlineData("how many days until wednesday")] [InlineData("what date is wednesday")] [InlineData("how many days until next friday")]
    [InlineData("what day is 7/4")] [InlineData("how many months until june")] [InlineData("how many hours until christmas")] [InlineData("what date is it in 2 months")]
    // More than was asked for.
    [InlineData("how many days until christmas and new year's")] [InlineData("how many days until christmas break")] [InlineData("how many days between christmas and march")] [InlineData("what day is july 4th and is it a holiday")] [InlineData("remind me how many days until christmas")] [InlineData("type how many days until christmas")] [InlineData("is july 4th a sunday")]
    public void No_date_or_not_sure_which(string words) => Assert.Null(router.Match(words, Screens.Editor()));

    [Fact]
    public async Task They_are_answered_without_a_turn()
    {
        using var rig = new Rig(real: true);
        foreach (var (words, answer) in new[] { ("how many feet in a mile", "1 mile is 5,280 feet."), ("How many days until Christmas?", "There are 2 days until Christmas."), ("what's 72 fahrenheit in celsius", "72 degrees Fahrenheit is about 22.2 degrees Celsius.") })
        {
            await rig.Ask(words);
            Assert.Equal(answer, rig.Conductor.Recent.All[^1].Answer);
        }
        Assert.Empty(rig.Prompt.Turns);
    }
}
