namespace Cue.Core.Pc;

public sealed record SettingsPage(string Uri, string Title);

/// <summary>The pages of Windows Settings by the words people use for them.</summary>
public static class SettingsPages
{
    /// <summary>Address after "ms-settings:", title, other names.</summary>
    private static readonly (string Id, string Title, string[] Also)[] Table =
    [
        ("", "Settings", ["home"]),
        // Bluetooth and devices
        ("bluetooth", "Bluetooth", ["blue tooth", "pair a device", "pairing", "headphones", "add a device", "bluetooth and devices"]),
        ("connecteddevices", "Devices", ["connected devices", "bluetooth devices"]),
        ("printers", "Printers and scanners", ["printer", "scanner", "print"]),
        ("mousetouchpad", "Mouse", ["mouse speed", "pointer speed", "cursor speed", "scroll wheel", "mouse pointer speed"]),
        ("devices-touchpad", "Touchpad", ["track pad", "gestures", "touch pad"]),
        ("pen", "Pen and Windows Ink", ["stylus", "ink", "digital pen"]),
        ("autoplay", "AutoPlay", ["usb autoplay"]),
        ("usb", "USB", ["usb devices"]),
        ("mobile-devices", "Mobile devices", ["phone link", "your phone", "phone"]),
        // Network
        ("network-wifi", "Wi-Fi", ["wifi", "wireless", "wi fi network", "wifi networks", "wlan"]),
        ("network-status", "Network and internet", ["network", "internet", "network status", "connection"]),
        ("network-ethernet", "Ethernet", ["wired network", "lan", "ip address"]),
        ("network-vpn", "VPN", ["v p n"]),
        ("network-airplanemode", "Airplane mode", ["flight mode", "aeroplane mode"]),
        ("network-mobilehotspot", "Mobile hotspot", ["hotspot", "tethering", "share wifi"]),
        ("network-proxy", "Proxy", ["proxy server"]),
        ("datausage", "Data usage", ["data limit", "metered connection"]),
        // System
        ("display", "Display", ["screen", "monitor", "monitors", "resolution", "screen resolution", "brightness", "scaling", "scale", "second screen", "external display", "refresh rate", "hdr"]),
        ("nightlight", "Night light", ["blue light", "night mode", "warm screen"]),
        ("sound", "Sound", ["audio", "volume", "speakers", "speaker", "output device", "microphone volume", "sound output", "audio output"]),
        ("apps-volume", "Volume mixer", ["app volume", "sound mixer", "mixer"]),
        // The switch for do not disturb is on this page. The address "quiethours" opens the page Focus since Windows 11, which has none.
        ("notifications", "Notifications", ["alerts", "notification", "banners", "do not disturb", "dnd"]),
        ("quiethours", "Focus", ["focus assist", "quiet hours", "focus sessions"]),
        ("powersleep", "Power and battery", ["power", "battery", "sleep", "screen timeout", "power mode", "battery saver", "battery usage", "energy saver", "power saver", "power and sleep"]),
        ("storagesense", "Storage", ["disk space", "disk", "hard drive", "free space", "storage sense", "clean up", "drive space", "disc space"]),
        ("multitasking", "Multitasking", ["snap windows", "snapping", "virtual desktops", "alt tab", "snap"]),
        ("project", "Projecting to this PC", ["projection", "wireless display", "cast", "miracast"]),
        ("remotedesktop", "Remote Desktop", ["remote access", "rdp"]),
        ("clipboard", "Clipboard", ["clipboard history", "copy paste"]),
        ("crossdevice", "Nearby sharing", ["nearby share", "share across devices", "shared experiences"]),
        ("optionalfeatures", "Optional features", ["windows features"]),
        ("about", "About this PC", ["about", "system info", "system information", "pc name", "computer name", "specs", "device specifications", "windows version", "ram"]),
        ("troubleshoot", "Troubleshoot", ["troubleshooting", "troubleshooter", "fix problems"]),
        ("recovery", "Recovery", ["reset this pc", "reset pc", "factory reset", "advanced startup"]),
        ("activation", "Activation", ["product key", "activate windows", "licence", "license"]),
        ("developers", "For developers", ["developer mode", "developer", "dev mode"]),
        // Personalisation
        ("personalization", "Personalization", ["personalisation", "appearance", "customize", "look"]),
        ("personalization-background", "Background", ["wallpaper", "desktop background", "desktop picture"]),
        ("colors", "Colors", ["colours", "dark mode", "light mode", "darkmode", "theme color", "accent color", "accent colour", "transparency", "color", "colour", "dark theme"]),
        ("themes", "Themes", ["theme", "desktop icons", "sound scheme"]),
        ("lockscreen", "Lock screen", ["lock", "screen saver", "screensaver"]),
        ("personalization-start", "Start", ["start menu"]),
        ("taskbar", "Taskbar", ["task bar", "system tray", "tray icons", "widgets"]),
        ("fonts", "Fonts", ["font"]),
        // Apps
        ("appsfeatures", "Installed apps", ["apps", "applications", "programs", "uninstall", "uninstall apps", "remove apps", "apps and features", "add or remove programs", "installed programs"]),
        ("defaultapps", "Default apps", ["default browser", "default programs", "file associations", "defaults"]),
        ("startupapps", "Startup apps", ["startup", "autostart", "apps at startup", "startup programs", "start up", "start up apps"]),
        ("videoplayback", "Video playback", ["video"]),
        // Accounts
        ("yourinfo", "Your info", ["account", "accounts", "my account", "profile picture", "microsoft account", "user account"]),
        ("emailandaccounts", "Email and accounts", ["email", "email accounts", "mail accounts"]),
        ("signinoptions", "Sign-in options", ["password", "pin", "fingerprint", "face recognition", "windows hello", "sign in", "login", "passkeys", "log in"]),
        ("otherusers", "Other users", ["add user", "users", "family", "guest account"]),
        ("workplace", "Access work or school", ["work account", "school account", "work or school"]),
        ("backup", "Windows Backup", ["back up", "sync settings", "onedrive backup", "sync"]),
        // Time and language
        ("dateandtime", "Date and time", ["time", "date", "clock", "time zone", "timezone"]),
        ("regionlanguage", "Language and region", ["language", "region", "keyboard layout", "languages", "keyboard language", "display language"]),
        ("typing", "Typing", ["keyboard", "autocorrect", "text suggestions", "spell check"]),
        ("speech", "Speech", ["voice", "text to speech", "speech language"]),
        // Gaming
        ("gaming-gamebar", "Game Bar", ["xbox game bar", "gaming"]),
        ("gaming-gamemode", "Game Mode", ["games"]),
        ("gaming-gamedvr", "Captures", ["game capture", "screen recording", "game clips"]),
        // Accessibility
        ("easeofaccess", "Accessibility", ["ease of access"]),
        ("easeofaccess-display", "Text size", ["font size", "bigger text", "larger text", "make text bigger"]),
        ("easeofaccess-visualeffects", "Visual effects", ["animations", "animation effects", "scrollbars", "scroll bars"]),
        ("easeofaccess-mousepointer", "Mouse pointer and touch", ["cursor size", "pointer size", "mouse pointer", "cursor", "cursor color"]),
        ("easeofaccess-cursor", "Text cursor", ["text cursor indicator"]),
        ("easeofaccess-magnifier", "Magnifier", ["zoom", "screen magnifier"]),
        ("easeofaccess-colorfilter", "Color filters", ["colour filters", "colorblind", "colour blind", "color blind", "grayscale", "greyscale"]),
        ("easeofaccess-highcontrast", "Contrast themes", ["high contrast", "contrast"]),
        ("easeofaccess-narrator", "Narrator", ["screen reader"]),
        ("easeofaccess-audio", "Audio accessibility", ["mono audio"]),
        ("easeofaccess-closedcaptioning", "Captions", ["subtitles", "live captions", "closed captions"]),
        ("easeofaccess-speechrecognition", "Speech accessibility", ["voice access", "voice typing", "dictation"]),
        ("easeofaccess-keyboard", "Keyboard accessibility", ["sticky keys", "filter keys", "on screen keyboard", "print screen key"]),
        // Privacy, security and updates
        ("privacy", "Privacy and security", ["security", "permissions", "app permissions"]),
        ("windowsdefender", "Windows Security", ["defender", "antivirus", "virus protection", "firewall", "windows defender", "virus"]),
        ("findmydevice", "Find my device", ["find my laptop", "find my pc"]),
        ("deviceencryption", "Device encryption", ["bitlocker", "encryption"]),
        ("privacy-webcam", "Camera privacy", ["camera", "webcam", "camera access", "camera permissions"]),
        ("privacy-microphone", "Microphone privacy", ["microphone", "mic", "microphone access", "mic access", "microphone permissions"]),
        ("privacy-location", "Location", ["location services", "gps", "location access"]),
        ("windowsupdate", "Windows Update", ["update", "updates", "check for updates", "software update"]),
        ("windowsupdate-history", "Update history", ["installed updates"]),
        ("windowsinsider", "Windows Insider Program", ["insider", "insider program"]),
    ];

