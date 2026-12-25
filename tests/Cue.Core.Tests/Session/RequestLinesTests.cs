using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>What was heard wrong is put right in the typing box, and the arrows there go through the requests before.</summary>
public class RequestLinesTests
{
    private static readonly Step Save = new Step.Click(1, "Save"), Send = new Step.Click(5, "Send");
    private readonly VirtualTime time = new();
    private readonly RequestLines lines;
    public RequestLinesTests() => lines = new(time);

    private static List<string> All(PastLines past)
    {
        var all = new List<string>();
        while (past.Step(true, "") is { } line) all.Add(line);
        return all;
    }

    // ---- what the box begins with ----

    [Fact]
    public void The_box_is_empty_when_nothing_was_heard()
    {
        var (text, past) = lines.Open();
        Assert.Equal("", text);
        Assert.Null(past.Step(true, "x"));
        Assert.False(lines.Any);
    }

    [Fact]
    public void Heard_words_are_there_while_the_request_runs_and_two_minutes_after()
    {
        lines.Began("email pam", spoken: true, 1);
        time.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal("email pam", lines.Open().Text);
        lines.Close("email pam");
        lines.Ended(1);
        time.Advance(TimeSpan.FromSeconds(119));
        lines.Ended(1);
        Assert.Equal("email pam", lines.Open().Text);
        lines.Close("email pam");
        time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal("", lines.Open().Text);
        Assert.False(lines.Any);
    }

    [Fact]
    public void Another_request_ending_says_nothing_about_these_words()
    {
        lines.Began("one", true, 1);
        lines.Began("two", true, 2);
        lines.Ended(1);
        time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal("two", lines.Open().Text);
    }

    [Fact]
    public void After_a_typed_request_the_box_is_empty()
    {
        lines.Began("email pam", true, 1);
        lines.Began("open paint", false, 2);
        var (text, past) = lines.Open();
        Assert.Equal("", text);
        Assert.Equal(["open paint", "email pam"], All(past));
    }

    [Fact]
    public void Words_beside_a_long_request_can_be_corrected_for_two_minutes()
    {
        lines.Began("volume fifty", true, 0);
        Assert.Equal("volume fifty", lines.Open().Text);
        time.Advance(TimeSpan.FromMinutes(3));
        Assert.Equal("", lines.Open().Text);
    }

    [Fact]
    public void An_unsent_line_comes_back_and_newer_words_come_first()
    {
        lines.Open();
        lines.Close("half a thought");
        Assert.Equal("half a thought", lines.Open().Text);
        lines.Close("half a thought");
        lines.Began("email pam", true, 1);
        lines.Ended(1);
        Assert.Equal("email pam", lines.Open().Text);
        lines.Close("email pam");
        time.Advance(TimeSpan.FromMinutes(3));
        Assert.Equal("half a thought", lines.Open().Text);
    }

    [Fact]
    public void Half_a_correction_comes_back_until_the_next_request()
    {
        lines.Began("email pam", true, 1);
        lines.Open();
        lines.Close("email sa");
        Assert.Equal("email sa", lines.Open().Text);
        Assert.True(lines.Sent("email sam").Fixes);
        lines.Began("email pam", true, 2);
        lines.Open();
        lines.Close("email sa");
        lines.Began("open paint", false, 3);
        Assert.Equal("", lines.Open().Text);
    }

    [Fact]
    public void Emptied_by_the_owner_it_stays_empty()
    {
        lines.Began("email pam", true, 1);
        lines.Open();
        lines.Close(" ");
        var (text, past) = lines.Open();
        Assert.Equal("", text);
        Assert.Equal(["email pam"], All(past));
    }

    // ---- what was sent ----

    [Theory]
    [InlineData("email pam the report", "email sam the report")]
    [InlineData("open spot if i", "open Spotify")]
    [InlineData("open spotify", "open spotify and play some quiet jazz for the evening")]
    [InlineData("votes", "notes")]
    [InlineData("shop the music", "stop the music")]
    [InlineData("add open my calendar", "and open my calendar")]
    [InlineData("okay so um email the thing to the guy from the lake house", "email the guy from the lake house")]
    [InlineData("打开日历", "打开日記")]
    public void One_thing_put_right_is_a_correction(string heard, string sent) => Assert.True(RequestLines.Alike(heard, sent));

    [Theory]
    [InlineData("tell Mia I am on my way", "and open my calendar")]
    [InlineData("tell Mia I am late", "also tell Tom I am late")]
    [InlineData("tell Mia I am late", "no, tell Sam that I am late")]
    [InlineData("put everyone on this list into the form", "volume 20")]
    [InlineData("email pam", "?")]
    [InlineData("email pam", "stop")]
    public void Something_else_is_none(string heard, string sent) => Assert.False(RequestLines.Alike(heard, sent));

    [Fact]
    public void A_line_that_did_not_come_from_the_box_corrects_nothing()
    {
        lines.Began("open the thesis scene", true, 1);
        Assert.Null(lines.Sent("open the lisbon scene").Offered);
        lines.Open();
        lines.Close("open the thesis scene");
        Assert.Null(lines.Sent("open the lisbon scene").Offered);
        lines.Open();
        Assert.True(lines.Sent("open the lisbon scene").Fixes);
        Assert.Null(lines.Sent("open the lisbon scene").Offered);
    }

