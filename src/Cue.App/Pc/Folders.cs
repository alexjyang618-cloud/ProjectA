using System.IO;
using Cue.Core.Pc;
using Microsoft.Win32;

namespace Cue.App.Pc;

/// <summary>Where the folders in KnownPlaces are on this PC. OneDrive and people move them, so Windows is asked.</summary>
internal static class Folders
{
    /// <summary>A path or a shell address for a KnownPlaces name, or null when this PC has none.</summary>
    public static string? PathOf(string place) => place switch
    {
        "recyclebin" => "shell:RecycleBinFolder", "thispc" => "shell:MyComputerFolder", "fonts" => "shell:Fonts", "startup" => "shell:Startup",
        "downloads" => PcNative.KnownFolder("374DE290-123F-4565-9164-39C4925E467B") ?? Path.Combine(Home, "Downloads"),
        "screenshots" => Screenshots,
        "documents" => Special(Environment.SpecialFolder.MyDocuments), "desktop" => Special(Environment.SpecialFolder.DesktopDirectory),
        "pictures" => Special(Environment.SpecialFolder.MyPictures), "videos" => Special(Environment.SpecialFolder.MyVideos), "music" => Special(Environment.SpecialFolder.MyMusic),
        "home" => Home, "appdata" => Special(Environment.SpecialFolder.ApplicationData), "temp" => Path.GetTempPath(), "programfiles" => Special(Environment.SpecialFolder.ProgramFiles),
        "onedrive" => OneDrive,
        _ when place.Length == 3 && place[1] == ':' => place,
        _ => null,
    };

    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string? Special(Environment.SpecialFolder f) => Environment.GetFolderPath(f) is { Length: > 0 } p ? p : null;

    /// <summary>The folder Windows itself saves screenshots in.</summary>
    public static string Screenshots => PcNative.KnownFolder("b7bede81-df94-4682-a7d8-57a52620b86f")
        ?? Path.Combine(Special(Environment.SpecialFolder.MyPictures) ?? Path.Combine(Home, "Pictures"), "Screenshots");

    private static string? OneDrive
    {
        get
        {
            foreach (var name in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
                if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } p && Directory.Exists(p)) return p;
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive");
            return key?.GetValue("UserFolder") as string is { Length: > 0 } u && Directory.Exists(u) ? u : null;
        }
    }

    /// <summary>The folders people keep their files in, the ones with new files first. No folder lies inside another.</summary>
    public static List<string> Personal()
    {
        var all = new[] { "downloads", "desktop", "documents", "screenshots", "pictures", "onedrive", "videos", "music" }.Select(PathOf).OfType<string>().ToList();
        var list = new List<string>();
        foreach (var p in all) if (!list.Any(l => Inside(p, l))) list.Add(p);
        return list;
    }

    public static bool Inside(string path, string folder)
    {
        var f = folder.TrimEnd('\\', '/');
        return path.StartsWith(f, StringComparison.OrdinalIgnoreCase) && (path.Length == f.Length || path[f.Length] is '\\' or '/');
    }

    /// <summary>For FindRank: whether a file lies in a named place. The answer for each place is looked up once.</summary>
    public static Func<string, string, bool> InPlace()
    {
        var known = new Dictionary<string, string?>();
        return (place, path) =>
        {
            if (!known.TryGetValue(place, out var folder)) known[place] = folder = PathOf(place);
            return folder is not null && Inside(path, folder);
        };
    }

    /// <summary>A full path for what was given: quotes, ~, %VARIABLES%, file: addresses, forward slashes and "Downloads\x" are all fine.</summary>
    public static string Expand(string text)
    {
        var s = text.Trim().Trim('"').Trim();
        if (s.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(s, UriKind.Absolute, out var u)) s = u.LocalPath;
        s = Environment.ExpandEnvironmentVariables(s).Replace('/', '\\');
        if (s is "~" || s.StartsWith(@"~\", StringComparison.Ordinal)) s = Home + s[1..];
        if (s.Length == 2 && s[1] == ':') s += "\\";
        var cut = s.IndexOf('\\');
        if (cut > 0 && s[cut - 1] != ':' && KnownPlaces.Find(s[..cut], out _) is { } place && PathOf(place) is { } root && !root.StartsWith("shell:", StringComparison.Ordinal)) s = root + s[cut..];
        return s;
    }
}
