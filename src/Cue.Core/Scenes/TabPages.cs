using System.Text.RegularExpressions;

namespace Cue.Core.Scenes;

/// <summary>One page in a browser's own list of visited pages.</summary>
public sealed record Visit(string Title, string Url, DateTime At);

/// <summary>A page that a browser window has in front of it, as the page's own Document says: its name and its address.</summary>
public sealed record InFront(string Title, string Url);

/// <summary>What could be read of a browser window's frame.</summary>
public sealed record TabStrip
{
    public string WindowTitle { get; init; } = "";
    /// <summary>All tabs in order. Not every browser says which one is in front.</summary>
    public IReadOnlyList<(string Title, bool Front)> Tabs { get; init; } = [];
    /// <summary>There is an address bar that can be read. Bar is null when it holds no address.</summary>
    public bool HasBar { get; init; }
    public string? Bar { get; init; }
    /// <summary>The pages that lie open in the window, the biggest first.</summary>
    public IReadOnlyList<InFront> Pages { get; init; } = [];
    /// <summary>The browser gives its tabs short names of its own instead of the pages' titles (Dia).</summary>
    public bool ShortNames { get; init; }
    /// <summary>The browser does not say when a window is private, so every address has to be in its list of visited pages.</summary>
    public bool MustAgree { get; init; }
}

/// <param name="Address">The page in front, or null when it is not known or may not be known.</param>
/// <param name="Behind">The other tabs whose page is certain.</param>
/// <param name="Unknown">The other tabs whose page is not.</param>
public sealed record OpenPages(string? Address, string Title, IReadOnlyList<InFront> Behind, int Unknown);

/// <summary>
/// Which pages are open in a browser window. Browsers tell other programs only the names of their tabs, so each name is looked up in
/// the browser's own list of visited pages. A name that fits several pages fits none: a scene that leaves out a tab and says so is
/// better than one that brings back somebody else's inbox.
/// </summary>
public static partial class TabPages
{
    /// <summary>Two addresses under one title: only visits this close to the newest one count. What was there last year is not in the way.</summary>
    public static readonly TimeSpan SameTime = TimeSpan.FromDays(30);
    /// <summary>A short name is looked for among the pages of the last weeks only. Over a whole year almost everything fits twice.</summary>
    public static readonly TimeSpan Recent = TimeSpan.FromDays(30);

    /// <summary>Browsers whose private windows Cue cannot tell from others.</summary>
    public static bool MustAgree(string exe) => exe.Equals("dia.exe", StringComparison.OrdinalIgnoreCase);

    public static OpenPages Read(TabStrip strip, IReadOnlyList<Visit> visits, DateTime now)
    {
        var newest = visits.Where(v => v.Url.Length > 0).OrderByDescending(v => v.At).ToList();
        var chosen = strip.Tabs.FirstOrDefault(t => t.Front).Title;
        var title = chosen is { Length: > 0 } ? Titles.Tab(chosen) : Titles.Page(strip.WindowTitle);

        string? address;
        if (strip.HasBar)
        {
            // The bar hides "https://www."; the visit has it all.
            var listed = strip.Bar is null ? null : newest.FirstOrDefault(v => Addresses.Same(v.Url, strip.Bar))?.Url;
            address = listed ?? (strip.MustAgree ? null : strip.Bar);
        }
        else
        {
            // Without a bar the page's own word counts, but only together with the list: a private window leaves nothing in it.
            address = null;
            // Where only the list says that a window is not private, the page itself has to be in it, not a chat beside it.
            foreach (var page in strip.MustAgree ? strip.Pages.Take(1) : strip.Pages)
            {
                if (newest.FirstOrDefault(v => Addresses.Same(v.Url, page.Url)) is not { } listed) continue;
                address = listed.Url;
                var name = Titles.Tab(page.Title);
                if (strip.ShortNames || chosen is not { Length: > 0 }) title = name.Length > 0 ? name : listed.Title.Length > 0 ? listed.Title : title;
                break;
            }
        }
        // The page in front is one the list does not know. It may be a private window, so nothing of it is told.
        if (strip.MustAgree && address is null && strip.Pages.Count > 0) return new(null, title, [], strip.Tabs.Count(t => !Titles.IsBlankPage(t.Title)));
        return strip.ShortNames ? Short(strip, newest, address, title, now) : Full(strip, newest, address, title);
    }

