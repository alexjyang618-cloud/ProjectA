using System.Reflection;
using System.Text.Json;

namespace Cue.Core.Tests.KeptFiles;

public sealed class SettingsFileTests : IDisposable
{
    private static readonly TimeSpan Soon = TimeSpan.FromMilliseconds(30);
    private readonly string folder = Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N"));
    private string File_ => Path.Combine(folder, "settings.json");

    public SettingsFileTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    private SettingsRead Read(string json) { File.WriteAllText(File_, json); return Settings.Read(folder); }
    private static async Task Until(Func<bool> done) { for (var n = 0; n < 500 && !done(); n++) await Task.Delay(20); Assert.True(done()); }

    [Fact]
    public void No_file_gives_the_defaults_without_a_word()
    {
        var read = Settings.Read(folder);
        Assert.Equal((SettingsState.Fine, null), (read.State, read.Words));
        Assert.False(read.Settings.Onboarded);
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public void Every_setting_comes_back_as_it_was_saved()
    {
        var all = new Settings
        {
            TalkKeys = ["f13", "ctrl+alt+m"], TypeKey = "ctrl+alt+t", Microphone = "{0.0.1}", SilenceMs = 1500, MicMode = "raw", KeepTakes = true, Words = ["Anki", "Zoë"], OpenMic = true, WakeWord = true, Speak = "tapped",
            Voice = "natural-3", VoiceSpeed = 1.4, Sounds = false, QuietOthers = false, AskSending = false, AskAnything = true, Pictures = false, WebSearch = false, Brain = "api", Power = "best", QuickModel = "a", SmartModel = "b", DeepModel = "c",
            DailySoftLimit = 0, HomePlace = "Boston", OwnerName = "Sam", StartWithWindows = true, ReducedMotion = true, Onboarded = true, SpeechWanted = true,
        };
        all.Save(folder);
        var read = Settings.Read(folder);
        Assert.Equal(SettingsState.Fine, read.State);
        Assert.Equal(JsonSerializer.Serialize(all), JsonSerializer.Serialize(read.Settings));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }

    /// <summary>A new field whose own default does not pass its own rule would be put back at every start.</summary>
    [Fact]
    public void The_defaults_are_values_that_Cue_takes()
    {
        new Settings().Save(folder);
        var read = Settings.Read(folder);
        Assert.Equal((SettingsState.Fine, 0), (read.State, read.PutBack.Count));
        Assert.Equal(JsonSerializer.Serialize(new Settings()), JsonSerializer.Serialize(read.Settings));
    }

    /// <summary>It threw while Cue started, so Cue did not start at all.</summary>
    [Fact]
    public void Half_an_emoji_in_a_name_costs_only_itself()
    {
        var read = Read("""{ "ownerName": "Zoë \ud83d", "words": ["Anki", "\ude00"], "speak": "never", "onboarded": true }""");
        Assert.Equal(("Zoë \ufffd", "never", true), (read.Settings.OwnerName, read.Settings.Speak, read.Settings.Onboarded));
        Assert.Equal(["Anki", "\ufffd"], read.Settings.Words);
        Assert.Equal(SettingsState.Lost, Read("""{ "\ud83d": 1, "onboarded": true }""").State);
    }

    [Fact]
    public void What_a_newer_Cue_wrote_survives_an_older_one()
    {
        var read = Read("""{ "speak": "never", "tomorrow": { "a": [1, null, "x"] }, "later": null, "Speak": "always" }""");
        Assert.Equal((SettingsState.Fine, "never"), (read.State, read.Settings.Speak));
        (read.Settings with { OwnerName = "Sam" }).Save(folder);
        using (var saved = JsonDocument.Parse(File.ReadAllText(File_)))
        {
            Assert.Equal("""{"a":[1,null,"x"]}""", JsonSerializer.Serialize(saved.RootElement.GetProperty("tomorrow")));
            Assert.Equal(JsonValueKind.Null, saved.RootElement.GetProperty("later").ValueKind);
        }
        // Twice, because one load after the save has to know it as well.
        (Settings.Load(folder) with { Sounds = false }).Save(folder);
        var last = File.ReadAllText(File_);
        Assert.Contains("tomorrow", last);
        Assert.Contains("\"ownerName\": \"Sam\"", last);
    }

    [Theory]
    // A word that is none of the choices, and one written another way.
    [InlineData("speak", "\"sometimes\"", "always", "speak answers")]
    [InlineData("speak", "\"Never \"", "never", null)]
    [InlineData("speak", "7", "always", "speak answers")]
    [InlineData("micMode", "\"loud\"", "default", "sound of the microphone")]
    [InlineData("power", "\"turbo\"", "auto", "power")]
    [InlineData("power", "\"BEST\"", "best", null)]
    [InlineData("brain", "\"other\"", "claude-code", "what Cue thinks with")]
    [InlineData("brain", "\"API\"", "api", null)]
    [InlineData("quickModel", "\" \"", "haiku", "quick model")]
    [InlineData("smartModel", "\"\"", "sonnet", "smart model")]
    [InlineData("deepModel", "false", "opus", "deep model")]
    // Numbers.
    [InlineData("silenceMs", "-5", 900, "quiet before sending")]
    [InlineData("silenceMs", "9000000", 900, "quiet before sending")]
    [InlineData("silenceMs", "99999999999999", 900, "quiet before sending")]
    [InlineData("silenceMs", "1200.0", 1200, null)]
    [InlineData("silenceMs", "\"1200\"", 1200, null)]
    [InlineData("silenceMs", "\"long\"", 900, "quiet before sending")]
    [InlineData("silenceMs", "[]", 900, "quiet before sending")]
    [InlineData("voiceSpeed", "0", 1.1, "speed of the voice")]
    [InlineData("voiceSpeed", "50", 1.1, "speed of the voice")]
    [InlineData("voiceSpeed", "2", 2.0, null)]
    [InlineData("dailySoftLimit", "-1", 3.0, "daily limit")]
    [InlineData("dailySoftLimit", "1e999", 3.0, "daily limit")]
    [InlineData("dailySoftLimit", "0", 0.0, null)]
    // Yes and no.
    [InlineData("pictures", "\"false\"", false, null)]
    [InlineData("askFirst", "0", true, "asking first")]
    [InlineData("keepTakes", "\"yes\"", false, "keeping requests with their sound")]
    [InlineData("headStart", "\"yes\"", true, "starting before you finish")]
    // Free text, and nothing chosen.
    [InlineData("ownerName", "5", "", "your name")]
    [InlineData("homePlace", "null", "", null)]
    [InlineData("microphone", "null", null, null)]
    [InlineData("microphone", "{}", null, "microphone")]
    [InlineData("typeKey", "\"\"", "ctrl+alt+space", "the key for typing")]
    [InlineData("typeKey", "\"a\"", "ctrl+alt+space", "the key for typing")]
    [InlineData("typeKey", "\"Alt + Ctrl + T\"", "ctrl+alt+t", null)]
    public void One_wrong_value_costs_only_itself(string field, string value, object? becomes, string? named)
    {
        var read = Read($$"""{ "onboarded": true, "{{field}}": {{value}}, "voice": "windows" }""");
        Assert.Equal(becomes, typeof(Settings).GetProperty(field, BindingFlags.IgnoreCase | BindingFlags.Instance | BindingFlags.Public)!.GetValue(read.Settings));
        Assert.Equal((true, "windows"), (read.Settings.Onboarded, read.Settings.Voice));
        Assert.Equal(named is null ? [] : [named], read.PutBack);
        Assert.Equal(named is not null, File.Exists(Path.Combine(folder, "settings.broken.json")));
        if (named is null) Assert.Null(read.Words); else Assert.Contains(named, read.Words);
        // Whatever was read can be written.
        read.Settings.Save(folder);
        Assert.Equal(SettingsState.Fine, Settings.Read(folder).State);
    }

    [Theory]
    [InlineData("[]", "rightctrl copilot ctrl+win", true)]
    [InlineData("\"rightctrl\"", "rightctrl copilot ctrl+win", true)]
    [InlineData("[\"nonsense\", 5, null]", "rightctrl copilot ctrl+win", true)]
    [InlineData("[\"F13\", \"nonsense\"]", "f13", true)]
    [InlineData("[\"a\", \"f14\"]", "f14", true)]
    [InlineData("[\"win+ctrl\", \"ctrl+win\"]", "ctrl+win", false)]
    public void There_is_always_a_talk_key(string value, string keys, bool said)
    {
        var read = Read($$"""{ "talkKeys": {{value}} }""");
        Assert.Equal(keys, string.Join(' ', read.Settings.TalkKeys));
        Assert.Equal(said ? ["the talk keys"] : [], read.PutBack);
    }

    [Fact]
    public void Own_words_lose_only_what_is_no_word() => Assert.Equal(["Anki", "Priya"], Read("""{ "words": ["Anki", 4, "", null, "Priya"] }""").Settings.Words);

    [Fact]
    public void Many_wrong_values_are_counted_and_not_listed()
    {
        var read = Read("""{ "speak": 1, "power": 1, "voice": 1, "voiceSpeed": 0, "silenceMs": 0 }""");
        Assert.StartsWith("5 settings", read.Words);
    }

    [Theory]
    [InlineData("{ \"speak\": \"never\", ")]
    [InlineData("")]
    [InlineData("\0\0\0\0")]
    [InlineData("[]")]
    public void A_broken_file_gives_the_version_before(string broken)
    {
        new Settings { Onboarded = true, OwnerName = "Sam" }.Save(folder);
        new Settings { Onboarded = true, OwnerName = "Sam", Speak = "never" }.Save(folder);
        var read = Read(broken);
        Assert.Equal((SettingsState.Older, "Sam", "always"), (read.State, read.Settings.OwnerName, read.Settings.Speak));
        Assert.Equal(broken, File.ReadAllText(Path.Combine(folder, "settings.broken.json")));
        // The broken one never becomes the version before.
        read.Settings.Save(folder);
        Assert.Contains("Sam", File.ReadAllText(File_ + ".bak"));
    }

    [Fact]
    public void A_file_from_Notepad_with_a_mark_in_front_is_a_good_one()
    {
        File.WriteAllText(File_, "{ \"speak\": \"never\", /* mine */ }", new System.Text.UTF8Encoding(true));
        var read = Settings.Read(folder);
        Assert.Equal((SettingsState.Fine, "never"), (read.State, read.Settings.Speak));
        new Settings().Save(folder);
        Assert.Contains("mine", File.ReadAllText(File_ + ".bak"));
    }

    [Fact]
    public void With_nothing_older_the_owner_is_told_and_not_welcomed_again()
    {
        var read = Read("{ \"onboarded\": true, \"speak\" \"never\" }");
        Assert.Equal((SettingsState.Lost, true), (read.State, read.Settings.Onboarded));
        Assert.NotNull(read.Words);
        Assert.False(Read("{ \"onboarded\": false, ").Settings.Onboarded);
    }

    // ---- the settings in force ----

    [Fact]
    public async Task The_owner_hears_of_it_once()
    {
        File.WriteAllText(File_, """{ "speak": "sometimes", "ownerName": "Sam" }""");
        var keeper = new SettingsKeeper(folder);
        Assert.Contains("speak answers", keeper.Trouble);
        await Until(() => File.ReadAllText(File_).Contains("always"));
        Assert.Null(new SettingsKeeper(folder).Trouble);
        Assert.Equal("Sam", keeper.Now.OwnerName);
    }

    [Fact]
    public void A_change_is_told_and_saved_and_nothing_is_written_without_one()
    {
        var keeper = new SettingsKeeper(folder);
        Assert.True(keeper.Save());
        Assert.False(File.Exists(File_));
        var told = new List<(string, string)>();
        keeper.Changed += (a, b) => told.Add((a.Speak, b.Speak));
        keeper.Change(s => s);
        keeper.Change(s => s with { Speak = "never" });
        Assert.True(keeper.Save());
        Assert.Equal([("always", "never")], told);
        Assert.Equal("never", Settings.Load(folder).Speak);
    }

    [Fact]
    public async Task A_file_that_is_held_is_not_written_over_and_is_read_later()
    {
        new Settings { Onboarded = true, OwnerName = "Sam", HomePlace = "Boston" }.Save(folder);
        SettingsKeeper keeper;
        using (new FileStream(File_, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            keeper = new SettingsKeeper(folder, Soon);
            Assert.NotNull(keeper.Trouble);
            Assert.True(keeper.Now.Onboarded);          // no welcome window
            Assert.Equal("", keeper.Now.OwnerName);
            keeper.Change(s => s with { Speak = "never" });
            Assert.False(keeper.Save());
        }
        await Until(() => keeper.Now.OwnerName == "Sam");
        Assert.True(keeper.Save());
        var saved = Settings.Load(folder);
        Assert.Equal(("Sam", "Boston", "never"), (saved.OwnerName, saved.HomePlace, saved.Speak));
    }

    [Fact]
    public async Task While_it_is_held_the_version_before_is_used()
    {
        new Settings { OwnerName = "Sam" }.Save(folder);
        new Settings { OwnerName = "Sam", Speak = "never" }.Save(folder);
        SettingsKeeper keeper;
        using (new FileStream(File_, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { keeper = new(folder, Soon); Assert.Equal("Sam", keeper.Now.OwnerName); }
        await Until(() => keeper.Now.Speak == "never");
    }
}
