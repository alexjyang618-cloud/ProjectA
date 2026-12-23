using Cue.Core.Pc;

namespace Cue.Core.Tests.Pc;

public class FindTests
{
    /// <summary>A Wednesday morning.</summary>
    private static readonly DateTime Now = new(2026, 12, 23, 8, 30, 0);
    private static FindQuery Q(string said) => FindQuery.Parse(said, Now);

    [Theory]
    [InlineData("the pdf I downloaded yesterday", "", "pdf", "2026-12-22 00:00", "2026-12-23 00:00", "downloads")]
    [InlineData("resume docx", "resume", "docx", null, null, null)]
    [InlineData("resume.docx", "resume", "docx", null, null, null)]
    [InlineData("tax pdf 2025", "tax 2025", "pdf", null, null, null)]
    [InlineData("photos from last week", "", "jpg", "2026-12-13 00:00", "2026-12-21 00:00", null)]
    [InlineData("the presentation I worked on this morning", "", "pptx", "2026-12-23 00:00", "2026-12-23 12:30", null)]
    [InlineData("budget spreadsheet from march", "budget", "xlsx", "2026-03-01 00:00", "2026-04-01 00:00", null)]
    [InlineData("invoice from 2024", "invoice", "", "2024-01-01 00:00", "2025-01-01 00:00", null)]
    [InlineData("notes on my desktop", "notes", "", null, null, "desktop")]
    [InlineData("lab report in the downloads folder", "lab report", "", null, null, "downloads")]
    [InlineData("word document about photosynthesis", "photosynthesis", "docx", null, null, null)]
    [InlineData("the essay from last friday", "essay", "", "2026-12-18 00:00", "2026-12-19 00:00", null)]
    [InlineData("zip files from the last 3 days", "", "zip", "2026-12-20 00:00", null, null)]
    [InlineData("documents from two days ago", "", "docx", "2026-12-21 00:00", "2026-12-22 00:00", null)]
    [InlineData("contract march 5", "contract", "", "2026-03-05 00:00", "2026-03-06 00:00", null)]
    [InlineData("contract 2026-12-01", "contract", "", "2026-12-01 00:00", "2026-12-02 00:00", null)]
    [InlineData("march report", "march report", "", null, null, null)]
    [InlineData("everything about may", "everything may", "", null, null, null)]
    [InlineData("files changed since monday", "", "", "2026-12-21 00:00", null, null)]
    [InlineData("\"my file about me\" pdf", "my file about me", "pdf", null, null, null)]
    [InlineData("*.pdf", "", "pdf", null, null, null)]
    [InlineData("the word file", "", "docx", null, null, null)]
    [InlineData("word list", "word list", "", null, null, null)]
    [InlineData("excel sheet budget", "budget", "xlsx", null, null, null)]
    [InlineData("résumé", "resume", "", null, null, null)]
    [InlineData("scholarship letter", "scholarship letter", "", null, null, null)]
    [InlineData("the last thing I downloaded", "", "", null, null, "downloads")]
    [InlineData("what did I download today", "", "", "2026-12-23 00:00", null, "downloads")]
    public void Reads_what_people_say(string said, string words, string ending, string? from, string? to, string? place)
    {
        var q = Q(said);
        Assert.Equal(words, string.Join(' ', q.Words));
        if (ending.Length == 0) Assert.Empty(q.Endings); else Assert.Contains(ending, q.Endings);
        Assert.Equal(from, q.From?.ToString("yyyy-MM-dd HH:mm"));
        Assert.Equal(to, q.To?.ToString("yyyy-MM-dd HH:mm"));
        Assert.Equal(place, q.Place);
    }

    [Fact]
    public void Reads_order_folders_and_screenshots()
    {
        var shot = Q("latest screenshot");
        Assert.True(shot.Screenshots && shot.Order == FindOrder.Newest && shot.Endings.Contains("png") && shot.Words.Count == 0);
        Assert.Equal(FindOrder.Largest, Q("the biggest video").Order);
        Assert.Equal(FindOrder.Largest, Q("large videos").Order);
        Assert.Equal(FindOrder.Oldest, Q("oldest photo").Order);
        Assert.Equal(FindOrder.Newest, Q("the last pdf").Order);
        Assert.Equal(FindOrder.Newest, Q("the file I just downloaded").Order);
        Assert.Equal("downloads", Q("the file I just downloaded").Place);
        Assert.True(Q("the thesis folder").FoldersOnly);
        Assert.Equal(["thesis"], Q("the thesis folder").Words);
        Assert.True(Q("the file").Order == FindOrder.Newest);
    }

