using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>Plain words for switches, outputs, battery and power: what must work at once, and what must be left to Claude or to other rules.</summary>
public class RouterSwitchTests
{
    private readonly Router router;
    public RouterSwitchTests() { var time = new VirtualTime(); router = new Router(() => ["Spotify", "Settings", "Bose Music", "Google Chrome", "Zoom Workplace"], new FakeScenes(), new RecentTalk(time), time); }

    private static readonly ScreenState Browser = Screens.Of("Google Chrome", "chrome.exe", 1, "News") with { Windows = [new(1, 1, "Google Chrome", "News", default, Front: true), new(2, 2, "Spotify", "Spotify", default)] };
    private static readonly ScreenState Desktop = Screens.Of("File Explorer", "explorer.exe", 9, "Desktop");

    private Step? One(string words, ScreenState? screen = null) => router.Match(words, screen ?? Browser)?.Steps.SingleOrDefault();

    [Theory]
    [InlineData("turn on wifi", "wifi on")]
    [InlineData("Turn off Wi-Fi.", "wifi off")]
    [InlineData("turn the wi fi off", "wifi off")]
    [InlineData("wifi on", "wifi on")]
    [InlineData("can you turn the wifi back on please", "wifi on")]
    [InlineData("is the wifi on?", "wifi")]
    [InlineData("Bluetooth on", "bluetooth on")]
    [InlineData("disable Bluetooth", "bluetooth off")]
    [InlineData("switch bluetooth off", "bluetooth off")]
    [InlineData("Is Bluetooth on?", "bluetooth")]
    [InlineData("is it possible that bluetooth is off?", "bluetooth")]
    [InlineData("Could it be that the wifi is off?", "wifi")]
    [InlineData("is bluetooth on or off", "bluetooth")]
    [InlineData("check if the wifi is on", "wifi")]
    [InlineData("tell me whether night light is on", "nightlight")]
    [InlineData("airplane mode", "airplane on")]
    [InlineData("turn on flight mode", "airplane on")]
    [InlineData("exit airplane mode", "airplane off")]
    [InlineData("am I in airplane mode", "airplane")]
    [InlineData("turn on night light", "nightlight on")]
    [InlineData("turn on the nightlight", "nightlight on")]
    [InlineData("night light off", "nightlight off")]
    [InlineData("is the night light still on", "nightlight")]
    [InlineData("do not disturb", "dnd on")]
    [InlineData("turn off do not disturb", "dnd off")]
    [InlineData("Turn on Don't Disturb", "dnd on")]
    [InlineData("is do not disturb on", "dnd")]
    public void Switches(string words, string what) => Assert.Equal(new Step.System(what), One(words));

    [Theory]
    [InlineData("play through the speakers", "output speakers")]
    [InlineData("play it through the speakers", "output speakers")]
    [InlineData("switch to my headphones", "output headphones")]
    [InlineData("switch back to the speakers", "output speakers")]
    [InlineData("use the Jabra", "output jabra")]
    [InlineData("use my AirPods Pro instead", "output airpods pro")]
    [InlineData("use the laptop speakers", "output laptop speakers")]
    [InlineData("switch the sound to the monitor", "output monitor")]
    [InlineData("play the sound on the TV", "output tv")]
    [InlineData("which outputs are there?", "output")]
    [InlineData("what sound outputs do I have", "output")]
    [InlineData("list the sound outputs", "output")]
    public void Outputs(string words, string what) => Assert.Equal(new Step.System(what), One(words));

    [Theory]
    [InlineData("how much battery is left?")]
    [InlineData("how much battery do I have left")]
    [InlineData("how much battery does my laptop have left")]
    [InlineData("what's my battery at")]
    [InlineData("battery level")]
    [InlineData("battery")]
    [InlineData("is it charging?")]
    [InlineData("is my laptop plugged in")]
    [InlineData("how long will the battery last")]
    public void Battery(string words) => Assert.Equal(new Step.System("battery"), One(words));

    [Theory]
    [InlineData("restart", "restart")]
    [InlineData("Restart the computer.", "restart")]
    [InlineData("reboot my pc", "restart")]
    [InlineData("shut down", "shutdown")]
    [InlineData("shutdown the laptop", "shutdown")]
    [InlineData("shut the computer down", "shutdown")]
    [InlineData("turn off the computer", "shutdown")]
    [InlineData("turn my laptop off", "shutdown")]
    [InlineData("power off", "shutdown")]
    [InlineData("hibernate", "hibernate")]
    [InlineData("sign out of Windows", "signout")]
    [InlineData("log me out of this computer", "signout")]
    [InlineData("cancel the shutdown", "cancelshutdown")]
    [InlineData("abort the restart", "cancelshutdown")]
    [InlineData("don't shut down", "cancelshutdown")]
    [InlineData("no, don't restart", "cancelshutdown")]
    public void Power(string words, string what) => Assert.Equal(new Step.System(what), One(words));

