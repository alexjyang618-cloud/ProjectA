namespace Cue.Core.Scenes;

/// <summary>
/// A file of a scene is not where it was. Windows remembers where files that were opened lately are, so one that was moved can
/// be found again. But a file with the same name can be another file, so it is taken only when there is just one, and the owner is told.
/// </summary>
public static class Namesakes
{
    /// <param name="Path">The file to open in its place, or null.</param>
    /// <param name="Said">What the owner is told, as a part of a sentence.</param>
    public sealed record Choice(string? Path, string Said);

    /// <param name="found">Files that are there now and were opened lately. Those with other names are passed over.</param>
    public static Choice Choose(string gone, IEnumerable<string> found)
    {
        var name = Titles.Leaf(gone);
        var shown = Titles.Short(name, 60);
        var same = found.Where(p => Titles.Leaf(p).Equals(name, StringComparison.OrdinalIgnoreCase) && !Plain(p).Equals(Plain(gone), StringComparison.OrdinalIgnoreCase))
            .DistinctBy(p => Plain(p).ToLowerInvariant()).ToList();
        if (same.Count == 0) return new(null, $"{shown} is not where it was any more");
        if (same.Count > 1) return new(null, $"{shown} is not where it was any more, and {same.Count} other folders have a file with that name");
        var folder = Titles.Leaf(Plain(same[0])[..^name.Length].TrimEnd('\\'));
        return new(same[0], $"{shown} was not where it was, so the one from {(folder.EndsWith(':') ? folder : $"the folder \"{Titles.Short(folder, 40)}\"")} was opened");
    }

    private static string Plain(string path) => path.Replace('/', '\\').TrimEnd('\\');
}
