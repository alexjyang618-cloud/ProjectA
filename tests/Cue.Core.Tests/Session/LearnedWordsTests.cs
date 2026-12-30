using Cue.Core.Session;
using Cue.Core.Voice;

namespace Cue.Core.Tests.Session;

/// <summary>A name that the owner corrects in the typing box is heard right from then on, and nothing else is learned.</summary>
public class LearnedWordsTests
{
    private static readonly string[] Apps = ["Spotify", "Google Chrome", "Todoist"];

    private static string Learned(string heard, string sent, params string[] own) =>
        string.Join(",", LearnedWords.From(heard, sent, own, w => AppMatch.IsName(w, Apps)));

    [Theory]
    [InlineData("tell Prea I am late", "tell Priya I am late", "Priya")]
    [InlineData("Tell pre a I am late.", "Tell Priya I am late.", "Priya")]
    [InlineData("send pre a message", "send Priya a message", "Priya")]
    [InlineData("what is Prya's number?", "what is Priya’s number?", "Priya")]
    [InlineData("put the east gate file on the left", "put the Eastgate file on the left", "Eastgate")]
    [InlineData("look up sotero in my notes", "look up Zotero in my notes", "Zotero")]
    [InlineData("write to prya ramen about lunch", "write to Priya Raman about lunch", "Priya,Raman")]
    [InlineData("tell Prea and Nickhil I am late", "tell Priya and Nikhil I am late", "Priya,Nikhil")]
    [InlineData("tell Prea that Prea is late", "tell Priya that Priya is late", "Priya")]
    [InlineData("ask Jose about it", "ask José about it", "José")]
    [InlineData("tell Prea their ready", "tell Priya they're ready", "Priya")]
    [InlineData("Prea", "Priya", "Priya")]
    public void A_corrected_name_is_learned(string heard, string sent, string words) => Assert.Equal(words, Learned(heard, sent));

    [Theory]
    // Ordinary words.
    [InlineData("put it over their", "put it over there")]
    [InlineData("tell them there late", "tell them they're late")]
    [InlineData("open the male", "open the mail")]
    // It would not help the next time: "prior" alone is a word, and Bob sounds like nothing in the line.
    [InlineData("open the prior file", "open the Priya file")]
    [InlineData("tell Prea I am late", "tell Bogdan I am late")]
    // Only written another way.
    [InlineData("tell priya I am late", "tell Priya I am late")]
    // Too short, or no word.
    [InlineData("tell Joh I am late", "tell Jo I am late")]
    [InlineData("open the zed nine file", "open the Z9 file")]
    [InlineData("open the kay twelve bee file", "open the K12B file")]
    // An app.
    [InlineData("ask to doist about it", "ask Todoist about it")]
    // Several words for one, or one for several, are no misheard name.
    [InlineData("tell Prea I am late", "tell Priya Raman's brother I am late")]
    // Nothing changed, or nothing there.
    [InlineData("tell Prea I am late", "tell Prea I am late")]
    [InlineData("", "Priya")]
    [InlineData("tell Prea", "")]
    public void Nothing_is_learned(string heard, string sent) => Assert.Equal("", Learned(heard, sent));

    [Theory]
    [InlineData("tell Prea I am late", "ask Priya for the numbers of last week")]
    [InlineData("tell Prea I am late", "ask Priya where she is now")]
    [InlineData("tell Prea", "email Priya")]
    public void Another_request_teaches_nothing(string heard, string sent) => Assert.Equal("", Learned(heard, sent));

    [Fact]
    public void More_than_two_new_words_are_another_text() =>
        Assert.Equal("", Learned("tell Prea and Nickhil and Sotero I am late", "tell Priya and Nikhil and Zotero I am late"));

    [Fact]
    public void A_word_that_is_known_is_not_learned_again() => Assert.Equal("", Learned("tell Prea I am late", "tell Priya I am late", "priya"));

    [Theory]
    [InlineData("log in, my password is sotero", "log in, my password is Zotero")]
    [InlineData("tell Prea the password is swordfish", "tell Priya the password is swordfish")]
    public void Nothing_from_a_line_with_a_password(string heard, string sent) => Assert.Equal("", Learned(heard, sent));

