using System.Globalization;
using System.Text.RegularExpressions;

namespace Cue.Core.Pc;

public enum FindOrder { Best, Newest, Oldest, Largest }

/// <summary>What a request such as "the pdf I downloaded yesterday" asks for.</summary>
public sealed partial record FindQuery
{
    /// <summary>Words that must be in the name (or in the folder's name).</summary>
    public IReadOnlyList<string> Words { get; init; } = [];
    /// <summary>File endings without the dot, or none for any.</summary>
    public IReadOnlyList<string> Endings { get; init; } = [];
    /// <summary>The words that gave the endings, such as "deck". Tried as name words when no such file is there.</summary>
    public IReadOnlyList<string> KindWords { get; init; } = [];
    public bool FoldersOnly { get; init; }
    public bool Screenshots { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    /// <summary>The time words as said: "yesterday".</summary>
    public string When { get; init; } = "";
    /// <summary>
    /// The month or the whole year (month 0) that was asked for. "The statement from March" is often called that and came in April,
    /// so a name that carries the date counts as well as the file's own date.
    /// </summary>
    public (int Year, int Month)? Period { get; init; }
    /// <summary>The time is when the file came to this PC, not when it was changed.</summary>
    public bool Arrived { get; init; }
    public FindOrder Order { get; init; }
    /// <summary>A KnownPlaces name, or null for everywhere.</summary>
    public string? Place { get; init; }

    private static readonly string[] WordDocs = ["docx", "doc", "docm", "odt", "rtf", "gdoc"];
    private static readonly string[] Sheets = ["xlsx", "xls", "xlsm", "csv", "ods", "gsheet", "xlsb"];
    private static readonly string[] Decks = ["pptx", "ppt", "ppsx", "pptm", "odp", "gslides", "key"];
    private static readonly string[] Pictures = ["png", "jpg", "jpeg", "heic", "webp", "gif", "bmp", "tif", "tiff", "svg", "raw", "dng"];
    private static readonly string[] Films = ["mp4", "mov", "mkv", "avi", "webm", "wmv", "m4v"];
    private static readonly string[] Sounds = ["mp3", "m4a", "wav", "flac", "aac", "ogg", "wma", "opus"];

    private static readonly Dictionary<string, string[]> Kinds = Build();

    private static Dictionary<string, string[]> Build()
    {
        var map = new Dictionary<string, string[]>();
        void Add(string[] endings, params string[] words) { foreach (var w in words) map[w] = endings; }
        Add(["pdf"], "pdf", "pdfs");
        Add(WordDocs, "worddoc", "docx", "docs", "odt", "rtf");
        Add([.. WordDocs, "pdf", "txt", "md"], "document", "documents", "doc");
        Add(Sheets, "spreadsheet", "spreadsheets", "excel", "xlsx", "xls", "sheet", "sheets", "workbook");
        Add(["csv"], "csv", "csvs");
        Add(Decks, "presentation", "presentations", "powerpoint", "powerpoints", "slides", "slideshow", "deck", "pptx", "ppt", "slide");
        Add(Pictures, "picture", "pictures", "photo", "photos", "image", "images", "pic", "pics");
        Add(["png"], "png", "pngs"); Add(["jpg", "jpeg"], "jpg", "jpeg", "jpgs"); Add(["heic"], "heic"); Add(["gif"], "gif", "gifs"); Add(["svg"], "svg", "svgs");
        Add(Films, "video", "videos", "movie", "movies", "clip", "clips", "screenrecording"); Add(["mp4"], "mp4", "mp4s"); Add(["mov"], "mov");
        Add(Sounds, "audio", "song", "songs", "voicememo", "mp3s"); Add(["mp3"], "mp3"); Add(["wav"], "wav");
        Add([.. Films, .. Sounds], "recording", "recordings");
        Add(["zip", "7z", "rar", "tar", "gz", "tgz"], "zip", "zips", "archive", "archives");
        Add(["exe", "msi", "msix", "appx", "msixbundle"], "installer", "installers", "setup"); Add(["exe"], "exe"); Add(["msi"], "msi");
        Add(["txt", "md", "log"], "textfile", "txt"); Add(["md"], "markdown", "md");
        Add(["epub", "mobi", "azw3"], "ebook", "ebooks", "epub");
        Add(["py", "ipynb"], "python"); Add(["ipynb"], "notebook"); Add(["psd"], "psd"); Add(["ics"], "ics"); Add(["html", "htm"], "html"); Add(["json"], "json");
        Add(["stl", "3mf", "obj", "step", "stp"], "stl", "3mf"); Add(["ttf", "otf"], "font", "fonts");
        return map;
    }

    private static readonly HashSet<string> Harmless =
        [.. WordDocs, .. Sheets, .. Decks, .. Pictures, .. Films, .. Sounds, "pdf", "txt", "md", "log", "csv", "json", "epub", "mobi", "azw3", "zip", "7z", "rar", "psd", "ics", "tex", "ipynb"];

    /// <summary>
    /// A file that only shows something. Whoever opens a file that was found by a guess must check this: a program, a script or a
    /// document with macros needs its full name in the step, so that Safety can ask the owner.
    /// </summary>
    public static bool IsHarmless(string ending) => Harmless.Contains(ending) && ending is not ("docm" or "xlsm" or "xlsb" or "pptm");

    /// <summary>Words that carry no meaning in a request for a file.</summary>
    private static readonly HashSet<string> Empty =
    [
        "the", "a", "an", "my", "i", "me", "we", "our", "that", "which", "this", "these", "those", "it", "is", "are", "was", "were", "in", "on", "at", "of", "for", "from", "to", "by", "with", "under",
        "file", "files", "named", "called", "titled", "name", "about", "all", "any", "some", "please", "find", "search", "look", "looking", "where", "show", "get", "got", "open", "opened", "have", "had", "been",
        "downloaded", "saved", "made", "created", "edited", "changed", "worked", "working", "wrote", "written", "modified", "added", "received", "took", "taken", "put", "used", "using", "just", "there", "one", "ones",
        "and", "or", "ago", "around", "sent", "exported", "scanned", "inside", "within", "during", "since", "copy", "version", "most", "ending", "extension", "type", "folder", "directory", "recorded",
        "thing", "things", "stuff", "something", "item", "items", "what", "whats", "did", "do", "does", "them", "opening",
    ];

    /// <summary>Endings that count as one when typed, "resume.docx" or "resume docx".</summary>
    private static bool IsEnding(string w) => Kinds.ContainsKey(w);

    // ---- reading the request ----

    private const string N = @"(?<n>\d{1,3}|an?|one|two|three|four|five|six|seven|eight|nine|ten|a few|few|a couple(?: of)?|couple(?: of)?)";
    private const string Unit = @"(?<u>minute|hour|day|week|month|year)s?";
    private const string Lead = @"(?<lead>since |from |in |on |during |within |over |of |before )?(?:the )?";
    private const string Day = @"(?<day>monday|tuesday|wednesday|thursday|friday|saturday|sunday)";
    private const string Month = @"(?<m>january|february|march|april|may|june|july|august|september|october|november|december|jan|feb|mar|apr|jun|jul|aug|sept|sep|oct|nov|dec)";

    [GeneratedRegex(@"\b" + Lead + @"(?:last|past) " + N + " " + Unit + @"\b")] private static partial Regex LastSome();
    [GeneratedRegex(@"\b" + Lead + N + " " + Unit + @" ago\b")] private static partial Regex Ago();
    [GeneratedRegex(@"\b" + Lead + @"past (?<u>hour|day|week|month|year)\b")] private static partial Regex Past();
    [GeneratedRegex(@"\b" + Lead + @"(?<w>day before yesterday|yesterday morning|yesterday afternoon|yesterday evening|yesterday|last night|this morning|this afternoon|this evening|tonight|today|last hour|last weekend|this weekend|this week|last week|this month|last month|this year|last year)(?:'s)?\b")] private static partial Regex Named();
    [GeneratedRegex(@"\b" + Lead + @"(?<last>last |this |past )?" + Day + @"(?:'s)?\b")] private static partial Regex Weekday();
    [GeneratedRegex(@"\b" + Lead + @"(?<y>(?:19|20)\d\d)-(?<mm>\d\d)-(?<d>\d\d)\b")] private static partial Regex Iso();
    [GeneratedRegex(@"\b" + Lead + Month + @" (?<d>\d{1,2})(?:st|nd|rd|th)?(?:,? (?<y>(?:19|20)\d\d))?\b")] private static partial Regex MonthDay();
    [GeneratedRegex(@"\b" + Lead + @"(?<d>\d{1,2})(?:st|nd|rd|th)? (?:of )?" + Month + @"(?:,? (?<y>(?:19|20)\d\d))?\b")] private static partial Regex DayMonth();
    [GeneratedRegex(@"\b(?:(?<lead>since |from |in |during )(?:last )?" + Month + @"(?: (?<y>(?:19|20)\d\d))?|" + Month + @" (?<y>(?:19|20)\d\d))\b")] private static partial Regex MonthOnly();
    [GeneratedRegex(@"\b(?<lead>since |from |in |during )(?<y>(?:19|20)\d\d)\b")] private static partial Regex YearOnly();
    [GeneratedRegex(@"\b(?:in|on|from|under|inside|within|at)? ?(?:my |the )?(?<p>downloads?|desktop|documents|pictures|videos|music|one ?drive|screenshots)(?<f> folder| directory)?\b")] private static partial Regex PlaceWords();
    [GeneratedRegex(@"[""\u201C](?<q>[^""\u201D]+)[""\u201D]")] private static partial Regex Quoted();
    [GeneratedRegex(@"\b(?:i(?:'ve)?|we|that|which|was|were|just|got|have|recently)(?: just| recently)? (?:downloaded|saved)\b|\bdownloaded\b")] private static partial Regex Downloaded();
    [GeneratedRegex(@"\b(?:latest|newest|most recent(?:ly)?|recent(?:ly)?|last)\b")] private static partial Regex NewestWords();
    [GeneratedRegex(@"\b(?:oldest|earliest)\b")] private static partial Regex OldestWords();
    [GeneratedRegex(@"\b(?:largest|biggest|huge|(?:large|big)(?= (?:files?|videos?|movies?|downloads?)))\b")] private static partial Regex LargestWords();

    /// <param name="now">The PC's local time.</param>
    public static FindQuery Parse(string said, DateTime now)
    {
        var q = new FindQuery();
        // Lower case first, so every pattern can be plain.
        var text = " " + said.ToLowerInvariant().Replace('\u2019', '\'').Replace("*.", " ") + " ";

        var fixedWords = new List<string>();
        foreach (Match m in Quoted().Matches(text)) fixedWords.AddRange(Pc.Words.Split(m.Groups["q"].Value));
        text = Quoted().Replace(text, " ");

        text = Regex.Replace(text, @"\bword (?:doc|docs|document|documents|file|files)\b|\b(?:doc|microsoft word) files?\b", " worddoc ");
        text = Regex.Replace(text, @"\bpower point\b", "powerpoint");
        text = Regex.Replace(text, @"\bscreen ?shots?\b", "screenshot");
        text = Regex.Replace(text, @"\bscreen recordings?\b", "screenrecording");
        text = Regex.Replace(text, @"\bvoice (?:memo|note|recording)s?\b", "voicememo");
        text = Regex.Replace(text, @"\btext files?\b", "textfile");

        (q, text) = ReadTime(q, text, now);

        if (Downloaded().IsMatch(text)) { q = q with { Arrived = true, Place = text.Contains("saved", StringComparison.Ordinal) ? null : "downloads" }; text = Downloaded().Replace(text, " "); }
        if (LargestWords().IsMatch(text)) { q = q with { Order = FindOrder.Largest }; text = LargestWords().Replace(text, " "); }
        else if (OldestWords().IsMatch(text)) { q = q with { Order = FindOrder.Oldest }; text = OldestWords().Replace(text, " "); }
        else if (NewestWords().IsMatch(text) || Regex.IsMatch(text, @"\bjust\b")) { q = q with { Order = FindOrder.Newest }; text = NewestWords().Replace(text, " "); }

        // "in documents" is a place; "documents from march" is a kind of file.
        foreach (Match m in PlaceWords().Matches(text))
        {
            var p = m.Groups["p"].Value.Replace(" ", "");
            var isPlace = m.Groups["f"].Success || p.StartsWith("download", StringComparison.Ordinal) || p is "desktop" or "onedrive" || Regex.IsMatch(m.Value, @"^ ?(?:in|on|under|inside|within|at)\b");
            if (!isPlace) continue;
            q = q with { Place = p.StartsWith("download", StringComparison.Ordinal) ? "downloads" : p };
            text = text.Remove(m.Index, m.Length).Insert(m.Index, " ");
            break;
        }

        var folders = Regex.IsMatch(text, @"\b(?:folder|directory)\b");
        var words = Pc.Words.Split(text);
        var endings = new List<string>();
        var kindWords = new List<string>();
        var names = new List<string>(fixedWords);
        foreach (var w in words)
        {
            if (w == "screenshot") { q = q with { Screenshots = true }; kindWords.Add(w); continue; }
            if (w == "excel" && words.Contains("sheet")) continue;
            if (IsEnding(w)) { foreach (var e in Kinds[w]) if (!endings.Contains(e)) endings.Add(e); kindWords.Add(w); continue; }
            if (Empty.Contains(w)) continue;
            names.Add(w);
        }
        if (q.Screenshots) endings = [.. Pictures];
        // "word" alone or next to nothing else means the program's files.
        if (names is ["word"] && fixedWords.Count == 0 && endings.Count == 0) { names.Clear(); endings.AddRange(WordDocs); kindWords.Add("word"); }
        if (folders && endings.Count > 0) { names.AddRange(kindWords); endings.Clear(); kindWords.Clear(); }

        q = q with { Words = names.Distinct().Take(8).ToList(), Endings = endings, KindWords = kindWords, FoldersOnly = folders };
        // Without a name, the newest is what people mean: "the pdf from yesterday".
        return q.Words.Count == 0 && q.Order == FindOrder.Best ? q with { Order = FindOrder.Newest } : q;
    }

    private static (FindQuery, string) ReadTime(FindQuery q, string text, DateTime now)
    {
        var today = now.Date;
        var week = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        DateTime month = new(today.Year, today.Month, 1), year = new(today.Year, 1, 1);

        (FindQuery, string) Take(Match m, DateTime from, DateTime? to)
        {
            // "since monday" runs until now; "before march" is everything earlier.
            var lead = m.Groups["lead"].Value.Trim();
            var set = lead switch
            {
                "since" => q with { From = from },
                "before" => q with { To = from },
                _ => q with { From = from, To = to },
            };
            return (set with { When = m.Value.Trim() }, text.Remove(m.Index, m.Length).Insert(m.Index, " "));
        }

        if (Ago().Match(text) is { Success: true } ago)
        {
            var n = Number(ago.Groups["n"].Value);
            return ago.Groups["u"].Value switch
            {
                "minute" => Take(ago, now.AddMinutes(-n - 10), null),
                "hour" => Take(ago, now.AddHours(-n - 1), now.AddHours(-n + 1)),
                // "Two weeks ago" is a guess, so the days around it count too.
                "day" => Take(ago, today.AddDays(-n), today.AddDays(-n + 1)),
                "week" => Take(ago, today.AddDays(-7 * n - 4), today.AddDays(-7 * n + 5)),
                "month" => Take(ago, today.AddMonths(-n).AddDays(-20), today.AddMonths(-n).AddDays(20)),
                _ => Take(ago, today.AddYears(-n).AddDays(-190), today.AddYears(-n).AddDays(190)),
            };
        }
        if (LastSome().Match(text) is { Success: true } some)
        {
            var n = Number(some.Groups["n"].Value);
            return Take(some, Back(now, some.Groups["u"].Value, n), null);
        }
        if (Named().Match(text) is { Success: true } named)
        {
            var saturday = week.AddDays(5);
            return named.Groups["w"].Value switch
            {
                "today" => Take(named, today, null),
                "this morning" => Take(named, today, today.AddHours(12.5)),
                "this afternoon" => Take(named, today.AddHours(11.5), today.AddHours(18.5)),
                "this evening" or "tonight" => Take(named, today.AddHours(16.5), null),
                "yesterday" => Take(named, today.AddDays(-1), today),
                "yesterday morning" => Take(named, today.AddDays(-1), today.AddHours(-11.5)),
                "yesterday afternoon" => Take(named, today.AddHours(-12.5), today.AddHours(-5.5)),
                "yesterday evening" => Take(named, today.AddHours(-7.5), today.AddHours(2)),
                "last night" => Take(named, today.AddHours(-7), today.AddHours(5)),
                "day before yesterday" => Take(named, today.AddDays(-2), today.AddDays(-1)),
                "last hour" => Take(named, now.AddHours(-1.2), null),
                "this week" => Take(named, week.AddDays(-1), null),
                // People start the week on Sunday or Monday; both are in.
                "last week" => Take(named, week.AddDays(-8), week),
                "this weekend" => Take(named, today >= saturday ? saturday : saturday.AddDays(-7), null),
                "last weekend" => Take(named, today >= saturday.AddDays(1) ? saturday : saturday.AddDays(-7), today >= saturday.AddDays(1) ? null : week),
                "this month" => Of(month, true, Take(named, month, null)),
                "last month" => Of(month.AddMonths(-1), true, Take(named, month.AddMonths(-1), month)),
                "this year" => Of(year, false, Take(named, year, null)),
                _ => Of(year.AddYears(-1), false, Take(named, year.AddYears(-1), year)),
            };
        }
        if (Past().Match(text) is { Success: true } past) return Take(past, Back(now, past.Groups["u"].Value, 1), null);
        if (Iso().Match(text) is { Success: true } iso && Make(iso, int.Parse(iso.Groups["mm"].Value, CultureInfo.InvariantCulture)) is { } d0) return Take(iso, d0, d0.AddDays(1));
        foreach (var m in new[] { MonthDay().Match(text), DayMonth().Match(text) })
            if (m.Success && Make(m, MonthOf(m.Groups["m"].Value)) is { } d1)
            {
                if (!m.Groups["y"].Success && d1 > today) d1 = d1.AddYears(-1);
                return Take(m, d1, d1.AddDays(1));
            }
        if (Weekday().Match(text) is { Success: true } wd)
        {
            var day = Array.IndexOf(["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"], wd.Groups["day"].Value);
            var back = ((int)today.DayOfWeek - day + 7) % 7;
            if (back == 0 && wd.Groups["last"].Value.StartsWith("last", StringComparison.Ordinal)) back = 7;
            var at = today.AddDays(-back);
            return Take(wd, at, at.AddDays(1));
        }
        if (MonthOnly().Match(text) is { Success: true } mo)
        {
            var m = MonthOf(mo.Groups["m"].Value);
            var y = mo.Groups["y"].Success ? int.Parse(mo.Groups["y"].Value, CultureInfo.InvariantCulture) : m > today.Month ? today.Year - 1 : today.Year;
            var from = new DateTime(y, m, 1);
            return Of(from, true, Take(mo, from, from.AddMonths(1)));
        }
        if (YearOnly().Match(text) is { Success: true } yo)
        {
            var from = new DateTime(int.Parse(yo.Groups["y"].Value, CultureInfo.InvariantCulture), 1, 1);
            return Of(from, false, Take(yo, from, from.AddYears(1)));
        }
        return (q, text);

        static (FindQuery, string) Of(DateTime start, bool month, (FindQuery Query, string Text) taken) =>
            taken.Query is { From: { } a, To: var b } && a == start && (b is null || b > a) && !taken.Query.When.StartsWith("since", StringComparison.Ordinal)
                ? (taken.Query with { Period = (start.Year, month ? start.Month : 0) }, taken.Text) : taken;

        DateTime? Make(Match m, int mm)
        {
            var y = m.Groups["y"].Success ? int.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture) : today.Year;
            var d = int.Parse(m.Groups["d"].Value, CultureInfo.InvariantCulture);
            return mm is >= 1 and <= 12 && d >= 1 && d <= DateTime.DaysInMonth(y, mm) ? new DateTime(y, mm, d) : null;
        }
    }

    private static DateTime Back(DateTime now, string unit, int n) => unit switch
    {
        "minute" => now.AddMinutes(-n), "hour" => now.AddHours(-n), "day" => now.Date.AddDays(-n), "week" => now.Date.AddDays(-7 * n), "month" => now.Date.AddMonths(-n), _ => now.Date.AddYears(-n),
    };

    private static int MonthOf(string m) => Array.IndexOf(["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"], m[..3]) + 1;

    private static int Number(string n) => n switch
    {
        "a" or "an" or "one" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6, "seven" => 7, "eight" => 8, "nine" => 9, "ten" => 10,
        _ when n.Contains("few", StringComparison.Ordinal) => 4, _ when n.Contains("couple", StringComparison.Ordinal) => 2,
        _ => int.TryParse(n, out var i) ? Math.Clamp(i, 1, 999) : 1,
    };
}
