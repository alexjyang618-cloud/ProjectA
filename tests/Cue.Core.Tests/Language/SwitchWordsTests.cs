using Cue.Core.Language;
using Cue.Core.Pc;

namespace Cue.Core.Tests.Language;

public class SwitchWordsTests
{
    [Theory]
    [InlineData("turn off bluetooth and then open spotify", "system bluetooth off")]
    [InlineData("switch off the wi-fi when you're done", "system wifi off")]
    [InlineData("I'm boarding, put it in airplane mode and pause the music", "system airplane on")]
    [InlineData("make the screen warmer for the evening", "system nightlight on")]
    [InlineData("mute all notifications for the meeting", "system dnd on")]
    [InlineData("pause the music and switch to my headphones", "system output")]
    [InlineData("play the sound from the laptop speaker", "system output")]
    [InlineData("save this and then shut down the computer", "system shutdown")]
    [InlineData("can you restart my pc in a way that keeps things", "system restart")]
    [InlineData("does the battery last until six", "system battery")]
    [InlineData("go to your settings and tell me what is there", "system cuesettings")]
    public void Claude_hears_of_the_words_that_fit(string request, string step) => Assert.Contains(step, SwitchWords.Line(request, []));

    [Theory]
    [InlineData("reply that I will be there at six")]
    [InlineData("play the new coldplay album on spotify")]
    [InlineData("connect my headphones")]
    [InlineData("how do I turn on the night light")]
    [InlineData("open settings")]
    [InlineData("turn it back on")]
    [InlineData("restart the video")]
    [InlineData("book a flight to Rome")]
    [InlineData("where is the wifi password")]
    [InlineData("too bright")]
    [InlineData("save my settings")]
    [InlineData("how long does the battery of the Aero last")]
    public void Every_other_request_pays_nothing(string request) => Assert.Null(SwitchWords.Line(request, []));

    [Fact]
    public void Turn_it_back_on_means_what_was_switched_before()
    {
        Exchange[] before = [new(1, default, "switch off bluetooth", "Bluetooth is off", "", "")];
        Assert.Contains("system bluetooth on", SwitchWords.Line("turn it back on", before));
        Assert.Null(SwitchWords.Line("what time is it in rome", before));
    }

    /// <summary>What Claude is taught has to be what Cue understands.</summary>
    [Fact]
    public void Every_word_that_is_taught_can_be_read()
    {
        var line = SwitchWords.Line("wifi bluetooth airplane mode night light do not disturb headphones my battery restart the pc your settings", [])!;
        foreach (var step in line[(line.IndexOf(": ", StringComparison.Ordinal) + 2)..^1].Split(" | "))
        {
            var bare = step.Split(" (")[0];
            Assert.True(StepParser.Parse(bare) is Step.System s && SystemWord.Parse(s.What) is not null, bare);
        }
        Assert.InRange(SwitchWords.Line("turn off the wifi", [])!.Length, 40, 140);
    }

    [Fact]
    public void Stands_in_the_first_turn_only()
    {
        var input = new TurnInput { Request = "turn off bluetooth and open spotify", Screen = ScreenState.None };
        Assert.Contains("system bluetooth off", new Prompt().Turn(input));
        Assert.DoesNotContain("system bluetooth", new Prompt().Turn(input with { First = false }));
        Assert.DoesNotContain("system bluetooth", new Prompt().Turn(input with { Done = ["did not work: no radio"] }));
        Assert.DoesNotContain("system bluetooth", new Prompt().System(new Settings(), []));
    }

    [Fact]
    public void Old_words_are_read_as_before()
    {
        foreach (var w in new[] { "darkmode", "lightmode", "screenshot", "lock", "sleep", "emptybin", "showdesktop" }) Assert.Equal(new Step.System(w), StepParser.Parse("system " + w));
        Assert.Equal(new Step.System("darkmode"), StepParser.Parse("system kind: darkmode"));
        Assert.Equal(new Step.Volume(null, VolumeMove.Up), StepParser.Parse("system volume up"));
        Assert.Equal(new Step.System("output Jabra Link"), StepParser.Parse("system output \"Jabra Link\""));
        Assert.Equal(new Step.System("cuesettings"), StepParser.Parse("open \"cuesettings\""));
        Assert.Equal(new Step.System("cuesettings"), StepParser.Parse("open \"settings:cuesettings\""));
        Assert.Equal(new Step.Open("settings:sound"), StepParser.Parse("open \"settings:sound\""));
        Assert.Null(StepParser.Parse("system shutdown in 10 minutes"));
    }
}
