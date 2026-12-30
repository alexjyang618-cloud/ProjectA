using Cue.Core.Voice;
using Cue.Evals;

namespace Cue.Core.Tests.Voice;

public class OwnWordsTests
{
    /// <summary>A list as an owner may have it: people, places, programs, a subject or two.</summary>
    private static readonly string[] Own =
    [
        "Priya", "Anki", "Eastgate", "Zotero", "Saoirse", "Marcus", "Maria", "Tobias", "Kaelin", "Obsidian", "Grafana", "Nikhil", "Bexley", "Todoist", "PyCharm", "Supabase", "Raycast", "Lakshmi", "Mia", "Anna", "José",
        "Priya Raman",
    ];

    [Theory]
    [InlineData("Tell Ankie I will be late.", "Tell Anki I will be late.")]
    [InlineData("Send pre a message", "Send Priya message")]
    [InlineData("What does obsidian look like", "What does Obsidian look like")]
    [InlineData("tell Priya Raman and priya", "tell Priya Raman and Priya")]
    [InlineData("Search for pre a.", "Search for Priya.")]
    [InlineData("Type the meeting with Prya is on Friday.", "Type the meeting with Priya is on Friday.")]
    [InlineData("What is Prya's number?", "What is Priya's number?")]
    [InlineData("Put the east gate file on the left", "Put the Eastgate file on the left")]
    [InlineData("Write that east-gate is closed", "Write that Eastgate is closed")]
    [InlineData("Search for pie charm recipes", "Search for PyCharm recipes")]
    [InlineData("Look up sotero in my notes", "Look up Zotero in my notes")]
    [InlineData("ask jose about it", "ask José about it")]
    [InlineData("tell priya about anki", "tell Priya about Anki")]
    [InlineData("write to prya raman", "write to Priya Raman")]
    public void Puts_right_anywhere(string heard, string meant) => Assert.Equal(meant, NameRepair.Fix(heard, [], [], Own));

    // Heard right, and close to a word on the list.
    [Theory]
    [InlineData("Send Priya a message")]
    [InlineData("Mark us as done")]
    [InlineData("Do you want to marry a doctor")]
    [InlineData("I tend to bias this way")]
    [InlineData("Show me a picture of the east side, gate four")]
    [InlineData("Open the prior version")]
    [InlineData("Find any key on the list")]
    [InlineData("Count the rows with any na in them")]
    [InlineData("Pray for rain, and pare a pear")]
    public void Leaves_alone(string heard) => Assert.Equal(heard, NameRepair.Fix(heard, [], [], Own));

    [Fact]
    public void A_word_of_the_owner_is_not_taken_for_an_app() => Assert.Equal("Open Anke", NameRepair.Fix("Open Anke", ["Anki"], [], ["Anke"]));

    [Fact]
    public void Two_words_that_fit_equally_well_are_no_answer() => Assert.Equal("Tell Anky", NameRepair.Fix("Tell Anky", [], [], ["Anki", "Anke"]));

    [Theory]
    [InlineData("Search for flights to San Francisco", "Sean")]
    [InlineData("How is the weather in Los Angeles", "Lois")]
    public void The_beginning_of_a_city_is_nobodys_name(string heard, string own) => Assert.Equal(heard, NameRepair.Fix(heard, [], [], [own]));

    [Fact]
    public void Without_words_nothing_changes() => Assert.Equal("Tell Ankie", NameRepair.Fix("Tell Ankie", [], []));

    /// <summary>
    /// The rule that matters most: what was heard right stays. Every request of the evals, about two hundred, with three lists of
    /// twenty names: none may change unless the name really is in it.
    /// </summary>
    [Fact]
    public void Ordinary_requests_never_change()
    {
        string[][] lists =
        [
            Own,
            ["Anna", "Ines", "Sean", "Dana", "Kenneth", "Alisa", "Candice", "Sierra", "Helena", "Kenya", "Aaron", "Erin", "Carrie", "Terry", "Wendy", "Philip", "Teresa", "Lena", "Nora", "Omar"],
            ["Figma", "Notion", "Linear", "Trello", "Kubernetes", "Ottolenghi", "Joaquin", "Siobhan", "Nguyen", "Halvorsen", "Ravensbourne", "Wozniak", "Tigran", "Thorsten", "Xiomara", "Aoife", "Okonkwo", "Yusuf", "Marguerite", "Slack"],
        ];
        var said = Scenarios.All.Concat(Hostile.All).SelectMany(s => s.Requests).Select(r => r.Replace(Scenario.Meanwhile, "")).Distinct().ToList();
        Assert.True(said.Count > 180, $"only {said.Count} requests");
        var wrong = new List<string>();
        foreach (var list in lists)
            foreach (var r in said)
            {
                var now = NameRepair.Fix(r, [], [], list);
                // Writing "priya" as "Priya" is what the list is for.
                if (!now.Equals(r, StringComparison.OrdinalIgnoreCase)) wrong.Add($"{r} -> {now}");
            }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public void The_list_takes_several_at_once_and_each_word_once()
    {
        var (words, problem) = OwnWords.Add(["anki"], " Priya ,  Deep   Work, Anki. ");
        Assert.Null(problem);
        Assert.Equal(["Priya", "Deep Work", "Anki"], words);
    }

    [Theory]
    [InlineData("42")]
    [InlineData("A name that goes on and on and never seems to end")]
    public void What_is_no_word_is_refused(string typed)
    {
        var (words, problem) = OwnWords.Add(["Anki"], typed);
        Assert.NotNull(problem);
        Assert.Equal(["Anki"], words);
    }

    [Fact]
    public void The_list_has_an_end()
    {
        string[] full = [.. Enumerable.Range(0, OwnWords.Most).Select(i => "word" + i)];
        Assert.NotNull(OwnWords.Add(full, "Priya").Problem);
        Assert.Null(OwnWords.Add(full, "Word7").Problem);          // only written another way
    }
}
