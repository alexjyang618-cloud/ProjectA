using System.Globalization;
using System.Text;
using Cue.Core.Notes;
using Cue.Core.Session;
using Cue.Core.Tests.Session;

namespace Cue.Core.Tests.Notes;

public sealed class NoteBookTests : IDisposable
{
    private readonly NoteDesk desk = new();
    private readonly VirtualTime time = new() { Now = new(2026, 12, 25, 14, 5, 0) };
    private Settings settings = new();
    private readonly DataFolders folders;
    private readonly CultureInfo before = CultureInfo.CurrentCulture;

    public NoteBookTests() { folders = new(Path.Combine(desk.Root, "cue"), Path.Combine(desk.Root, "cue")); CultureInfo.CurrentCulture = new("de-DE"); }
    public void Dispose() { CultureInfo.CurrentCulture = before; desk.Dispose(); }

    private NoteBook Book() => new(() => settings, f => settings = settings with { NotesFolder = f }, desk.Places, folders, time, time);
    private string Chosen(string? daily = null) { var v = desk.Vault("Brain", daily); settings = settings with { NotesFolder = v }; return v; }

    /// <summary>Moves the clock while something waits on it.</summary>
    private async Task<T> Go<T>(Task<T> task)
    {
        for (var i = 0; i < 5000 && !task.IsCompleted; i++) { await Task.Delay(1); time.Advance(TimeSpan.FromMilliseconds(2)); }
        return await task;
    }
    private async Task<NoteEnd> Add(NoteBook book, string text) => (await Go(book.AddAsync(text))).End;
    private static string Text(string path) => Encoding.UTF8.GetString(File.ReadAllBytes(path));

    [Theory]
    [InlineData("# Friday\n\nSlept well.\n", "# Friday\n\nSlept well.\n- 14:05 Call the bank\n")]
    [InlineData("# Friday\r\nSlept well.\r\n", "# Friday\r\nSlept well.\r\n- 14:05 Call the bank\r\n")]
    [InlineData("Slept well.", "Slept well.\n- 14:05 Call the bank")]
    [InlineData("A\r\nB", "A\r\nB\r\n- 14:05 Call the bank")]
    [InlineData("\uFEFFGr\u00FC\u00DFe\n", "\uFEFFGr\u00FC\u00DFe\n- 14:05 Call the bank\n")]
    [InlineData("", "- 14:05 Call the bank\n")]
    public async Task The_line_goes_to_the_end_and_can_be_taken_away(string was, string now)
    {
        var path = NoteDesk.Put(Chosen(), "2026-12-25.md", was);
        var book = Book();
        Assert.Equal(NoteEnd.Written, await Add(book, "Call the bank"));
        Assert.Equal(now, Text(path));
        Assert.True(book.CanUndo);
        Assert.Equal(NoteUndo.Done, await Go(book.UndoAsync()));
        Assert.Equal(was, Text(path));
        Assert.False(book.CanUndo);
    }

