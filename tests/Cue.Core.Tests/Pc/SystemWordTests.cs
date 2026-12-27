using Cue.Core.Pc;

namespace Cue.Core.Tests.Pc;

public class SystemWordTests
{
    [Theory]
    [InlineData("wifi off", "wifi off")]
    [InlineData("Wi-Fi on.", "wifi on")]
    [InlineData("kind: wifi off", "wifi off")]
    [InlineData("\"wifi off\"", "wifi off")]
    [InlineData("wifi", "wifi")]
    [InlineData("bluetooth (is it on?)", "bluetooth")]
    [InlineData("output \"Headphones (Jabra)\"", "output Headphones (Jabra)")]
    [InlineData("bluetooth: on", "bluetooth on")]
    [InlineData("airplane mode on", "airplane on")]
    [InlineData("night light off", "nightlight off")]
    [InlineData("do not disturb on", "dnd on")]
    [InlineData("output", "output")]
    [InlineData("outputs", "output")]
    [InlineData("output \"Jabra Link 380\"", "output Jabra Link 380")]
    [InlineData("sound output speakers", "output speakers")]
    [InlineData("output: “headphones”", "output headphones")]
    [InlineData("battery", "battery")]
    [InlineData("reboot", "restart")]
    [InlineData("shut down", "shutdown")]
    [InlineData("log out", "signout")]
    [InlineData("hibernate", "hibernate")]
    [InlineData("cancel shutdown", "cancelshutdown")]
    [InlineData("cue settings", "cuesettings")]
    public void Reads_the_words_and_spells_them_one_way(string said, string spelled)
    {
        Assert.Equal(spelled, SystemWord.Parse(said)?.ToString());
        Assert.Equal(SystemWord.Parse(said), SystemWord.Parse(spelled));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("on")]
    [InlineData("darkmode")]
    [InlineData("lock")]
    [InlineData("volume up")]
    [InlineData("shutdown off")]
    [InlineData("shutdown 10m")]
    [InlineData("restart \"Spotify\"")]
    [InlineData("wifi toggle")]
    public void Anything_unclear_is_no_such_word(string? said) => Assert.Null(SystemWord.Parse(said));

    [Fact]
    public void Knows_what_only_tells_and_what_ends_the_session()
    {
        Assert.True(SystemWord.Parse("wifi")!.Asks);
        Assert.False(SystemWord.Parse("wifi off")!.Asks);
        Assert.True(SystemWord.Parse("output")!.Asks);
        Assert.False(SystemWord.Parse("output jabra")!.Asks);
        Assert.True(new Step.System("battery").NeedsTurn);
        Assert.False(new Step.System("bluetooth on").NeedsTurn);
        Assert.False(new Step.System("lock").NeedsTurn);
        Assert.All(new[] { "restart", "shutdown", "signout", "hibernate" }, w => Assert.True(SystemWord.Parse(w)!.Ends));
        Assert.False(SystemWord.Parse("cancelshutdown")!.Ends);
    }

    [Fact]
    public void Says_how_a_switch_stands()
    {
        Assert.Equal("Bluetooth is on", new SystemWord(SystemKind.Bluetooth, true).State(true));
        Assert.Equal("night light was off already", new SystemWord(SystemKind.NightLight, false).State(false, true));
        Assert.StartsWith("Wi-Fi is off. ", new SystemWord(SystemKind.Wifi, false).State(false));
        Assert.Equal("Wi-Fi is off", new SystemWord(SystemKind.Wifi).State(false));
    }

    // ---- outputs ----

    private static readonly SoundOutput
        Laptop = new("1", "Speakers (Realtek(R) Audio)", OutputForm.Speakers, true), Jabra = new("2", "Headphones (Jabra Evolve2 65)", OutputForm.Headphones),
        Pods = new("3", "Headphones (Alex’s AirPods Pro)", OutputForm.Headphones), PodsCall = new("4", "Headset (Alex’s AirPods Pro Hands-Free AG Audio)", OutputForm.Headphones),
        Screen = new("5", "LG ULTRAGEAR (NVIDIA High Definition Audio)", OutputForm.Screen), Dock = new("6", "Speakers (USB Dock)", OutputForm.Speakers);

    [Theory]
    [InlineData("speakers", "1")]
    [InlineData("the speakers", "1")]
    [InlineData("my headphones", "2")]
    [InlineData("the Jabra", "2")]
    [InlineData("the jabra headset", "2")]
    [InlineData("head phones", "2")]
    [InlineData("Jabbra", "2")]
    [InlineData("the TV", "5")]
    [InlineData("the monitor", "5")]
    public void Finds_the_output_that_is_meant(string said, string id) => Assert.Equal(id, SoundOutputs.Pick(said, [Laptop, Jabra, Screen]).Hit?.Id);

    [Theory]
    [InlineData("air pods", "3")]
    [InlineData("my airpods", "3")]
    [InlineData("AirPods Pro", "3")]
    [InlineData("laptop speakers", "1")]
    [InlineData("the computer's speakers", "1")]
    public void One_thing_with_two_entries_is_the_one_for_music(string said, string id) => Assert.Equal(id, SoundOutputs.Pick(said, [Dock with { InUse = false }, Laptop with { InUse = false }, PodsCall, Pods]).Hit?.Id);

