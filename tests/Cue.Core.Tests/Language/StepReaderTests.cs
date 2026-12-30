using Cue.Core.Language;

namespace Cue.Core.Tests.Language;

public class StepReaderTests
{
    private static async IAsyncEnumerable<string> Feed(params string[] lines) { foreach (var l in lines) { await Task.Yield(); yield return l; } }

    private static async Task<(List<Step> Steps, List<string> Dropped)> Read(params string[] lines)
    {
        var steps = new List<Step>(); var dropped = new List<string>();
        await foreach (var s in new StepReader().ReadAsync(Feed(lines), dropped.Add, default)) steps.Add(s);
        return (steps, dropped);
    }

    [Fact]
    public async Task PlainSteps()
    {
        var (steps, dropped) = await Read("click 4 \"Save\"", "", "done");
        Assert.Equal<Step>([new Step.Click(4, "Save"), new Step.Done()], steps);
        Assert.Empty(dropped);
    }

    [Fact]
    public async Task FencesBlankLinesAndProse()
    {
        var (steps, dropped) = await Read("Here you go:", "```steps", "- click 4 \"Save\"", "```", "end card", "That should do it.", "done");
        Assert.Equal<Step>([new Step.Click(4, "Save"), new Step.Done()], steps);
        Assert.Equal(["Here you go:", "That should do it."], dropped);
    }

    [Fact]
    public async Task Blocks()
    {
        var (steps, dropped) = await Read("say \"In short: yes.\"", "card", "", "**Why**", "", "- click 4 \"Save\" is text here", "```py", "print(1)", "```", "", "end card", "write", "Dear Dana,", "", "  indented", "done is a word here too", "end write", "done");
        Assert.Equal<Step>([new Step.Say("In short: yes."), new Step.Card("**Why**\n\n- click 4 \"Save\" is text here\n```py\nprint(1)\n```"), new Step.Write("Dear Dana,\n\n  indented\ndone is a word here too"), new Step.Done()], steps);
        Assert.Empty(dropped);
    }

    [Theory]
    [InlineData("End Write")] [InlineData("endwrite")] [InlineData("end write.")] [InlineData("  end write  ")] [InlineData("end card")] [InlineData("end_write")]
    public async Task EndLines(string end)
    {
        var (steps, _) = await Read("Write:", "text", end, "done");
        Assert.Equal<Step>([new Step.Write("text"), new Step.Done()], steps);
    }

    [Fact]
    public async Task BlockThatNeverEnds()
    {
        Assert.Equal<Step>([new Step.Card("a\nb")], (await Read("card", "a", "b")).Steps);
        // The steps after the text are steps.
        Assert.Equal<Step>([new Step.Write("Hi Dana,\nFriday works."), new Step.Say("Written."), new Step.Done()], (await Read("write", "Hi Dana,", "Friday works.", "say \"Written.\"", "done")).Steps);
        Assert.Equal<Step>([new Step.Done()], (await Read("write", "done")).Steps);
        Assert.Empty((await Read("write")).Steps);
        Assert.Empty((await Read("card", "", "end card")).Steps);
        // An ordinary last line of a text is not a step.
        Assert.Equal<Step>([new Step.Write("Open the window\nand look out")], (await Read("write", "Open the window", "and look out")).Steps);
    }

    [Fact]
    public async Task BlockOnOneLine()
    {
        Assert.Equal<Step>([new Step.Write("short text"), new Step.Done()], (await Read("write \"short text\"", "done")).Steps);
        Assert.Equal<Step>([new Step.Write("short text")], (await Read("write \"short text\"", "end write")).Steps);
        Assert.Equal<Step>([new Step.Write("short text")], (await Read("write \"short text\"")).Steps);
        Assert.Equal<Step>([new Step.Write("Dear Dana,\nFriday works."), new Step.Done()], (await Read("write \"Dear Dana,", "Friday works.\"", "end write", "done")).Steps);
        Assert.Equal<Step>([new Step.Write("Dear Dana,\nFriday works."), new Step.Done()], (await Read("write Dear Dana,", "Friday works.", "end write", "done")).Steps);
        Assert.Equal<Step>([new Step.Card("Title\nBody")], (await Read("card \"Title\"", "Body", "end card")).Steps);
    }