    [Fact]
    public async Task A_missing_file_is_made_and_goes_again()
    {
        var path = Path.Combine(Chosen("""{"folder":"Daily"}"""), "Daily", "2026-12-25.md");
        var book = Book();
        await Add(book, "One"); await Add(book, "Zw\u00F6lf");
        Assert.Equal("- 14:05 One\n- 14:05 Zw\u00F6lf\n", Text(path));
        await Go(book.UndoAsync());
        Assert.Equal("- 14:05 One\n", Text(path));
        await Go(book.UndoAsync());
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task Notes_that_wait_in_a_file_that_was_held_at_the_start_go_in_as_well()
    {
        var first = Book();
        Assert.True(first.Keep("One")); Assert.True(first.Keep("Two"));
        first.Dispose();
        var waits = Path.Combine(folders.Roaming, "notes-waiting.json");
        File.Delete(waits + ".bak");
        var path = Path.Combine(Chosen(), "2026-12-25.md");
        NoteBook book;
        using (new FileStream(waits, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) book = Book();
        await Add(book, "Three");
        await Go(book.PourAsync().ContinueWith(_ => 0));
        await Go(book.PourAsync().ContinueWith(_ => 0));
        Assert.Equal(["- 14:05 One", "- 14:05 Three", "- 14:05 Two"], Text(path).Split('\n', StringSplitOptions.RemoveEmptyEntries).Order());
        Assert.Equal(0, book.Waiting);
        using var again = Book();
        Assert.Equal(0, again.Waiting);
    }

    [Fact]
    public async Task A_new_file_has_the_template_and_keeps_it()
    {
        var vault = Chosen("""{"template":"Day"}""");
        NoteDesk.Put(vault, "Day.md", "# {{title}}\r\n");
        var book = Book();
        await Add(book, "One");
        var path = Path.Combine(vault, "2026-12-25.md");
        Assert.Equal("# 2026-12-25\r\n- 14:05 One\r\n", Text(path));
        await Go(book.UndoAsync());
        Assert.Equal("# 2026-12-25\r\n", Text(path));
    }

    [Fact]
    public async Task A_file_in_utf_16_stays_one()
    {
        var path = Path.Combine(Chosen(), "2026-12-25.md");
        File.WriteAllText(path, "A\r\n", Encoding.Unicode);
        await Add(Book(), "One");
        Assert.Equal("A\r\n- 14:05 One\r\n", File.ReadAllText(path));
        Assert.Equal(0, new FileInfo(path).Length % 2);
    }

    [Theory]
    [InlineData("A\n- 14:05 One\nMine\n", false, "A\n- 14:05 One\nMine\n")]
    [InlineData("A\n- 14:05 One more\n", false, "A\n- 14:05 One more\n")]
    [InlineData("A\nx- 14:05 One\n", false, "A\nx- 14:05 One\n")]
    [InlineData("A and more\n- 14:05 One\n", true, "A and more\n")]
    [InlineData("A\n- 14:05 One\n\n  ", true, "A\n")]
    [InlineData("A\n- 14:05 One", true, "A\n")]
    [InlineData("", false, "")]
    public async Task Undo_takes_the_last_line_only_when_it_is_that_note(string changed, bool done, string left)
    {
        var path = NoteDesk.Put(Chosen(), "2026-12-25.md", "A\n");
        var book = Book();
        await Add(book, "One");
        File.WriteAllText(path, changed);
        Assert.Equal(done ? NoteUndo.Done : NoteUndo.Changed, await Go(book.UndoAsync()));
        Assert.Equal(left, Text(path));
    }

    [Fact]
    public async Task Undo_is_for_a_few_minutes()
    {
        Chosen();
        var book = Book();
        await Add(book, "One");
        time.Advance(NoteBook.Undoable + TimeSpan.FromSeconds(1));
        Assert.False(book.CanUndo);
    }

    [Fact]
    public async Task A_file_that_is_busy_for_a_moment_is_waited_for()
    {
        var path = NoteDesk.Put(Chosen(), "2026-12-25.md", "A\n");
        var book = Book();
        Task<(NoteEnd End, int Older)> adding;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { adding = book.AddAsync("One"); await Task.Delay(50); Assert.False(adding.IsCompleted); }
        Assert.Equal(NoteEnd.Written, (await Go(adding)).End);
        Assert.Equal("A\n- 14:05 One\n", Text(path));
    }

    [Fact]
    public async Task A_note_that_cannot_be_written_is_kept_over_a_restart_and_goes_in_with_the_next()
    {
        var path = NoteDesk.Put(Chosen(), "2026-12-25.md", "A\n");
        var first = Book();
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Assert.Equal(NoteEnd.Busy, await Add(first, "One"));
        Assert.Equal("A\n", Text(path));
        Assert.Equal(1, first.Waiting);

        first.Dispose();
        time.Now = new(2026, 12, 25, 15, 0, 0);
        var second = Book();
        Assert.Equal(1, second.Waiting);
        Assert.Equal((NoteEnd.Written, 1), await Go(second.AddAsync("Two")));
        Assert.Equal("A\n- 14:05 One\n- 15:00 Two\n", Text(path));
        Assert.Equal(0, Book().Waiting);
    }

    [Fact]
    public async Task A_waiting_note_is_tried_again_by_itself_once()
    {
        var path = NoteDesk.Put(Chosen(), "2026-12-25.md", "A\n");
        var book = Book();
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) await Add(book, "One");
        for (var i = 0; i < 2000 && book.Waiting > 0; i++) { await Task.Delay(1); time.Advance(TimeSpan.FromSeconds(1)); }
        time.Advance(TimeSpan.FromHours(3));
        await book.PourAsync();
        Assert.Equal("A\n- 14:05 One\n", Text(path));
    }

    [Fact]
    public async Task A_vault_that_is_gone_is_not_made_anew()
    {
        var vault = Chosen();
        Directory.Delete(vault, true);
        var book = Book();
        Assert.Equal(NoteEnd.Gone, await Add(book, "One"));
        Assert.False(Directory.Exists(vault));
        Assert.Equal(NoteUndo.Done, await Go(book.UndoAsync()));
        Assert.Equal(0, Book().Waiting);
    }

    [Fact]
    public async Task A_note_from_yesterday_goes_to_yesterday()
    {
        var book = Book();
        Assert.True(book.Keep("One"));
        time.Now = new(2026, 12, 26, 9, 0, 0);
        var vault = Chosen();
        await book.PourAsync();
        Assert.Equal("- 14:05 One\n", Text(Path.Combine(vault, "2026-12-25.md")));
    }

    [Fact]
    public async Task Todays_notes_are_read_back()
    {
        var path = NoteDesk.Put(Chosen(), "2026-12-25.md", "- 09:00 Slept well\r\n- [ ] 10:00 task\n- 10:00\ntext - 11:00 no\n  - 11:00 inner\n");
        var book = Book();
        await Add(book, "AM radio");
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            Assert.Equal([new("09:00", "Slept well"), new("14:05", "AM radio")], await Go(book.TodayAsync()));
        time.Now = new(2026, 12, 26, 9, 0, 0);
        Assert.Empty((await Go(book.TodayAsync()))!);
    }

    [Theory]
    [InlineData("en-US", "- 2:05 PM Call")]
    [InlineData("en-GB", "- 14:05 Call")]
    [InlineData("de-DE", "- 14:05 Call")]
    [InlineData("fi-FI", "- 14.05 Call")]
    [InlineData("ko-KR", null)]
    [InlineData("zh-TW", null)]
    public void The_time_is_written_as_the_pc_shows_it_and_found_again(string culture, string? line)
    {
        CultureInfo.CurrentCulture = new(culture);
        var written = NoteBook.Line(new("a", "Call", time.Now));
        if (line is not null) Assert.Equal(line, written);
        var m = NoteBook.Shape(CultureInfo.CurrentCulture).Match(written);
        Assert.Equal((NoteBook.Hour(time.Now), "Call"), (m.Groups["t"].Value, m.Groups["b"].Value));
    }

    [Fact]
    public async Task The_words_are_never_in_the_log()
    {
        var log = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var sink = Log.Sink;
        Action<string> mine = log.Enqueue;
        Log.Sink = mine;
        // Another test may take the log meanwhile.
        bool whole;
        try
        {
            var path = NoteDesk.Put(Chosen(), "2026-12-25.md", "A\n");
            var book = Book();
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) await Add(book, "Zanzibar");
            await Add(book, "Zanzibar");
        }
        finally { whole = Log.Sink == mine; if (whole) Log.Sink = sink; }
        if (whole) Assert.Contains(log, l => l.Contains("notes:"));
        Assert.DoesNotContain(log, l => l.Contains("Zanzibar") || l.Contains("notes:") && (l.Contains("Brain") || l.Contains("2026-12-25.md")));
    }

