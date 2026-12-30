using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class NameRepairTests
{
    private static readonly string[] Apps =
    [
        "Anki", "PyCharm Community Edition 2024.3", "PyCharm", "Zotero 7", "Todoist", "iTunes", "ChatGPT", "Claude", "Slack", "Spotify", "Steam", "Canva", "Microsoft Word", "Microsoft Teams", "Figma",
        "Google Chrome", "LibreOffice Writer", "Blender", "File Explorer", "Notepad", "Paint", "Microsoft Edge", "Discord", "Clock", "Mail", "Photos", "Camera", "Zoom Workplace", "Visual Studio Code",
    ];
    private static readonly string[] Scenes = ["Thesis", "Deep work", "Econ", "Lisbon trip"];

    // All of these were written by the recogniser, for a clear voice that said the right name.
    [Theory]
    [InlineData("Open anky", "Open Anki")]
    [InlineData("Close Anky and play some music.", "Close Anki and play some music.")]
    [InlineData("Switch to Pie Charm.", "Switch to PyCharm.")]
    [InlineData("Close Pie Sharm and play some music.", "Close PyCharm and play some music.")]
    [InlineData("Open Sotero.", "Open Zotero.")]
    [InlineData("Open toad oist", "Open Todoist")]
    [InlineData("Close eye tunes, and play some music.", "Close iTunes, and play some music.")]
    [InlineData("Open chat GBT", "Open ChatGPT")]
    [InlineData("Close plender, and play some music", "Close Blender, and play some music")]
    [InlineData("Close liberoffis writer and play some music", "Close LibreOffice Writer and play some music")]
    [InlineData("Can you open cloud?", "Can you open Claude?")]
    [InlineData("Open cloud. Then play some music.", "Open Claude. Then play some music.")]
    [InlineData("Open my theses scene.", "Open my Thesis scene.")]
    [InlineData("Start the icon scene", "Start the Econ scene")]
    public void Puts_right(string heard, string meant) => Assert.Equal(meant, NameRepair.Fix(heard, Apps, Scenes));

    [Theory]
    [InlineData("Open Spotify and play some jazz.")]
    [InlineData("Open Word.")]
    [InlineData("open visual studio code")]
    [InlineData("Open canvas.")]                    // a website of its own
    [InlineData("Go to times.")]                    // not Teams
    [InlineData("Open Sigma.")]                     // may be Figma, may be not
    [InlineData("Open click.")]
    [InlineData("Close point.")]
    [InlineData("Open the cloud settings.")]
    [InlineData("What does cloud mean?")]
    [InlineData("Search for pie charm recipes")]
    [InlineData("Go to cloud.google.com.")]         // an address
    [InlineData("Open cloud.txt")]                  // a file
    [InlineData("Start a timer for ten minutes.")]
    [InlineData("Close this tab.")]
    [InlineData("Go to the top.")]
    [InlineData("Open my morning scene.")]
    [InlineData("Set the scene for my thesis")]
    [InlineData("")]
    public void Leaves_alone(string heard) => Assert.Equal(heard, NameRepair.Fix(heard, Apps, Scenes));

    [Theory]
    [InlineData("Open the last scene.")]
    [InlineData("Set the first scene.")]
    [InlineData("Resume my latest scene.")]
    public void A_scene_that_is_counted_is_not_named(string heard) => Assert.Equal(heard, NameRepair.Fix(heard, Apps, ["Lost", "Forest", "Ladies", "Latest news"]));

    [Fact]
    public void Two_names_that_fit_equally_well_are_no_answer() => Assert.Equal("Open slick", NameRepair.Fix("Open slick", ["Slack", "Sleck"], []));
}
