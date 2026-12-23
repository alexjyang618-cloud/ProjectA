// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Net;
using System.Text.RegularExpressions;

namespace Cue.Core.Pc;

/// <param name="Url">What to open in the browser.</param>
/// <param name="AppUrl">The same in the site's own Windows app, for when it is installed.</param>
/// <param name="Searched">False when the site takes no search words in its address: only its start page opens.</param>
public sealed record SiteHit(string Name, string Url, string? AppUrl, bool Searched);

/// <summary>Sites that can be opened and searched by address, so nothing has to find a search box first.</summary>
public static partial class Sites
{
    private sealed record Site(string Name, string Home, string? Search, string[] Also, string? AppHome = null, string? AppSearch = null);

    private static readonly Site[] Table =
    [
        new("Google", "https://www.google.com/", "https://www.google.com/search?q=", ["web", "the web", "internet", "the internet", "online", "search"]),
        new("Google Images", "https://images.google.com/", "https://www.google.com/search?udm=2&q=", ["images", "image search", "pictures of", "google pictures"]),
        new("Google News", "https://news.google.com/", "https://news.google.com/search?q=", ["news"]),
        new("Google Shopping", "https://shopping.google.com/", "https://www.google.com/search?udm=28&q=", ["shopping"]),
        new("Google Maps", "https://www.google.com/maps", "https://www.google.com/maps/search/?api=1&query=", ["maps", "map"]),
        new("directions", "https://www.google.com/maps/dir/", "https://www.google.com/maps/dir/?api=1&destination=", ["google maps directions", "route", "navigate", "navigation"]),
        new("Gmail", "https://mail.google.com/", "https://mail.google.com/mail/u/0/#search/", ["google mail", "g mail"]),
        new("Google Drive", "https://drive.google.com/", "https://drive.google.com/drive/search?q=", ["drive", "g drive"]),
        new("Google Docs", "https://docs.google.com/document/", "https://docs.google.com/document/u/0/?q=", ["docs"]),
        new("Google Sheets", "https://docs.google.com/spreadsheets/", "https://docs.google.com/spreadsheets/u/0/?q=", ["sheets"]),
        new("Google Slides", "https://docs.google.com/presentation/", "https://docs.google.com/presentation/u/0/?q=", ["slides"]),
        new("Google Calendar", "https://calendar.google.com/", "https://calendar.google.com/calendar/u/0/r/search?q=", ["calendar", "gcal"]),
        new("Google Translate", "https://translate.google.com/", "https://translate.google.com/?sl=auto&op=translate&text=", ["translate"]),
        new("Google Scholar", "https://scholar.google.com/", "https://scholar.google.com/scholar?q=", ["scholar"]),
        new("Google Photos", "https://photos.google.com/", "https://photos.google.com/search/", []),
        new("Google Meet", "https://meet.google.com/", null, ["meet"]),
        new("Gemini", "https://gemini.google.com/app", null, ["google gemini"]),
        new("YouTube", "https://www.youtube.com/", "https://www.youtube.com/results?search_query=", ["you tube", "yt"]),
        new("YouTube Music", "https://music.youtube.com/", "https://music.youtube.com/search?q=", ["yt music"]),
        new("Spotify", "https://open.spotify.com/", "https://open.spotify.com/search/", [], "spotify:", "spotify:search:"),
        new("Netflix", "https://www.netflix.com/", "https://www.netflix.com/search?q=", []),
        new("Prime Video", "https://www.primevideo.com/", "https://www.primevideo.com/search?phrase=", ["amazon prime video", "amazon video", "prime"]),
        new("Disney+", "https://www.disneyplus.com/", null, ["disney plus", "disney"]),
        new("Hulu", "https://www.hulu.com/", "https://www.hulu.com/search?q=", []),
        new("Max", "https://play.hbomax.com/", null, ["hbo max", "hbo"]),
        new("Twitch", "https://www.twitch.tv/", "https://www.twitch.tv/search?term=", []),
        new("SoundCloud", "https://soundcloud.com/", "https://soundcloud.com/search?q=", ["sound cloud"]),
        new("Apple Music", "https://music.apple.com/", "https://music.apple.com/search?term=", []),
        new("GitHub", "https://github.com/", "https://github.com/search?q=", ["git hub"]),
        new("Stack Overflow", "https://stackoverflow.com/", "https://stackoverflow.com/search?q=", []),
        new("Reddit", "https://www.reddit.com/", "https://www.reddit.com/search/?q=", []),
        new("Wikipedia", "https://en.wikipedia.org/", "https://en.wikipedia.org/w/index.php?search=", ["wiki"]),
        new("Amazon", "https://www.amazon.com/", "https://www.amazon.com/s?k=", []),
        new("eBay", "https://www.ebay.com/", "https://www.ebay.com/sch/i.html?_nkw=", ["e bay"]),
        new("Etsy", "https://www.etsy.com/", "https://www.etsy.com/search?q=", []),
        new("Walmart", "https://www.walmart.com/", "https://www.walmart.com/search?q=", []),
        new("Target", "https://www.target.com/", "https://www.target.com/s?searchTerm=", []),
        new("Best Buy", "https://www.bestbuy.com/", "https://www.bestbuy.com/site/searchpage.jsp?st=", []),
        new("Newegg", "https://www.newegg.com/", "https://www.newegg.com/p/pl?d=", ["new egg"]),
        new("IKEA", "https://www.ikea.com/", null, []),
        new("X", "https://x.com/", "https://x.com/search?q=", ["twitter", "x com"]),
        new("LinkedIn", "https://www.linkedin.com/", "https://www.linkedin.com/search/results/all/?keywords=", ["linked in"]),
        new("Facebook", "https://www.facebook.com/", "https://www.facebook.com/search/top?q=", ["face book"]),
        new("Instagram", "https://www.instagram.com/", "https://www.instagram.com/explore/search/keyword/?q=", ["insta"]),
        new("TikTok", "https://www.tiktok.com/", "https://www.tiktok.com/search?q=", ["tik tok"]),
        new("Pinterest", "https://www.pinterest.com/", "https://www.pinterest.com/search/pins/?q=", []),
        new("Quora", "https://www.quora.com/", "https://www.quora.com/search?q=", []),
        new("WhatsApp Web", "https://web.whatsapp.com/", null, ["whatsapp"]),
        new("Discord", "https://discord.com/app", null, []),
        new("Messenger", "https://www.messenger.com/", null, ["facebook messenger"]),
        new("Slack", "https://app.slack.com/", null, []),
        new("ChatGPT", "https://chatgpt.com/", "https://chatgpt.com/?q=", ["chat gpt", "openai"]),
        new("Claude", "https://claude.ai/new", "https://claude.ai/new?q=", ["claude ai"]),
        new("Perplexity", "https://www.perplexity.ai/", "https://www.perplexity.ai/search?q=", []),
        new("Notion", "https://www.notion.so/", null, []),
        new("Canva", "https://www.canva.com/", "https://www.canva.com/search?q=", []),
        new("Figma", "https://www.figma.com/files/", null, []),
        new("Outlook", "https://outlook.live.com/mail/", null, ["outlook web", "hotmail", "outlook mail"]),
        new("OneDrive", "https://onedrive.live.com/", null, []),
        new("Dropbox", "https://www.dropbox.com/home", null, []),
        new("Bing", "https://www.bing.com/", "https://www.bing.com/search?q=", []),
        new("DuckDuckGo", "https://duckduckgo.com/", "https://duckduckgo.com/?q=", ["duck duck go"]),
        new("IMDb", "https://www.imdb.com/", "https://www.imdb.com/find/?q=", ["i m d b"]),
        new("Rotten Tomatoes", "https://www.rottentomatoes.com/", "https://www.rottentomatoes.com/search?search=", []),
        new("Yelp", "https://www.yelp.com/", "https://www.yelp.com/search?find_desc=", []),
        new("Tripadvisor", "https://www.tripadvisor.com/", "https://www.tripadvisor.com/Search?q=", ["trip advisor"]),
        new("Airbnb", "https://www.airbnb.com/", "https://www.airbnb.com/s/", ["air bnb"]),
        new("Booking.com", "https://www.booking.com/", "https://www.booking.com/searchresults.html?ss=", ["booking"]),
        new("Google Flights", "https://www.google.com/travel/flights", "https://www.google.com/travel/flights?q=", ["flights"]),
        new("Khan Academy", "https://www.khanacademy.org/", "https://www.khanacademy.org/search?page_search_query=", []),
        new("Quizlet", "https://quizlet.com/", "https://quizlet.com/search?query=", []),
        new("Wolfram Alpha", "https://www.wolframalpha.com/", "https://www.wolframalpha.com/input?i=", ["wolfram"]),
        new("arXiv", "https://arxiv.org/", "https://arxiv.org/search/?searchtype=all&query=", ["archive org papers"]),
        new("PubMed", "https://pubmed.ncbi.nlm.nih.gov/", "https://pubmed.ncbi.nlm.nih.gov/?term=", ["pub med"]),
        new("Hacker News", "https://news.ycombinator.com/", "https://hn.algolia.com/?q=", []),
        new("npm", "https://www.npmjs.com/", "https://www.npmjs.com/search?q=", []),
        new("PyPI", "https://pypi.org/", "https://pypi.org/search/?q=", []),
        new("MDN", "https://developer.mozilla.org/", "https://developer.mozilla.org/search?q=", ["mozilla docs"]),
        new("Microsoft Learn", "https://learn.microsoft.com/", "https://learn.microsoft.com/search/?terms=", []),
        new("Hugging Face", "https://huggingface.co/", "https://huggingface.co/search/full-text?q=", []),
        new("ESPN", "https://www.espn.com/", "https://www.espn.com/search/_/q/", []),
        new("Yahoo Finance", "https://finance.yahoo.com/", "https://finance.yahoo.com/lookup/?s=", []),
        new("Zillow", "https://www.zillow.com/", null, []),
        new("Steam store", "https://store.steampowered.com/", "https://store.steampowered.com/search/?term=", []),
    ];

