namespace Cue.Core.Tests;

public class SettingsTests
{
    [Theory]
    [InlineData("{ \"talkKeys\": [] }")]
    [InlineData("{ \"talkKeys\": null }")]
    [InlineData("{ }")]
    public void A_file_without_talk_keys_gives_the_usual_ones(string json)
    {
        var folder = Directory.CreateTempSubdirectory("cue-settings").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "settings.json"), json);
            Assert.Equal(new Settings().TalkKeys, Settings.Load(folder).TalkKeys);
        }
        finally { Directory.Delete(folder, true); }
    }
}