    [Fact]
    public void Any_text_can_be_read()
    {
        var random = new Random(7);
        string[] parts = ["last", "the", "31", "february", "march 32", "0", "years ago", "999 years ago", "since", "\"", "'", "%", "2026-13-45", "in", "folder", "\u0301", "*", "\\", "monday", "a few", "zip", "before", "last week", "🙂"];
        for (int i = 0; i < 3000; i++)
        {
            var said = string.Join(' ', Enumerable.Range(0, random.Next(1, 7)).Select(_ => parts[random.Next(parts.Length)]));
            var q = FindQuery.Parse(said, Now);
            var sql = SearchSql.Build(q, [@"C:\Users\o'brien"]);
            Assert.Equal(0, sql.Count(c => c == '\'') % 2);
        }
    }

    private static FileHit File(string path, string modified, long size = 1000, string? created = null, bool folder = false) =>
        new(path, size, DateTime.Parse(modified), DateTime.Parse(created ?? modified), folder);

    private static readonly FileHit[] Disk =
    [
        File(@"C:\Users\a\Downloads\Tax return 2025.pdf", "2026-04-02 10:00"),
        File(@"C:\Users\a\Documents\Taxes\2025 summary.pdf", "2026-03-02 10:00"),
        File(@"C:\Users\a\Documents\Syntax notes.pdf", "2026-12-20 10:00"),
        File(@"C:\Users\a\Downloads\lecture 9.pdf", "2026-12-22 15:00"),
        File(@"C:\Users\a\Downloads\lecture 8.pdf", "2026-12-15 15:00"),
        File(@"C:\Users\a\Downloads\old paper.pdf", "2019-01-01 00:00", created: "2026-12-22 18:00"),
        File(@"C:\Users\a\Documents\Resume.docx", "2026-10-01 09:00"),
        File(@"C:\Users\a\Documents\Resume old version for summer jobs.docx", "2026-12-01 09:00"),
        File(@"C:\Users\a\Documents\~$Resume.docx", "2026-12-23 08:00"),
        File(@"C:\Users\a\AppData\Local\Temp\Resume.docx", "2026-12-23 08:00"),
        File(@"C:\Users\a\Pictures\Screenshots\Screenshot 2026-12-22 101010.png", "2026-12-22 10:10"),
        File(@"C:\Users\a\Pictures\Screenshots\Screenshot 2026-12-23 080101.png", "2026-12-23 08:01"),
        File(@"C:\Users\a\Pictures\cat.png", "2026-12-23 08:20"),
        File(@"C:\Users\a\Documents\Thesis", "2026-12-23 08:20", folder: true),
        File(@"C:\Users\a\Documents\Thesis\chapter 1.docx", "2026-12-19 08:20"),
        File(@"C:\Users\a\Videos\trip.mp4", "2026-08-01 08:20", 3_000_000_000),
        File(@"C:\Users\a\Videos\clip.mp4", "2026-12-01 08:20", 5_000_000),
        File(@"C:\Users\a\Desktop\Q3 deck.pdf", "2026-12-01 08:20"),
    ];

