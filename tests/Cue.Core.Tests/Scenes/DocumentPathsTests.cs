using Cue.Core.Scenes;

namespace Cue.Core.Tests.Scenes;

public class DocumentPathsTests
{
    [Theory]
    [InlineData("\"C:\\Windows\\notepad.exe\" \"C:\\a b\\c.txt\"", "C:\\a b\\c.txt")]
    [InlineData("C:\\Windows\\system32\\NOTEPAD.EXE C:\\Users\\me\\My notes\\c.txt", "C:\\Users\\me\\My|C:\\Users\\me\\My notes\\c.txt")]
    [InlineData("\"C:\\x\\Acrobat.exe\" /n \"C:\\f.pdf\" D:\\g.pdf", "C:\\f.pdf|D:\\g.pdf")]
    [InlineData("\"C:\\x\\app.exe\" --type=renderer https://a.example", "")]
    [InlineData("", "")]
    public void PathsOnACommandLine(string line, string paths) => Assert.Equal(paths.Split('|', StringSplitOptions.RemoveEmptyEntries), DocumentPaths.OnCommandLine(line));

    [Fact]
    public void ACloudAddressBecomesTheSyncedFile()
    {
        string[] disk = [@"C:\Users\me\OneDrive\Documents\My thesis\Chapter 2.docx", @"C:\Users\me\Work\Team\plan.xlsx"];
        string? Find(string url) => DocumentPaths.Synced(url, ["", @"C:\Users\me\OneDrive", @"C:\Users\me\Work\"], p => disk.Contains(p));
        Assert.Equal(disk[0], Find("https://d.docs.live.net/1a2b3c/Documents/My%20thesis/Chapter%202.docx"));
        Assert.Equal(disk[1], Find("https://firm.sharepoint.com/personal/me/Documents/Team/plan.xlsx"));
        Assert.Null(Find("https://d.docs.live.net/1a2b3c/Documents/other.docx"));
        Assert.Null(Find("https://d.docs.live.net/x/..%2F..%2Fsecret.docx"));
        Assert.Null(Find(@"C:\Users\me\a.docx"));
    }

    [Theory]
    [InlineData("Program.cs - projecta - Visual Studio Code", @"C:\code\projecta")]
    [InlineData("● note.md - Alex - Obsidian - Visual Studio Code", @"C:\docs\Alex - Obsidian")]
    [InlineData("projecta - Visual Studio Code", @"C:\code\projecta")]
    [InlineData("a.py - projecta - Data Science - Visual Studio Code", @"C:\code\projecta")]
    [InlineData("main (Workspace) - Visual Studio Code", @"C:\code\main.code-workspace")]
    [InlineData("a.py - projectab - Visual Studio Code", null)]
    [InlineData("Welcome - Visual Studio Code", null)]
    [InlineData("Visual Studio Code", null)]
    public void EditorTitlesNameTheirFolder(string title, string? folder) =>
        Assert.Equal(folder, DocumentPaths.CodeFolder(title, [@"C:\code\projecta", @"C:\old\projecta", @"C:\docs\Obsidian", @"C:\docs\Alex - Obsidian", @"C:\code\main.code-workspace"]));

    [Fact]
    public void EditorFoldersAreFileAddresses()
    {
        Assert.Equal(@"C:\Users\me\a b", DocumentPaths.FromFileUri("file:///c%3A/Users/me/a%20b"));
        Assert.Null(DocumentPaths.FromFileUri("vscode-remote://wsl%2Bubuntu/home/me/x"));
        Assert.Null(DocumentPaths.FromFileUri("file://server/share"));
    }

    [Theory]
    [InlineData("Ideas - Alex - Obsidian - Obsidian v1.8.4", "obsidian://open?vault=Alex%20-%20Obsidian&file=Ideas", "Ideas")]
    [InlineData("Alex - Obsidian - Obsidian 1.10.0", "obsidian://open?vault=Alex%20-%20Obsidian", "Alex - Obsidian")]
    [InlineData("New tab - Alex - Obsidian - Obsidian v1.8.4", "obsidian://open?vault=Alex%20-%20Obsidian", "Alex - Obsidian")]
    [InlineData("Ideas - Other - Obsidian v1.8.4", null, null)]
    [InlineData("Obsidian", null, null)]
    public void ObsidianNotesGetALink(string title, string? link, string? note)
    {
        var got = DocumentPaths.ObsidianNote(title, """{"vaults":{"a1":{"path":"C:\\Users\\me\\OneDrive\\Alex - Obsidian","ts":1,"open":true},"b2":{"path":"C:\\x\\Work"}}}""");
        Assert.Equal(link, got?.Link);
        Assert.Equal(note, got?.Note);
        Assert.Null(DocumentPaths.ObsidianNote(title, "not json"));
        Assert.Null(DocumentPaths.ObsidianNote(title, "{}"));
    }
}
