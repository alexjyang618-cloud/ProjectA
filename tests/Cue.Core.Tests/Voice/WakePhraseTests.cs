using System.Globalization;
using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

/// <summary>"Hey Cue" in what the recogniser writes. The pieces are real ones from the measurements, or written like them.</summary>
public class WakePhraseTests
{
    /// <summary>"_He 0.54|y 0.70|_Q 1.02": pieces and when they begin; "_" is a space.</summary>
    internal static IReadOnlyList<HeardPiece> Pieces(string text) =>
        [.. text.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(' ')).Select(p => new HeardPiece(p[0].Replace('_', ' '), float.Parse(p[1], CultureInfo.InvariantCulture), 0.08f))];

    /// <summary>One piece per word, a quarter of a second each.</summary>
    private static IReadOnlyList<HeardPiece> Words(string text) => [.. text.Split(' ').Select((w, i) => new HeardPiece(" " + w, i * 0.25f, 0.2f))];

    [Theory]
    [InlineData("Hey Q")] [InlineData("Hey Q.")] [InlineData("Hey, Q")] [InlineData("Hey Cue.")] [InlineData("HQ.")] [InlineData("AQ")] [InlineData("Hey queue")] [InlineData("Hiq")] [InlineData("Hey Kyo.")] [InlineData("Hake you.")]
    [InlineData("Hey you.")] [InlineData("Hate you.")] [InlineData("Hey, cute,")] [InlineData("Thank you.")] [InlineData("Hugh.")]
    public void It_is_the_phrase(string words) => Assert.NotNull(WakePhrase.Find(Words(words)));

    [Theory]
    [InlineData("")] [InlineData("Hey, thank you.")] [InlineData("Okay, thank you so much.")] [InlineData("Hey")] [InlineData("Okay, cool.")] [InlineData("Hey Hugh.")] [InlineData("Hey, cute dog!")] [InlineData("Hey Kate, are you there?")] [InlineData("They queued for hours.")]
    [InlineData("I hate you.")] [InlineData("I'll take you there.")] [InlineData("She wrote a haiku.")] [InlineData("They accuse him.")] [InlineData("The rescue came in time.")] [InlineData("Say it to you again.")]
    public void It_is_not(string words) => Assert.Null(WakePhrase.Find(words.Length == 0 ? [] : Words(words)));

    [Fact]
    public void In_pieces_it_ends_where_the_next_word_begins()
    {
        var alone = WakePhrase.Find(Pieces("_He 0.54|y 0.70|_ 0.94|Q 1.02"))!.Value;
        Assert.Equal((0.54f, 1.02f, false), (alone.From, alone.Name, alone.Followed));
        Assert.Equal(1.02f + WakePhrase.LongestName, alone.To, 3);
        var asked = WakePhrase.Find(Pieces("_He 0.54|y 0.70|_ 0.94|Q 1.02|_what 1.26|_time 1.50"))!.Value;
        Assert.True(asked.Followed);
        Assert.Equal(1.26f - WakePhrase.Before, asked.To, 3);
        // The comma belongs to nobody.
        Assert.Equal(1.26f - WakePhrase.Before, WakePhrase.Find(Pieces("_He 0.54|y 0.70|_ 0.94|Q 1.02|, 1.10|_what 1.26"))!.Value.To, 3);
        // The next word comes much later: that says nothing about the end of the name.
        Assert.False(WakePhrase.Find(Pieces("_Hey 0.5|_Q 1.0|_what 2.6"))!.Value.Followed);
    }

    [Fact]
    public void Of_two_the_last_one_counts() => Assert.Equal(2.0f, WakePhrase.Find(Pieces("_Hey 0.5|_Q 1.0|_Hey 1.7|_Q 2.0|_open 2.3"))!.Value.Name);

    [Fact]
    public void A_word_that_goes_on_is_another_word()
    {
        Assert.Null(WakePhrase.Find(Pieces("_Hey 0.5|_cu 0.9|cumber 1.1")));
        // But a Q is said alone, and what the recogniser hangs on to it is the end of the name.
        Assert.Equal("I miss it.", WakePhrase.After(Pieces("_Hey 0.5|_Q 0.9|A 1.0|_I 1.2|_miss 1.3|_it. 1.5")));
    }

    [Theory]
    [InlineData("Hey Q, what time is it?", "What time is it?")]
    [InlineData("Hey Cue open Spotify.", "Open Spotify.")]
    [InlineData("Hake you remind me at five.", "Remind me at five.")]
    [InlineData("Hey Q", "")]
    [InlineData("Hey Q, thank you.", "Thank you.")]
    [InlineData("What time is it?", null)]
    public void The_request_is_what_comes_after_it(string words, string? request) => Assert.Equal(request, WakePhrase.After(Words(words)));

    [Theory]
    [InlineData("Hey Cue, open Spotify.", "Open Spotify.")]
    [InlineData("Hey Q.", "")]
    [InlineData("Cue. Open Spotify.", "Open Spotify.")]
    [InlineData("Queue", "")]
    [InlineData("Queue the next song.", "Queue the next song.")]
    [InlineData("You open it.", "You open it.")]
    [InlineData("What does hey Cue do?", "What does hey Cue do?")]
    [InlineData("Hey, cute dog pictures.", "Hey, cute dog pictures.")]
    [InlineData("", "")]
    public void A_request_loses_only_the_phrase(string words, string left) => Assert.Equal(left, WakePhrase.Without(words));
}