    private static readonly Dictionary<string, Site> ByName = Table
        .SelectMany(s => s.Also.Append(s.Name).Select(n => (Key: Words.Squash(n), s))).DistinctBy(p => p.Key).ToDictionary(p => p.Key, p => p.s);
    private static readonly Dictionary<string, Site> ByHost = Table.DistinctBy(s => Host(s.Home)).ToDictionary(s => Host(s.Home), s => s);

    private static string Host(string url) => Bare(new Uri(url).Host);
    private static string Bare(string host) => host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;

    private static Site? Known(string name)
    {
        var said = name.Trim().ToLowerInvariant();
        if (ByName.TryGetValue(Words.Squash(said), out var s)) return s;
        // "youtube.com" and "www.youtube.com".
        return Uri.TryCreate("https://" + said.Replace("https://", "").Replace("http://", ""), UriKind.Absolute, out var u) && ByHost.TryGetValue(Bare(u.Host), out s) ? s : null;
    }

    /// <summary>The start page of a known site ("youtube", "google docs"), or null.</summary>
    public static SiteHit? Home(string name) => Known(name) is { } s ? new(s.Name, s.Home, s.AppHome, true) : null;

    /// <summary>
    /// A search on a site. A site Cue does not know is searched through Google: by its address when one was given
    /// ("nytimes.com"), else by its name as a further word. Empty words open the start page.
    /// </summary>
    public static SiteHit Search(string site, string query)
    {
        var words = string.Join(' ', query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (words.Length > 1500) words = words[..1500];
        var q = Uri.EscapeDataString(words);
        if (Known(site) is { } s)
        {
            if (words.Length == 0) return new(s.Name, s.Home, s.AppHome, true);
            return s.Search is null ? new(s.Name, s.Home, s.AppHome, false) : new(s.Name, s.Search + q, s.AppSearch is null ? null : s.AppSearch + q, true);
        }
        if (Address(site) is { } url)
        {
            var host = Bare(new Uri(url).Host);
            return words.Length == 0 ? new(host, url, null, true) : new(host, "https://www.google.com/search?q=" + Uri.EscapeDataString("site:" + host + " " + words), null, true);
        }
        var both = (site.Trim() + " " + words).Trim();
        return new("Google", both.Length == 0 ? "https://www.google.com/" : "https://www.google.com/search?q=" + Uri.EscapeDataString(both), null, true);
    }

    [GeneratedRegex(@"^(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)+([a-z]{2,24}|xn--[a-z0-9-]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Domain();

    /// <summary>Endings that are files far more often than sites.</summary>
    private static readonly HashSet<string> FileEndings =
    [
        "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "md", "csv", "json", "xml", "html", "htm", "js", "ts", "py", "cs", "cpp", "java", "exe", "msi", "zip", "rar",
        "png", "jpg", "jpeg", "gif", "mp3", "mp4", "wav", "mov", "mkv", "ini", "log", "bat", "ps", "lnk", "rtf", "psd", "svg", "epub", "yml", "yaml", "tex", "ipynb", "heic",
    ];

    /// <summary>
    /// A full http or https address for what was given, or null when it is not one. "example.com/a" gets https, "localhost:3000"
    /// gets http. Other schemes are refused: they can start programs.
    /// </summary>
    public static string? Address(string text)
    {
        var s = text.Trim().Trim('"', '<', '>').Trim();
        if (s.Length is 0 or > 4000 || s.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))) return null;
        var full = s;
        if (!s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (s.IndexOf("://", StringComparison.Ordinal) is >= 0 and var scheme && s[..scheme].All(char.IsLetterOrDigit)) return null;
            var end = s.IndexOfAny(['/', '?', '#']);
            var authority = end < 0 ? s : s[..end];
            var colon = authority.LastIndexOf(':');
            var host = colon > 0 && int.TryParse(authority[(colon + 1)..], out var port) && port is > 0 and < 65536 ? authority[..colon] : authority;
            var local = host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(host, out var ip) && host.Contains('.') && ip is not null);
            if (!local && !Domain().IsMatch(host)) return null;
            full = (local ? "http://" : "https://") + s;
        }
        return Uri.TryCreate(full, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u!.Host.Length > 0 && u.UserInfo.Length == 0 ? u.AbsoluteUri : null;
    }

    /// <summary>True when the text can only be a web address, not a file ("report.pdf") or an app ("paint.net").</summary>
    public static bool IsAddress(string text)
    {
        if (Address(text) is null) return false;
        var s = text.Trim();
        if (s.StartsWith("http", StringComparison.OrdinalIgnoreCase) && s.Contains("://", StringComparison.Ordinal) || s.StartsWith("www.", StringComparison.OrdinalIgnoreCase) || s.Contains('/')) return true;
        var m = Domain().Match(s.Contains(':') ? s[..s.IndexOf(':')] : s);
        if (!m.Success) return true;
        var ending = m.Groups[1].Value.ToLowerInvariant();
        return !FileEndings.Contains(ending) && !(s.Equals("paint.net", StringComparison.OrdinalIgnoreCase) || s.Equals("draw.io", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The site's name for a result line: "github.com".</summary>
    public static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? Bare(u.Host) : "a page";
}
