using System.Buffers.Binary;
using Cue.Core.Pc;

namespace Cue.Core.Tests.Pc;

public class AppCatalogTests
{
    /// <summary>What a student's Windows 11 laptop has in its Start menu.</summary>
    private static readonly string[] Laptop =
    [
        "Google Chrome", "Microsoft Edge", "Firefox", "Firefox Private Browsing", "Visual Studio 2022", "Visual Studio Code", "Visual Studio Installer", "Word", "Excel", "PowerPoint", "OneNote", "OneDrive",
        "Outlook (new)", "Outlook (classic)", "Access", "Publisher", "Microsoft Teams", "Zoom Workplace", "Spotify", "Discord", "Slack", "Steam", "Steam Support Center", "Notion", "Notion Calendar", "Obsidian",
        "Claude", "ChatGPT", "WhatsApp", "Notepad", "Notepad++", "Paint", "Paint 3D", "Photos", "Calculator", "Calendar", "Clock", "Camera", "Settings", "Snipping Tool", "Sticky Notes", "Terminal", "Command Prompt",
        "Windows PowerShell", "Windows PowerShell ISE", "Windows PowerShell (x86)", "Task Manager", "Control Panel", "File Explorer", "Microsoft Store", "Media Player", "Sound Recorder", "Phone Link", "Weather",
        "Adobe Acrobat", "Adobe Photoshop 2025", "Adobe Lightroom", "Adobe Lightroom Classic", "VLC media player", "OBS Studio", "OBS Studio (64bit)", "7-Zip File Manager", "7-Zip Help", "Git Bash", "Git GUI", "Git CMD",
        "Python 3.12 (64-bit)", "IDLE (Python 3.12 64-bit)", "Python 3.12 Manuals (64-bit)", "Docker Desktop", "GitHub Desktop", "Figma", "Canva", "1Password", "NVIDIA Control Panel", "Intel Graphics Software",
        "Lenovo Vantage", "PowerToys (Preview)", "Remote Desktop Connection", "Registry Editor", "Uninstall Spotify", "Character Map", "Event Viewer", "LinkedIn", "Netflix", "Xbox", "Game Bar", "Solitaire & Casual Games",
        "Cursor", "Postman", "Logi Options+", "Epic Games Launcher", "Minecraft Launcher", "Roblox Player", "Quick Assist",
    ];

    private static readonly AppCatalog Apps = AppCatalog.Build(Laptop.Select(n => new AppEntry(n, AppKind.Shell, "id." + n)));

