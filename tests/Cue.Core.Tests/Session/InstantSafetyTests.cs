using Cue.Core.Language;

namespace Cue.Core.Tests.Session;

/// <summary>A click or a key that the router found asks the same question as the same step from Claude, whatever the owner wants to be asked about.</summary>
public class InstantSafetyTests
{
    private static readonly string[] Risky = ["Delete", "Send", "Pay now", "Place order", "Uninstall", "Sign out", "Don't save", "Submit", "Subscribe", "Allow"], Harmless = ["Next page", "Layout", "Bold", "Details", "Zoom in", "Back to list"];
    private static readonly Level[] Every = [Level.Full, Level.PayAndSend, Level.Careful, Level.EveryTime];

    private static ScreenState Page(string label) => Screens.Of("Google Chrome", "chrome.exe", 9, "Shop - Google Chrome", ("link", "Help"), ("button", label), ("button", "Info")) with { Url = "https://shop.example/list", Text = "Things" };

    public static TheoryData<string, Level> Clicks()
    {
        var all = new TheoryData<string, Level>();
        foreach (var label in Risky.Concat(Harmless)) foreach (var level in Every) all.Add(label, level);
        return all;
    }

    /// <summary>What was asked, in what words, and what was then done, when the owner says no.</summary>
    private static async Task<(string Questions, string Details, int Done, int Turns)> Run(ScreenState on, Level level, string words, Step? claude)
    {
        using var rig = new Rig(real: true);
        rig.Settings = new Settings { Asks = level.Asks()!.Value };
        rig.Pc.Screen = on;
        if (claude is not null) rig.Brain.Then(claude).Then(new Step.Done());
        rig.Stage.Yes.SetResult(false);
        await rig.Ask(words);
        return (string.Join('|', rig.Stage.Questions), string.Join('|', rig.Stage.Details), rig.Pc.Steps.Count, rig.Prompt.Turns.Count);
    }

    [Theory]
    [MemberData(nameof(Clicks))]
    public async Task A_click_by_name_asks_what_the_click_of_claude_asks(string label, Level level)
    {
        // The rules look at the words of the request too. So Claude's click is for the same words, on a screen where the router cannot know which one is meant.
        var words = $"click {label}";
        var ours = await Run(Page(label), level, words, null);
        var step = new Step.Click(2, label);
        var seen = Page(label);
        var asks = level.Asks()!.Value;
        var verdict = new Safety().Check(step, seen, null, words, new Settings { Asks = asks });
        Assert.Equal(0, ours.Turns);
        Assert.Equal(verdict.Ruling == Ruling.Ask ? 1 : 0, ours.Questions.Length > 0 ? 1 : 0);
        Assert.Equal(verdict.Ruling == Ruling.Allow ? 1 : 0, ours.Done);
        // The whole way of Claude's step, with a list that is said to be incomplete, so that the router keeps out of it.
        if (level != Level.EveryTime)
        {
            var theirs = await Run(Page(label) with { Partial = true }, level, words, step);
            Assert.True(theirs.Turns > 0);
            Assert.Equal((theirs.Questions, theirs.Details, theirs.Done), (ours.Questions, ours.Details, ours.Done));
        }
        if (Harmless.Contains(label)) Assert.Equal(("", 1), (ours.Questions, ours.Done));
        if (label is "Delete" && level is Level.Careful or Level.EveryTime && label is "Delete" || label is "Send" or "Pay now" or "Place order" && level != Level.Full) Assert.NotEqual("", ours.Questions);
    }

    /// <summary>Cue keeps its hands off an app that keeps passwords: its numbers do not go there, Claude is not shown it, and a name opens nothing there either.</summary>
    [Theory]
    [InlineData("bitwarden.exe", null, Level.Full)]
    [InlineData("bitwarden.exe", null, Level.Careful)]
    [InlineData("chrome.exe", "chrome://password-manager/passwords", Level.Full)]
    public async Task Nothing_is_clicked_by_name_in_an_app_that_keeps_passwords(string exe, string? url, Level level)
    {
        using var rig = new Rig(real: true);
        rig.Settings = new Settings { Asks = level.Asks()!.Value };
        rig.Pc.Screen = Screens.Of("Passwords", exe, 9, "Passwords", ("listitem", "Netflix"), ("button", "Copy password")) with { Url = url };
        rig.Brain.Always = _ => [new Step.Say("That app keeps passwords, so it is yours to click."), new Step.Done()];
        await rig.Ask("click copy password");
        Assert.Empty(rig.Pc.Steps);
        Assert.Empty(rig.Stage.Questions);
        Assert.Single(rig.Prompt.Turns);
    }

    public static TheoryData<string, string, Level> Presses()
    {
        var all = new TheoryData<string, string, Level>();
        foreach (var (words, keys) in new[] { ("press alt F4", "alt+f4"), ("press control W", "ctrl+w"), ("press the delete key", "delete"), ("press shift delete", "shift+delete"), ("press control enter", "ctrl+enter"), ("press control V", "ctrl+v"), ("press windows V", "win+v"),
            ("press enter", "enter"), ("press control C", "ctrl+c"), ("press F5", "f5"), ("press page down", "pagedown"), ("press windows R", "win+r"), ("press windows X", "win+x"), ("press control alt delete", "ctrl+alt+delete") })
            foreach (var level in Every) all.Add(words, keys, level);
        return all;
    }

