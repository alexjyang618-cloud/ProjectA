using System.Globalization;
using System.Text.RegularExpressions;

namespace Cue.Core.Scenes;

/// <summary>
/// The "where you left off" line. The note itself holds no "20 minutes ago", because it is read later than it is
/// written; the card adds that when it is shown.
/// </summary>
public static partial class LeftOff
{
    public static SceneBrief Brief(Scene scene, IReadOnlyList<SceneItem> items, IReadOnlyDictionary<string, DateTime> touched, DateTime now, TimeSpan thisTime) =>
        new(scene.Name, [.. items.Take(SceneItems.Most).SelectMany((i, n) => Lines(i, n == 0, touched))], now, thisTime, scene.TimeSpent, scene.LeftOff);

    private static IEnumerable<SceneBriefItem> Lines(SceneItem i, bool front, IReadOnlyDictionary<string, DateTime> touched)
    {
        var app = Titles.Browsers.GetValueOrDefault(i.Exe) ?? Titles.Bare(i.Exe);
        switch (i.Kind)
        {
            case PutKind.File:
                yield return new(IsFolder(i) ? "folder" : "file", SceneItems.Name(i), IsFolder(i) ? "" : app, touched.TryGetValue(i.What, out var t) ? t : null, front);
                break;
            case PutKind.App:
                yield return new("app", SceneItems.Name(i), "", null, front);
                break;
            default:
                yield return new("page", SceneItems.Name(i), app, null, front);
                // Of the other tabs only the site is known.
                foreach (var site in i.Tabs.Select(Addresses.Site).Distinct().Take(6)) yield return new("page", site, app, null, false);
                break;
        }
    }

