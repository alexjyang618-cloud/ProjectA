using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class HeardTextTests
{
    [Theory]
    [InlineData("Um, open Spotify.", "Open Spotify.")]
    [InlineData("Open, uh, Spotify and, um, play some jazz.", "Open, Spotify and, play some jazz.")]
    [InlineData("Mm-hmm. Open Notion.", "Open Notion.")]
    [InlineData("Set the volume to forty per cent.", "Set the volume to forty percent.")]
    [InlineData("What's the weather in Boston to morrow?", "What's the weather in Boston tomorrow?")]
    [InlineData("Remind me at 5.30 to call mom.", "Remind me at 5:30 to call mom.")]
    [InlineData("Wake me at 7.15.", "Wake me at 7:15.")]
    [InlineData("Lunch 12.45 pm", "Lunch 12:45 pm")]
    [InlineData("Set zoom to 1.25", "Set zoom to 1.25")]
    [InlineData("Open the the settings", "Open the settings")]
    [InlineData("very very good", "Very very good")]
    [InlineData("The flights were about$600 and US$40 more.", "The flights were about $600 and US $40 more.")]
    [InlineData("  hello   world ", "Hello world")]
    [InlineData("[BLANK_AUDIO]", "")]
    [InlineData("...", "")]
    [InlineData("Hmm.", "")]
    [InlineData("Mm-hmm.", "")]
    [InlineData("Yeah.", "Yeah.")]
    [InlineData("Find the summer photos", "Find the summer photos")]
    [InlineData("Open Hummingbird and umbrella notes", "Open Hummingbird and umbrella notes")]
    public void Cleans(string raw, string clean) => Assert.Equal(clean, HeardText.Clean(raw));

    [Theory]
    [InlineData("Yeah.")]
    [InlineData("Okay.")]
    [InlineData("Thank you.")]
    public void Lone_words_from_silence_are_dropped(string raw) => Assert.Equal("", HeardText.Clean(raw, sure: false));

    /// <summary>A spoken "No." to a question of Cue was thrown away: it is shorter than 200 ms.</summary>
    [Theory]
    [InlineData("No.", 120, "No.")] [InlineData("yes", 100, "Yes")] [InlineData("Stop.", 150, "Stop.")]
    [InlineData("No.", 40, "")] [InlineData("Yeah.", 150, "")] [InlineData("Okay.", 150, "")] [InlineData("Yeah.", 260, "Yeah.")]
    public void A_quick_answer_counts_and_a_noise_does_not(string raw, double voicedMs, string want) => Assert.Equal(want, HeardText.Clean(raw, voicedMs));

    [Fact]
    public void Real_words_survive_even_when_faint() => Assert.Equal("Next song", HeardText.Clean("Next song", sure: false));

    [Theory]
    [InlineData("What's the weather in", true)]
    [InlineData("Open Spotify and", true)]
    [InlineData("Send it to the.", true)]
    [InlineData("Open Spotify.", false)]
    [InlineData("Summarize this", false)]
    [InlineData("Zoom in", false)]
    [InlineData("", false)]
    public void Knows_an_unfinished_request(string words, bool unfinished) => Assert.Equal(unfinished, HeardText.Unfinished(words));

    [Theory]
    [InlineData("Rename this file.", "And move it.", "Rename this file and move it.")]
    [InlineData("Open Spotify.", "Then play jazz.", "Open Spotify then play jazz.")]
    [InlineData("Open Spotify.", "Close Chrome.", "Open Spotify. Close Chrome.")]
    [InlineData("Whether it should mention", "The interviews.", "Whether it should mention the interviews.")]
    [InlineData("A word about the budget", "Because it was high.", "A word about the budget because it was high.")]
    [InlineData("I will write to", "Martin tomorrow.", "I will write to Martin tomorrow.")]
    [InlineData("Close it.", "The other one too.", "Close it. The other one too.")]
    [InlineData("", "Hello.", "Hello.")]
    [InlineData("Hello.", "", "Hello.")]
    public void Joins(string a, string b, string both) => Assert.Equal(both, HeardText.Join(a, b));
}
