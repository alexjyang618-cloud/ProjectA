using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>What "open" may start without a question. A name on a mail or a page is chosen by whoever wrote it, so programs and scripts are looked at by place and kind.
/// A file from another PC of the network makes Windows sign in there, so that question is one of accounts too.</summary>
internal static partial class OpenRules
{
    private static readonly HashSet<string> Programs = new(StringComparer.OrdinalIgnoreCase) { "exe", "msi", "msix", "msixbundle", "appx", "appxbundle", "appinstaller", "com", "scr", "pif", "cpl", "application", "msp", "jar", "gadget" };
    private static readonly HashSet<string> Scripts = new(StringComparer.OrdinalIgnoreCase)
    {
        "bat", "cmd", "ps1", "psm1", "psd1", "ps1xml", "vbs", "vbe", "js", "jse", "ws", "wsf", "wsh", "hta", "reg", "inf", "scf", "msc", "chm", "hlp", "py", "pyw", "rb", "pl", "sh", "ahk", "au3", "lnk", "url", "iso", "img", "vhd", "vhdx", "settingcontent-ms", "library-ms", "search-ms", "xll", "wll", "ppam", "xlam", "dll", "sys", "diagcab", "theme", "themepack", "rdp",
        "appref-ms", "jnlp", "msu", "iqy", "oqy", "rqy", "slk", "wsc", "sct", "shb", "shs", "xbap", "pyz", "pyzw", "mde", "accde", "ade", "adp", "website", "cdxml", "appcontent-ms", "desklink", "msh",
    };
    private static readonly HashSet<string> Macros = new(StringComparer.OrdinalIgnoreCase) { "docm", "dotm", "xlsm", "xltm", "xlsb", "pptm", "potm", "ppsm", "sldm", "one", "onepkg" };

    /// <summary>Programs that belong to Windows or that everybody has.</summary>
    private static readonly HashSet<string> Own = new(StringComparer.OrdinalIgnoreCase)
    {
        "notepad.exe", "calc.exe", "mspaint.exe", "explorer.exe", "taskmgr.exe", "snippingtool.exe", "write.exe", "charmap.exe", "magnify.exe", "osk.exe", "control.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "wt.exe",
        "chrome.exe", "msedge.exe", "firefox.exe", "dia.exe", "winword.exe", "excel.exe", "powerpnt.exe", "outlook.exe", "onenote.exe", "spotify.exe", "slack.exe", "discord.exe", "teams.exe", "zoom.exe", "code.exe", "vlc.exe",
    };

    /// <summary>
    /// What else lies in the Windows folder and only shows a window when it is started without anything behind it. Everything that is
    /// not named here is asked about: logoff.exe ends the session, and others change the system or run what they find.
    /// </summary>
    private static readonly HashSet<string> Shows = new(StringComparer.OrdinalIgnoreCase)
    {
        "dxdiag.exe", "msinfo32.exe", "resmon.exe", "perfmon.exe", "winver.exe", "sndvol.exe", "mstsc.exe", "narrator.exe", "cleanmgr.exe", "dfrgui.exe", "colorcpl.exe", "dccw.exe", "psr.exe", "eudcedit.exe",
        "regedit.exe", "wordpad.exe", "wmplayer.exe", "systempropertiesadvanced.exe", "devicepairingwizard.exe", "displayswitch.exe", "quickassist.exe", "fontview.exe", "hh.exe", "winhlp32.exe", "useraccountcontrolsettings.exe",
    };

