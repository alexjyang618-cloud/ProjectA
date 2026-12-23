using System.Net;
using System.Text.RegularExpressions;

namespace Cue.Core.Scenes;

/// <summary>Web addresses in scenes: reading them from an address bar, comparing them, and making them from words.</summary>
public static partial class Addresses
{
    /// <summary>
    /// The full address for what an address bar shows. Browsers hide "https://", and show local pages as a path.
    /// Null for search words someone is typing, for the browser's own pages, and for anything else that cannot be opened again.
    /// </summary>
    public static string? FromBar(string? shown)
    {
        var s = Titles.Plain(shown ?? "");
        if (s.Length is 0 or > 8000) return null;
        if (DrivePath().IsMatch(s)) return FileAddress(s);
        if (s.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return s.Contains(' ') ? s.Replace(" ", "%20") : s;
        if (s.Contains(' ')) return null;
        if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return Web(s);
        if (!Host().IsMatch(s)) return null;
        var host = s.Split('/', '?', '#', ':')[0];
        var local = host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || IPAddress.TryParse(host, out _) || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
        return Web((local ? "http://" : "https://") + s);
    }

    /// <summary>A http or https address, with https added when it is missing; null when it is anything else.</summary>
    public static string? Web(string address)
    {
        var s = address.Trim();
        if (!s.Contains("://")) { if (!Host().IsMatch(s)) return null; s = "https://" + s; }
        return Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.Host.Length > 0 && u.UserInfo.Length == 0 ? s : null;
    }

    /// <summary>"C:\a b\page.html" as "file:///C:/a%20b/page.html".</summary>
    public static string FileAddress(string path) =>
        "file:///" + path[..2] + string.Join('/', path[2..].Replace('\\', '/').Split('/').Select(p => Uri.EscapeDataString(Uri.UnescapeDataString(p))));

    /// <summary>The path in a "file:///" address, or null.</summary>
    public static string? PathOf(string address)
    {
        if (!address.StartsWith("file:///", StringComparison.OrdinalIgnoreCase)) return null;
        var p = Uri.UnescapeDataString(address[8..].Split('?', '#')[0]).Replace('/', '\\');
        return DrivePath().IsMatch(p) ? p : null;
    }

    /// <summary>For comparing: no scheme, no "www.", no last slash, no place within the page.</summary>
    public static string Bare(string address)
    {
        var s = address.Trim();
        var at = s.IndexOf("://", StringComparison.Ordinal);
        if (at >= 0) s = s[(at + 3)..];
        var hash = s.IndexOf('#');
        if (hash >= 0) s = s[..hash];
        if (s.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) s = s[4..];
        s = s.TrimEnd('/', '?');
        var slash = s.IndexOf('/');
        return slash < 0 ? s.ToLowerInvariant() : s[..slash].ToLowerInvariant() + (address.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? Uri.UnescapeDataString(s[slash..]).ToLowerInvariant() : s[slash..]);
    }

    /// <summary>
    /// The address, but only when the browser's list of visited pages has it too; then in the list's full spelling. A private window
    /// leaves nothing in that list, so this keeps its page out of a scene even where the window does not say that it is private.
    /// </summary>
    public static string? Vouched(string? address, IReadOnlyList<string>? visits) => address is null ? null : visits?.FirstOrDefault(v => Same(v, address));

    public static bool Same(string a, string b) => Bare(a) == Bare(b);

    /// <summary>"docs.google.com" for an address, for people.</summary>
    public static string Site(string address)
    {
        if (PathOf(address) is { } path) return Titles.Leaf(path);
        if (!Uri.TryCreate(address, UriKind.Absolute, out var u) || u.Host.Length == 0) return Titles.Short(address, 40);
        return u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host;
    }

    private static readonly Dictionary<string, string> Searches = new(StringComparer.OrdinalIgnoreCase)
    {
        ["google"] = "https://www.google.com/search?q=", ["youtube"] = "https://www.youtube.com/results?search_query=", ["maps"] = "https://www.google.com/maps/search/",
        ["images"] = "https://www.google.com/search?udm=2&q=", ["news"] = "https://news.google.com/search?q=", ["scholar"] = "https://scholar.google.com/scholar?q=",
        ["wikipedia"] = "https://en.wikipedia.org/w/index.php?search=", ["reddit"] = "https://www.reddit.com/search/?q=", ["github"] = "https://github.com/search?q=",
        ["amazon"] = "https://www.amazon.com/s?k=", ["ebay"] = "https://www.ebay.com/sch/i.html?_nkw=", ["bing"] = "https://www.bing.com/search?q=",
        ["duckduckgo"] = "https://duckduckgo.com/?q=", ["linkedin"] = "https://www.linkedin.com/search/results/all/?keywords=", ["x"] = "https://x.com/search?q=",
        ["gmail"] = "https://mail.google.com/mail/u/0/#search/", ["drive"] = "https://drive.google.com/drive/search?q=", ["spotify"] = "https://open.spotify.com/search/",
        ["instagram"] = "https://www.instagram.com/explore/search/keyword/?q=", ["tiktok"] = "https://www.tiktok.com/search?q=", ["facebook"] = "https://www.facebook.com/search/top?q=",
        ["netflix"] = "https://www.netflix.com/search?q=", ["walmart"] = "https://www.walmart.com/search?q=", ["target"] = "https://www.target.com/s?searchTerm=", ["bestbuy"] = "https://www.bestbuy.com/site/searchpage.jsp?st=",
    };

    private static readonly Dictionary<string, string> Alias = new(StringComparer.OrdinalIgnoreCase)
    {
        ["googlemaps"] = "maps", ["twitter"] = "x", ["web"] = "google", ["googlescholar"] = "scholar", ["googlenews"] = "news", ["googleimages"] = "images", ["googledrive"] = "drive", ["ddg"] = "duckduckgo", ["insta"] = "instagram", ["wiki"] = "wikipedia",
    };

    /// <summary>The search page of a site for some words. A site Cue does not know is searched through Google.</summary>
    public static string Search(string site, string words)
    {
        var name = site.Trim().ToLowerInvariant().Replace(" ", "");
        if (name.StartsWith("www.", StringComparison.Ordinal)) name = name[4..];
        if (name.EndsWith(".com", StringComparison.Ordinal) || name.EndsWith(".org", StringComparison.Ordinal)) name = name[..^4];
        if (Alias.TryGetValue(name, out var a)) name = a;
        var q = words.Trim();
        if (q.Length == 0) return Searches.TryGetValue(name, out var home) ? new Uri(home).GetLeftPart(UriPartial.Authority) + "/" : Web(site) ?? Searches["google"] + Uri.EscapeDataString(site.Trim());
        if (Searches.TryGetValue(name, out var search)) return search + Uri.EscapeDataString(q);
        return Searches["google"] + Uri.EscapeDataString(site.Contains('.') ? $"site:{site.Trim()} {q}" : $"{site.Trim()} {q}".Trim());
    }

    [GeneratedRegex(@"^[A-Za-z]:[\\/]")] private static partial Regex DrivePath();
    [GeneratedRegex(@"^(localhost|\d{1,3}(\.\d{1,3}){3}|([\p{L}\p{N}]([\p{L}\p{N}_-]*[\p{L}\p{N}])?\.)+\p{L}[\p{L}\p{N}-]+)(:\d{1,5})?([/?#]\S*)?$")] private static partial Regex Host();
}
