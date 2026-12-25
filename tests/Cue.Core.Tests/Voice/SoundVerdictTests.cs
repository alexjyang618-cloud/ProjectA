using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class SoundVerdictTests
{
    private static SoundVerdict Decide(string current, int usual, int speech, int raw, int first = 0, int speechFirst = 0, int rawFirst = 0) =>
        SoundVerdict.Of([new("default", 40, usual, first), new("speech", 40, speech, speechFirst), new("raw", 40, raw, rawFirst)], current);

    [Theory]
    [InlineData("default", 5, 0, 4, "speech")]
    [InlineData("default", 5, 4, 0, "raw")]
    [InlineData("speech", 0, 5, 4, "default")]
    [InlineData("raw", 9, 2, 4, "speech")]
    [InlineData("default", 2, 0, 0, "speech")]          // of two that are equally good, Windows' own for speech
    [InlineData("default", 0, 5, 4, null)]              // the one in use is best
    [InlineData("raw", 3, 3, 3, null)]                  // a tie keeps what there is
    [InlineData("speech", 0, 0, 0, null)]
    [InlineData("raw", 0, 0, 1, null)]                  // one word is no difference
    [InlineData("raw", 0, 0, 2, "default")]
    [InlineData("default", 30, 25, 21, null)]           // none was understood
    [InlineData("default", 40, 40, 40, null)]
    [InlineData("default", 30, 25, 20, "raw")]          // half of the words is just enough
    [InlineData("nonsense", 5, 0, 5, "speech")]
    [InlineData("", 1, 0, 1, null)]
    public void Changes_only_for_a_real_difference(string current, int usual, int speech, int raw, string? use) =>
        Assert.Equal(use, Decide(current, usual, speech, raw).Use);

    [Fact]
    public void Among_equals_the_one_with_the_right_first_words_wins() => Assert.Equal("raw", Decide("default", 5, 1, 1, speechFirst: 1).Use);

    [Fact]
    public void Right_first_words_alone_do_not_change_anything() => Assert.Null(Decide("default", 1, 1, 1, first: 1).Use);

    [Fact]
    public void Says_it_plainly()
    {
        Assert.Equal("Speech is understood better than Default, which you have now.", Decide("default", 5, 0, 4).Says);
        Assert.Equal("Raw, which you have now, is understood best. Keep it.", Decide("raw", 5, 4, 0).Says);
        Assert.Equal("No difference. Keep Raw.", Decide("raw", 1, 1, 1).Says);
        Assert.Equal("The difference is too small to count. Keep Raw, which you have now.", Decide("raw", 0, 1, 1).Says);
        Assert.Contains("quieter room", Decide("raw", 39, 39, 39).Says);
    }

    [Fact]
    public void A_sound_this_microphone_does_not_have_was_the_usual_one_all_along()
    {
        SoundScore usual = new("default", 40, 0, 0), speech = new("speech", 40, 0, 0);
        Assert.Null(SoundVerdict.Of([usual, speech], "raw").Use);
        Assert.Contains("Default", SoundVerdict.Of([usual, speech], "raw").Says);
        Assert.Equal("speech", SoundVerdict.Of([usual with { Wrong = 4 }, speech], "raw").Use);
        // And when not even that one could be tried, the best there is.
        Assert.Equal("speech", SoundVerdict.Of([speech, new("raw", 40, 3, 0)], "default").Use);
    }

    [Fact]
    public void Nothing_read_is_no_verdict()
    {
        Assert.Null(SoundVerdict.Of([], "default").Use);
        Assert.Null(SoundVerdict.Of([SoundScore.Of("default", []), SoundScore.Of("raw", [])], "raw").Use);
    }

    [Fact]
    public void Adds_up_the_sentences()
    {
        var s = SoundScore.Of("speech", [("Close Outlook.", "Close out look"), ("Open Dia.", "Open the ear"), ("Close it.", "Who's it"), ("Open Word.", "")]);
        Assert.Equal(new SoundScore("speech", 8, 5, 2), s);
        Assert.Equal(3, s.Right);
    }

    [Fact]
    public void One_sentence_that_went_astray_counts_no_more_than_its_words() =>
        Assert.Equal(new SoundScore("raw", 2, 2, 1), SoundScore.Of("raw", [("Open Word.", "well what I wanted to say was something else altogether")]));

    [Fact]
    public void Every_sound_has_a_name_of_its_own()
    {
        Assert.Equal(["default", "speech", "raw"], MicSounds.All);
        Assert.Equal(3, MicSounds.All.Select(MicSounds.Name).Distinct().Count());
        Assert.Equal("Default", MicSounds.Name("what"));
        Assert.Equal(MicSounds.Usual, new Settings().MicMode);
    }
}
