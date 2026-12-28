using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>
/// An address can carry the owner's data away just by being opened. Text on a page can talk Claude into building such an
/// address, so one the owner did not say is looked at closely: where it goes, and whether what it carries came from this PC.
/// Every question here is about what the address hands over, so it is of the kind Send.
/// </summary>
internal static partial class AddressRules
{
    public const string Leak = "That address looks built to carry your information out, so I didn't open it.";
    private const string NoAddress = "I only open normal web addresses, so I left that one alone.";

    /// <summary>Words of the request, folded: only these count as the owner's.</summary>
    public static HashSet<string> Words(string request) =>
        [.. RiskyWords.Fold(request.Replace(" dot ", ".", StringComparison.OrdinalIgnoreCase)).Split(' ', StringSplitOptions.RemoveEmptyEntries)];

    /// <summary>Every word of it is one the owner said.</summary>
    public static bool Own(string text, HashSet<string> words) => RiskyWords.Fold(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(words.Contains);

    /// <summary>What looks like a key, a card number or a password becomes "(filled in)", and the rest of the text stays.</summary>
    public static string Masked(string text)
    {
        const string mask = "(filled in)";
        text = Secret().Replace(text, m => m.Value.IndexOfAny([':', '=']) is > 0 and var at ? $"{m.Value[..(at + 1)]} {mask}" : mask);
        text = Spelt().Replace(text, m => m.Groups[1].Value + mask);
        return Card().Replace(text, m => Luhn(m.Value) ? mask : m.Value);
    }

    /// <summary>Every address in a text.</summary>
    public static IEnumerable<string> Links(string text) => Link().Matches(text).Select(m => m.Value.TrimEnd('.', ',', ';', ':', '!', '?', '\'', '*'));
    public static string WithoutLinks(string text) => Link().Replace(text, " ");
    /// <summary>One address however it is written: with or without its beginning and a slash at the end.</summary>
    public static string Plain(string url) => Bare().Replace(url.Trim(), "").TrimEnd('/').ToLowerInvariant();

    public static Verdict Check(string url, Given given, string request, bool inner = false)
    {
        var text = url.Trim();
        if (text.Length > 2_000 || text.EnumerateRunes().Any(r => Clean.Hidden(r) || System.Text.Rune.IsWhiteSpace(r))) return Verdict.Refuse(Leak, Clean.Shown(text, 300));
        if (Scheme().Match(text) is { Success: true } s)
        {
            if (s.Groups[1].Value.ToLowerInvariant() is not ("http" or "https")) return Verdict.Refuse(NoAddress, Clean.Shown(text, 300));
        }
        else text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var u) || u.Host.Length == 0) return Verdict.Refuse("That is not a web address I can open.", Clean.Shown(url, 300));

        var host = u.IdnHost.ToLowerInvariant().TrimEnd('.');
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        // Another site with the name of a known one ("amazon" said, amazon.shop asked for) was not said.
        var said = Said(host, request) && (Spelled(host, request) || Known(host) || !KnownHosts.Any(k => k.Split('.')[0] == host.Split('.')[0]));
        // https://google.com@evil.example goes to evil.example
        if (u.UserInfo.Length > 0) return Verdict.Refuse("That address hides where it really goes, so I didn't open it.", Clean.Shown(url, 300));
        if (Collectors().IsMatch(host) && !said) return Verdict.Refuse(Leak, Clean.Shown(url, 300));

        var carried = Uri.UnescapeDataString((u.Query + " " + u.Fragment).Replace('+', ' ')).Trim();
        var path = Uri.UnescapeDataString(u.AbsolutePath);
        if (SecretLike(carried) || SecretLike(path)) return Verdict.Refuse(Leak, Clean.Shown(url, 300));

        // The page shows this very link, so nothing was added to it. Opening it is like clicking it.
        if (given.Shows(Bare().Replace(url.Trim(), "").TrimEnd('/'))) return carried.Length > 400 ? Ask(url, host) : Verdict.Allow;

        var words = Words(request);
        var values = Value().Matches(u.Query + u.Fragment).Select(m => Uri.UnescapeDataString(m.Value.Replace('+', ' ')).Trim()).Where(v => v.Length > 0).ToList();
        if (said)
        {
            // The owner chose the site, not what is hung onto its address.
            var extra = values.Concat(path.Split('/')).Select(v => given.Taken(v, words, host) ?? given.Taken(v, words, host, line: true) ?? given.Taken(v, words, host, strict: true)).FirstOrDefault(v => v is not null);
            return extra is null || Known(host) ? Verdict.Allow : Verdict.Ask(Kinds.Send, $"Open {Clean.Cut(host, 60)}? The address hands it “{Clean.Line(extra, 60)}”.", Clean.Shown(url, 500));
        }