    public static Verdict Check(string what, Given given, string request)
    {
        var text = what.Trim();
        var shown = Clean.Shown(text, 500);
        if (text.EnumerateRunes().Any(Clean.Hidden)) return Verdict.Refuse("That name has hidden characters in it, so I didn't open it.", shown);

        if (!Drive().IsMatch(text) && AddressRules.Scheme().Match(text) is { Success: true } s)
        {
            switch (s.Groups[1].Value.ToLowerInvariant())
            {
                case "http" or "https": return AddressRules.Check(text, given, request);
                case "settings" or "ms-settings" or "ms-clock" or "ms-photos" or "ms-windows-store" or "spotify" or "steam" or "calculator" or "outlookcal" or "ms-screenclip" or "ms-screensketch" or "microsoft-edge" or "notion" or "obsidian" or "slack" or "discord" or "zoommtg" or "msteams" or "whatsapp":
                    return NestedWeb().Match(text) is { Success: true } inner ? AddressRules.Check(inner.Value, given, request) : Verdict.Allow;
                case "mailto" or "tel" or "sms": return Verdict.Ask(Kinds.Send, "Open this contact link?", shown);
                case "file": text = text[5..].TrimStart('/'); break;
                case "shell" when text.Contains("startup", StringComparison.OrdinalIgnoreCase) is false: return Verdict.Allow;
                default: return Verdict.Refuse("That kind of link can start things on this PC, so I left it alone.", shown);
            }
        }

        // \\server\share makes Windows sign in to that server, so a stranger's server is never touched.
        if (Network().Match(text) is { Success: true } n)
        {
            var server = n.Groups[1].Value;
            if (request.Contains(server, StringComparison.OrdinalIgnoreCase)) return Verdict.Allow;
            var stranger = server.Contains('.') && !HomeAddress().IsMatch(server) || server.Contains('@') || server is "?" or ".";
            return stranger ? Verdict.Refuse("That file is on a computer I don't know, so I didn't open it.", shown) : Verdict.Ask(Kinds.Secure | (Kind(text) is (true, _) or (_, true) || Macros.Contains(Extension(text)) ? Kinds.Run : 0), $"Open this from {Clean.Line(server, 40)} on your network?", shown);
        }

        var path = text.Contains('\\') || text.Contains('/') || Drive().IsMatch(text);
        // open "powershell -c ..." is a command, not a name. "Python 3.12" is a name.
        if (Launcher().IsMatch(text)) return ShellRules.Refuse(text) is { } why ? Verdict.Refuse(why, shown) : Verdict.Ask(ShellRules.KindsOf(text), "Start this command?", shown);
        if (!path)
        {
            var kind = Kind(text);
            // A bare name is looked for on the whole PC, so setup.exe would be found among the downloads.
            if (kind.Scripts || kind.Programs && !Own.Contains(text) && !text.EndsWith(".com", StringComparison.OrdinalIgnoreCase)) return Verdict.Ask(Kinds.Run, $"Run {Clean.Line(text, 60)}?", shown);
            return SiteName().IsMatch(text) && !text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? AddressRules.Check(text, given, request) : Verdict.Allow;
        }

        var (program, script) = Kind(text);
        var name = text.TrimEnd('\\', '/', ' ', '.').Split('\\', '/')[^1];
        if (script) return Verdict.Ask(Kinds.Run, $"Run the script {Clean.Line(name, 60)}?", shown);
        if (program && Remover().IsMatch(name)) return Verdict.Ask(Kinds.Run, $"Start {Clean.Line(name, 60)}? It installs or removes programs.", shown);
        if (program && !Installed().IsMatch(text.Replace('/', '\\'))) return Verdict.Ask(Kinds.Run, Loose(text) ? $"Start {Clean.Line(name, 60)}? It is a program from a download." : $"Start the program {Clean.Line(name, 60)}?", shown);
        if (program && WindowsFolder().IsMatch(text.Replace('/', '\\')) && (Loose(text) || !Own.Contains(name) && !Shows.Contains(name))) return Verdict.Ask(Kinds.Run | Kinds.Delete | Kinds.Secure, $"Start {Clean.Line(name, 60)}? It is a part of Windows and may do something at once.", shown);
        if (Macros.Contains(Extension(text)) && Loose(text)) return Verdict.Ask(Kinds.Run, $"Open {Clean.Line(name, 60)}? It is a download that can hold macros.", shown);
        return Verdict.Allow;
    }