    [Theory]
    [MemberData(nameof(Presses))]
    public async Task A_key_by_name_is_judged_like_the_key_of_claude(string words, string keys, Level level)
    {
        var step = new Step.Key(KeyNames.Parse(keys)!);
        foreach (var on in new[]
        {
            Screens.Of("File Explorer", "explorer.exe", 9, "Documents", ("listitem", "Report.docx")) with { Text = "Report.docx" }, Screens.Of("Notepad", "notepad.exe", 9, "*Untitled - Notepad", ("textarea", "Text editor")) with { Text = "abc" },
            Screens.Of("Outlook", "outlook.exe", 9, "Hello - Message", ("textarea", "Message body"), ("button", "Forward")) with { Text = "Hello" },
        })
        {
            using var rig = new Rig(real: true);
            rig.Settings = new Settings { Asks = level.Asks()!.Value };
            rig.Pc.Screen = on;
            rig.Stage.Yes.SetResult(false);
            rig.Brain.Then(new Step.Say("No."));
            await rig.Ask(words);
            var first = Assert.IsType<Step.Key>(rig.Safety.Checked.First());
            Assert.Equal(step.Keys, first.Keys);
            var verdict = new Safety().Check(step, on, null, words, rig.Settings);
            Assert.Equal(verdict.Ruling == Ruling.Ask, rig.Stage.Questions.Count > 0);
            Assert.Equal(verdict.Ruling == Ruling.Allow ? 1 : 0, rig.Pc.Steps.Count);
        }
    }

    [Fact]
    public async Task After_a_yes_it_is_clicked_and_claude_is_never_asked()
    {
        using var rig = new Rig(real: true);
        rig.Pc.Screen = Page("Delete");
        rig.Stage.Yes.SetResult(true);
        await rig.Ask("click delete");
        Assert.Single(rig.Stage.Questions);
        Assert.Equal([new Step.Click(2, "Delete")], rig.Pc.Steps);
        Assert.Empty(rig.Prompt.Turns);
    }

    [Fact]
    public async Task A_harmless_click_a_box_and_a_key_need_no_turn()
    {
        using var rig = new Rig(real: true);
        await rig.Ask("click cancel");
        await rig.Ask("press control C");
        rig.Pc.Screen = Screens.Of("App", "app.exe", 9, "Options", ("checkbox", "Show the ruler"), ("menuitem", "View"));
        await rig.Ask("check show the ruler");
        await rig.Ask("open the view menu");
        Assert.Equal(["Click", "Key", "Check", "Click"], rig.Pc.Steps.Select(s => s.GetType().Name));
        Assert.Empty(rig.Prompt.Turns);
        Assert.Empty(rig.Stage.Questions);
    }

    [Fact]
    public async Task When_the_name_is_gone_from_the_newer_screen_or_stands_twice_claude_takes_over()
    {
        foreach (var newer in new[] { Page("Details"), Page("Bold") with { Controls = [.. Page("Bold").Controls, new Control(4, "link", "Bold", new Box(5, 5, 20, 20))] } })
        {
            using var rig = new Rig(real: true);
            var reads = 0;
            rig.Pc.Screen = Page("Bold");
            rig.Pc.OnRead = () => { if (Interlocked.Increment(ref reads) > 1) rig.Pc.Screen = newer; };
            rig.Brain.Then(new Step.Say("Which one?"));
            rig.Ears.Words = "click bold";
            rig.Keys.Down();
            await rig.Until(() => reads > 1, "a second look", stepMs: 50);
            rig.Keys.Up();
            await rig.Until(() => !rig.Conductor.Busy && rig.Conductor.Recent.All.Count > 0);
            Assert.Empty(rig.Pc.Steps);
            Assert.NotEmpty(rig.Prompt.Turns);
        }
    }

    [Fact]
    public async Task The_control_is_found_again_when_its_number_changed()
    {
        using var rig = new Rig(real: true);
        var reads = 0;
        rig.Pc.Screen = Page("Bold");
        rig.Pc.OnRead = () => { if (Interlocked.Increment(ref reads) > 1) rig.Pc.Screen = Screens.Of("Google Chrome", "chrome.exe", 9, "Shop - Google Chrome", ("link", "Help"), ("link", "New"), ("button", "Bold")); };
        rig.Ears.Words = "click bold";
        rig.Keys.Down();
        await rig.Until(() => reads > 1, "a second look", stepMs: 50);
        rig.Keys.Up();
        await rig.Until(() => !rig.Conductor.Busy && rig.Conductor.Recent.All.Count > 0);
        Assert.Equal([new Step.Click(3, "Bold")], rig.Pc.Steps);
        Assert.Empty(rig.Prompt.Turns);
    }
}