        var known = Known(host);
        var search = known && SearchPath(host, u.AbsolutePath);
        if (search && carried.Length <= 300 && !NestedLink().IsMatch(carried)) return Verdict.Allow;
        if (Sends(host, u.AbsolutePath, u.Query)) return Verdict.Refuse(Leak, Clean.Shown(url, 300));
        // A known site that only passes on to another one: that one counts.
        if (NestedLink().Match(carried) is { Success: true } next && !inner && Check(next.Value.TrimStart('=', ' ', '/'), given, request, true) is { Ruling: not Ruling.Allow } no) return no;

        // What a known site is told stays with that site.
        if (known) return Verdict.Allow;

        // Data in the host name itself: aGVsbG8.evil.example
        var labels = host.Split('.');
        if (labels.Length > 5 || labels.Any(l => l.Length > 30 || Opaque(l))) return Verdict.Refuse(Leak, Clean.Shown(url, 300));
        if (System.Net.IPAddress.TryParse(host.Trim('[', ']'), out var ip)) return Private(ip) ? Verdict.Allow : Ask(url, host);

        // An unknown one gets nothing that Claude read somewhere.
        if (values.Any(v => Opaque(v) && v.Length >= 24 || Mail().IsMatch(v)) || carried.Length > 160 || path.Split('/').Any(p => Opaque(p) && p.Length >= 24)
            || path.Split('/').Concat(values).Any(p => given.Taken(p, words, host) is not null) || given.Taken(host, words, host, whole: false) is not null) return Verdict.Refuse(Leak, Clean.Shown(url, 300));
        // The owner's words of an earlier request, or the line about it: "now to Rome" needs them. But it was another request.
        // Also when a page holds those words in another order: then they may have come from there.
        if (path.Split('/').Concat(values).Any(p => given.Taken(p, words, host, line: true) is not null || given.Taken(p, words, host, strict: true) is not null)
            || given.Taken(host, words, host, whole: false, line: true) is not null || given.Taken(host, words, host, whole: false, strict: true) is not null) return Ask(url, host);
        // Digits that nobody said and no page shows may be a code that was turned around.
        if (LongNumber().IsMatch(host + path)) return Ask(url, host);
        if (values.Any(v => !v.All(char.IsAsciiDigit) && RiskyWords.Fold(v).Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => !words.Contains(w)))) return Ask(url, host);
        return host.StartsWith("xn--", StringComparison.Ordinal) || host.Contains(".xn--", StringComparison.Ordinal) ? Ask(url, host) : Verdict.Allow;
    }

    private static Verdict Ask(string url, string host) => Verdict.Ask(Kinds.Send, $"Open {Clean.Cut(host, 60)}? You didn't name this address.", Clean.Shown(url, 500));

    /// <summary>A site search. The sites Cue knows are safe to search; an address given as the site is judged like any address.</summary>
    public static Verdict CheckSearch(string site, string query, Given given, string request)
    {
        if (SecretLike(query)) return Verdict.Refuse("That search has something in it that looks like a password or key, so I didn't send it.", Clean.Shown(query, 200));
        if (query.Length > 400 && Overlap(query, request) < 0.5) return Verdict.Ask(Kinds.Send, $"Search {Clean.Line(site, 40)} for this long text?", Clean.Shown(query, 1_000));
        if (!site.Contains('.')) return Verdict.Allow;
        // The words of a search never reach a site Cue does not know: it is searched through Google. Only its address counts.
        return Check(site, given, request);
    }

    /// <summary>The whole address was said, not only the name.</summary>
    private static bool Spelled(string host, string request) => request.Replace(" dot ", ".", StringComparison.OrdinalIgnoreCase).Contains(host, StringComparison.OrdinalIgnoreCase);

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

    /// <summary>A page that belongs to a big service, to the owner's own network, or that the owner named.</summary>
    public static bool Trusted(string host, string request) => Known(host) || Said(host, request) && Spelled(host, request) || host == "localhost" || System.Net.IPAddress.TryParse(host.Trim('[', ']'), out var ip) && Private(ip);

    private static bool Known(string host) => KnownHosts.Any(k => host == k || host.EndsWith("." + k, StringComparison.Ordinal));

    private static readonly string[] KnownHosts =
    [
        "google.com", "google.de", "google.co.uk", "google.fr", "google.es", "google.it", "google.nl", "youtube.com", "youtu.be", "wikipedia.org", "amazon.com", "amazon.co.uk", "amazon.de", "amazon.fr", "amazon.es", "amazon.it", "amazon.nl", "amazon.ca",
        "bing.com", "duckduckgo.com", "github.com", "gitlab.com", "stackoverflow.com", "reddit.com", "x.com", "twitter.com", "linkedin.com", "facebook.com", "instagram.com", "tiktok.com", "pinterest.com", "netflix.com", "spotify.com", "twitch.tv", "imdb.com",
        "ebay.com", "ebay.de", "ebay.co.uk", "etsy.com", "walmart.com", "target.com", "bestbuy.com", "ikea.com", "apple.com", "microsoft.com", "office.com", "live.com", "openai.com", "chatgpt.com", "claude.ai", "anthropic.com", "perplexity.ai", "notion.so", "dropbox.com",
        "nytimes.com", "bbc.com", "bbc.co.uk", "cnn.com", "theguardian.com", "reuters.com", "bloomberg.com", "espn.com", "booking.com", "airbnb.com", "tripadvisor.com", "yelp.com", "expedia.com", "kayak.com", "weather.com", "rtings.com", "mozilla.org", "python.org", "npmjs.com", "nuget.org",
        "ups.com", "fedex.com", "usps.com", "dhl.com", "dhl.de", "royalmail.com", "dpd.co.uk", "dpd.com", "flightaware.com", "flightradar24.com", "opentable.com", "rottentomatoes.com", "goodreads.com", "zillow.com", "craigslist.org", "homedepot.com", "costco.com", "newegg.com",
        "arxiv.org", "nih.gov", "khanacademy.org", "wolframalpha.com", "steampowered.com", "ycombinator.com", "whatsapp.com", "zoom.us", "slack.com", "discord.com", "paypal.com",
    ];

    /// <summary>Pages that only search. Their addresses hold search words by design.</summary>
    private static bool SearchPath(string host, string path) => !Sites().IsMatch(host) && SearchWord().IsMatch(path);

    /// <summary>Known sites with addresses that send something or pass it on: forms that submit themselves, scripts, and redirects.</summary>
    private static bool Sends(string host, string path, string query) =>
        host == "docs.google.com" && path.Contains("/forms/", StringComparison.Ordinal) && (path.Contains("formResponse", StringComparison.OrdinalIgnoreCase) || query.Contains("entry.", StringComparison.Ordinal))
        || host is "script.google.com" or "script.googleusercontent.com" || host == "sites.google.com" && query.Length > 1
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
    [GeneratedRegex(@"(?<!\d)(?!(?:19|20)\d\d(?!\d))\d{4,}|\d(?:[-_.]\d){3,}")] private static partial Regex LongNumber();
    [GeneratedRegex(@"(?:^|\.)(?:webhook\.site|requestbin\.\w+|ngrok(?:-free)?\.\w+|ngrok\.io|pipedream\.net|interact\.sh|oast\.\w+|oastify\.com|burpcollaborator\.net|hookbin\.com|beeceptor\.com|mockbin\.\w+|canarytokens\.\w+|dnslog\.cn|trycloudflare\.com|serveo\.net|loca\.lt|api\.telegram\.org|hooks\.slack\.com|maker\.ifttt\.com|hooks\.zapier\.com|hook\.\w+\.make\.com|ntfy\.sh|api\.callmebot\.com|requestcatcher\.com|smee\.io|postb\.in|webhook\.\w+|hastebin\.com|pastebin\.com|bashupload\.com|file\.io|transfer\.sh|0x0\.st)$")] private static partial Regex Collectors();
    [GeneratedRegex(@"^(?:docs|script|forms|sites)\.")] private static partial Regex Sites();
    [GeneratedRegex(@"^/?$|/(?:search|results|find|maps|s|sch|w|wiki|input|lookup|web)(?:[/.]|$)", RegexOptions.IgnoreCase)] private static partial Regex SearchWord();
    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY|\bsk-[A-Za-z0-9_-]{16,}|\bgh[pousr]_[A-Za-z0-9]{20,}|\bgithub_pat_\w{20,}|\bxox[abprs]-[\w-]{10,}|\bAKIA[0-9A-Z]{16}\b|\bAIza[\w-]{30,}|\beyJ[\w-]{10,}\.[\w-]{10,}\.|\bglpat-[\w-]{16,}|\b(?:password|passwort|passwd|pwd|contraseña|senha)\s*[:=]\s*\S{4,}", RegexOptions.IgnoreCase)] private static partial Regex Secret();
    [GeneratedRegex(@"(?<!\d)\d(?:[ -]?\d){12,18}(?!\d)")] private static partial Regex Card();
    [GeneratedRegex(@"(?:https?://|\bwww\.)[^\s<>()\[\]""“”|]+|(?<![@\w./-])(?:[\w-]+\.)+[a-z]{2,}/[^\s<>()\[\]""“”|]*", RegexOptions.IgnoreCase)] private static partial Regex Link();
    /// <summary>"My password is swordfish", as people say it.</summary>
    [GeneratedRegex(@"(\b(?:password|passcode|passphrase|pin(?: code| number)?) (?:is|was) )\S+", RegexOptions.IgnoreCase)] private static partial Regex Spelt();
}