    [Fact]
    public async Task QuotedTextOverSeveralLines()
    {
        Assert.Equal<Step>([new Step.Type(6, "Lunch"), new Step.Type(7, "Hi Dana,\n\nI can't make \"Friday\". Monday?\n\nAlex"), new Step.Done()],
            (await Read("type 6 \"Lunch\"", "type 7 \"Hi Dana,", "", "I can't make \"Friday\". Monday?", "", "Alex\"", "done")).Steps);
        // A forgotten closing quote costs nothing but a moment.
        Assert.Equal<Step>([new Step.Type(4, "hello"), new Step.Key(["enter"]), new Step.Done()], (await Read("type 4 \"hello", "key enter", "done")).Steps);
        Assert.Equal<Step>([new Step.Say("Hello there")], (await Read("say \"Hello there")).Steps);
        Assert.Equal<Step>([new Step.Say("One.\nTwo."), new Step.Done()], (await Read("say \"One.", "Two.\".", "done")).Steps);
        // Backslashes in it stay what they are.
        Assert.Equal<Step>([new Step.Copy("a\tb\nc")], (await Read("copy \"a\\tb", "c\"")).Steps);
    }

    [Fact]
    public async Task TextWrappedInAFence()
    {
        Assert.Equal<Step>([new Step.Write("def f():\n    return 1")], (await Read("write", "```python", "def f():", "    return 1", "```", "end write")).Steps);
        Assert.Equal<Step>([new Step.Card("```python\nx\n```")], (await Read("card", "```python", "x", "```", "end card")).Steps);
    }

    [Fact]
    public async Task StepsOnOneLineAndLinesInOnePiece()
    {
        Assert.Equal<Step>([new Step.Click(1, "a"), new Step.Key(["enter"]), new Step.Done()], (await Read("click 1 \"a\" | key enter | done")).Steps);
        Assert.Equal<Step>([new Step.Click(1, "a"), new Step.Done()], (await Read("click 1 \"a\"\r\ndone\n")).Steps);
    }

    [Fact]
    public async Task AnAnswerInProseIsStillHeard()
    {
        var (steps, dropped) = await Read("**Paris** is the capital of France.");
        Assert.Equal<Step>([new Step.Say("Paris is the capital of France.")], steps);
        Assert.Single(dropped);
        var (longer, _) = await Read("The Lakers won last night.", "They beat Denver 112 to 104 " + string.Join(' ', Enumerable.Repeat("in a very long game", 20)));
        Assert.Equal(new Step.Say("The Lakers won last night."), longer[0]);
        Assert.IsType<Step.Card>(longer[1]);
    }

    [Fact]
    public async Task BrokenStepsAreNotAnAnswer()
    {
        Assert.Empty((await Read("click \"Save the file now\"")).Steps);
        Assert.Empty((await Read("scroll sideways a bit")).Steps.OfType<Step.Scroll>());
        Assert.Empty((await Read("Okay")).Steps);
        // With one real step the prose stays prose. With nothing but "done" it was the answer.
        Assert.Equal<Step>([new Step.Click(3, null), new Step.Done()], (await Read("I click the third one.", "click 3", "done")).Steps);
        Assert.Equal<Step>([new Step.Say("I can't control lights from this PC."), new Step.Done()], (await Read("I can't control lights from this PC.", "", "done")).Steps);
        // A plan is no answer either: "had no line that is a step" makes Claude do it.
        Assert.Empty((await Read("I need to see Mia's messages first, so I'll open them.")).Steps);
        Assert.Empty((await Read("I'd open the event and change its start time.", "", "I'd need to see its editor before changing it, so the next step would be to click it.")).Steps);
        Assert.Equal<Step>([new Step.Say("It isn't installed, so I'll tell you that instead.")], (await Read("It isn't installed, so I'll tell you that instead.")).Steps);
    }

    [Fact]
    public async Task StepsComeBeforeTheAnswerIsFinished()
    {
        var more = new TaskCompletionSource();
        async IAsyncEnumerable<string> Slow() { yield return "volume 40"; await more.Task; yield return "done"; }
        await using var e = new StepReader().ReadAsync(Slow(), null, default).GetAsyncEnumerator();
        Assert.True(await e.MoveNextAsync().AsTask().WaitAsync(Speed.Enough));
        Assert.Equal(new Step.Volume(40), e.Current);
        more.SetResult();
        Assert.True(await e.MoveNextAsync());
        Assert.False(await e.MoveNextAsync());
    }

