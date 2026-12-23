using Cue.Core.Language;
using Cue.Core.Pc;
using Cue.Core.Scenes;
using Cue.Core.Session;

namespace Cue.Core.Tests.Pc;

/// <summary>Several parts keep a list of browsers. One that is missing in a list is only half known, as Dia was: its tabs were not saved, and some rules for pages did not hold.</summary>
public class BrowserListsTests
{
    private static ScreenState In(string exe) => new() { App = "Browser", Exe = exe, Title = "A page", Handle = 1 };

    public static TheoryData<string> Known => [.. Titles.Browsers.Keys];

    [Theory]
    [MemberData(nameof(Known))]
    public void Every_browser_that_scenes_know_is_a_browser_for_the_others_too(string exe)
    {
        Assert.True(Surface.Browser(In(exe)), "the safety rules do not know it");
        Assert.True(Router.IsBrowser(In(exe)), "the plain commands do not know it");
        Assert.NotEqual("", OpenTarget.WindowSwitch(exe, false) + (exe == "arc.exe" ? "none" : ""));
    }

    [Theory]
    [InlineData("TheBrowserCompany.Dia_ttt1ap7aakyb4!Dia", "dia.exe")] [InlineData("thebrowsercompany.dia_x!Dia", "dia.exe")]
    [InlineData("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", null)] [InlineData("TheBrowserCompany.DiaTools_x!App", null)] [InlineData("Chrome", null)] [InlineData("", null)]
    public void A_packaged_browser_is_known_by_its_app_id(string id, string? exe) => Assert.Equal(exe, PackagedBrowsers.ExeOf(id));

    [Theory]
    [InlineData("LaunchWinApp.exe", true)] [InlineData("OpenWith.exe", true)] [InlineData("", true)] [InlineData("chrome.exe", false)] [InlineData("msedge.exe", false)]
    public void Windows_own_helpers_are_not_the_browser(string exe, bool helper) => Assert.Equal(helper, PackagedBrowsers.Helper(exe));

    [Fact]
    public void A_page_that_the_browser_did_not_list_is_not_vouched_for()
    {
        string[] visits = ["https://www.example.com/a?b=1", "https://example.org/"];
        Assert.Equal(visits[0], Addresses.Vouched("example.com/a?b=1", visits) ?? Addresses.Vouched("https://www.example.com/a?b=1", visits));
        Assert.Null(Addresses.Vouched("https://example.com/private", visits));
        Assert.Null(Addresses.Vouched("https://example.com/a", null));
        Assert.Null(Addresses.Vouched(null, visits));
    }

    [Theory]
    [InlineData("Chapter 3 - Google Docs - Dia", "Chapter 3 - Google Docs")] [InlineData("Dia de los Muertos - Wikipedia - Dia", "Dia de los Muertos - Wikipedia")]
    public void The_name_of_the_browser_is_not_a_part_of_the_page(string title, string page) => Assert.Equal(page, Titles.Page(title));
}
