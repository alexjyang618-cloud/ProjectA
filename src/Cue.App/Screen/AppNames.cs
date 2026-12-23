// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using Cue.Core;

namespace Cue.App.Screen;

/// <summary>The name people use for a program, and what kind of program it is.</summary>
internal static class AppNames
{
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome.exe"] = "Chrome", ["msedge.exe"] = "Edge", ["firefox.exe"] = "Firefox", ["brave.exe"] = "Brave", ["arc.exe"] = "Arc",
        ["opera.exe"] = "Opera", ["vivaldi.exe"] = "Vivaldi", ["explorer.exe"] = "File Explorer", ["notepad.exe"] = "Notepad",
        ["winword.exe"] = "Word", ["excel.exe"] = "Excel", ["powerpnt.exe"] = "PowerPoint", ["outlook.exe"] = "Outlook", ["olk.exe"] = "Outlook",
        ["onenote.exe"] = "OneNote", ["ms-teams.exe"] = "Teams", ["teams.exe"] = "Teams", ["code.exe"] = "VS Code", ["cursor.exe"] = "Cursor",
        ["windowsterminal.exe"] = "Terminal", ["cmd.exe"] = "Command Prompt", ["powershell.exe"] = "PowerShell", ["pwsh.exe"] = "PowerShell",
        ["taskmgr.exe"] = "Task Manager", ["mspaint.exe"] = "Paint", ["snippingtool.exe"] = "Snipping Tool", ["spotify.exe"] = "Spotify",
        ["discord.exe"] = "Discord", ["slack.exe"] = "Slack", ["notion.exe"] = "Notion", ["obsidian.exe"] = "Obsidian", ["zoom.exe"] = "Zoom",
        ["whatsapp.exe"] = "WhatsApp", ["steam.exe"] = "Steam", ["steamwebhelper.exe"] = "Steam", ["claude.exe"] = "Claude", ["mmc.exe"] = "Management Console",
        ["systemsettings.exe"] = "Settings", ["calculatorapp.exe"] = "Calculator", ["photos.exe"] = "Photos", ["acrobat.exe"] = "Acrobat",
        ["acrord32.exe"] = "Acrobat Reader", ["vlc.exe"] = "VLC", ["idea64.exe"] = "IntelliJ IDEA", ["devenv.exe"] = "Visual Studio",
        ["startmenuexperiencehost.exe"] = "Start menu", ["searchhost.exe"] = "Windows Search", ["searchapp.exe"] = "Windows Search",
        ["shellexperiencehost.exe"] = "Notifications", ["shellhost.exe"] = "Quick Settings", ["lockapp.exe"] = "Lock screen",
    };

    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "arc.exe", "opera.exe", "vivaldi.exe", "chromium.exe", "zen.exe", "librewolf.exe",
        "waterfox.exe", "comet.exe", "dia.exe", "thorium.exe", "floorp.exe", "duckduckgo.exe",
    };

    /// <summary>Programs whose windows are never put in a picture, and whose field values and text are never read.</summary>
    private static readonly HashSet<string> Secret = new(StringComparer.OrdinalIgnoreCase)
    {
        "1password.exe", "bitwarden.exe", "keepass.exe", "keepassxc.exe", "keepassxc-proxy.exe", "lastpass.exe", "lastapp.exe", "dashlane.exe",
        "enpass.exe", "nordpass.exe", "keeperpasswordmanager.exe", "roboform.exe", "robotaskbaricon.exe", "proton pass.exe", "protonpass.exe",
        "authy desktop.exe", "ente auth.exe", "stickypassword.exe", "passwarden.exe", "buttercup.exe", "padloc.exe", "zoho vault.exe",
        "credentialuibroker.exe", "consent.exe", "logonui.exe", "keepassx.exe", "avirapasswordmanager.exe", "rememBear.exe",
    };

    public static bool IsKnown(string exe) => Known.ContainsKey(exe);
    public static bool IsBrowser(string exe) => Browsers.Contains(exe);
    public static bool IsSecret(string exe) => Secret.Contains(exe);

    /// <summary>The browser's own list of saved passwords. The title is enough to tell, and a wrong hit only costs one picture.</summary>
    public static bool IsSecretPage(string exe, string title, string? url) => IsBrowser(exe)
        && (title.Contains("Password Manager", StringComparison.OrdinalIgnoreCase)
            || url is not null && (url.Contains("://password-manager", StringComparison.OrdinalIgnoreCase) || url.Contains("wallet/passwords", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("about:logins", StringComparison.OrdinalIgnoreCase)));

    private static readonly ConcurrentDictionary<string, string> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The friendly name for a program file. A program Cue has not met yet needs a look into the file, which a slow disk
    /// can hold up, so with <paramref name="wait"/> off the file name stands in and the real name is ready next time.
    /// </summary>
    public static string Of(string? path, bool wait)
    {
        if (string.IsNullOrEmpty(path)) return "App";
        var exe = Path.GetFileName(path);
        if (Known.TryGetValue(exe, out var known)) return known;
        if (Cache.TryGetValue(path, out var cached)) return cached;
        var lookup = Task.Run(() => Cache[path] = FromFile(path));
        if (wait) try { if (lookup.Wait(120)) return lookup.Result; } catch (AggregateException) { }
        return Tidy(Path.GetFileNameWithoutExtension(path));
    }

    private static string FromFile(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            foreach (var name in new[] { info.FileDescription, info.ProductName })
                if (name?.Trim() is { Length: > 1 and <= 40 } good && !good.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return good;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Log.Error("app name", e); }
        return Tidy(Path.GetFileNameWithoutExtension(path));
    }

    private static string Tidy(string name) => name.Length == 0 ? "App" : char.ToUpperInvariant(name[0]) + name[1..];
}
