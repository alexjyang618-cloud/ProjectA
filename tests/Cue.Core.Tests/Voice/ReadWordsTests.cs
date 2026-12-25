using Cue.Core.Session;
using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

/// <summary>Which words mean "read aloud", and which only sound like it. A new word needs a row in the first list of each pair and must leave the second alone.</summary>
public class ReadWordsTests
{
    private static ReadWish? Asked(string words) => ReadWords.Asked(Spoken.Phrase(Spoken.Clean(words)));
    private static ReadOrder? Order(string words) => ReadWords.Order(string.Join(' ', Spoken.Tokens(words)));

    [Theory]
    [InlineData("Read this to me.", ReadWhat.This)]
    [InlineData("Can you read this to me, please?", ReadWhat.This)]
    [InlineData("read this out loud", ReadWhat.This)]
    [InlineData("Read this.", ReadWhat.This)]
    [InlineData("read this email to me", ReadWhat.This)]
    [InlineData("read me this email", ReadWhat.This)]
    [InlineData("read aloud", ReadWhat.This)]
    [InlineData("Read to me.", ReadWhat.This)]
    [InlineData("start reading out loud", ReadWhat.This)]
    [InlineData("read what it says", ReadWhat.This)]
    [InlineData("read the rest of the article to me", ReadWhat.This)]
    [InlineData("Read this page out.", ReadWhat.Page)]
    [InlineData("read out this page", ReadWhat.Page)]
    [InlineData("read the article out loud to me", ReadWhat.Page)]
    [InlineData("read me the whole page", ReadWhat.Page)]
    [InlineData("read my screen", ReadWhat.Page)]
    [InlineData("read what's on the screen", ReadWhat.Page)]
    [InlineData("read everything", ReadWhat.Page)]
    [InlineData("Read the selection.", ReadWhat.Selection)]
    [InlineData("read the selected text aloud", ReadWhat.Selection)]
    [InlineData("read the highlighted part to me", ReadWhat.Selection)]
    [InlineData("read what I've selected", ReadWhat.Selection)]
    [InlineData("read me what I highlighted", ReadWhat.Selection)]
    [InlineData("read your answer aloud", ReadWhat.Answer)]
    [InlineData("read me the answer", ReadWhat.Answer)]
    [InlineData("read what you wrote", ReadWhat.Answer)]
    [InlineData("read this paragraph to me", ReadWhat.Part)]
    [InlineData("Read it aloud.", ReadWhat.It)]
    [InlineData("read that to me", ReadWhat.It)]
    [InlineData("read it out", ReadWhat.It)]
    public void Asks_to_read(string words, object what) => Assert.Equal(new ReadWish((ReadWhat)what), Asked(words));

    [Theory]
    [InlineData("read this page from the top", ReadWhat.Page)]
    [InlineData("read this to me from the beginning", ReadWhat.This)]
    [InlineData("Read from the start.", ReadWhat.This)]
    [InlineData("read it from the top", ReadWhat.It)]
    public void From_the_top(string words, object what) => Assert.Equal(new ReadWish((ReadWhat)what, true), Asked(words));

    [Theory]
    [InlineData("read")] [InlineData("read it")] [InlineData("read that")]
    [InlineData("read this and check the weather")]
    [InlineData("read this and tell me what it means")]
    [InlineData("read this page and register me, my name is Alex Kim")]
    [InlineData("read this page, how hot does the oven need to be")]
    [InlineData("read all of this list and say who is in it")]
    [InlineData("read my mail to me")]
    [InlineData("read my emails")]
    [InlineData("read me the names on this list")]
    [InlineData("read me the second paragraph")]
    [InlineData("read me the headlines")]
    [InlineData("read me the news")]
    [InlineData("read this in French")]
    [InlineData("read the last email from Dana")]
    [InlineData("mark this as read")]
    [InlineData("ready")]
    [InlineData("how do i read this file")]
    [InlineData("read the tax pdf from march to me")]
    [InlineData("summarize this page and read it to me")]
    public void Is_for_somebody_else(string words) => Assert.Null(Asked(words));