    /// <summary>The one page with exactly this title, or null when there is none or more than one.</summary>
    public static string? Only(string title, IReadOnlyList<Visit> visits) => Named(title, [.. visits.OrderByDescending(v => v.At)]) is [var one] ? one.Url : null;

    /// <summary>Tabs that carry the title of their page.</summary>
    private static OpenPages Full(TabStrip strip, List<Visit> newest, string? address, string front)
    {
        // Which one is in front may not be known; then it is the first with the name of the page in front.
        var tabs = strip.Tabs.ToList();
        if (tabs.FindIndex(t => t.Front) is var at && at < 0) at = tabs.FindIndex(t => Titles.Tab(t.Title) == front);
        if (at >= 0) tabs.RemoveAt(at);

        var names = tabs.Where(t => !Titles.IsBlankPage(t.Title)).Select(t => Titles.Tab(t.Title)).ToList();
        var left = new Dictionary<string, Queue<Visit>?>(StringComparer.Ordinal);
        foreach (var same in names.GroupBy(n => n, StringComparer.Ordinal))
        {
            var all = Named(same.Key, newest);
            var others = all.Where(v => address is null || !SamePage(v.Url, address)).ToList();
            // Two tabs with one name are two pages when the list knows exactly two.
            left[same.Key] = all.Count == 0 || others.Count > same.Count() ? null : new(others);
        }
        var behind = new List<InFront>();
        var unknown = 0;
        foreach (var name in names)
        {
            if (left[name] is not { } pages) unknown++;
            // Nothing left means that the same page is open twice.
            else if (pages.TryDequeue(out var page) && !behind.Any(b => SamePage(b.Url, page.Url))) behind.Add(new(name, page.Url));
        }
        return new(address, front, behind, unknown);
    }

    /// <summary>The different pages with this title, newest first, without those from long before the newest.</summary>
    private static List<Visit> Named(string title, List<Visit> newest)
    {
        var all = newest.Where(v => v.Title == title).ToList();
        return all.Count == 0 ? all : Different(all.Where(v => all[0].At - v.At <= SameTime));
    }

