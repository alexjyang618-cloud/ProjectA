using Cue.Core.Pc;

namespace Cue.Core.Tests.Pc;

public class OpenAndWebTests
{
    [Theory]
    [InlineData("Spotify", OpenKind.Name, "Spotify")]
    [InlineData("settings:bluetooth", OpenKind.Settings, "bluetooth")]
    [InlineData("ms-settings:display", OpenKind.Settings, "display")]
    [InlineData(@"C:\Users\me\file.pdf", OpenKind.Path, @"C:\Users\me\file.pdf")]
    [InlineData("\"C:/Users/me/my file.pdf\"", OpenKind.Path, "C:/Users/me/my file.pdf")]
    [InlineData("C:", OpenKind.Path, "C:")]
    [InlineData(@"\\nas\share", OpenKind.Path, @"\\nas\share")]
    [InlineData(@"~\notes", OpenKind.Path, @"~\notes")]
    [InlineData(@"%APPDATA%\x", OpenKind.Path, @"%APPDATA%\x")]
    [InlineData("youtube.com", OpenKind.Web, "https://youtube.com/")]
    [InlineData("https://example.com/a?b=c", OpenKind.Web, "https://example.com/a?b=c")]
    [InlineData("report.docx", OpenKind.Name, "report.docx")]
    [InlineData("paint.net", OpenKind.Name, "paint.net")]
    [InlineData("downloads", OpenKind.Name, "downloads")]
    [InlineData("AC/DC", OpenKind.Name, "AC/DC")]
    public void Tells_names_paths_pages_and_addresses_apart(string what, OpenKind kind, string rest)
    {
        var t = OpenTarget.Parse(what);
        Assert.Equal((kind, rest), (t.Kind, t.What));
        Assert.False(t.NewWindow);
    }

    [Theory]
    [InlineData("chrome new window", "chrome", false)]
    [InlineData("new chrome window", "chrome", false)]
    [InlineData("a new window of Word", "Word", false)]
    [InlineData("Chrome in a new window", "Chrome", false)]
    [InlineData("another file explorer window", "file explorer", false)]
    [InlineData("chrome incognito", "chrome", true)]
    [InlineData("incognito window in chrome", "chrome", true)]
    [InlineData("edge private window", "edge", true)]
    [InlineData("private browsing", "private browsing", false)]
    public void Hears_new_and_private_windows(string what, string app, bool isPrivate)
    {
        var t = OpenTarget.Parse(what);
        if (what != "private browsing") Assert.True(t.NewWindow);
        Assert.Equal((app, isPrivate), (t.What, t.Private));
    }

    [Theory]
    [InlineData("browser", true, false)]
    [InlineData("my browser", true, false)]
    [InlineData("the default web browser", true, false)]
    [InlineData("incognito window", true, true)]
    [InlineData("an incognito window", true, true)]
    [InlineData("private window", true, true)]
    [InlineData("in private window", true, true)]
    [InlineData("a new incognito window", true, true)]
    [InlineData("new private tab", true, true)]
    [InlineData("a private browsing window", true, true)]
    [InlineData("chrome", false, false)]
    [InlineData("file browser", false, false)]
    [InlineData("private notes", false, false)]
    [InlineData("the", false, false)]
    public void Knows_when_any_browser_will_do(string said, bool browser, bool hidden)
    {
        // As it arrives after the words for a new or private window were taken out.
        var name = OpenTarget.Parse(said).What;
        Assert.Equal(browser, OpenTarget.IsBrowser(name, out var isPrivate));
        Assert.Equal(hidden, isPrivate);
    }

