using System.Text.Json;

namespace Cue.Core.Tests.KeptFiles;

/// <summary>What Cue asks about before it does it, in settings.json: files of older versions, broken ones, and the way back to an older version.</summary>
public sealed class AskingSettingsTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N"));
    private string File_ => Path.Combine(folder, "settings.json");

    public AskingSettingsTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    private SettingsRead Read(string json) { File.WriteAllText(File_, json); return Settings.Read(folder); }
    private JsonElement Saved(Settings s) { s.Save(folder); return JsonDocument.Parse(File.ReadAllText(File_)).RootElement; }

    [Theory]
    [InlineData("true", Level.Careful)]
    [InlineData("false", Level.Full)]
    [InlineData("\"False\"", Level.Full)]
    [InlineData("null", Level.Careful)]
    public void A_file_with_the_one_switch_becomes_a_level_without_a_word(string first, Level level)
    {
        var json = $$"""{ "talkKeys": ["f13"], "askFirst": {{first}}, "ownerName": "Sam", "onboarded": true, "later": [1] }""";
        var read = Read(json);
        Assert.Equal((SettingsState.Fine, null, level), (read.State, read.Words, Levels.Of(read.Settings.Asks)));
        Assert.Equal(("f13", "Sam", true), (read.Settings.TalkKeys.Single(), read.Settings.OwnerName, read.Settings.Onboarded));
        // Nothing is written for it, and nothing gets lost once something is.
        Assert.Equal(json, File.ReadAllText(File_));
        Assert.Equal([File_], Directory.GetFiles(folder));
        var saved = Saved(read.Settings with { Sounds = false });
        Assert.Equal("[1]", JsonSerializer.Serialize(saved.GetProperty("later")));
        Assert.Single(saved.EnumerateObject(), p => p.NameEquals("askFirst"));
        Assert.Equal((SettingsState.Fine, read.Settings.Asks), (Settings.Read(folder).State, Settings.Load(folder).Asks));
    }

    [Fact]
    public void Without_a_file_or_a_word_about_it_Cue_is_careful()
    {
        Assert.Equal(Levels.Careful, Settings.Load(folder).Asks);
        Assert.Equal(Levels.Careful, Read("""{ "onboarded": true }""").Settings.Asks);
        Assert.Equal(Levels.Careful, Read("{ \"onboarded\": true, ").Settings.Asks);
    }

    [Fact]
    public void Every_set_comes_back_as_it_was_saved()
    {
        foreach (var asks in Enumerable.Range(0, 64).Select(i => (Kinds)i))
        {
            new Settings { Asks = asks }.Save(folder);
            var read = Settings.Read(folder);
            Assert.Equal((SettingsState.Fine, asks), (read.State, read.Settings.Asks));
        }
    }

    [Theory]
    [InlineData("askPayments", "payments")] [InlineData("askSending", "sending")] [InlineData("askDeleting", "deleting")] [InlineData("askInstalling", "installing")] [InlineData("askSecurity", "security")] [InlineData("askAnything", "everything else")]
    public void A_value_that_makes_no_sense_means_asking(string field, string named)
    {
        var none = string.Join(", ", new[] { "askPayments", "askSending", "askDeleting", "askInstalling", "askSecurity", "askAnything" }.Where(f => f != field).Select(f => $"\"{f}\": false"));
        foreach (var value in new[] { "0", "\"no\"", "[]", "{}", "\"\"" })
        {
            var read = Read($$"""{ "askFirst": true, {{none}}, "{{field}}": {{value}}, "ownerName": "Sam" }""");
            Assert.True((bool)typeof(Settings).GetProperty(char.ToUpperInvariant(field[0]) + field[1..])!.GetValue(read.Settings)!, $"{field}: {value}");
            // It costs only itself.
            Assert.Equal((1, "Sam"), (System.Numerics.BitOperations.PopCount((uint)read.Settings.Asks), read.Settings.OwnerName));
            Assert.Equal(SettingsState.Some, read.State);
            Assert.Contains(named, read.Words);
        }
        // One that is not there, or misspelt, takes nothing away.
        if (field != "askAnything") Assert.True(Read($$"""{ {{none}}, "{{field}}s": false }""").Settings.Asks != Kinds.None);
    }

    [Fact]
    public void A_broken_askFirst_never_switches_asking_off()
    {
        foreach (var value in new[] { "0", "\"off\"", "[]", "{}" })
        {
            var read = Read($$"""{ "askFirst": {{value}} }""");
            Assert.Equal((Levels.Careful, "asking first"), (read.Settings.Asks, read.PutBack.Single()));
        }
        const string none = "\"askPayments\": false, \"askSending\": false, \"askDeleting\": false, \"askInstalling\": false, \"askSecurity\": false";
        Assert.Equal(Levels.Careful, Read($$"""{ "askFirst": 7, {{none}} }""").Settings.Asks);
        Assert.Equal(Kinds.None, Read($$"""{ "askFirst": false, {{none}} }""").Settings.Asks);
    }

    // ---- an older Cue ----

    /// <summary>What a version before this one does with the file: it knows askFirst, and keeps everything else as it was.</summary>
    private void InAnOlderCue(Func<bool, bool> switched)
    {
        var all = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(File_))!;
        var asks = all["askFirst"].GetBoolean();
        all["askFirst"] = JsonSerializer.SerializeToElement(switched(asks));
        all["sounds"] = JsonSerializer.SerializeToElement(false);
        File.WriteAllText(File_, JsonSerializer.Serialize(all));
    }

    /// <summary>It has one switch for five kinds, so it asks about more than was chosen or just as much, and never about less.</summary>
    [Fact]
    public void An_older_Cue_is_at_least_as_strict()
    {
        foreach (var asks in Enumerable.Range(0, 64).Select(i => (Kinds)i)) Assert.Equal(asks != Kinds.None, Saved(new Settings { Asks = asks }).GetProperty("askFirst").GetBoolean());
    }

    [Fact]
    public void A_day_with_an_older_Cue_changes_nothing()
    {
        foreach (var asks in Enumerable.Range(0, 64).Select(i => (Kinds)i))
        {
            new Settings { Asks = asks }.Save(folder);
            InAnOlderCue(first => first);
            var read = Settings.Read(folder);
            Assert.Equal((SettingsState.Fine, asks, false), (read.State, read.Settings.Asks, read.Settings.Sounds));
        }
    }

    [Fact]
    public void Whoever_switched_asking_on_there_is_asked_here_too()
    {
        new Settings { Asks = Kinds.None }.Save(folder);
        InAnOlderCue(_ => true);
        Assert.Equal((SettingsState.Fine, Levels.Careful), (Settings.Read(folder).State, Settings.Load(folder).Asks));
        // Switched off there, the choice that was made here stands: it is the stricter one.
        new Settings { Asks = Kinds.Pay | Kinds.Delete }.Save(folder);
        InAnOlderCue(_ => false);
        Assert.Equal(Kinds.Pay | Kinds.Delete, Settings.Load(folder).Asks);
    }

    [Fact]
    public void A_change_is_kept_by_the_one_who_keeps_the_settings()
    {
        File.WriteAllText(File_, """{ "askFirst": false, "ownerName": "Sam" }""");
        var keeper = new SettingsKeeper(folder);
        Assert.Equal((Kinds.None, null), (keeper.Now.Asks, keeper.Trouble));
        keeper.Change(s => s with { Asks = s.Asks | Kinds.Pay });
        Assert.True(keeper.Save());
        Assert.Equal((Kinds.Pay, "Sam", Level.Custom), (Settings.Load(folder).Asks, Settings.Load(folder).OwnerName, Levels.Of(Settings.Load(folder).Asks)));
    }
}