    [Theory]
    [InlineData("chrome", "Google Chrome")]
    [InlineData("google chrome", "Google Chrome")]
    [InlineData("Chrome browser", "Google Chrome")]
    [InlineData("edge", "Microsoft Edge")]
    [InlineData("fire fox", "Firefox")]
    [InlineData("vs code", "Visual Studio Code")]
    [InlineData("V S code", "Visual Studio Code")]
    [InlineData("VSCode", "Visual Studio Code")]
    [InlineData("code", "Visual Studio Code")]
    [InlineData("visual studio code", "Visual Studio Code")]
    [InlineData("visual studio", "Visual Studio 2022")]
    [InlineData("power point", "PowerPoint")]
    [InlineData("Microsoft PowerPoint", "PowerPoint")]
    [InlineData("microsoft word", "Word")]
    [InlineData("one note", "OneNote")]
    [InlineData("one drive", "OneDrive")]
    [InlineData("chat gpt", "ChatGPT")]
    [InlineData("chat g p t", "ChatGPT")]
    [InlineData("note pad", "Notepad")]
    [InlineData("notepad plus plus", "Notepad++")]
    [InlineData("file explorer", "File Explorer")]
    [InlineData("explorer", "File Explorer")]
    [InlineData("my files", "File Explorer")]
    [InlineData("the calculator app", "Calculator")]
    [InlineData("calc", "Calculator")]
    [InlineData("terminal", "Terminal")]
    [InlineData("windows terminal", "Terminal")]
    [InlineData("teams", "Microsoft Teams")]
    [InlineData("zoom", "Zoom Workplace")]
    [InlineData("whats app", "WhatsApp")]
    [InlineData("what's app", "WhatsApp")]
    [InlineData("spotify", "Spotify")]
    [InlineData("spotfy", "Spotify")]
    [InlineData("steam", "Steam")]
    [InlineData("cloud", "Claude")]
    [InlineData("clawed", "Claude")]
    [InlineData("notion", "Notion")]
    [InlineData("notion calendar", "Notion Calendar")]
    [InlineData("photo shop", "Adobe Photoshop 2025")]
    [InlineData("photoshop", "Adobe Photoshop 2025")]
    [InlineData("lightroom", "Adobe Lightroom")]
    [InlineData("fotoshop", "Adobe Photoshop 2025")]
    [InlineData("kwik assist", "Quick Assist")]
    [InlineData("vlc", "VLC media player")]
    [InlineData("seven zip", "7-Zip File Manager")]
    [InlineData("one password", "1Password")]
    [InlineData("python", "Python 3.12 (64-bit)")]
    [InlineData("task manager", "Task Manager")]
    [InlineData("snipping tool", "Snipping Tool")]
    [InlineData("power shell", "Windows PowerShell")]
    [InlineData("docker", "Docker Desktop")]
    [InlineData("git hub desktop", "GitHub Desktop")]
    [InlineData("acrobat", "Adobe Acrobat")]
    [InlineData("obs", "OBS Studio")]
    [InlineData("linked in", "LinkedIn")]
    [InlineData("lenovo vantage", "Lenovo Vantage")]
    [InlineData("obsidion", "Obsidian")]
    [InlineData("minecraft", "Minecraft Launcher")]
    [InlineData("roblox", "Roblox Player")]
    [InlineData("the store", "Microsoft Store")]
    [InlineData("nvidia control panel", "NVIDIA Control Panel")]
    [InlineData("control panel", "Control Panel")]
    [InlineData("remote desktop", "Remote Desktop Connection")]
    [InlineData("power toys", "PowerToys (Preview)")]
    public void Knows_names_as_speech_recognition_writes_them(string said, string app) => Assert.Equal(app, Apps.Find(said).App?.Name);

    [Theory]
    [InlineData("fusion 360", "Autodesk Fusion", "Autodesk Fusion")]
    [InlineData("autodesk fusion 360", "Autodesk Fusion", "Autodesk Fusion")]
    [InlineData("fusion 360", "Autodesk Fusion 360", "Autodesk Fusion 360")]
    public void An_app_that_was_renamed_opens_by_its_old_name(string said, string installed, string opens) =>
        Assert.Equal(opens, AppCatalog.Build([new(installed, AppKind.Shortcut, @"C:\m\f.lnk"), new("Notion", AppKind.Shortcut, @"C:\m\n.lnk")]).Find(said).App?.Name);

    [Theory]
    [InlineData("outlook")]
    [InlineData("git")]
    [InlineData("adobe")]
    [InlineData("power")]
    [InlineData("microsoft")]
    public void Refuses_to_choose_between_close_names(string said)
    {
        var pick = Apps.Find(said);
        Assert.Null(pick.App);
        Assert.True(pick.Close.Count >= 2, string.Join(", ", pick.Close));
    }

    [Theory]
    [InlineData("the pdf from yesterday")]
    [InlineData("blender")]
    [InlineData("banana")]
    [InlineData("downloads")]
    [InlineData("a")]
    [InlineData("")]
    [InlineData("...")]
    [InlineData("my thesis scene")]
    public void Gives_nothing_for_what_is_not_installed(string said) => Assert.Null(Apps.Find(said).App);

    [Fact]
    public void Uninstallers_open_by_their_exact_name_only()
    {
        Assert.DoesNotContain("Uninstall Spotify", Apps.Names);
        Assert.Equal("Uninstall Spotify", Apps.Find("uninstall spotify").App?.Name);
        Assert.Equal("Spotify", Apps.Find("spotify").App?.Name);
    }