    [Fact]
    public void What_can_be_chosen()
    {
        Vault[] vaults = [new(@"C:\Brain", "Brain"), new(@"C:\Work", "Work")];
        Assert.Equal([("", "Not chosen yet"), (@"C:\Brain", "Obsidian: Brain"), (@"C:\Work", "Obsidian: Work"), ("off", "Off")], NoteBook.Choices("", vaults));
        Assert.Equal([(@"c:\work\", "Obsidian: Work"), (@"C:\Brain", "Obsidian: Brain"), ("off", "Off")], NoteBook.Choices(@"c:\work\", vaults));
        Assert.Equal([("off", "Off"), (@"C:\Brain", "Obsidian: Brain"), (@"C:\Work", "Obsidian: Work")], NoteBook.Choices("off", vaults));
        Assert.Equal((@"D:\Log", "Folder: Log"), NoteBook.Choices(@"D:\Log", vaults)[0]);
    }

    [Theory]
    [InlineData("Brain", "Second Brain")]
    [InlineData("the second brain one", "Second Brain")]
    [InlineData("second", "Work")]
    [InlineData("the first one", "Second Brain")]
    [InlineData("the last one", "Work Archive")]
    [InlineData("work", "Work")]
    [InlineData("put it in the archive", null)]
    [InlineData("archive", "Work Archive")]
    [InlineData("neither", null)]
    [InlineData("", null)]
    public void Which_vault_is_meant(string said, string? name) =>
        Assert.Equal(name, NoteBook.Meant(said, [new("a", "Second Brain"), new("b", "Work"), new("c", "Work Archive")])?.Name);
}
