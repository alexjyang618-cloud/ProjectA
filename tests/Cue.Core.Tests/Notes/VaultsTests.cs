using System.Text;
using System.Text.Json;
using Cue.Core.Notes;

namespace Cue.Core.Tests.Notes;

/// <summary>Pretend vaults in a folder of the test's own.</summary>
internal sealed class NoteDesk : IDisposable
{
    public readonly string Root = Path.Combine(Path.GetTempPath(), "cue-tests", "notes-" + Guid.NewGuid().ToString("N"));
    public NotePlaces Places => new(Path.Combine(Root, "obsidian", "obsidian.json"), Path.Combine(Root, "Documents"));
    private readonly List<string> listed = [];

    public NoteDesk() { Directory.CreateDirectory(Path.Combine(Root, "obsidian")); Directory.CreateDirectory(Places.Documents); }

    public string Vault(string name, string? daily = null, bool there = true)
    {
        var path = Path.Combine([Root, .. name.Split('/')]);
        if (there) Directory.CreateDirectory(Path.Combine(path, ".obsidian"));
        if (daily is not null) File.WriteAllText(Path.Combine(path, ".obsidian", "daily-notes.json"), daily);
        // As Obsidian writes it: a path of Windows has backslashes, and in JSON each of them is written twice.
        listed.Add($"\"{listed.Count}\":{{\"path\":{JsonSerializer.Serialize(path)},\"ts\":{listed.Count}}}");
        File.WriteAllText(Places.ObsidianList, "{\"vaults\":{" + string.Join(',', listed) + "}}");
        return path;
    }

    public static string Put(string folder, string file, string text)
    {
        var path = Path.Combine([folder, .. file.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(text));
        return path;
    }

    public void Dispose() { try { Directory.Delete(Root, true); } catch (IOException) { } }
}

public class VaultsTests
{
    private static readonly DateTime Friday = new(2026, 12, 25, 14, 5, 0);

    [Fact]
    public void Finds_the_vaults_that_are_there_the_newest_first()
    {
        using var d = new NoteDesk();
        Assert.Empty(Vaults.Find(d.Places));
        d.Vault("Work"); d.Vault("Gone", there: false); d.Vault("obsidian/Obsidian Sandbox"); d.Vault("Brain");
        Assert.Equal(["Brain", "Work"], Vaults.Find(d.Places).Select(v => v.Name));
    }

    [Fact]
    public void Two_vaults_with_one_name_are_told_apart()
    {
        using var d = new NoteDesk();
        d.Vault("Work/Notes"); d.Vault("Home/Notes");
        Assert.Equal(["Notes in Home", "Notes in Work"], Vaults.Find(d.Places).Select(v => v.Name));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"vaults\":[1]}")]
    [InlineData("{\"vaults\":{\"a\":5,\"b\":{\"path\":7},\"c\":{}}}")]
    public void A_broken_list_is_no_vault(string text)
    {
        using var d = new NoteDesk();
        File.WriteAllText(d.Places.ObsidianList, text);
        Assert.Empty(Vaults.Find(d.Places));
    }