    private static bool IsFolder(SceneItem i) => i.Exe.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) || i.What.Contains("::{");

    private static bool IsPage(SceneItem i) => i.What.StartsWith("http", StringComparison.OrdinalIgnoreCase) || i.What.StartsWith("file:", StringComparison.OrdinalIgnoreCase);

    /// <summary>"You were working on Chapter 2.docx, with notes.txt and 3 tabs open." Written without Claude, from names and times.</summary>
    public static string Write(IReadOnlyList<SceneItem> items, IReadOnlyDictionary<string, DateTime> touched, DateTime? since)
    {
        DateTime Touched(SceneItem i) => touched.TryGetValue(i.What, out var t) ? t : DateTime.MinValue;
        // A note in Obsidian is a link to the app, but to the owner it is a document.
        var files = items.Where(i => i.Kind == PutKind.File && !IsFolder(i) || i.Kind == PutKind.Url && !IsPage(i)).OrderByDescending(Touched).ToList();
        var folders = items.Where(i => i.Kind == PutKind.File && IsFolder(i)).ToList();
        var pages = items.Where(i => i.Kind == PutKind.Web || i.Kind == PutKind.Url && IsPage(i)).ToList();
        var apps = items.Where(i => i.Kind == PutKind.App).ToList();
        var tabs = pages.Sum(p => 1 + p.Tabs.Count);

        var main = files.FirstOrDefault(f => since is { } s && Touched(f) >= s);
        var with = new List<string>();
        var more = files.Where(f => f != main).ToList();
        with.AddRange(more.Take(2).Select(SceneItems.Name));
        with.AddRange(folders.Take(1).Select(f => $"the {SceneItems.Name(f)} folder"));
        if (tabs == 1) with.Add($"\"{SceneItems.Name(pages[0])}\"");
        if (tabs > 1) with.Add($"{tabs} tabs");
        if (more.Count > 2) with.Add(more.Count == 3 ? "1 more file" : $"{more.Count - 2} more files");
        if (main is null && files.Count == 0 && folders.Count == 0 && tabs < 2 || with.Count == 0) with.AddRange(apps.Take(2).Select(SceneItems.Name));

        if (main is not null) return with.Count == 0 ? $"You were working on {SceneItems.Name(main)}." : $"You were working on {SceneItems.Name(main)}, with {SceneItems.List(with, 5)} open.";
        if (with.Count == 0) return "";
        var note = $"You had {SceneItems.List(with, 5)} open";
        // Only pages: say which one was in front, a count alone helps nobody.
        if (tabs > 1 && files.Count == 0) note += $", last on \"{SceneItems.Name(pages[0])}\"";
        return note + ".";
    }

    /// <summary>What Claude wrote, made safe to show: one or two plain sentences, or "" when it is not usable.</summary>
    public static string Clean(string? written)
    {
        // Claude may answer in the steps it otherwise writes: say "You were ...", then done.
        var s = Titles.Plain(Marks().Replace(written ?? "", ""));
        if (AsStep().Match(s) is { Success: true } step) s = step.Groups[1].Value;
        s = s.Trim(' ', '"', '“', '”');
        if (s.Length < 8 || !s.Any(char.IsLetter)) return "";
        if (s.Length <= 240) return s;
        var stop = s.LastIndexOf(". ", 238, StringComparison.Ordinal);
        return stop > 40 ? s[..(stop + 1)] : Titles.Short(s, 240);
    }

    /// <summary>The line on the title card: the note, and when that was. Before the first note there is still something to say: what the scene holds.</summary>
    public static string OnCard(Scene scene, DateTime now)
    {
        var note = Note(scene);
        return Last(scene) is not { } then || note.Length == 0 ? note : $"{note} Last here {Ago(then, now)}.";
    }

    /// <summary>The answer to "what was I doing in thesis?".</summary>
    public static string Tell(Scene scene, DateTime now, bool open)
    {
        var note = Note(scene) is { Length: > 0 } n ? n : "Nothing is saved in it yet.";
        if (open) return $"{note} It is open now.";
        var all = scene.TimeSpent < TimeSpan.FromMinutes(1) ? "" : $", {Span(scene.TimeSpent)} in all";
        return Last(scene) is { } then ? $"{note} Last here {Ago(then, now)}{all}." : note;
    }

    private static string Note(Scene scene) => scene.LeftOff.Trim() is { Length: > 0 } note ? note : Write(scene.Items, new Dictionary<string, DateTime>(), null);

    /// <summary>The last moment the owner was certainly in the scene, also when they never said "that's a wrap".</summary>
    internal static DateTime? Last(Scene s) => new[] { s.Wrapped, s.Seen, s.Opened }.Max();

    public static string Ago(DateTime then, DateTime now)
    {
        var gone = now - then;
        var days = (now.Date - then.Date).Days;
        if (gone < TimeSpan.FromMinutes(2)) return "just now";
        if (gone < TimeSpan.FromMinutes(55)) return $"{(int)Math.Round(gone.TotalMinutes)} minutes ago";
        if (gone < TimeSpan.FromMinutes(90)) return "an hour ago";
        if (days == 0 || gone < TimeSpan.FromHours(6)) return $"{(int)Math.Round(gone.TotalHours)} hours ago";
        if (days == 1) return "yesterday";
        if (days < 7) return "on " + then.ToString("dddd", CultureInfo.InvariantCulture);
        if (days < 14) return "last week";
        return days < 60 ? $"{days / 7} weeks ago" : "on " + then.ToString(then.Year == now.Year ? "d MMMM" : "d MMMM yyyy", CultureInfo.InvariantCulture);
    }

    /// <summary>"35 min", "1 h 20 min", "under a minute".</summary>
    public static string Span(TimeSpan t)
    {
        var min = (int)Math.Round(t.TotalMinutes);
        if (min < 1) return "under a minute";
        if (min < 60) return $"{min} min";
        return min % 60 == 0 || min >= 600 ? $"{(int)Math.Round(min / 60.0)} h" : $"{min / 60} h {min % 60} min";
    }

    [GeneratedRegex(@"^say\s+[""“](.+?)[""”](\s+done\.?)?$", RegexOptions.IgnoreCase)] private static partial Regex AsStep();
    // Only what is certainly Markdown: file names may hold _ and #.
    [GeneratedRegex(@"`+|\*\*|^\s*(#+|[-•>*])\s", RegexOptions.Multiline)] private static partial Regex Marks();
}
