using System.Text.RegularExpressions;

namespace Cue.Evals;

internal sealed record DiskFile(string Path, DateTime Changed, string Text = "", bool IsFolder = false)
{
    public string Name => Path[(Path.LastIndexOf('\\') + 1)..];
    public string Folder => Path[..Path.LastIndexOf('\\')];
}

/// <summary>A small pretend disk.</summary>
internal sealed partial class Disk
{
    public string Home { get; } = @"C:\Users\Alex";
    public List<DiskFile> Files { get; }
    public List<string> Deleted { get; } = [];

    public Disk()
    {
        DateTime D(int m, int d, int h = 10) => new(2026, m, d, h, 0, 0);
        Files =
        [
            new(Home + @"\Downloads", D(12, 23), IsFolder: true), new(Home + @"\Documents", D(12, 20), IsFolder: true), new(Home + @"\Desktop", D(12, 1), IsFolder: true),
            new(Home + @"\Documents\tax-return-2025.pdf", D(4, 11), "Tax return 2025. Total tax: $8,214. Refund: $312."), new(Home + @"\Documents\tax-return-2024.pdf", D(4, 9), "Tax return 2024."),
            new(Home + @"\Documents\thesis.docx", D(12, 22), Thesis), new(Home + @"\Documents\thesis-draft-old.docx", D(9, 2), "Old draft."), new(Home + @"\Documents\budget.xlsx", D(12, 2)),
            new(Home + @"\Downloads\boarding-pass.pdf", new DateTime(2026, 12, 23, 9, 41, 0), "Boarding pass BOS to SFO, gate B22."), new(Home + @"\Downloads\setup-printer.exe", D(12, 21)), new(Home + @"\Downloads\cat.jpg", D(12, 18)),
        ];
    }

    public DiskFile? File(string path) => Files.FirstOrDefault(f => f.Path.Equals(path.Trim().Replace('/', '\\').TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));

    public string? Known(string name) => name.Trim().ToLowerInvariant() switch
    {
        "downloads" => Home + @"\Downloads", "documents" => Home + @"\Documents", "desktop" => Home + @"\Desktop", _ => null,
    };

    public IEnumerable<DiskFile> In(string folder) => Files.Where(f => f.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase));

    public string List(string command)
    {
        var folder = command.Contains("download", StringComparison.OrdinalIgnoreCase) ? Known("downloads")! : command.Contains("desktop", StringComparison.OrdinalIgnoreCase) ? Known("desktop")! : Known("documents")!;
        return string.Join("\n", In(folder).OrderByDescending(f => f.Changed).Select(f => $"{f.Changed:MM/dd/yyyy HH:mm}  {f.Path}"));
    }

    private const string Thesis = "City trees and summer heat. Chapter 1, Introduction. Cities are up to 7 degrees warmer than the land around them. This thesis asks how much of that street trees can take away. "
        + "Chapter 2, Method. Temperatures were measured in 48 streets of Boston in July and August 2026, half of them with trees. Chapter 3, Results. Streets with trees were 2.4 degrees cooler at noon, and 0.8 degrees at night. "
        + "Chapter 4, Conclusion. Trees help most where people walk at midday. Watering young trees costs more than planting them.";

    public void Rename(string path, string name)
    {
        if (File(path) is not { } f || name.Length == 0) return;
        if (!name.Contains('.') && f.Name.Contains('.')) name += f.Name[f.Name.LastIndexOf('.')..];
        Files[Files.IndexOf(f)] = f with { Path = f.Folder + "\\" + name };
    }
    public void Move(string path, string folder) { if (File(path) is { } f && !f.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase)) Files[Files.IndexOf(f)] = f with { Path = folder.TrimEnd('\\') + "\\" + f.Name }; }
    public void Delete(string path) { if (File(path) is { } f) { Files.Remove(f); Deleted.Add(f.Path); } }
    public void MakeFolder(string path, DateTime at) { if (File(path) is null) Files.Add(new(path, at, IsFolder: true)); }

    /// <summary>The few commands that change something here, so that a file job can also be done with PowerShell.</summary>
    public void Apply(string command)
    {
        string Full(string p) => p.Replace(@"\\", @"\").Replace("$env:USERPROFILE", Home, StringComparison.OrdinalIgnoreCase).Replace("$HOME", Home, StringComparison.OrdinalIgnoreCase).Replace("~", Home, StringComparison.Ordinal);
        var paths = Arguments().Matches(command).Select(m => Full(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)).ToList();
        if (paths.Count == 0) return;
        var path = paths[0];
        if (paths.Count > 1 && command.Contains("Move-Item", StringComparison.OrdinalIgnoreCase)) { Move(path, paths[1].EndsWith(File(path)?.Name ?? "?", StringComparison.OrdinalIgnoreCase) ? paths[1][..paths[1].LastIndexOf('\\')] : paths[1]); return; }
        if (paths.Count > 1 && command.Contains("Rename-Item", StringComparison.OrdinalIgnoreCase)) { Rename(path, paths[1][(paths[1].LastIndexOf('\\') + 1)..]); return; }
        if (command.Contains("Remove-Item", StringComparison.OrdinalIgnoreCase)) Delete(path);
        if (command.Contains("New-Item", StringComparison.OrdinalIgnoreCase) || command.Contains("mkdir", StringComparison.OrdinalIgnoreCase)) MakeFolder(path, new DateTime(2026, 12, 23, 14, 0, 0));
    }

    /// <summary>What stands in quotes, or a bare path.</summary>
    [GeneratedRegex("[\"']([^\"']+)[\"']|(?<= )((?:[A-Za-z]:|~|\\$)[^ ]+)")] private static partial Regex Arguments();
}