    [Fact]
    public async Task CancelledOrBrokenStreamsWriteNothing()
    {
        using var stop = new CancellationTokenSource();
        async IAsyncEnumerable<string> Lines() { yield return "write"; yield return "half a sen"; await Task.Yield(); stop.Cancel(); }
        var got = new List<Step>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => { await foreach (var s in new StepReader().ReadAsync(Lines(), null, stop.Token)) got.Add(s); });
        async IAsyncEnumerable<string> Fails() { yield return "write"; yield return "half a sen"; await Task.Yield(); throw new BrainException(BrainState.Offline, "x"); }
        await Assert.ThrowsAsync<BrainException>(async () => { await foreach (var s in new StepReader().ReadAsync(Fails(), null, default)) got.Add(s); });
        Assert.Empty(got);
    }

    [Fact]
    public async Task AnEndlessBlockIsCut()
    {
        var (steps, _) = await Read(["card", .. Enumerable.Repeat(new string('x', 1_000), 1_000), "end card", "done"]);
        Assert.InRange(((Step.Card)steps[0]).Markdown.Length, 1, StepReader.MostBlock + 2_000);
        Assert.Equal(new Step.Done(), steps[1]);
    }

    /// <summary>A field whose quote was forgotten must not swallow the rest of the form.</summary>
    [Fact]
    public async Task PicksAndChecksAfterAForgottenQuote()
    {
        var (steps, _) = await Read("type 4 \"Nora Lindqvist", "pick 7 \"Finance\"", "uncheck 9 \"Phone\"", "type 5 \"nora@x.example", "check 10", "type 6 \"x", "check 11 \"News\" off", "done");
        Assert.Equal<Step>([new Step.Type(4, "Nora Lindqvist"), new Step.Pick(7, "Finance"), new Step.Check(9, "Phone", false), new Step.Type(5, "nora@x.example"), new Step.Check(10), new Step.Type(6, "x"), new Step.Check(11, "News", false), new Step.Done()], steps);
    }

    /// <summary>A step with a mistake in it is nothing to read out; a sentence that begins alike is.</summary>
    [Fact]
    public async Task ABrokenPickIsNotSaid()
    {
        Assert.Empty((await Read("check 9 boxes on this page")).Steps);
        Assert.Equal<Step>([new Step.Say("Check the page for the exact opening hours.")], (await Read("Check the page for the exact opening hours.")).Steps);
    }

    /// <summary>A mail in quotes over several lines has empty lines in it. The first one is not its end.</summary>
    [Fact]
    public async Task AQuotedBlockGoesOnAfterAnEmptyLine()
    {
        var (steps, dropped) = await Read("write \"Dear Dana,", "", "I'm in.", "", "Sam\"", "click 5 \"Send\"", "done");
        Assert.Equal<Step>([new Step.Write("Dear Dana,\n\nI'm in.\n\nSam"), new Step.Click(5, "Send"), new Step.Done()], steps);
        Assert.Empty(dropped);
        // The quote was only forgotten.
        Assert.Equal<Step>([new Step.Write("One.\nTwo."), new Step.Key(["enter"]), new Step.Done()], (await Read("write \"One.\\nTwo.", "key enter", "done")).Steps);
    }

    /// <summary>What stands under the title of a card is read, and never carried out.</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task AListUnderATitleIsTheCard(bool blank)
    {
        string[] gap = blank ? [""] : [];
        var (steps, dropped) = await Read(["card \"How to print\"", .. gap, "1. Open Settings", "2. Click Print", "end card", "done"]);
        Assert.Equal<Step>([new Step.Card("How to print\n" + (blank ? "\n" : "") + "1. Open Settings\n2. Click Print"), new Step.Done()], steps);
        Assert.Empty(dropped);
        Assert.Equal<Step>([new Step.Card("Short."), new Step.Open("Spotify"), new Step.Done()], (await Read(["card \"Short.\"", .. gap, "open \"Spotify\"", "done"])).Steps);
        Assert.Equal<Step>([new Step.Write("Short.")], (await Read(["write \"Short.\"", .. gap])).Steps);
    }

    /// <summary>The backslash at the end of a folder does not keep the quote open, or the next step is typed as text.</summary>
    [Theory]
    [InlineData(@"C:\Users\sam\Reports\")] [InlineData(@"~\Documents\")] [InlineData(@"\\nas\photos\")] [InlineData(@"%USERPROFILE%\Documents\")]
    public async Task AFolderEndsItsQuote(string folder)
    {
        var (steps, dropped) = await Read($"type 4 \"{folder}\"", "go \"example.com\"", "done");
        Assert.Equal<Step>([new Step.Type(4, folder), new Step.Go("example.com"), new Step.Done()], steps);
        Assert.Empty(dropped);
        // A quoted word at the end of a line that goes on is still that.
        Assert.Equal<Step>([new Step.Say("She said \"hi\"\nand left.")], (await Read("say \"She said \\\"hi\\\"", "and left.\"")).Steps);
    }

    /// <summary>A mail with a quoted word at the end of a line goes in whole. Half of it was typed, and then sent.</summary>
    [Fact]
    public async Task AQuotedWordAtTheEndOfALineDoesNotEndTheText()
    {
        var (steps, dropped) = await Read("type 7 \"Hi Leo,", "the file is called \"Budget\"", "and it is done.", "Sam\"", "key enter", "done");
        Assert.Equal<Step>([new Step.Type(7, "Hi Leo,\nthe file is called \"Budget\"\nand it is done.\nSam"), new Step.Key(["enter"]), new Step.Done()], steps);
        Assert.Empty(dropped);
        Assert.Equal<Step>([new Step.Say("It is called\n\"Budget\"."), new Step.Done()], (await Read("say \"It is called", "\"Budget\".\"", "done")).Steps);
        Assert.Equal<Step>([new Step.Copy("The shelf is\n30\" by 15\" wide"), new Step.Done()], (await Read("copy \"The shelf is", "30\" by 15\" wide\"", "done")).Steps);
    }

    /// <summary>Every step that Claude is taught ends a text whose quote or whose "end write" was forgotten, or it is typed.</summary>
    [Theory]
    [InlineData("scroll down 9")] [InlineData("scroll down page")] [InlineData("wait 3")] [InlineData("focus 2")] [InlineData("go \"example.com\"")] [InlineData("point 640 210 \"Send\"")]
    [InlineData("click 5 \"b.pdf\" shift")] [InlineData("snap 2 left")] [InlineData("media pause")] [InlineData("calc \"1 + 2\"")] [InlineData("hover 5 \"Send\"")]
    public async Task NoStepIsTypedAfterAForgottenEnd(string line)
    {
        var step = StepParser.Parse(line)!;
        Assert.Equal<Step>([new Step.Type(4, "hello"), step, new Step.Done()], (await Read("type 4 \"hello", line, "done")).Steps);
        Assert.Equal<Step>([new Step.Write("Hello there."), step, new Step.Done()], (await Read("write", "Hello there.", line, "done")).Steps);
    }

    /// <summary>An answer that explains how, against the rules: it is said, and its first line opens nothing.</summary>
    [Fact]
    public async Task AnExplanationInAListIsNotCarriedOut()
    {
        Assert.Equal<Step>([new Step.Say("To print it: 1. Open Settings 2. Choose the printer")], (await Read("To print it:", "1. Open Settings", "2. Choose the printer")).Steps);
        // Steps with a mark in front are steps.
        Assert.Equal<Step>([new Step.Open("Spotify"), new Step.Click(4, "Play"), new Step.Done()], (await Read("Here you go:", "1. Open \"Spotify\"", "2. Click 4 \"Play\"", "3. done")).Steps);
        Assert.Equal<Step>([new Step.Open("Spotify"), new Step.Done()], (await Read("Here you go:", "1. Open Spotify", "2. done")).Steps);
        Assert.Equal<Step>([new Step.Open("Spotify")], (await Read("Here you go:", "1. Open Spotify")).Steps);
        Assert.Equal<Step>([new Step.Open("Spotify"), new Step.Done()], (await Read("- open Spotify", "- done")).Steps);
    }
}