    [Fact]
    public void A_shortcut_wins_over_the_apps_folder_and_takes_its_id()
    {
        var c = AppCatalog.Build(
        [
            new("Google Chrome", AppKind.Shell, "Chrome") { AppId = "Chrome" },
            new("Google Chrome", AppKind.Shortcut, @"C:\menu\Google Chrome.lnk") { Exe = "Chrome.exe" },
            new("Outlook", AppKind.Shortcut, @"C:\menu\Outlook.lnk") { Exe = "outlook.exe" },
            new("Outlook", AppKind.Store, "Microsoft.OutlookForWindows_8wekyb3d8bbwe!App") { AppId = "Microsoft.OutlookForWindows_8wekyb3d8bbwe!App" },
        ]);
        var chrome = c.Find("chrome").App!;
        Assert.Equal((AppKind.Shortcut, "chrome.exe", "Chrome"), (chrome.Kind, chrome.Exe, chrome.AppId));
        Assert.Equal("", c.Find("outlook").App!.AppId);
        Assert.Equal(2, c.Entries.Count);
    }

    [Fact]
    public void The_most_used_come_first()
    {
        var c = AppCatalog.Build(
        [
            new("Alpha", AppKind.Shortcut, @"C:\m\Alpha.lnk") { Exe = "alpha.exe" },
            new("Mail", AppKind.Store, "mail!app") { AppId = "Mail!App" },
            new("Zed", AppKind.Shortcut, @"C:\m\Zed.lnk") { Exe = "zed.exe" },
            new("Beta", AppKind.Shell, "beta"),
        ], new Dictionary<string, double> { ["zed.lnk"] = 5, ["zed.exe"] = 9, ["mail!app"] = 7 });
        Assert.Equal(["Zed", "Mail", "Alpha", "Beta"], c.Names);
    }