    // ---- with everything around it ----

    private static Rig Learning(Action<Rig>? before = null)
    {
        var rig = new Rig(before);
        rig.Conductor.ChangeSettings = change => rig.Settings = change(rig.Settings);
        return rig;
    }

    /// <summary>Says it, opens the box on it and sends the line with these words instead.</summary>
    private static async Task Correct(Rig rig, string heard, string sent)
    {
        await rig.Ask(heard);
        rig.Keys.Box();
        Assert.Equal(heard, rig.Conductor.Lines.Open().Text);
        rig.Conductor.Typing(true);
        await rig.Conductor.SubmitAsync(sent);
        await rig.Until(() => !rig.Conductor.Busy);
    }

    private static Rig Answering(int times)
    {
        var rig = Learning();
        for (var i = 0; i < times; i++) rig.Brain.Then(new Step.Say("Okay."), new Step.Done());
        return rig;
    }

    [Fact]
    public async Task The_same_misheard_sentence_is_right_the_next_time()
    {
        using var rig = Answering(3);
        await Correct(rig, "tell Prea I am late", "tell Priya I am late");
        Assert.Equal(["Priya"], rig.Settings.Words);
        Assert.Equal(("Cue", "Cue will write “Priya” from now on. Settings, Talking has the list."), Assert.Single(rig.Stage.Toasts));
        // As the ears do it with what the recogniser gives.
        var next = NameRepair.Fix("tell Prea I am late", rig.Pc.Apps, [], rig.Settings.Words);
        await rig.Ask(next);
        Assert.Equal("tell Priya I am late", rig.Prompt.Turns[^1].Request);
    }

    [Fact]
    public async Task It_is_told_and_kept_once()
    {
        using var rig = Answering(4);
        await Correct(rig, "tell Prea I am late", "tell Priya I am late");
        await Correct(rig, "ask Prea about lunch", "ask Priya about lunch");
        Assert.Equal(["Priya"], rig.Settings.Words);
        Assert.Single(rig.Stage.Toasts);
    }

    [Fact]
    public async Task Two_names_are_one_toast()
    {
        using var rig = Answering(2);
        await Correct(rig, "tell Prea and Nickhil I am late", "tell Priya and Nikhil I am late");
        Assert.Equal(["Priya", "Nikhil"], rig.Settings.Words);
        Assert.Equal("Cue will write “Priya” and “Nikhil” from now on. Settings, Talking has the list.", Assert.Single(rig.Stage.Toasts).Text);
    }

    [Theory]
    [InlineData("put the lamp over their", "put the lamp over there")]
    [InlineData("tell Prea I am late", "ask Priya where she is now")]
    [InlineData("play it on spotty fly now", "play it on Spotify now")]
    public async Task Ordinary_words_other_requests_and_apps_leave_the_list_alone(string heard, string sent)
    {
        using var rig = Answering(2);
        await Correct(rig, heard, sent);
        Assert.Empty(rig.Settings.Words);
        Assert.Empty(rig.Stage.Toasts);
    }

    [Fact]
    public async Task An_app_from_the_book_of_names_is_left_to_that_book()
    {
        using var rig = Answering(2);
        rig.Conductor.Names.Yes("sotero", "Zotero");
        await Correct(rig, "look that up in sotero", "look that up in Zotero");
        Assert.Empty(rig.Settings.Words);
    }

    [Fact]
    public async Task A_typed_line_that_corrects_nothing_teaches_nothing()
    {
        using var rig = Answering(2);
        await rig.Ask("tell Prea I am late");
        await rig.Conductor.SubmitAsync("tell Priya I am late");
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Empty(rig.Settings.Words);
    }

    [Fact]
    public async Task A_full_list_stays_as_it_is_and_nothing_is_promised()
    {
        using var rig = Answering(2);
        var full = Enumerable.Range(0, OwnWords.Most).Select(i => $"Qx{i}").ToArray();
        rig.Settings = rig.Settings with { Words = full };
        await Correct(rig, "tell Prea I am late", "tell Priya I am late");
        Assert.Equal(full, rig.Settings.Words);
        Assert.Empty(rig.Stage.Toasts);
    }
}
