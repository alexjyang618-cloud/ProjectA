namespace Cue.Core.Pc;

/// <summary>
/// Browsers that Windows installs as a package, like apps from its Store. Their program lies in a folder nobody may list, and for
/// "what opens web pages" Windows names a helper of its own. The app id says which browser it is, and an alias in the owner's
/// WindowsApps folder starts it with everything a normal program understands.
/// </summary>
public static class PackagedBrowsers
{
    private static readonly (string Package, string Exe)[] Known =
    [
        ("TheBrowserCompany.Dia", "dia.exe"), ("TheBrowserCompany.Arc", "arc.exe"), ("Mozilla.Firefox", "firefox.exe"), ("Mozilla.MozillaFirefox", "firefox.exe"),
        ("BraveSoftware.BraveBrowser", "brave.exe"), ("OperaSoftwareAS.OperaStable", "opera.exe"), ("DuckDuckGo.DesktopBrowser", "duckduckgo.exe"),
    ];

    /// <summary>"dia.exe" for "TheBrowserCompany.Dia_ttt1ap7aakyb4!Dia", or null.</summary>
    public static string? ExeOf(string appId)
    {
        var end = appId.IndexOf('_');
        return end <= 0 ? null : Known.FirstOrDefault(k => k.Package.Equals(appId[..end], StringComparison.OrdinalIgnoreCase)).Exe;
    }

    /// <summary>Windows' own helpers. They are named instead of the app when a package opens the address.</summary>
    public static bool Helper(string exe) => exe.Length == 0 || exe.ToLowerInvariant() is "launchwinapp.exe" or "openwith.exe" or "applicationframehost.exe" or "rundll32.exe" or "explorer.exe";
}