    private static bool InPlace(string place, string path) => path.StartsWith(@"C:\Users\a\" + place, StringComparison.OrdinalIgnoreCase);
    private static FindRank.Outcome Find(string said) => FindRank.Choose(Q(said), Disk, Now, InPlace);

    [Theory]
    [InlineData("the pdf I downloaded yesterday", "old paper.pdf", 2)]
    [InlineData("latest screenshot", "Screenshot 2026-12-23 080101.png", 2)]
    [InlineData("resume docx", "Resume.docx", 2)]
    [InlineData("resume", "Resume.docx", 2)]
    [InlineData("my résumé", "Resume.docx", 2)]
    [InlineData("tax pdf 2025", "Tax return 2025.pdf", 2)]
    [InlineData("lecture pdf", "lecture 9.pdf", 2)]
    [InlineData("lectures from last week", "lecture 8.pdf", 1)]
    [InlineData("the biggest video", "trip.mp4", 2)]
    [InlineData("the thesis folder", "Thesis", 1)]
    [InlineData("thesis chapter", "chapter 1.docx", 1)]
    public void Puts_the_right_file_first(string said, string first, int count)
    {
        var o = Find(said);
        Assert.Equal("", o.Note);
        Assert.Equal(first, o.Hits[0].Name);
        Assert.True(o.Hits.Count >= count, string.Join(", ", o.Hits.Select(h => h.Name)));
    }

    private static readonly FileHit[] Papers =
    [
        File(@"C:\Users\a\Documents\Bank\Statement March 2026.pdf", "2026-04-02 10:00"),
        File(@"C:\Users\a\Documents\Bank\Statement February 2026.pdf", "2026-03-03 10:00"),
        File(@"C:\Users\a\Documents\Bank\Statement March 2025.pdf", "2025-04-02 10:00"),
        File(@"C:\Users\a\Documents\Bank\Statement 2026-11.pdf", "2026-12-02 10:00"),
        File(@"C:\Users\a\Documents\Bank\03-31-2026 statement card.pdf", "2026-04-09 10:00"),
        File(@"C:\Users\a\Documents\Tax return 2025.pdf", "2026-04-10 10:00"),
        File(@"C:\Users\a\Documents\Tax return 2024.pdf", "2025-04-10 10:00"),
        File(@"C:\Users\a\Documents\W-2 2025.pdf", "2026-02-01 10:00"),
        File(@"C:\Users\a\Documents\March of the penguins.pdf", "2026-11-01 10:00"),
        File(@"C:\Users\a\Documents\Jo CV 2026.pdf", "2026-09-01 10:00"),
        File(@"C:\Users\a\Documents\recovery plan.pdf", "2026-12-01 10:00"),
        File(@"C:\Users\a\Documents\Rental agreement.pdf", "2024-09-01 10:00"),
    ];

    [Theory]
    [InlineData("the statement from march", "Statement March 2026.pdf")]
    [InlineData("the statement from march 2025", "Statement March 2025.pdf")]
    [InlineData("the bank statement from last month", "Statement 2026-11.pdf")]
    [InlineData("card statement from march", "03-31-2026 statement card.pdf")]
    [InlineData("the tax pdf from last year", "Tax return 2025.pdf")]
    [InlineData("the tax return from 2025", "Tax return 2025.pdf")]
    [InlineData("the tax pdf from february", "W-2 2025.pdf")]
    [InlineData("the pdf from march", "03-31-2026 statement card.pdf")]
    [InlineData("my resume", "Jo CV 2026.pdf")]
    [InlineData("the lease", "Rental agreement.pdf")]
    [InlineData("tax pdf february", "W-2 2025.pdf")]
    [InlineData("statement march", "Statement March 2026.pdf")]
    public void Finds_a_file_by_what_it_is_and_the_time_it_is_about(string said, string first)
    {
        var o = FindRank.Choose(Q(said), Papers, Now, InPlace);
        Assert.Equal("", o.Note);
        Assert.Equal(first, o.Hits[0].Name);
        Assert.DoesNotContain(o.Hits, h => h.Name.Contains("penguins") || h.Name.Contains("recovery"));
        // Whatever is chosen here has to come out of the index and out of the walk as well.
        Assert.All(o.Hits, h => Assert.True(FindRank.Loose(Q(said), h.Name, false)));
    }

    [Theory]
    [InlineData("report.docx", @"C:\d\report.docx", true)]
    [InlineData("report.docx", @"C:\d\report final.docx", false)]
    [InlineData("my thesis", @"C:\d\Thesis.docx", true)]
    [InlineData("my thesis", @"C:\d\Thesis notes.docx", false)]
    [InlineData("the lab report", @"C:\d\Lab-Report.pdf", true)]
    [InlineData("the pdf from yesterday", @"C:\d\Yesterday.pdf", false)]
    [InlineData("budget spreadsheet", @"C:\d\Budget.xlsx", false)]
    public void Opens_by_name_only_what_has_just_that_name(string said, string path, bool same) =>
        Assert.Equal(same, FindRank.IsCalled(File(path, "2026-12-01 10:00"), said, Q(said)));

    [Theory]
    [InlineData("pdf", true)]
    [InlineData("docx", true)]
    [InlineData("exe", false)]
    [InlineData("msi", false)]
    [InlineData("docm", false)]
    [InlineData("py", false)]
    [InlineData("lnk", false)]
    [InlineData("", false)]
    public void Knows_what_only_shows_something(string ending, bool harmless) => Assert.Equal(harmless, FindQuery.IsHarmless(ending));

    [Fact]
    public void Index_queries_know_other_names_and_dates_in_names()
    {
        var sql = SearchSql.Build(Q("tax pdf from march"), []);
        Assert.Contains("System.FileName LIKE '%w_2%'", sql);
        Assert.Contains("OR System.FileName LIKE '%mar%' OR System.FileName LIKE '%2026%03%' OR System.FileName LIKE '%03%2026%')", sql);
        Assert.Contains("System.FileName LIKE '%2025%'", SearchSql.Build(Q("tax return from 2025"), []));
        // Two words and a year: the year may only be the file's own date, so the index must not insist on it.
        Assert.DoesNotContain("2025", SearchSql.Build(Q("tax return 2025"), []));
        Assert.Contains("%2025%", SearchSql.Build(Q("2025"), []));
        Assert.Contains("%1040%", SearchSql.Build(Q("1040 form"), []));
        Assert.DoesNotContain("%mar%", SearchSql.Build(Q("tax since march"), []));
    }

    [Fact]
    public void Never_shows_lock_files_or_program_data() => Assert.Equal(2, Find("resume docx").Hits.Count);

    [Theory]
    [InlineData("lecture pdf from today", "from other times", "lecture 9.pdf")]
    [InlineData("resume on my desktop", "desktop", "Resume.docx")]
    [InlineData("q3 deck", "Other types", "Q3 deck.pdf")]
    [InlineData("resume banana", "some of them", "Resume.docx")]
    public void Says_what_it_left_out_when_nothing_fits(string said, string note, string first)
    {
        var o = Find(said);
        Assert.Contains(note, o.Note, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(first, o.Hits[0].Name);
    }

    [Fact]
    public void Nothing_is_nothing()
    {
        Assert.Empty(Find("zebra").Hits);
        Assert.Empty(FindRank.Choose(Q("resume"), [], Now, InPlace).Hits);
    }

    [Fact]
    public void Twelve_at_most_with_path_size_and_age()
    {
        var many = Enumerable.Range(1, 40).Select(i => File($@"C:\Users\a\Documents\note {i}.txt", "2026-12-22 14:05", 2048)).ToList();
        var o = FindRank.Choose(Q("note"), many, Now, InPlace);
        Assert.Equal(12, o.Hits.Count);
        var lines = FindRank.Text(o, Now).Split('\n');
        Assert.Equal(12, lines.Length);
        Assert.StartsWith(@"1. C:\Users\a\Documents\note ", lines[0]);
        Assert.EndsWith(" | 2 KB | yesterday 14:05", lines[0]);
    }

    [Theory]
    [InlineData("2026-12-23 08:29", "just now")]
    [InlineData("2026-12-23 07:00", "today 07:00")]
    [InlineData("2026-12-20 07:00", "3 days ago (Sun 07:00)")]
    [InlineData("2025-01-02 07:00", "2025-01-02")]
    [InlineData("2027-01-02 07:00", "2027-01-02")]
    public void Ages_read_well(string at, string text) => Assert.Equal(text, FindRank.Age(DateTime.Parse(at), Now));

    [Fact]
    public void Walking_keeps_only_names_that_can_matter()
    {
        Assert.True(FindRank.Loose(Q("resume docx"), "My Resume.docx", false));
        Assert.True(FindRank.Loose(Q("q3 deck"), "Q3 deck.pdf", false));
        Assert.False(FindRank.Loose(Q("resume docx"), "cat.png", false));
        Assert.True(FindRank.Loose(Q("latest screenshot"), "Screenshot 1.png", false));
        Assert.False(FindRank.Loose(Q("latest screenshot"), "a.txt", false));
        Assert.True(FindRank.SkipFolder("node_modules") && FindRank.SkipFolder(".git") && !FindRank.SkipFolder("Documents"));
    }

    [Fact]
    public void Index_queries_ask_for_what_was_said()
    {
        var sql = SearchSql.Build(Q("tax pdf I downloaded yesterday"), [@"C:\Users\O'Neil", @"D:\Docs\"]);
        Assert.StartsWith("SELECT TOP 200 System.ItemPathDisplay, System.Size, System.DateModified, System.DateCreated, System.ItemType FROM SystemIndex WHERE ", sql);
        Assert.Contains("(SCOPE='file:C:/Users/O''Neil' OR SCOPE='file:D:/Docs')", sql);
        Assert.Contains("System.FileName LIKE '%tax%'", sql);
        Assert.Contains("CONTAINS(System.FileName, '\"tax*\"')", sql);
        Assert.Contains("System.FileExtension = '.pdf'", sql);
        Assert.Matches(@"System\.DateCreated >= '20\d\d-\d\d-\d\d \d\d:\d\d:\d\d'", sql);
        Assert.EndsWith("ORDER BY System.DateCreated DESC", sql);
        Assert.DoesNotContain("CONTAINS", SearchSql.Build(Q("tax"), [], likeOnly: true));
        Assert.Contains("CONTAINS(*, '\"photo*\" AND \"synthesis*\"')", SearchSql.Build(Q("photo-synthesis about") with { Words = ["photo", "synthesis"] }, [], inside: true));
        Assert.DoesNotContain("DROP", SearchSql.Build(Q("'; DROP TABLE x --"), []));
    }
}