    [Fact]
    public void Sign_out_alone_is_the_button_of_the_app_in_front()
    {
        Assert.Null(One("sign out"));
        Assert.Null(router.Match("sign out", null));
        Assert.Equal(new Step.System("signout"), One("sign out", Desktop));
        Assert.Equal(new Step.System("signout"), One("log out", ScreenState.None));
    }

    /// <summary>"Your" and "Cue's" are Cue's own; everything else is Windows.</summary>
    [Theory]
    [InlineData("open Cue's settings", "cue")]
    [InlineData("open the cue settings", "cue")]
    [InlineData("open your settings", "cue")]
    [InlineData("show me your settings", "cue")]
    [InlineData("Open queue settings", "cue")]
    [InlineData("open the settings of Cue", "cue")]
    [InlineData("Cue, open your settings", "cue")]
    [InlineData("open your preferences", "cue")]
    [InlineData("open Windows settings", "settings:home")]
    [InlineData("open the system settings", "settings:home")]
    [InlineData("open the PC settings", "settings:home")]
    [InlineData("open sound settings", "settings:sound")]
    [InlineData("open bluetooth settings", "settings:bluetooth")]
    [InlineData("open the wifi settings", "settings:network-wifi")]
    public void Whose_settings(string words, string where) => Assert.Equal(where == "cue" ? new Step.System("cuesettings") : new Step.Open(where), One(words));

    /// <summary>With a program in front its own settings may be meant, so Claude looks.</summary>
    [Theory]
    [InlineData("open settings")]
    [InlineData("Cue, open settings")]
    [InlineData("open the settings")]
    [InlineData("open my settings")]
    public void Settings_alone_depends_on_what_is_in_front(string words)
    {
        Assert.Equal(new Step.Open("settings:home"), One(words, Desktop));
        Assert.Null(One(words));
        Assert.Null(router.Match(words, null));
    }

    [Theory]
    [InlineData("restart Spotify")]
    [InlineData("restart the song")]
    [InlineData("shut down in ten minutes")]
    [InlineData("shut down Spotify")]
    [InlineData("shut down at eleven")]
    [InlineData("turn off the lights")]
    [InlineData("turn it off")]
    [InlineData("turn off the screen")]
    [InlineData("turn on the wifi on my phone")]
    [InlineData("turn off wifi and bluetooth")]
    [InlineData("is it possible to turn bluetooth off")]
    [InlineData("is it possible that bluetooth is broken")]
    [InlineData("is it possible that Sam is off")]
    [InlineData("could it be that the wifi is slow")]
    [InlineData("check if the wifi is on and turn it off")]
    [InlineData("if the wifi is on turn it off")]
    [InlineData("is it possible that bluetooth was off this morning")]
    [InlineData("why is the wifi off")]
    [InlineData("how do I turn on night light")]
    [InlineData("night mode")]
    [InlineData("wifi")]
    [InlineData("bluetooth")]
    [InlineData("connect my headphones")]
    [InlineData("use the speaker notes")]
    [InlineData("use a different font")]
    [InlineData("switch to speaker view")]
    [InlineData("switch to the monitor")]
    [InlineData("switch the audio to Spanish")]
    [InlineData("play this on Spotify")]
    [InlineData("play jazz on the speakers")]
    [InlineData("which battery should I buy")]
    [InlineData("open youtube settings")]
    [InlineData("sign out of Gmail")]
    [InlineData("sign out of my account")]
    [InlineData("cancel the meeting")]
    [InlineData("how much is left")]
    public void The_rest_is_for_claude_or_somebody_else(string words) => Assert.IsNotType<Step.System>(One(words));

    [Fact]
    public void Rules_that_were_there_before_still_win()
    {
        Assert.Equal(new Step.Volume(40), One("set the sound to forty"));
        Assert.Equal(new Step.Volume(100), One("set the sound to max"));
        Assert.Equal(new Step.Volume(null, VolumeMove.Unmute), One("turn the sound on"));
        Assert.Equal(new Step.Focus(2), One("switch to Spotify"));
        Assert.Equal(new Step.Open("Bose Music"), One("switch to Bose Music"));
        Assert.Equal(new Step.System("darkmode"), One("turn on dark mode"));
        Assert.Equal(new Step.System("sleep"), One("put the pc to sleep"));
    }
}
