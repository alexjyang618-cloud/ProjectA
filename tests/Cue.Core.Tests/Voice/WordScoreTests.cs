using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class WordScoreTests
{
    [Theory]
    [InlineData("Close Outlook, and open Spotify!", "close outlook and open spotify")]
    [InlineData("Um, close uh Outlook", "close outlook")]                               // as HeardText tidies
    [InlineData("Set a timer for 20 minutes.", "set a timer for twenty minutes")]
    [InlineData("twenty-five", "twenty five")]
    [InlineData("25%", "twenty five percent")]
    [InlineData("25 per cent", "twenty five percent")]
    [InlineData("Remind me at 5:30 p.m.", "remind me at five thirty pm")]
    [InlineData("Remind me at 5.30pm", "remind me at five thirty pm")]
    [InlineData("at 7:05", "at seven oh five")]
    [InlineData("at 7:00", "at seven")]
    [InlineData("at 7pm", "at seven pm")]
    [InlineData("the 3rd of May", "the third of may")]
    [InlineData("the 21st", "the twenty first")]
    [InlineData("It costs$1,200", "it costs one thousand two hundred dollars")]
    [InlineData("a hundred and five", "a hundred five")]
    [InlineData("105", "one hundred five")]
    [InlineData("a hundred and more", "a hundred and more")]
    [InlineData("3.5", "three point five")]
    [InlineData("What\u2019s on R&D", "what's on r and d")]
    [InlineData("the U.S. map", "the us map")]
    [InlineData("a to-do list", "a to do list")]
    [InlineData("caf\u00E9 \u00FCber", "caf\u00E9 \u00FCber")]
    [InlineData("", "")]
    [InlineData("... [noise]", "")]
    [InlineData("99999999999999999999999", "nine nine nine nine nine nine nine nine nine nine nine nine nine nine nine nine nine nine nine nine nine nine nine")]
    public void What_is_only_written_another_way_is_the_same(string text, string words) => Assert.Equal(words, string.Join(' ', WordScore.Words(text)));

    [Theory]
    [InlineData("Close Outlook and open Spotify.", "close outlook and open spotify", 0)]
    [InlineData("Close Outlook and open Spotify.", "Those Outlook and open Spotify.", 1)]
    [InlineData("Close Outlook and open Spotify.", "Outlook and open Spotify.", 1)]             // the first word is gone
    [InlineData("Close Outlook and open Spotify.", "Please close Outlook and open Spotify.", 1)]
    [InlineData("Close Outlook and open Spotify.", "Close out look and open Spotify.", 0)]
    [InlineData("Close Outlook and open Spotify.", "Close Outlook and open spot if I.", 3)]
    [InlineData("Open One Drive", "open OneDrive", 0)]
    [InlineData("Close Outlook and open Spotify.", "", 5)]
    [InlineData("", "yeah", 1)]
    [InlineData("", "", 0)]
    [InlineData("Set a timer for twenty minutes.", "Set a timer for 20 minutes", 0)]
    [InlineData("Set a timer for twenty minutes.", "Set a timer for 30 minutes", 1)]
    [InlineData("b a", "a b", 2)]
    public void Counts_words_left_out_put_in_and_taken_for_others(string want, string heard, int errors) =>
        Assert.Equal(errors, WordScore.Errors(WordScore.Words(want), WordScore.Words(heard)));

    [Fact]
    public void Its_own_sentences_are_read_as_they_stand()
    {
        foreach (var s in SoundCheck.Sentences)
        {
            var words = WordScore.Words(s);
            Assert.InRange(words.Count, 5, 9);
            Assert.Equal(0, WordScore.Errors(words, WordScore.Words(s.ToUpperInvariant().TrimEnd('.'))));
        }
        // What goes wrong is the first word and the names of apps, also when only the first three are read.
        Assert.True(SoundCheck.Sentences.Count(s => s.StartsWith("Close ", StringComparison.Ordinal)) >= 2);
        Assert.Contains(SoundCheck.Sentences.Take(SoundCheck.InTurn), s => s.StartsWith("Close ", StringComparison.Ordinal));
        Assert.Contains(SoundCheck.Sentences.Take(SoundCheck.InTurn), s => s.StartsWith("Open ", StringComparison.Ordinal));
    }
}
