using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace Cue.App.Staging;

/// <summary>What browsers built on Chromium keep on this PC: their profiles, and whether they bring back the last windows by themselves.</summary>
internal static class BrowserFiles
{
    /// <summary>The folder with all profiles, or null.</summary>
    public static string? Root(string exe)
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var root = exe switch
        {
            "chrome.exe" => Path.Combine(local, @"Google\Chrome\User Data"),
            "msedge.exe" => Path.Combine(local, @"Microsoft\Edge\User Data"),
            "brave.exe" => Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data"),
            "vivaldi.exe" => Path.Combine(local, @"Vivaldi\User Data"),
            "chromium.exe" => Path.Combine(local, @"Chromium\User Data"),
            // Installed as a package, so its files lie in the package's own copy of the folder.
            "dia.exe" => Packaged(local, "TheBrowserCompany.Dia", "Dia"),
            "arc.exe" => Packaged(local, "TheBrowserCompany.Arc", "Arc"),
            "opera.exe" => Path.Combine(roaming, @"Opera Software\Opera Stable"),
            _ => "",
        };
        return root.Length > 0 && Directory.Exists(root) ? root : null;
    }

    /// <summary>The first folder that holds a list of visited pages: in the package's copy of AppData, or where a normal program would keep it.</summary>
    private static string Packaged(string local, string package, string name)
    {
        try
        {
            var homes = Directory.EnumerateDirectories(Path.Combine(local, "Packages"), package + "_*").Take(4).SelectMany(p => new[] { Path.Combine(p, "LocalCache", "Local"), Path.Combine(p, "LocalState") }).Append(local);
            var all = homes.SelectMany(h => new[] { Path.Combine(h, name, "User Data"), Path.Combine(h, "TheBrowserCompany", name, "User Data"), Path.Combine(h, "The Browser Company", name, "User Data") }).Where(Directory.Exists).ToList();
            return all.FirstOrDefault(r => new[] { r }.Concat(Directory.EnumerateDirectories(r)).Any(d => File.Exists(Path.Combine(d, "History")))) ?? all.FirstOrDefault() ?? "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>Firefox' profiles, from its installer and from the Store. Each has its list of visited pages in "places.sqlite".</summary>
    public static IReadOnlyList<string> FirefoxProfiles()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        try
        {
            var packages = Path.Combine(local, "Packages");
            var store = Directory.Exists(packages) ? Directory.EnumerateDirectories(packages, "Mozilla.*").Take(4).Select(p => Path.Combine(p, "LocalCache", "Roaming")) : [];
            return [.. store.Prepend(roaming).Select(r => Path.Combine(r, "Mozilla", "Firefox", "Profiles")).Where(Directory.Exists).SelectMany(Directory.EnumerateDirectories).Take(40)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>
    /// The profile a window belongs to, as its folder's name: "Profile 1". The browser groups windows on the taskbar by it:
    /// "Chrome.UserData.Profile1", and just "Chrome" for the first one. Empty when there is only one, so nothing has to be said.
    /// </summary>
    public static string Profile(string exe, string aumid)
    {
        try
        {
            if (aumid.Length == 0 || Root(exe) is not { } root) return "";
            // The id names it, so it counts even while its files are still being written.
            if (aumid.Contains(".UserData.", StringComparison.OrdinalIgnoreCase))
            {
                var tail = aumid[(aumid.LastIndexOf('.') + 1)..];
                return Directory.EnumerateDirectories(root).Select(d => Path.GetFileName(d)!).FirstOrDefault(p => string.Concat(p.Where(char.IsAsciiLetterOrDigit)).Equals(tail, StringComparison.OrdinalIgnoreCase)) ?? "";
            }
            return Profiles(root) is { Count: > 1 } all && all.Contains("Default") ? "Default" : "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    public static bool HasProfile(string exe, string profile) =>
        profile.Length > 0 && profile.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '_') && Root(exe) is { } root && Directory.Exists(Path.Combine(root, profile));

    private static List<string> Profiles(string root) => [.. Directory.EnumerateDirectories(root).Where(d => Path.GetFileName(d) is "Default" || Path.GetFileName(d).StartsWith("Profile ", StringComparison.Ordinal)).Where(d => File.Exists(Path.Combine(d, "Preferences"))).Select(d => Path.GetFileName(d)!)];

    /// <summary>"Continue where you left off" is on: the first window of the browser brings all of the last ones back.</summary>
    public static bool BringsBack(string exe, string profile)
    {
        try
        {
            var policy = exe switch { "chrome.exe" => @"Software\Policies\Google\Chrome", "msedge.exe" => @"Software\Policies\Microsoft\Edge", _ => "" };
            if (policy.Length > 0)
                foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                {
                    using var key = hive.OpenSubKey(policy);
                    if (key?.GetValue("RestoreOnStartup") is int set) return set == 1;
                }
            if (Root(exe) is not { } root) return false;
            if (profile.Length == 0) profile = Get(Path.Combine(root, "Local State"), "profile", "last_used") is { ValueKind: JsonValueKind.String } last ? last.GetString()! : "Default";
            // The settings that bad programs like to change are kept in a signed file of their own.
            return new[] { "Secure Preferences", "Preferences" }.Any(f => Get(Path.Combine(root, profile, f), "session", "restore_on_startup") is { ValueKind: JsonValueKind.Number } n && n.TryGetInt32(out var how) && how == 1);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or System.Security.SecurityException or ArgumentException) { return false; }
    }

    private static JsonElement? Get(string file, string part, string name)
    {
        if (!File.Exists(file)) return null;
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var json = JsonDocument.Parse(stream);
        return json.RootElement.TryGetProperty(part, out var p) && p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) ? v.Clone() : null;
    }
}