    private static List<Visit> Different(IEnumerable<Visit> visits)
    {
        var found = new List<Visit>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var v in visits) if (seen.Add(Essence(v.Url))) found.Add(v);
        return found;
    }

    /// <summary>Tabs with a name the browser made up. It counts when it fits exactly one recent page.</summary>
    private static OpenPages Short(TabStrip strip, List<Visit> newest, string? address, string front, DateTime now)
    {
        var pages = Different(newest.Where(v => v.Title.Trim().Length > 0 && now - v.At <= Recent)).Select(v => new Known(v)).ToList();
        var tabs = strip.Tabs.ToList();
        var at = tabs.FindIndex(t => t.Front);
        if (at < 0 && address is not null)
        {
            // By everything that is known of the page in front, the tab with the name most like it.
            var known = new Known(new(front, address, now));
            at = tabs.FindIndex(t => Key(t.Title) is { Length: > 0 } k && k == known.Title);
            if (at < 0) at = tabs.FindIndex(t => known.Fits(Key(t.Title)));
            // One tab, one page.
            if (at < 0 && tabs.Count == 1) at = 0;
        }
        // Otherwise one of the others is the page in front, and which one is not known.
        var lost = at < 0 && address is not null ? 1 : 0;
        if (at >= 0 && address is not null) tabs.RemoveAt(at);

        var behind = new List<InFront>();
        var unknown = 0;
        foreach (var (name, _) in tabs)
        {
            if (Titles.IsBlankPage(name)) continue;
            var key = Key(name);
            var fits = pages.Where(p => p.Fits(key)).Take(2).ToList();
            if (fits.Count != 1) unknown++;
            // It is open twice, or it is the tab of the page in front.
            else if (address is not null && SamePage(fits[0].Visit.Url, address)) lost = 0;
            else if (!behind.Any(b => SamePage(b.Url, fits[0].Visit.Url))) behind.Add(new(fits[0].Visit.Title, fits[0].Visit.Url));
        }
        return new(address, front, behind, Math.Max(0, unknown - lost));
    }

    /// <summary>How many recent pages a short name fits: 0, 1, or 2 for more. For the outline of a browser that Cue has not met.</summary>
    public static int Fitting(string name, IReadOnlyList<Visit> visits, DateTime now) =>
        Different(visits.Where(v => v.Title.Trim().Length > 0 && now - v.At <= Recent).OrderByDescending(v => v.At)).Select(v => new Known(v)).Where(p => p.Fits(Key(name))).Take(2).Count();

    /// <summary>A visited page with all the short names it could go by.</summary>
    private sealed class Known(Visit visit)
    {
        public Visit Visit => visit;
        public string Title { get; } = Key(visit.Title);
        private readonly HashSet<string> parts = [.. Parts().Split(Titles.NoCount(Titles.Tab(visit.Title))).Select(Key).Where(p => p.Length > 0)];
        private readonly HashSet<string> sites = [.. SiteNames(visit.Url)];

        /// <summary>The title, its start up to the end of a word, one part of it between separators, or the name of the site.</summary>
        public bool Fits(string key)
        {
            if (key.Length == 0) return false;
            if (key == Title || parts.Contains(key) || sites.Contains(key.Replace(" ", "", StringComparison.Ordinal))) return true;
            if (key.EndsWith('…')) return key.Length > 6 && Title.StartsWith(key[..^1].TrimEnd(), StringComparison.Ordinal);
            return key.Length >= 4 && Title.Length > key.Length && Title.StartsWith(key, StringComparison.Ordinal) && !char.IsLetterOrDigit(Title[key.Length]);
        }
    }

    /// <summary>For comparing names: small letters, no unread count, one kind of dots.</summary>
    private static string Key(string name)
    {
        var s = Titles.NoCount(Titles.Tab(name)).ToLowerInvariant().Replace("...", "…", StringComparison.Ordinal);
        return s.Trim(' ', '-', '–', '—', '|', '·', '•', ':');
    }

    /// <summary>"github" and "github.com" for github.com; "googledocs" for docs.google.com. Not "docs": that is a word of its own.</summary>
    private static IEnumerable<string> SiteNames(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.HostNameType != UriHostNameType.Dns) yield break;
        var host = u.IdnHost.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        yield return host;
        var labels = host.Split('.');
        if (labels.Length < 2) yield break;
        // "bbc.co.uk": the last two belong together.
        var main = labels.Length > 2 && labels[^1].Length == 2 && labels[^2] is "co" or "com" or "org" or "net" or "ac" or "gov" or "edu" && labels.Length > 2 ? labels.Length - 3 : labels.Length - 2;
        yield return labels[main];
        for (int i = 0; i < main; i++)
        {
            yield return labels[i] + labels[main];
            yield return labels[main] + labels[i];
        }
    }

    /// <summary>Two addresses of one page: they differ only in where a link was clicked, or in what a search was sent along with.</summary>
    public static bool SamePage(string a, string b) => Essence(a) == Essence(b);

    private static string Essence(string url)
    {
        var bare = Addresses.Bare(url);
        var cut = bare.IndexOf('?');
        if (cut < 0) return bare;
        var path = bare[..cut].TrimEnd('/');
        var asked = bare[(cut + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries).ToList();
        static string Of(string pair) => pair.Split('=')[0].ToLowerInvariant();
        // A search is its words, and a video is its number.
        if (path.EndsWith("/search", StringComparison.Ordinal) && asked.Any(p => Of(p) == "q")) asked.RemoveAll(p => Of(p) is not ("q" or "tbm" or "udm" or "start" or "page" or "first" or "type"));
        else if (path is "youtube.com/watch" or "m.youtube.com/watch" && asked.Any(p => Of(p) == "v")) asked.RemoveAll(p => Of(p) != "v");
        else asked.RemoveAll(p => Of(p) is var k && (k.StartsWith("utm_", StringComparison.Ordinal) || Tracking.Contains(k)));
        return asked.Count == 0 ? path : path + "?" + string.Join('&', asked);
    }

    private static readonly HashSet<string> Tracking = new(StringComparer.Ordinal)
    {
        "gclid", "gbraid", "wbraid", "gad_source", "gad_campaignid", "fbclid", "msclkid", "dclid", "twclid", "ttclid", "li_fat_id", "igsh", "igshid", "mc_cid", "mc_eid", "_ga", "_gl", "_hsenc", "_hsmi", "mkt_tok", "yclid", "srsltid", "ref_src", "ref_url",
    };

    [GeneratedRegex(@"\s+[-–—|•·:»›/]+\s+|:\s+")] private static partial Regex Parts();
}