    [Fact]
    public void Several_that_fit_are_named_and_the_one_in_use_wins()
    {
        SoundOutput[] two = [Laptop with { InUse = false }, Dock, Jabra with { InUse = true }];
        var choice = SoundOutputs.Pick("speakers", two);
        Assert.Null(choice.Hit);
        Assert.Equal("several outputs fit: Speakers (Realtek Audio) and Speakers (USB Dock). Say which one", SoundOutputs.Missing("speakers", choice, two));
        Assert.Equal("1", SoundOutputs.Pick("speakers", [Laptop, Dock]).Hit?.Id);
    }

    [Theory]
    [InlineData("bose")]
    [InlineData("headphones")]
    [InlineData("the")]
    [InlineData("")]
    public void What_is_not_there_is_not_guessed(string said)
    {
        var choice = SoundOutputs.Pick(said, [Laptop, Screen]);
        Assert.Null(choice.Hit);
        Assert.Contains("There is Speakers (Realtek Audio) and LG ULTRAGEAR", SoundOutputs.Missing(said, choice, [Laptop, Screen]));
    }

    [Fact]
    public void Lists_the_outputs()
    {
        Assert.Equal("The sound comes from Speakers (Realtek Audio). There is also Headphones (Jabra Evolve2 65)", SoundOutputs.Say([Jabra, Laptop]));
        Assert.Equal("The sound comes from Speakers (Realtek Audio), the only output", SoundOutputs.Say([Laptop]));
        Assert.Equal("No speakers or headphones are connected", SoundOutputs.Say([]));
        Assert.Equal("no speakers or headphones are connected", SoundOutputs.Missing("x", default, []));
    }

    // ---- battery ----

    [Theory]
    [InlineData(true, 64, false, false, 11_000, "The battery is at 64 percent and not charging, with about 3 hours left")]
    [InlineData(true, 64, false, false, -1, "The battery is at 64 percent and not charging")]
    [InlineData(true, 20, false, false, 2_700, "The battery is at 20 percent and not charging, with about 45 minutes left")]
    [InlineData(true, 40, false, false, 5_400, "The battery is at 40 percent and not charging, with about 1 and a half hours left")]
    [InlineData(true, 40, false, false, 3_600, "The battery is at 40 percent and not charging, with about 1 hour left")]
    [InlineData(true, 64, true, true, -1, "The battery is at 64 percent and charging")]
    [InlineData(true, 80, true, false, -1, "The battery is at 80 percent, plugged in but not charging")]
    [InlineData(true, 100, true, false, -1, "The battery is full, and the PC is plugged in")]
    [InlineData(true, 100, true, true, -1, "The battery is full, and the PC is plugged in")]
    [InlineData(true, null, true, true, -1, "Windows does not say how full the battery is and charging")]
    [InlineData(false, null, true, false, -1, "This PC has no battery")]
    public void Battery(bool there, int? percent, bool plugged, bool charging, int left, string said) => Assert.Equal(said.Replace("is and charging", "is, but it is charging"), BatteryText.Say(there, percent, plugged, charging, left));

    // ---- the switch in Settings ----

    [Fact]
    public void Takes_the_switch_and_not_its_neighbours()
    {
        SeenSwitch[] display = [new("Schedule night light", "a", true, true), new("Night light", "b", false, true), new("HDR", "c", true, true), new("Advanced display", "d", null, true)];
        Assert.Equal((1, false, true), SwitchPage.Pick(SystemKind.NightLight, display));
        SeenSwitch[] notices = [new("Notifications", "", true, true), new("Do not disturb", "", true, true), new("Turn on do not disturb automatically", "", false, true)];
        Assert.Equal((1, true, true), SwitchPage.Pick(SystemKind.DoNotDisturb, notices));
        Assert.Equal((0, false, false), SwitchPage.Pick(SystemKind.Airplane, [new("Flight mode", "", false, false)]));
        Assert.Equal((0, true, true), SwitchPage.Pick(SystemKind.NightLight, [new("Éclairage nocturne", "", true, true)]));
        Assert.Equal((0, true, true), SwitchPage.Pick(SystemKind.NightLight, [new("Night light, Use warmer colors to help block blue light", "", true, true)]));
    }

    [Fact]
    public void The_button_of_the_night_light_page_says_the_other_state()
    {
        Assert.Equal((0, false, true), SwitchPage.Pick(SystemKind.NightLight, [new("Turn on now", "", null, true), new("Schedule night light", "", true, true)]));
        Assert.Equal((0, true, true), SwitchPage.Pick(SystemKind.NightLight, [new("Turn off now", "", null, true)]));
        Assert.Null(SwitchPage.Pick(SystemKind.Airplane, [new("Turn off now", "", null, true)]));
    }

    [Fact]
    public void Nothing_or_two_of_a_name_is_no_switch()
    {
        Assert.Null(SwitchPage.Pick(SystemKind.NightLight, []));
        Assert.Null(SwitchPage.Pick(SystemKind.NightLight, [new("Schedule night light", "", true, true), new("Night light", "", null, true)]));
        Assert.Null(SwitchPage.Pick(SystemKind.NightLight, [new("Night light schedule", "", true, true)]));
        Assert.Null(SwitchPage.Pick(SystemKind.Airplane, [new("Airplane mode", "", true, true), new("Airplane mode", "", false, true)]));
        Assert.All(new[] { SystemKind.Airplane, SystemKind.NightLight, SystemKind.DoNotDisturb }, k => Assert.NotEmpty(SwitchPage.Pages(k)));
    }
}