    [Theory]
    [InlineData("Pause.", ReadOrder.Pause)] [InlineData("wait", ReadOrder.Pause)] [InlineData("Wait a second.", ReadOrder.Pause)] [InlineData("hold on", ReadOrder.Pause)] [InlineData("pause the reading", ReadOrder.Pause)]
    [InlineData("one moment, please", ReadOrder.Pause)] [InlineData("pause it", ReadOrder.Pause)]
    [InlineData("Go on.", ReadOrder.GoOn)] [InlineData("continue", ReadOrder.GoOn)] [InlineData("okay, go on", ReadOrder.GoOn)] [InlineData("keep reading", ReadOrder.GoOn)] [InlineData("read on", ReadOrder.GoOn)] [InlineData("resume", ReadOrder.GoOn)] [InlineData("play", ReadOrder.GoOn)]
    [InlineData("Stop.", ReadOrder.Stop)] [InlineData("stop reading", ReadOrder.Stop)] [InlineData("that's enough", ReadOrder.Stop)] [InlineData("stop it", ReadOrder.Stop)] [InlineData("okay, stop now", ReadOrder.Stop)] [InlineData("thanks, that's all", ReadOrder.Stop)] [InlineData("be quiet", ReadOrder.Stop)] [InlineData("no", ReadOrder.Stop)]
    [InlineData("Skip.", ReadOrder.Next)] [InlineData("skip this", ReadOrder.Next)] [InlineData("next paragraph", ReadOrder.Next)] [InlineData("skip to the next section", ReadOrder.Next)] [InlineData("skip this paragraph", ReadOrder.Next)] [InlineData("next", ReadOrder.Next)]
    [InlineData("skip this sentence", ReadOrder.NextSentence)] [InlineData("next sentence", ReadOrder.NextSentence)]
    [InlineData("Go back.", ReadOrder.Back)] [InlineData("previous paragraph", ReadOrder.Back)] [InlineData("go back a paragraph", ReadOrder.Back)] [InlineData("read that paragraph again", ReadOrder.Back)]
    [InlineData("Again.", ReadOrder.Again)] [InlineData("say that again", ReadOrder.Again)] [InlineData("go back a sentence", ReadOrder.Again)] [InlineData("repeat that", ReadOrder.Again)] [InlineData("what was that?", ReadOrder.Again)]
    [InlineData("Start over.", ReadOrder.FromTop)] [InlineData("from the beginning", ReadOrder.FromTop)] [InlineData("go back to the beginning", ReadOrder.FromTop)] [InlineData("read it from the top", ReadOrder.FromTop)]
    [InlineData("Faster.", ReadOrder.Faster)] [InlineData("read faster", ReadOrder.Faster)] [InlineData("a bit faster please", ReadOrder.Faster)] [InlineData("speed up", ReadOrder.Faster)] [InlineData("that's too slow", ReadOrder.Faster)]
    [InlineData("Slower.", ReadOrder.Slower)] [InlineData("read more slowly", ReadOrder.Slower)] [InlineData("slow down a bit", ReadOrder.Slower)] [InlineData("too fast", ReadOrder.Slower)]
    public void Steers(string words, object order) => Assert.Equal((ReadOrder)order, Order(words));

    [Theory]
    [InlineData("volume 30")] [InlineData("louder")] [InlineData("pause the music")] [InlineData("skip this song")] [InlineData("next track")] [InlineData("go back to Chrome")] [InlineData("next tab")]
    [InlineData("what does that word mean")] [InlineData("stop the timer")] [InlineData("play some jazz")] [InlineData("continue with the form")] [InlineData("wait for the download")] [InlineData("okay")] [InlineData("thanks")]
    [InlineData("never mind")] [InlineData("read this page")] [InlineData("open the next page")] [InlineData("who wrote this")] [InlineData("")]
    public void Says_nothing_to_the_reading(string words) => Assert.Null(Order(words));
}