    // ---- the arrows ----

    [Fact]
    public void The_last_twenty_requests_newest_first_and_each_once()
    {
        for (var i = 1; i <= 25; i++) lines.Began("request " + i, i % 2 == 0, i);
        lines.Began("request 10", false, 26);
        var all = All(lines.Open().Past);
        Assert.Equal(RequestLines.Most, all.Count);
        Assert.Equal(["request 10", "request 25", "request 24"], all.Take(3));
        Assert.Single(all, "request 10");
    }

    [Fact]
    public void What_is_in_the_box_already_is_not_the_first_one_up()
    {
        lines.Began("one", false, 1);
        lines.Began("two", true, 2);
        var (text, past) = lines.Open();
        Assert.Equal("two", text);
        Assert.Equal("one", past.Step(true, text));
    }

    [Fact]
    public void Up_and_down_keep_what_was_changed()
    {
        var past = new PastLines(["new", "old"]);
        Assert.Null(past.Step(false, "draft"));
        Assert.False(past.Back);
        Assert.Equal("new", past.Step(true, "draft"));
        Assert.Equal("old", past.Step(true, "newer"));
        Assert.Null(past.Step(true, "old"));
        Assert.Equal("newer", past.Step(false, "old"));
        Assert.Equal("draft", past.Step(false, "newer"));
        Assert.False(past.Back);
    }

    [Fact]
    public void A_password_does_not_come_up_again()
    {
        lines.Began("log in, my password is swordfish", false, 1);
        Assert.Empty(All(lines.Open().Past));
    }

    [Fact]
    public void Forgetting_takes_all_of_it()
    {
        lines.Began("email pam", true, 1);
        lines.Open();
        lines.Close("email sa");
        lines.Clear();
        var (text, past) = lines.Open();
        Assert.Equal("", text);
        Assert.Empty(All(past));
        Assert.Null(lines.Sent("email sam").Offered);
    }

    // ---- with everything around it ----

    /// <summary>The key, the box, the words and Enter.</summary>
    private static (string Was, Task Sent) Fix(Rig rig, string words)
    {
        rig.Keys.Box();
        var was = rig.Conductor.Lines.Open().Text;
        rig.Conductor.Typing(true);
        return (was, rig.Conductor.SubmitAsync(words));
    }