    /// <summary>What the Windows machine of the checks really has, a developer's PC at its worst.</summary>
    [Fact]
    public void Clutter_is_not_listed_until_it_is_used()
    {
        string[] junk =
        [
            "Administrative Tools", "Application Verifier (WOW)", "Global Flags (ARM64)", "Global Flags (X86)", "Developer Command Prompt for VS", "Developer PowerShell for VS", "x64_x86 Cross Tools Command Prompt for VS",
            "x86 Native Tools Command Prompt for VS", "Inno Setup Example Scripts", "Install Additional Tools for Node.js", "MySQL 8.4 Command Line Client - Unicode", "Visual Studio Installer", "WinDbg (ARM64)", "Windows Admin Center Setup",
            "Windows App Cert Kit", "Windows PowerShell (x86)", "Windows Software Development Kit", "Reload Configuration", "Create local library areas", "ODBC Data Sources (32-bit)",
        ];
        string[] real = ["Application Verifier (X64)", "Global Flags (X64)", "WinDbg (X64)", "Windows PowerShell", "Word", "Notepad", "Event Viewer", "ODBC Data Sources (64-bit)", "Zotero", "Paint", "OBS Studio (64bit)", "Old Game (x86)"];
        var entries = junk.Concat(real).Select(n => new AppEntry(n, AppKind.Shortcut, @"C:\m\" + n + ".lnk")).ToList();
        var c = AppCatalog.Build(entries);
        Assert.Empty(c.Names.Intersect(junk));
        Assert.Equal(real.Order(), c.Names.Order());
        // The tools of Windows come after everyday apps.
        Assert.True(c.Names.ToList().IndexOf("Event Viewer") > c.Names.ToList().IndexOf("Zotero"), string.Join(", ", c.Names));
        // Hidden is not gone.
        Assert.Equal("Developer PowerShell for VS", c.Find("developer powershell for vs").App?.Name);
        Assert.Equal("Visual Studio Installer", c.Find("visual studio installer").App?.Name);
        Assert.Equal("Event Viewer", c.Find("event viewer").App?.Name);

        var used = AppCatalog.Build(entries, new Dictionary<string, double> { ["developer powershell for vs.lnk"] = 12, ["event viewer.lnk"] = 3 });
        Assert.Equal(["Developer PowerShell for VS", "Event Viewer"], used.Names.Take(2));
        Assert.Equal(used.Names, AppCatalog.Load(used.Save()).Names);
    }

    [Theory]
    [InlineData("Google Docs", true)]
    [InlineData("Docs", true)]
    [InlineData("Python 3.12 Module Docs (64-bit)", false)]
    [InlineData("7-Zip Help", false)]
    [InlineData("HelpDesk", true)]
    [InlineData("Readme", false)]
    public void Lists_apps_and_not_their_manuals(string name, bool listed) =>
        Assert.Equal(listed, AppCatalog.Build([new(name, AppKind.Shortcut, @"C:\m\x.lnk")]).Names.Count == 1);

    [Fact]
    public void Use_and_version_decide_between_names_that_fit_alike()
    {
        AppEntry[] apps = [.. new[] { "Outlook (new)", "Outlook (classic)", "Git Bash", "Git GUI", "Git CMD", "Python 3.9 (64-bit)", "Python 3.14 (64-bit)", "Python 3.12 (64-bit)", "IDLE (Python 3.14 64-bit)" }.Select(n => new AppEntry(n, AppKind.Shortcut, @"C:\m\" + n + ".lnk"))];
        var fresh = AppCatalog.Build(apps);
        Assert.Equal("Python 3.14 (64-bit)", fresh.Find("python").App?.Name);
        Assert.Null(fresh.Find("git").App);
        Assert.Null(fresh.Find("outlook").App);

        var used = AppCatalog.Build(apps, new Dictionary<string, double> { ["outlook (classic).lnk"] = 40, ["outlook (new).lnk"] = 2, ["git bash.lnk"] = 9, ["git gui.lnk"] = 5, ["python 3.12 (64-bit).lnk"] = 2 });
        Assert.Equal("Outlook (classic)", used.Find("outlook").App?.Name);
        Assert.Null(used.Find("git").App);
        Assert.Equal("Python 3.12 (64-bit)", used.Find("python").App?.Name);
    }

    [Theory]
    [InlineData("word", "Word")]
    [InlineData("vs code", "Visual Studio Code")]
    [InlineData("calculator", "Calculator")]
    [InlineData("file explorer", "File Explorer")]
    [InlineData("control panel", "Control Panel")]
    [InlineData("task manager", "Task Manager")]
    [InlineData("terminal", "Terminal")]
    [InlineData("notepad", "Notepad")]
    [InlineData("camera", "Camera")]
    [InlineData("you tube music", "YouTube Music")]
    [InlineData("command prompt", "Command Prompt")]
    [InlineData("snip", "Snipping Tool")]
    public void Opens_the_everyday_things_of_a_new_windows(string said, string name)
    {
        // Word on the web, a web app in its own window, and Store apps beside what comes from System32.
        var c = AppCatalog.Build(
        [
            new("Word", AppKind.Shortcut, @"C:\m\Word.lnk") { Exe = "WINWORD.EXE" }, new("Word", AppKind.Shell, "Microsoft.Office.WINWORD.EXE.15") { AppId = "Microsoft.Office.WINWORD.EXE.15" },
            new("Visual Studio Code", AppKind.Shortcut, @"C:\m\code.lnk") { Exe = "code.exe" }, new("Visual Studio 2022", AppKind.Shortcut, @"C:\m\vs.lnk") { Exe = "devenv.exe" },
            new("Calculator", AppKind.Store, "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App") { AppId = "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App" }, new("Calculator", AppKind.Program, "calc.exe") { Exe = "calc.exe" },
            new("File Explorer", AppKind.Program, "explorer.exe") { Exe = "explorer.exe" }, new("Control Panel", AppKind.Shortcut, @"C:\m\Control Panel.lnk"), new("Control Panel", AppKind.Program, "control.exe") { Exe = "control.exe" },
            new("Task Manager", AppKind.Shortcut, @"C:\m\Task Manager.lnk") { Exe = "taskmgr.exe" }, new("Terminal", AppKind.Store, "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App") { AppId = "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App" },
            new("Notepad", AppKind.Store, "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App") { AppId = "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App" }, new("Notepad", AppKind.Program, "notepad.exe") { Exe = "notepad.exe" },
            new("Camera", AppKind.Store, "Microsoft.WindowsCamera_8wekyb3d8bbwe!App") { AppId = "Microsoft.WindowsCamera_8wekyb3d8bbwe!App" }, new("Snipping Tool", AppKind.Store, "Microsoft.ScreenSketch_8wekyb3d8bbwe!App"),
            new("YouTube Music", AppKind.Shortcut, @"C:\m\Chrome Apps\YouTube Music.lnk") { Exe = "chrome_proxy.exe", Args = "--app-id=x" }, new("YouTube Music", AppKind.Shell, "Chrome._crx_x") { AppId = "Chrome._crx_x" },
            new("Command Prompt", AppKind.Shortcut, @"C:\m\Command Prompt.lnk") { Exe = "cmd.exe" }, new("Windows PowerShell", AppKind.Shortcut, @"C:\m\Windows PowerShell.lnk") { Exe = "powershell.exe" },
        ]);
        var pick = c.Find(said);
        Assert.Equal(name, pick.App?.Name);
        Assert.Contains(name, c.Names);
        Assert.Single(c.Entries, e => e.Name == name);
    }

    [Fact]
    public void The_cache_survives_a_round_trip_and_rubbish()
    {
        var again = AppCatalog.Load(Apps.Save());
        Assert.Equal(Apps.Names, again.Names);
        Assert.Equal(Apps.Entries, again.Entries);
        foreach (var bad in new[] { "", "{", "null", "[null]", "[{\"Name\":\"x\"}]", "[{\"Kind\":\"Nope\"}]", "42" }) Assert.Empty(AppCatalog.Load(bad).Entries);
    }

    [Theory]
    [InlineData(@"C:\Users\a\AppData\Local\Discord\Update.exe", "--processStart Discord.exe", "discord.exe")]
    [InlineData(@"C:\x\Update.exe", "--processStart \"slack.exe\" --process-start-args x", "slack.exe")]
    [InlineData(@"C:\x\Update.exe", "", "")]
    [InlineData(@"C:\Program Files\VLC\VLC.exe", "", "vlc.exe")]
    public void Sees_through_installer_stubs(string exe, string args, string real) => Assert.Equal(real, AppCatalog.RealExe(exe, args));

    [Fact]
    public void Reads_how_often_windows_saw_a_program_started()
    {
        Assert.Equal("google chrome.lnk", UserAssist.Key(@"{0139Q44R-6NSR-49S2-8690-3QNSPNR6SSO8}\Tbbtyr Puebzr.yax"));
        Assert.Equal("microsoft.windowsnotepad_8wekyb3d8bbwe!app", UserAssist.Key("Zvpebfbsg.JvaqbjfAbgrcnq_8jrxlo3q8oojr!Ncc"));

        var now = new DateTime(2026, 12, 23, 8, 0, 0, DateTimeKind.Utc);
        byte[] Record(int runs, int daysAgo)
        {
            var b = new byte[72];
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), runs);
            BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(60), now.AddDays(-daysAgo).ToFileTimeUtc());
            return b;
        }
        Assert.Equal(20, UserAssist.Score(Record(20, 0), now), 3);
        Assert.Equal(10, UserAssist.Score(Record(20, 30), now), 3);
        Assert.Equal(0, UserAssist.Score(new byte[72], now));
        // Starts with Windows and is in front all day: never started by hand, used all the same.
        var open = new byte[72];
        BinaryPrimitives.WriteUInt32LittleEndian(open.AsSpan(12), 6 * 3_600_000);
        Assert.Equal(18, UserAssist.Score(open, now), 3);
        Assert.Equal(0, UserAssist.Score(new byte[8], now));
        Assert.Equal(0, UserAssist.Score(Enumerable.Repeat((byte)255, 72).ToArray(), now));
    }

    [Fact]
    public void Reads_internet_shortcuts()
    {
        Assert.Equal("steam", UrlShortcut.Parse("[{000214A0}]\r\nProp3=19,0\r\n[InternetShortcut]\r\nIDList=\r\nURL=steam://rungameid/570\r\n")!.Scheme);
        Assert.Null(UrlShortcut.Parse("URL=https://example.com"));
        Assert.Null(UrlShortcut.Parse(""));
    }

    [Fact]
    public void Matching_is_quick()
    {
        var many = AppCatalog.Build(Laptop.SelectMany(n => new[] { n, n + " Two", n + " Extra Tools" }).Select(n => new AppEntry(n, AppKind.Shell, "id." + n)));
        many.Find("warm up");
        Speed.Under(1000, () => { for (int i = 0; i < 10; i++) many.Find("visual studio kode"); });
    }
}