    private static readonly HashSet<string> Extra = ["settings", "setting", "page", "options", "preferences", "menu"];

    public static IEnumerable<SettingsPage> All => Table.Select(Page);
    private static SettingsPage Page((string Id, string Title, string[] Also) t) => new("ms-settings:" + t.Id, t.Title);

    /// <summary>The page for "bluetooth", "the wifi settings", "ms-settings:display"... or null when none clearly fits.</summary>
    public static SettingsPage? Find(string said)
    {
        var text = said.Trim();
        foreach (var prefix in new[] { "ms-settings:", "settings:" })
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) text = text[prefix.Length..].Trim();
        foreach (var t in Table) if (t.Id.Equals(text, StringComparison.OrdinalIgnoreCase)) return Page(t);
        var words = Words.Split(text);
        while (words.Count > 1 && words[0] is ("the" or "my")) words.RemoveAt(0);
        while (words.Count > 0 && Extra.Contains(words[^1])) words.RemoveAt(words.Count - 1);
        if (words.All(w => w is "windows" or "system" or "pc" or "computer" or "all" or "main")) return Page(Table[0]);
        var ranked = NameMatch.Rank(string.Join(' ', words), Table, t => t.Also.Append(t.Title), NameMatch.Good);
        return NameMatch.Pick(ranked, 0.78) is { } hit ? Page(hit.Item) : null;
    }

    /// <summary>True for "bluetooth settings" and the like, where "settings" was said, so an app of that name is second choice.</summary>
    public static bool Asked(string said)
    {
        var words = Words.Split(said);
        return words.Count > 1 && words[^1] is "settings" or "setting";
    }
}