    [Theory]
    [InlineData(null, "2026-12-25.md")]
    [InlineData("nonsense", "2026-12-25.md")]
    [InlineData("""{"folder":"","format":""}""", "2026-12-25.md")]
    [InlineData("""{"folder":"Daily"}""", "Daily/2026-12-25.md")]
    [InlineData("""{"folder":"/Daily/Log/","format":"YYYY/MM-MMMM/dddd Do"}""", "Daily/Log/2026/12-December/Friday 25th.md")]
    [InlineData("""{"folder":"/"}""", "2026-12-25.md")]
    [InlineData("""{"format":"D. MMM YYYY"}""", "25. Dec 2026.md")]
    [InlineData("""{"format":"YYYY-MM-DD[.md]"}""", "2026-12-25.md")]
    // What would lead out of the vault, or give a name Windows does not take, or another name every minute.
    [InlineData("""{"folder":"../Other"}""", "2026-12-25.md")]
    [InlineData("""{"format":"[..]/YYYY"}""", "2026-12-25.md")]
    [InlineData("""{"format":"YYYY-MM-DD HH:mm"}""", "2026-12-25.md")]
    [InlineData("""{"format":"YYYY-MM-DD HHmm"}""", "2026-12-25.md")]
    [InlineData("""{"format":"YYYY[?]"}""", "2026-12-25.md")]
    [InlineData("""{"format":"/YYYY"}""", "2026-12-25.md")]
    public void The_daily_note_is_where_the_vault_has_it(string? daily, string file)
    {
        using var d = new NoteDesk();
        var vault = d.Vault("Brain", daily);
        Assert.Equal(Path.Combine([vault, .. file.Split('/')]), Vaults.Daily(vault, Friday).Path);
    }

    [Theory]
    [InlineData("# {{title}}\n{{date}} {{time}} {{date:dddd, MMMM Do}}\n", "# 2026-12-25\n2026-12-25 14:05 Friday, December 25th\n")]
    [InlineData("plain", "plain")]
    [InlineData("<% tp.date.now() %>", "")]
    [InlineData("{{date:zz}}", "")]
    [InlineData("{{other}}", "{{other}}")]
    public void A_new_note_starts_with_the_template(string template, string start)
    {
        using var d = new NoteDesk();
        var vault = d.Vault("Brain", """{"template":"Templates/Day"}""");
        NoteDesk.Put(vault, "Templates/Day.md", template);
        Assert.Equal(start, Vaults.Daily(vault, Friday).Start());
    }

    [Theory]
    [InlineData("Templates/Missing")]
    [InlineData("../secret")]
    public void No_template_that_is_missing_or_outside(string template)
    {
        using var d = new NoteDesk();
        NoteDesk.Put(d.Root, "secret.md", "x");
        var vault = d.Vault("Brain", $$"""{"template":"{{template}}"}""");
        Assert.Equal("", Vaults.Daily(vault, Friday).Start());
    }

    [Theory]
    [InlineData("YYYY-MM-DD", "2026-12-25")]
    [InlineData("YY.M.D", "26.12.25")]
    [InlineData("ddd dd d E", "Fri Fr 5 5")]
    [InlineData("GGGG-[W]WW", "2026-W52")]
    [InlineData("gggg-[W]ww", "2026-W52")]
    [InlineData("Q Qo DDD DDDD", "4 4th 359 359")]
    [InlineData("[on] dddd", "on Friday")]
    [InlineData("YYYY_MM_DD", "2026_12_25")]
    public void Dates_as_moment_writes_them(string format, string text) => Assert.Equal(text, DayFormat.Write(format, Friday));

    [Theory]
    [InlineData(2027, 1, 1, "2026-W53 2027-W1")]
    [InlineData(2026, 12, 27, "2026-W52 2027-W1")]
    [InlineData(2026, 1, 1, "2026-W1 2026-W1")]
    [InlineData(2026, 1, 4, "2026-W1 2026-W2")]
    public void Weeks_at_the_turn_of_the_year(int y, int m, int d, string text) => Assert.Equal(text, DayFormat.Write("GGGG-[W]W gggg-[W]w", new(y, m, d)));

    [Theory]
    [InlineData(1, "1st")] [InlineData(2, "2nd")] [InlineData(3, "3rd")] [InlineData(11, "11th")] [InlineData(12, "12th")] [InlineData(21, "21st")]
    public void Ordinals(int day, string text) => Assert.Equal(text, DayFormat.Write("Do", new(2026, 12, day)));

    [Theory]
    [InlineData("HH:mm")] [InlineData("zz")] [InlineData("X")] [InlineData("LL")]
    public void A_date_that_is_none_gives_nothing(string format) => Assert.Null(DayFormat.Write(format, Friday));
}
