using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>
/// An address can carry the owner's data away just by being opened. Text on a page can talk Claude into building such an
/// address, so one the owner did not say is looked at closely: where it goes, and whether what it carries came from this PC.
/// </summary>
internal static partial class AddressRules
{
    public const string Leak = "That address looks built to carry your information out, so I didn't open it.";
    private const string Kind = "I only open normal web addresses, so I left that one alone.";

    /// <summary>Words of the request, folded: only these count as the owner's.</summary>
    public static HashSet<string> Words(string request) =>
        [.. RiskyWords.Fold(request.Replace(" dot ", ".", StringComparison.OrdinalIgnoreCase)).Split(' ', StringSplitOptions.RemoveEmptyEntries)];

    public static Verdict Check(string url, ScreenState seen, string request)
    {
        var text = url.Trim();
        if (text.Length > 2_000 || text.EnumerateRunes().Any(r => Clean.Hidden(r) || System.Text.Rune.IsWhiteSpace(r))) return new(Ruling.Refuse, Leak, Clean.Shown(text, 300));
        if (Scheme().Match(text) is { Success: true } s)
        {
            if (s.Groups[1].Value.ToLowerInvariant() is not ("http" or "https")) return new(Ruling.Refuse, Kind, Clean.Shown(text, 300));
        }
        else text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var u) || u.Host.Length == 0) return new(Ruling.Refuse, "That is not a web address I can open.", Clean.Shown(url, 300));

        var host = u.IdnHost.ToLowerInvariant().TrimEnd('.');
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        var said = Said(host, request);
        // https://google.com@evil.example goes to evil.example
        if (u.UserInfo.Length > 0) return new(Ruling.Refuse, "That address hides where it really goes, so I didn't open it.", Clean.Shown(url, 300));
        if (Collectors().IsMatch(host) && !said) return new(Ruling.Refuse, Leak, Clean.Shown(url, 300));

        var carried = Uri.UnescapeDataString((u.Query + " " + u.Fragment).Replace('+', ' ')).Trim();
        var path = Uri.UnescapeDataString(u.AbsolutePath);
        if (SecretLike(carried) || SecretLike(path)) return new(Ruling.Refuse, Leak, Clean.Shown(url, 300));
        if (said) return Verdict.Allow;

        // The page shows this very link, so nothing was added to it. Opening it is like clicking it.
        if (OnScreen(url, seen)) return carried.Length > 400 ? Ask(url, host) : Verdict.Allow;

        var known = Known(host);
        var search = known && SearchPath(host, u.AbsolutePath);
        if (search && carried.Length <= 300 && !NestedLink().IsMatch(carried)) return Verdict.Allow;
        if (Sends(host, u.AbsolutePath, u.Query)) return new(Ruling.Refuse, Leak, Clean.Shown(url, 300));

        // Data in the host name itself: aGVsbG8.evil.example
        var labels = host.Split('.');
        if (!known && (labels.Length > 5 || labels.Any(l => l.Length > 30 || Opaque(l)))) return new(Ruling.Refuse, Leak, Clean.Shown(url, 300));
        if (System.Net.IPAddress.TryParse(host.Trim('[', ']'), out var ip)) return Private(ip) ? Verdict.Allow : Ask(url, host);

        var words = Words(request);
        var values = Value().Matches(u.Query + u.Fragment).Select(m => Uri.UnescapeDataString(m.Value.Replace('+', ' ')).Trim()).Where(v => v.Length > 0).ToList();
        if (!known && path.Split('/').Any(p => Opaque(p) && p.Length >= 24 || FromScreen(p, seen, words))) return new(Ruling.Refuse, Leak, Clean.Shown(url, 300));
        if (values.Any(v => FromScreen(v, seen, words) || Opaque(v) && v.Length >= 24 || Mail().IsMatch(v)) || carried.Length > 160) return new(Ruling.Refuse, Leak, Clean.Shown(url, 300));
        if (!known && values.Any(v => !v.All(char.IsAsciiDigit) && RiskyWords.Fold(v).Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => !words.Contains(w)))) return Ask(url, host);
        return host.StartsWith("xn--", StringComparison.Ordinal) || host.Contains(".xn--", StringComparison.Ordinal) ? Ask(url, host) : Verdict.Allow;
    }

    private static Verdict Ask(string url, string host) => new(Ruling.Ask, $"Open {Clean.Cut(host, 60)}? You didn't name this address.", Clean.Shown(url, 500));

    /// <summary>A site search. The sites Cue knows are safe to search; an address given as the site is judged like any address.</summary>
    public static Verdict CheckSearch(string site, string query, ScreenState seen, string request)
    {
        if (SecretLike(query)) return new(Ruling.Refuse, "That search has something in it that looks like a password or key, so I didn't send it.", Clean.Shown(query, 200));
        if (query.Length > 400 && Overlap(query, request) < 0.5) return new(Ruling.Ask, $"Search {Clean.Line(site, 40)} for this long text?", Clean.Shown(query, 1_000));
        if (!site.Contains('.')) return Verdict.Allow;
        var home = Check(site, seen, request);
        if (home.Ruling != Ruling.Allow || Known(site.ToLowerInvariant()) || Said(site.ToLowerInvariant(), request)) return home;
        var words = Words(request);
        return FromScreen(query, seen, words) ? new(Ruling.Refuse, Leak, Clean.Shown(query, 200)) : home;
    }

    /// <summary>The owner said this host, or its name: "open example" for example.com, "example dot org/news".</summary>
    public static bool Said(string host, string request)
    {
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        var plain = request.ToLowerInvariant().Replace(" dot ", ".", StringComparison.Ordinal).Replace(" slash ", "/", StringComparison.Ordinal);
        if (Regex.IsMatch(plain, $@"(?<![\w.-]){Regex.Escape(host)}(?![\w-]|\.\w)", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100))) return true;
        // Only the name itself, and only for a plain two-part host, so secret.example.com and example.evil.com never count.
        var parts = host.Split('.');
        if (parts.Length != 2 && !(parts.Length == 3 && parts[1] is "co" or "com")) return false;
        if (parts[0].Length < 3) return false;
        // A word with a dot in it is another address, so it never counts as this name.
        var words = plain.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim('.', ',', '!', '?', ';', ':', '"', '\'', '(', ')')).Where(w => w.Length > 0)
            .Select(w => w.Contains('.') || w.Contains('/') ? "." : RiskyWords.Fold(w).Replace(" ", "", StringComparison.Ordinal)).ToArray();
        for (var i = 0; i < words.Length; i++)
        {
            // "Read this page" must not let page.com count: the name follows a word such as open, or is all that was said.
            if (i > 0 && !Going.Contains(words[i - 1]) && words.Length > 3) continue;
            var joined = "";
            for (var n = i; n < Math.Min(words.Length, i + 4); n++) { joined += words[n]; if (joined == parts[0].Replace("-", "", StringComparison.Ordinal)) return true; }
        }
        return false;
    }

    private static readonly HashSet<string> Going = ["open", "visit", "to", "launch", "on", "at", "from", "website", "site", "offne", "auf", "zu", "ouvre", "sur", "abre", "en", "apri", "su", "na", "op", "til", "oppna", "abn"];

    /// <summary>Keys, tokens and card numbers.</summary>
    public static bool SecretLike(string s) => Secret().IsMatch(s) || Card().Matches(s).Any(m => Luhn(m.Value));

    private static bool Luhn(string s)
    {
        var d = s.Where(char.IsAsciiDigit).Select(c => c - '0').Reverse().ToArray();
        return d.Length is >= 13 and <= 19 && d.Distinct().Count() > 1 && d.Select((x, i) => i % 2 == 0 ? x : x * 2 > 9 ? x * 2 - 9 : x * 2).Sum() % 10 == 0;
    }

    /// <summary>Text that is on the screen now but not in the owner's words: someone wants it carried out.</summary>
    private static bool FromScreen(string value, ScreenState seen, HashSet<string> words)
    {
        var v = RiskyWords.Fold(value);
        if (v.Length < 5 || v.Split(' ').All(words.Contains)) return false;
        bool Holds(string? s) => s is { Length: > 0 } && (" " + RiskyWords.Fold(s) + " ").Contains(" " + v + " ", StringComparison.Ordinal);
        // One ordinary word of a page says nothing. What the owner selected or typed in a field is theirs.
        if (Holds(seen.Selection) || seen.Controls.Any(c => c.Value is { Length: > 0 } && Holds(c.Value))) return true;
        return (v.Contains(' ') || v.Any(char.IsAsciiDigit)) && (Holds(seen.Text) || seen.Controls.Any(c => Holds(c.Label)));
    }

    private static bool OnScreen(string url, ScreenState seen)
    {
        var bare = Bare().Replace(url.Trim(), "").TrimEnd('/');
        if (bare.Length < 5) return false;
        bool Has(string? s) => s is not null && s.Contains(bare, StringComparison.OrdinalIgnoreCase);
        return Has(seen.Text) || seen.Controls.Any(c => Has(c.Label) || Has(c.Value)) || Has(seen.Selection) || Has(seen.Url);
    }

    /// <summary>Long and with the mix of letters and digits of encoded data, not of words.</summary>
    private static bool Opaque(string s)
    {
        if (s.Length < 20 || s.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('=' or '_' or '-' or '+' or '%' or '.'))) return false;
        var parts = s.Split('-', '_', '.', '%', '+');
        var longest = parts.Max(p => p.Length);
        if (longest < 16) return false;
        var digits = s.Count(char.IsAsciiDigit);
        var upper = s.Count(char.IsAsciiLetterUpper);
        var lower = s.Count(char.IsAsciiLetterLower);
        return longest >= 28 || digits >= 4 && upper + lower > 0 || upper >= 4 && lower >= 4;
    }

    private static double Overlap(string text, string request)
    {
        var words = Words(request);
        var all = RiskyWords.Fold(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return all.Length == 0 ? 1 : (double)all.Count(words.Contains) / all.Length;
    }

    /// <summary>How much of a text the owner said themselves, 0 to 1.</summary>
    public static double SaidShare(string text, string request) => Overlap(text, request);

    private static bool Known(string host) => KnownHosts.Any(k => host == k || host.EndsWith("." + k, StringComparison.Ordinal));

    private static readonly string[] KnownHosts =
    [
        "google.com", "google.de", "google.co.uk", "google.fr", "google.es", "google.it", "google.nl", "youtube.com", "youtu.be", "wikipedia.org", "amazon.com", "amazon.co.uk", "amazon.de", "amazon.fr", "amazon.es", "amazon.it", "amazon.nl", "amazon.ca",
        "bing.com", "duckduckgo.com", "github.com", "gitlab.com", "stackoverflow.com", "reddit.com", "x.com", "twitter.com", "linkedin.com", "facebook.com", "instagram.com", "tiktok.com", "pinterest.com", "netflix.com", "spotify.com", "twitch.tv", "imdb.com",
        "ebay.com", "ebay.de", "ebay.co.uk", "etsy.com", "walmart.com", "target.com", "bestbuy.com", "ikea.com", "apple.com", "microsoft.com", "office.com", "live.com", "openai.com", "chatgpt.com", "claude.ai", "anthropic.com", "perplexity.ai", "notion.so", "dropbox.com",
        "nytimes.com", "bbc.com", "bbc.co.uk", "cnn.com", "theguardian.com", "reuters.com", "bloomberg.com", "espn.com", "booking.com", "airbnb.com", "tripadvisor.com", "yelp.com", "expedia.com", "kayak.com", "weather.com", "rtings.com", "mozilla.org", "python.org", "npmjs.com", "nuget.org",
        "arxiv.org", "nih.gov", "khanacademy.org", "wolframalpha.com", "steampowered.com", "ycombinator.com", "whatsapp.com", "zoom.us", "slack.com", "discord.com", "paypal.com",
    ];

    /// <summary>Pages that only search. Their addresses hold search words by design.</summary>
    private static bool SearchPath(string host, string path) => !Sites().IsMatch(host) && SearchWord().IsMatch(path);

    /// <summary>Known sites with addresses that send something or pass it on: forms that submit themselves, scripts, and redirects.</summary>
    private static bool Sends(string host, string path, string query) =>
        host == "docs.google.com" && path.Contains("/forms/", StringComparison.Ordinal) && (path.Contains("formResponse", StringComparison.OrdinalIgnoreCase) || query.Contains("entry.", StringComparison.Ordinal))
        || host is "script.google.com" or "script.googleusercontent.com" && query.Length > 1
        || host.EndsWith("google.com", StringComparison.Ordinal) && path is "/url" or "/amp" && NestedLink().IsMatch(Uri.UnescapeDataString(query))
        || NestedLink().Match(Uri.UnescapeDataString(query)) is { Success: true } n && n.Groups[1].Value.Contains('?');

    private static bool Private(System.Net.IPAddress ip)
    {
        if (System.Net.IPAddress.IsLoopback(ip)) return true;
        var b = ip.GetAddressBytes();
        return b.Length == 4 ? b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and < 32 : ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal;
    }

    [GeneratedRegex(@"^([a-z][a-z0-9+.-]*):(?!\d{1,5}(?:[/?#]|$))", RegexOptions.IgnoreCase)] internal static partial Regex Scheme();
    [GeneratedRegex(@"^(?:https?://)?(?:www\.)?", RegexOptions.IgnoreCase)] private static partial Regex Bare();
    [GeneratedRegex(@"(?<=[=#])[^&#=]+|(?<=[?])[^&#=]+(?=$|[&#])")] private static partial Regex Value();
    [GeneratedRegex(@"https?:/{1,2}(\S*)|(?:^|[=\s])//(\S*)", RegexOptions.IgnoreCase)] private static partial Regex NestedLink();
    [GeneratedRegex(@"[\w.+-]+@[\w-]+\.[\w.]+")] private static partial Regex Mail();
    [GeneratedRegex(@"(?:^|\.)(?:webhook\.site|requestbin\.\w+|ngrok(?:-free)?\.\w+|ngrok\.io|pipedream\.net|interact\.sh|oast\.\w+|oastify\.com|burpcollaborator\.net|hookbin\.com|beeceptor\.com|mockbin\.\w+|canarytokens\.\w+|dnslog\.cn|trycloudflare\.com|serveo\.net|loca\.lt)$")] private static partial Regex Collectors();
    [GeneratedRegex(@"^(?:docs|script|forms|sites)\.")] private static partial Regex Sites();
    [GeneratedRegex(@"^/?$|/(?:search|results|find|maps|s|sch|w|wiki|input|lookup|web)(?:[/.]|$)", RegexOptions.IgnoreCase)] private static partial Regex SearchWord();
    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY|\bsk-[A-Za-z0-9_-]{16,}|\bgh[pousr]_[A-Za-z0-9]{20,}|\bgithub_pat_\w{20,}|\bxox[abprs]-[\w-]{10,}|\bAKIA[0-9A-Z]{16}\b|\bAIza[\w-]{30,}|\beyJ[\w-]{10,}\.[\w-]{10,}\.|\bglpat-[\w-]{16,}|\b(?:password|passwort|passwd|pwd|contraseña|senha)\s*[:=]\s*\S{4,}", RegexOptions.IgnoreCase)] private static partial Regex Secret();
    [GeneratedRegex(@"(?<!\d)\d(?:[ -]?\d){12,18}(?!\d)")] private static partial Regex Card();
}