    [Fact]
    public async Task A_corrected_request_stops_the_misheard_one_and_stands_alone()
    {
        using var rig = new Rig();
        rig.Brain.Then(Save, new TaskCompletionSource().Task, Send).Then(new Step.Say("Sent to Sam."), new Step.Done());
        rig.Speak("email pam the report");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        Assert.Equal("email pam the report", Fix(rig, "email sam the report").Was);
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Now.Line == "Sent to Sam.");
        Assert.Equal("email sam the report", rig.Prompt.Turns[^1].Request);
        Assert.Single(rig.Pc.Did);
        Assert.Contains("misheard", rig.Conductor.Recent.All[0].Outcome);
        Assert.Null(rig.Conductor.Recent.Unfinished());
        // Typed now, so there is nothing that was misheard.
        Assert.Equal("", rig.Conductor.Lines.Open().Text);
    }

    [Fact]
    public async Task A_question_before_something_risky_is_not_agreed_to_by_a_correction()
    {
        using var rig = new Rig(r => r.Safety.Rule = (step, _, _) => step == Send ? new Verdict(Ruling.Ask, "Send it to Pam?", "Hi") : Verdict.Allow);
        rig.Brain.Then(Send, new Step.Done()).Then(new Step.Say("Okay."), new Step.Done());
        rig.Speak("email pam the report");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        Assert.Equal("email pam the report", Fix(rig, "email sam the report").Was);
        await rig.Until(() => !rig.Conductor.Busy && rig.Prompt.Turns.Count == 2);
        rig.Stage.Yes.TrySetResult(true);
        await Rig.Calm();
        Assert.Empty(rig.Pc.Did);
        await rig.Until(() => rig.Stage.Closed == 1);
    }

    [Fact]
    public async Task Yes_in_the_box_that_lies_over_a_question_is_no_yes()
    {
        using var rig = new Rig(r => r.Safety.Rule = (step, _, _) => step == Send ? new Verdict(Ruling.Ask, "Send it to Pam?", "Hi") : Verdict.Allow);
        rig.Brain.Then(Send, new Step.Done());
        rig.Speak("email pam the report");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        await Fix(rig, "yes").Sent;
        await Rig.Calm();
        Assert.Empty(rig.Pc.Did);
        Assert.Equal((Mode.Asking, "Send it to Pam?"), (rig.Stage.Now.Mode, rig.Stage.Now.Line));
        rig.Stage.Yes.TrySetResult(true);
        await rig.Until(() => rig.Pc.Did.Count == 1 && !rig.Conductor.Busy);
    }

    [Fact]
    public async Task A_correction_while_cue_asks_for_words_is_not_the_answer()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Ask("Which Pam?")).Then(new Step.Say("Okay."), new Step.Done());
        rig.Speak("email pam the report");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        Fix(rig, "email sam the report");
        await rig.Until(() => !rig.Conductor.Busy && rig.Prompt.Turns.Count == 2);
        Assert.Equal("email sam the report", rig.Prompt.Turns[1].Request);
    }

    [Fact]
    public async Task Answers_never_get_among_the_requests()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Ask("What is the code?")).Then(new Step.Ask("And the other one?")).Then(new Step.Say("Okay."), new Step.Done());
        rig.Speak("fill in this form");
        await rig.Until(() => rig.Stage.Questions.Count == 1);
        rig.Stage.Answer.TrySetResult("4711 blue");
        rig.Stage.Answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await rig.Until(() => rig.Stage.Questions.Count == 2);
        rig.Speak("0815 red");
        await rig.Until(() => !rig.Conductor.Busy);
        var (text, past) = rig.Conductor.Lines.Open();
        Assert.Equal("fill in this form", text);
        Assert.Empty(All(past));
    }

    [Fact]
    public async Task Enter_without_a_change_lets_the_request_go_on()
    {
        using var rig = new Rig();
        var go = new TaskCompletionSource();
        rig.Brain.Then(Save, go.Task, Send, new Step.Done());
        rig.Speak("save and send that thing");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        await Fix(rig, "save and send that thing").Sent;
        go.SetResult();
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal([Save, Send], rig.Pc.Steps);
        Assert.Single(rig.Prompt.Turns);
    }

    [Fact]
    public async Task Something_else_in_the_box_is_added_as_before()
    {
        using var rig = new Rig();
        rig.Brain.Then(Save, new TaskCompletionSource().Task).Then(new Step.Say("Both."), new Step.Done());
        rig.Speak("tell Mia that I am on my way");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        Fix(rig, "and open my calendar after that");
        await rig.Until(() => !rig.Conductor.Busy && rig.Prompt.Turns.Count == 2);
        Assert.Equal("tell Mia that I am on my way. And open my calendar after that", rig.Prompt.Turns[1].Request);
    }

    [Fact]
    public async Task What_was_added_and_misheard_is_corrected_and_the_first_request_goes_on()
    {
        using var rig = new Rig();
        rig.Brain.Then(Save, new TaskCompletionSource().Task).Then(new Step.Type(2, "x"), new TaskCompletionSource().Task).Then(new Step.Say("Both."), new Step.Done());
        rig.Speak("tell Mia that I am on my way");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        rig.Speak("and open my colander after that");
        await rig.Until(() => rig.Pc.Did.Count == 2);
        Assert.Equal("and open my colander after that", Fix(rig, "and open my calendar after that").Was);
        await rig.Until(() => !rig.Conductor.Busy && rig.Prompt.Turns.Count == 3);
        Assert.Equal("tell Mia that I am on my way. And open my calendar after that", rig.Prompt.Turns[2].Request);
        Assert.Contains(rig.FactsOf(2), f => f.Contains("misheard", StringComparison.Ordinal));
        Assert.True(rig.FactsOf(2).Count >= 3);
    }

    [Fact]
    public async Task Stop_in_the_box_stops()
    {
        using var rig = new Rig();
        rig.Brain.Then(Save, new TaskCompletionSource().Task);
        rig.Speak("shop");
        await rig.Until(() => rig.Pc.Did.Count == 1);
        await Fix(rig, "stop").Sent;
        Assert.False(rig.Conductor.Busy);
        Assert.Equal("Stopped.", rig.Stage.Now.Line);
        // Stopped because it was misheard: the words are still there to be put right.
        Assert.Equal("shop", rig.Conductor.Lines.Open().Text);
    }

    [Fact]
    public async Task A_correction_counts_as_typed()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Say("There is no such app. Shall I open Paint?")).Then(new Step.Say("Shall I open Word?"));
        rig.Keys.Down(); rig.Keys.Tap();
        await rig.Until(() => rig.Ears.Calls.Contains("start hands-free"), stepMs: 0);
        rig.Ears.Finish("open photo hop for me please");
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Said.Count == 1);
        await Fix(rig, "open photoshop for me please").Sent.WaitAsync(Speed.Enough);
        await rig.Until(() => !rig.Conductor.Busy);
        rig.Stage.Silent();
        await Rig.Calm();
        Assert.Single(rig.Ears.Calls, "start hands-free");
        Assert.Single(rig.Stage.Said);
    }

    [Fact]
    public async Task Forget_what_you_did_empties_the_arrows_too()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Say("Okay."), new Step.Done());
        await rig.Ask("email pam the report");
        rig.Speak("forget what you did");
        await rig.Until(() => !rig.Conductor.Busy && rig.Stage.Now.Line.Contains("forgot", StringComparison.Ordinal));
        var (text, past) = rig.Conductor.Lines.Open();
        Assert.Equal("", text);
        Assert.Empty(All(past));
    }
}