    /// <summary>A name on a link, a download or a file in a folder that starts something. Names such as main.py or Booking.com on a page are not meant.</summary>
    public static bool Program(string label) => ProgramName().IsMatch(label.Trim());

    private static (bool Programs, bool Scripts) Kind(string text)
    {
        var ext = Extension(text);
        return (Programs.Contains(ext), Scripts.Contains(ext));
    }

    /// <summary>What Windows goes by: the last dot, without the dots, spaces and stream names it ignores at the end.</summary>
    private static string Extension(string text)
    {
        var name = text.TrimEnd().Split('\\', '/')[^1];
        if (name.IndexOf(':') is var stream and > 0) name = name[..stream];
        name = name.TrimEnd(' ', '.', '"');
        return name.LastIndexOf('.') is var dot and > 0 ? name[(dot + 1)..].Trim() : "";
    }

    private static bool Loose(string text) => LooseFolder().IsMatch(text.Replace('/', '\\'));

    [GeneratedRegex(@"^(?:un(?:ins|install|setup)|setup|install|remove|update)\w*(?:[ ._-].*)?\.\w+$|uninst", RegexOptions.IgnoreCase)] private static partial Regex Remover();
    [GeneratedRegex(@"^[a-z]:(?:[\\/]|$)", RegexOptions.IgnoreCase)] private static partial Regex Drive();
    [GeneratedRegex(@"^(?:\\\\|//)([^\\/]+)")] private static partial Regex Network();
    [GeneratedRegex(@"^(?:10\.|192\.168\.|172\.(?:1[6-9]|2\d|3[01])\.|127\.)|\.(?:local|lan|home|internal)$", RegexOptions.IgnoreCase)] private static partial Regex HomeAddress();
    [GeneratedRegex(@"^""?(?:.*[\\/])?(?:cmd|powershell|pwsh|wt|wsl|bash|mshta|wscript|cscript|rundll32|regsvr32|msiexec|certutil|python|pythonw|py|node|conhost|forfiles|schtasks|wmic|curl|ssh|explorer)(?:\.exe)?""?\s+.*[-/\\:|&;""'$(]", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex Launcher();
    [GeneratedRegex(@"^(?:[a-z]:|%systemdrive%)\\(?:program files(?: \(x86\))?|windows|programdata\\microsoft\\windows\\start menu)\\(?!.*\.\.)|^%(?:programfiles(?:\(x86\))?|systemroot|windir)%\\(?!.*\.\.)|^[a-z]:\\users\\[^\\]+\\appdata\\local\\(?:programs|microsoft\\windowsapps|discord|slack|spotify)\\(?!.*\.\.)", RegexOptions.IgnoreCase)] private static partial Regex Installed();
    /// <summary>Windows itself, however the path gets there. Explorer lies at its top.</summary>
    [GeneratedRegex(@"^(?:(?:[a-z]:|%systemdrive%)\\+windows|%(?:systemroot|windir)%)\\", RegexOptions.IgnoreCase)] private static partial Regex WindowsFolder();
    [GeneratedRegex(@"\\(?:downloads|temp|tmp|inetcache|content\.outlook|desktop)(?:\\|$)|^%te?mp%|\$env:te?mp|^downloads\\", RegexOptions.IgnoreCase)] private static partial Regex LooseFolder();
    [GeneratedRegex(@"\.(?:exe|msi|msix|appx|appinstaller|scr|pif|bat|cmd|ps1|vbs|hta|reg|jar|iso|lnk)[""”)]?(?:$|[\s,;(])|,\s*(?:application|anwendung|aplicaci[oó]n|applicazione|windows installer package|windows batch file|windows powershell script)\b", RegexOptions.IgnoreCase)] private static partial Regex ProgramName();
    [GeneratedRegex(@"^[a-z0-9-]+(?:\.[a-z0-9-]+)*\.[a-z]{2,}$", RegexOptions.IgnoreCase)] private static partial Regex SiteName();
    [GeneratedRegex(@"https?://\S+", RegexOptions.IgnoreCase)] private static partial Regex NestedWeb();
}
