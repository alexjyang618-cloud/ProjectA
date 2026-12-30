using Cue.Core.Tests.Session;
using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class ReadingTextTests
{
    private static string Words(ReadingText t) => string.Join(" | ", t.Pieces.Select(p => (p.Begins ? "¶" : "") + p.Text));

    [Fact]
    public void Paragraphs_and_sentences()
    {
        var t = ReadingText.Of("The market opens early.\n\nIt closes at noon on Saturdays, when most people have gone home already. Bring a bag.");
        Assert.Equal([0, 1, 1], t.Pieces.Select(p => p.Paragraph));
        Assert.Equal([true, true, false], t.Pieces.Select(p => p.Begins));
        Assert.Equal((1, 1, 0), (t.Next(0)!.Value, t.Start(2), t.Start(0)));
        Assert.Null(t.Next(1));
        Assert.Equal(0, t.Share(0));
        Assert.InRange(t.Share(2), 0.5, 0.95);
        Assert.Equal(1, t.Share(3));
    }

    [Fact]
    public void The_same_text_as_any_answer_gets()
    {
        var t = ReadingText.Of("The **bill** came to $5.");
        Assert.Equal("¶The bill came to five dollars.", Words(t));
    }

    [Fact]
    public void One_foreign_digit_does_not_end_the_reading() => Assert.Equal("¶Call room twelve.", Words(ReadingText.Of("Call room １２.")));

    [Fact]
    public void Nothing_to_say()
    {
        Assert.Empty(ReadingText.Of("").Pieces);
        Assert.Empty(ReadingText.Of("\n --- \n***\n", "and more").Pieces);
        Assert.Equal(1, ReadingText.Of("").Share(0));
    }

    [Fact]
    public void Another_script_is_known()
    {
        Assert.True(ReadingText.Of("今日はとても良い天気ですね。散歩に行きましょう。").Foreign);
        Assert.True(ReadingText.Of("Сегодня хорошая погода. OK.").Foreign);
        Assert.False(ReadingText.Of("Die Straße ist naß, und ça va très bien. 東京").Foreign);
        Assert.False(ReadingText.Of("12 + 30").Foreign);
    }

    [Theory]
    [InlineData("word ", 6000)]
    [InlineData("x", 3000)]
    [InlineData("One more sentence stands here. ", 500)]
    [InlineData("😀a", 2000)]
    public void No_piece_is_too_long_for_a_voice(string unit, int times)
    {
        var t = ReadingText.Of(string.Concat(Enumerable.Repeat(unit, times)));
        Assert.NotEmpty(t.Pieces);
        Assert.All(t.Pieces, p => Assert.InRange(p.Text.Length, 1, ReadingText.Longest));
        Assert.True(t.Pieces.Sum(p => p.Text.Length) <= ReadingText.Most * 1.2);
    }

    [Fact]
    public void More_than_twenty_minutes_ends_with_a_word_about_it()
    {
        var t = ReadingText.Of(string.Join('\n', Enumerable.Repeat("This paragraph is about a hundred letters long, and there are very many of them on this one page.", 400)), "something else");
        Assert.Equal(ReadingText.TooLong, t.Rest);
        Assert.StartsWith("That is as much as I read in one go.", t.Pieces[^1].Paragraph == t.Pieces[^2].Paragraph ? t.Pieces[^2].Text : t.Pieces[^1].Text);
        Assert.InRange(t.Pieces.Sum(p => p.Text.Length), ReadingText.Most * 0.9, ReadingText.Most * 1.1);
    }

    [Fact]
    public void What_is_missing_is_the_last_thing_said()
    {
        var t = ReadingText.Of("One line.", "That was all.");
        Assert.Equal("¶One line. | ¶That was all.", Words(t));
    }
}

public class NarratorTests
{
    private readonly VirtualTime time = new();
    // Three paragraphs: pieces 0 1 2, 3 4 5, 6.
    private static readonly ReadingText Text = ReadingText.Of(string.Join('\n',
        "Alpha one is the first sentence here. Alpha two is the second sentence here. Alpha three is the third sentence here.",
        "Beta one is the first sentence here. Beta two is the second sentence here. Beta three is the third sentence here.",
        "Gamma one is the only sentence here."));

    private Narrator At(int piece)
    {
        var n = new Narrator(Text, time);
        Assert.True(n.Began(n.Begin(), piece));
        return n;
    }

    [Fact]
    public void The_text_of_these_tests() => Assert.Equal([0, 0, 0, 1, 1, 1, 2], Text.Pieces.Select(p => p.Paragraph));