    [Theory]
    [InlineData("a private browser window")]
    [InlineData("new incognito browser window")]
    [InlineData("an incognito browser")]
    [InlineData("a new incognito window")]
    public void Any_browser_does_for_a_private_window(string said)
    {
        var t = OpenTarget.Parse(said);
        Assert.True(t.NewWindow && t.Private && OpenTarget.IsBrowser(t.What, out _), t.What);
        // Either would open otherwise.
        var apps = AppCatalog.Build([new("Sticky Notes (new)", AppKind.Shortcut, @"C:\m\s.lnk"), new("Safe Exam Browser", AppKind.Shortcut, @"C:\m\b.lnk")]);
        Assert.True(apps.Find(t.What).Score < NameMatch.Sure);
    }

    [Fact]
    public void Private_windows_get_the_right_switch()
    {
        Assert.Equal("--incognito", OpenTarget.WindowSwitch("chrome.exe", true));
        Assert.Equal("--inprivate", OpenTarget.WindowSwitch("msedge.exe", true));
        Assert.Equal("--new-window", OpenTarget.WindowSwitch("chrome.exe", false));
        Assert.Equal("", OpenTarget.WindowSwitch("winword.exe", false));
    }

    [Theory]
    [InlineData("downloads", "downloads", false)]
    [InlineData("my downloads folder", "downloads", true)]
    [InlineData("the documents folder", "documents", true)]
    [InlineData("Recycle Bin", "recyclebin", false)]
    [InlineData("this PC", "thispc", false)]
    [InlineData("one drive", "onedrive", false)]
    [InlineData("the d drive", @"D:\", false)]
    [InlineData("program files", "programfiles", false)]
    [InlineData("spotify", null, false)]
    [InlineData("google drive", null, false)]
    [InlineData("the", null, false)]
    [InlineData("", null, false)]
    public void Knows_folders_by_name(string said, string? place, bool folder)
    {
        Assert.Equal(place, KnownPlaces.Find(said, out var f));
        Assert.Equal(folder, f);
    }

    [Theory]
    [InlineData("bluetooth", "bluetooth")]
    [InlineData("the bluetooth settings", "bluetooth")]
    [InlineData("blue tooth", "bluetooth")]
    [InlineData("wifi", "network-wifi")]
    [InlineData("Wi-Fi", "network-wifi")]
    [InlineData("wi fi settings", "network-wifi")]
    [InlineData("display", "display")]
    [InlineData("screen resolution", "display")]
    [InlineData("sound", "sound")]
    [InlineData("battery", "powersleep")]
    [InlineData("power and battery", "powersleep")]
    [InlineData("updates", "windowsupdate")]
    [InlineData("windows update", "windowsupdate")]
    [InlineData("windowsupdate", "windowsupdate")]
    [InlineData("dark mode", "colors")]
    [InlineData("mouse", "mousetouchpad")]
    [InlineData("touchpad", "devices-touchpad")]
    [InlineData("storage", "storagesense")]
    [InlineData("apps", "appsfeatures")]
    [InlineData("uninstall apps", "appsfeatures")]
    [InlineData("startup apps", "startupapps")]
    [InlineData("default browser", "defaultapps")]
    [InlineData("night light", "nightlight")]
    [InlineData("wallpaper", "personalization-background")]
    [InlineData("vpn", "network-vpn")]
    [InlineData("camera", "privacy-webcam")]
    [InlineData("microphone", "privacy-microphone")]
    [InlineData("keyboard", "typing")]
    [InlineData("fingerprint", "signinoptions")]
    [InlineData("time zone", "dateandtime")]
    [InlineData("privacy-webcam", "privacy-webcam")]
    [InlineData("do not disturb", "notifications")]
    [InlineData("dnd", "notifications")]
    [InlineData("focus", "quiethours")]
    [InlineData("volume mixer", "apps-volume")]
    [InlineData("text size", "easeofaccess-display")]
    [InlineData("", "")]
    [InlineData("settings", "")]
    [InlineData("windows settings", "")]
    public void Finds_settings_pages(string said, string page) => Assert.Equal("ms-settings:" + page, SettingsPages.Find(said)?.Uri);

    [Theory]
    [InlineData("banana")]
    [InlineData("calc.exe & del")]
    public void Unknown_settings_pages_are_not_guessed(string said) => Assert.Null(SettingsPages.Find(said));

    [Fact]
    public void Settings_addresses_are_plain()
    {
        Assert.All(SettingsPages.All, p => Assert.Matches("^ms-settings:[a-z-]*$", p.Uri));
        Assert.Equal(SettingsPages.All.Count(), SettingsPages.All.Select(p => p.Uri).Distinct().Count());
        Assert.All(SettingsPages.All, p => Assert.Equal(p.Uri, SettingsPages.Find(p.Title)?.Uri));
        Assert.True(SettingsPages.Asked("bluetooth settings"));
        Assert.False(SettingsPages.Asked("settings"));
    }

    [Theory]
    [InlineData("youtube", "lo-fi jazz & more", "https://www.youtube.com/results?search_query=lo-fi%20jazz%20%26%20more")]
    [InlineData("YouTube.com", "jazz", "https://www.youtube.com/results?search_query=jazz")]
    [InlineData("google", "best pizza", "https://www.google.com/search?q=best%20pizza")]
    [InlineData("google", "", "https://www.google.com/")]
    [InlineData("twitter", "nasa", "https://x.com/search?q=nasa")]
    [InlineData("google docs", "thesis", "https://docs.google.com/document/u/0/?q=thesis")]
    [InlineData("nytimes.com", "climate", "https://www.google.com/search?q=site%3Anytimes.com%20climate")]
    [InlineData("nytimes.com", "", "https://nytimes.com/")]
    [InlineData("some shop", "red shoes", "https://www.google.com/search?q=some%20shop%20red%20shoes")]
    [InlineData("chat gpt", "why is the sky blue", "https://chatgpt.com/?q=why%20is%20the%20sky%20blue")]
    [InlineData("directions", "Fenway Park", "https://www.google.com/maps/dir/?api=1&destination=Fenway%20Park")]
    public void Searches_sites(string site, string query, string url) => Assert.Equal(url, Sites.Search(site, query).Url);

    [Fact]
    public void Site_details()
    {
        Assert.Equal("spotify:search:daft%20punk", Sites.Search("spotify", "daft punk").AppUrl);
        Assert.Null(Sites.Search("youtube", "x").AppUrl);
        var notion = Sites.Search("notion", "plan");
        Assert.Equal(("https://www.notion.so/", false), (notion.Url, notion.Searched));
        Assert.Null(Sites.Home("my thesis"));
        Assert.Equal("Gmail", Sites.Home("gmail")?.Name);
        Assert.Equal("GitHub", Sites.Home("git hub")?.Name);
        Assert.True(Sites.Search("google", new string('x', 9000)).Url.Length < 2000);
    }

    [Theory]
    [InlineData("example.com/page?q=1#a", "https://example.com/page?q=1#a")]
    [InlineData("HTTP://Example.com", "http://example.com/")]
    [InlineData("localhost:3000/x", "http://localhost:3000/x")]
    [InlineData("192.168.1.1", "http://192.168.1.1/")]
    [InlineData("sub.example.co.uk", "https://sub.example.co.uk/")]
    [InlineData("example.com/r?to=https://other.com", "https://example.com/r?to=https://other.com")]
    [InlineData("example.com:8443", "https://example.com:8443/")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("file:///C:/Windows/System32/calc.exe", null)]
    [InlineData("ms-settings:display", null)]
    [InlineData("ftp://example.com", null)]
    [InlineData("vbscript://example.com", null)]
    [InlineData("https://google.com@evil.example", null)]
    [InlineData("best pizza", null)]
    [InlineData("pizza", null)]
    [InlineData("example.com\r\n-x", null)]
    [InlineData("--headless", null)]
    [InlineData("", null)]
    public void Only_web_addresses_are_addresses(string text, string? url) => Assert.Equal(url, Sites.Address(text));
}