    [Fact]
    public void It_waits_and_goes_on_with_the_sentence_it_was_in()
    {
        var n = At(4);
        var old = n.Turn;
        n.Hold();
        Assert.Equal((ReadPhase.Held, 4), (n.Phase, n.At));
        Assert.False(n.Began(old, 5));                 // what the voice still tells of the turn before
        Assert.False(n.Ended(old, ReadEnd.Cut));
        Assert.Equal((ReadPhase.Held, 4), (n.Phase, n.At));
        var turn = n.Begin();
        Assert.NotEqual(old, turn);
        Assert.True(n.Began(turn, 5));
        Assert.False(n.Began(turn, 4));                // never backwards
        Assert.False(n.Began(turn, 99));
    }

    [Theory]
    [InlineData(0, ReadOrder.Next, 3)] [InlineData(4, ReadOrder.Next, 6)]
    [InlineData(2, ReadOrder.NextSentence, 3)]
    [InlineData(2, ReadOrder.Back, 0)] [InlineData(5, ReadOrder.Back, 3)] [InlineData(4, ReadOrder.Back, 0)] [InlineData(3, ReadOrder.Back, 0)] [InlineData(6, ReadOrder.Back, 3)] [InlineData(0, ReadOrder.Back, 0)]
    [InlineData(4, ReadOrder.Again, 3)] [InlineData(0, ReadOrder.Again, 0)]
    [InlineData(5, ReadOrder.FromTop, 0)] [InlineData(5, ReadOrder.GoOn, 5)] [InlineData(5, ReadOrder.Faster, 5)]
    public void Where_it_goes(int from, object order, int to)
    {
        var n = At(from);
        n.Hold();
        n.Do((ReadOrder)order);
        Assert.Equal((ReadPhase.Held, to), (n.Phase, n.At));
        // The same out of a pause: whoever says "skip" wants to hear what comes.
        n = At(from);
        n.Pause();
        n.Do((ReadOrder)order);
        Assert.Equal((ReadPhase.Held, to), (n.Phase, n.At));
    }

    [Theory]
    [InlineData(6, ReadOrder.Next)] [InlineData(6, ReadOrder.NextSentence)] [InlineData(0, ReadOrder.Stop)]
    public void What_ends_it(int from, object order)
    {
        var n = At(from);
        n.Hold();
        n.Do((ReadOrder)order);
        Assert.Equal(ReadPhase.Over, n.Phase);
        Assert.False(n.Takes(ReadOrder.GoOn));
        n.Do(ReadOrder.Back);
        n.Pause();
        Assert.Equal(ReadPhase.Over, n.Phase);
    }

    [Fact]
    public void Faster_and_slower_have_an_end()
    {
        var n = At(0);
        n.Do(ReadOrder.Faster);
        Assert.Equal(1.2, n.Speed, 3);
        n.Do(ReadOrder.Slower);
        Assert.Equal(1, n.Speed, 3);
        for (var i = 0; i < 20; i++) n.Do(ReadOrder.Faster);
        Assert.InRange(n.Speed, 1.5, 2);
        for (var i = 0; i < 40; i++) n.Do(ReadOrder.Slower);
        Assert.InRange(n.Speed, 0.5, 0.7);
    }

    [Theory]
    [InlineData(ReadEnd.Done, ReadPhase.Over)] [InlineData(ReadEnd.Failed, ReadPhase.Over)] [InlineData(ReadEnd.Cut, ReadPhase.Held)] [InlineData(ReadEnd.Lost, ReadPhase.Paused)]
    public void How_the_voice_ends(object how, object phase)
    {
        var n = At(1);
        Assert.True(n.Ended(n.Turn, (ReadEnd)how));
        Assert.Equal((ReadPhase)phase, n.Phase);
    }

    [Fact]
    public void After_a_long_wait_it_does_not_start_by_itself()
    {
        var n = At(1);
        time.Advance(TimeSpan.FromMinutes(10));
        Assert.False(n.Late);
        n.Hold();
        time.Advance(Narrator.LongestWait);
        Assert.False(n.Late);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(n.Late);
    }

    [Fact]
    public void Out_of_sight_only_go_on_is_meant_for_it()
    {
        var n = At(1);
        n.Pause();
        Assert.True(n.Takes(ReadOrder.Back));
        n.Folded = true;
        Assert.False(n.Takes(ReadOrder.Back));
        Assert.False(n.Takes(ReadOrder.Pause));
        Assert.True(n.Takes(ReadOrder.GoOn));
        n.Do(ReadOrder.GoOn);
        Assert.False(n.Folded);
    }
}
