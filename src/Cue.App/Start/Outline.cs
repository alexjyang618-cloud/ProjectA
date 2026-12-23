using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Cue.App.Staging;
using Cue.Core.Scenes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;

namespace Cue.App.Start;

/// <summary>
/// "Cue.exe --outline dia.exe FILE": writes down how the windows of a program are built, to teach Cue a browser it has not met.
/// Kinds, classes, places and lengths only. Never a page's name, address or text: a file like this is meant to be shown to somebody.
/// </summary>
internal static partial class Outline
{
    private const int Most = 1500, Deepest = 24;

    public static int Write(string exe, string file)
    {
        var sb = new StringBuilder();
        try
        {
            var windows = Desk.Windows(untitled: true).Where(w => w.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)).ToList();
            sb.Append($"{exe}: {windows.Count} windows; profile folder {(BrowserFiles.Root(exe) is null ? "not found" : "found")}\n");
            using var uia = new UIA3Automation { ConnectionTimeout = TimeSpan.FromSeconds(2), TransactionTimeout = TimeSpan.FromSeconds(2) };
            foreach (var w in windows.Take(3)) Window(sb, uia, w);
        }
        catch (Exception e) { sb.Append($"stopped: {e.GetType().Name} 0x{e.HResult:X8}\n"); }
        File.WriteAllText(file, sb.ToString());
        return 0;
    }

    private static void Window(StringBuilder sb, UIA3Automation uia, Win w)
    {
        var end = Tail().Match(w.Title);
        sb.Append($"\nwindow class {StagingNative.ClassName(w.Handle)}, id {Safe(StagingNative.Aumid(w.Handle))}, title {w.Title.Length} letters, ends with \"{end.Value}\", minimized {w.Minimized}\n");
        using (var reader = new BrowserReader())
        {
            var page = reader.Read(w.Handle);
            sb.Append($"Cue reads: address {(page?.Address is null ? "no" : "yes")}, bar {page?.HasBar}, {page?.Tabs.Count ?? 0} tabs, the page itself gives one {(page?.InPage is null ? "no" : "yes")}, list of visited pages {(TabAddresses.Has(w.Exe) ? "there" : "not there")} (not opened)\n");
        }
        var left = Most;
        var clock = Stopwatch.StartNew();
        Walk(sb, uia.FromHandle(w.Handle), 0, ref left, clock);
        sb.Append($"{Most - left} parts in {clock.ElapsedMilliseconds} ms\n");
    }

    private static void Walk(StringBuilder sb, AutomationElement el, int depth, ref int left, Stopwatch clock)
    {
        if (left-- <= 0 || depth > Deepest || clock.Elapsed.TotalSeconds > 40) return;
        var p = el.Properties;
        var type = p.ControlType.ValueOrDefault;
        var name = p.Name.ValueOrDefault ?? "";
        var value = el.Patterns.Value.PatternOrDefault?.Value.ValueOrDefault ?? "";
        var scheme = Scheme().Match(value).Value;
        var box = p.BoundingRectangle.ValueOrDefault;
        sb.Append(' ', depth).Append(type)
            .Append(p.ClassName.ValueOrDefault is { Length: > 0 } c ? " ." + Safe(c) : "").Append(p.AutomationId.ValueOrDefault is { Length: > 0 } id ? " #" + Safe(id) : "")
            .Append(name.Length == 0 ? "" : Plain().IsMatch(name) ? $" \"{name}\"" : $" name:{name.Length}")
            .Append(value.Length == 0 ? "" : scheme.Length > 0 ? " value:" + scheme : $" value:{value.Length}")
            .Append(p.IsOffscreen.ValueOrDefault ? " offscreen" : "").Append(el.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true ? " selected" : "")
            .Append($" {box.X},{box.Y} {box.Width}x{box.Height}\n");
        // What a site shows is the owner's. The browser's own pages, which some browsers build their frame from, are not.
        if (type == ControlType.Document && scheme is "http" or "https" or "file") return;
        AutomationElement[] kids;
        try { kids = el.FindAllChildren(); } catch (Exception e) when (e is not OutOfMemoryException) { sb.Append(' ', depth + 1).Append("no answer\n"); return; }
        foreach (var kid in kids)
            try { Walk(sb, kid, depth + 1, ref left, clock); } catch (Exception e) when (e is not OutOfMemoryException) { sb.Append(' ', depth + 1).Append("gone\n"); }
    }

    /// <summary>Class names and ids come from programs. Anything long or with odd signs in it could be data.</summary>
    private static string Safe(string s) => s.Length <= 60 && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '!' or ' ' or ':') ? s : $"({s.Length})";

    [GeneratedRegex(@"^(?:back|forward|go back|go forward|reload|refresh|stop|new tab|new window|close|close tab|minimi[sz]e|maximi[sz]e|restore|menu|search|search tabs|address and search bar|address bar|url bar|omnibox|tabs|tab strip|sidebar|toolbar|downloads|bookmarks|extensions|settings|profile|chat|ask|split view)$", RegexOptions.IgnoreCase)] private static partial Regex Plain();
    // Only these. "intranet:8080" in an address bar begins like a scheme too, and would tell a name.
    [GeneratedRegex(@"^(?:https?|file|about|chrome|edge|dia|arc|brave|chrome-extension|view-source)(?=:)")] private static partial Regex Scheme();
    [GeneratedRegex(@"\s[-–—|]\s(?:Dia|Arc|Comet|Google Chrome|Microsoft\W?\s?Edge|Brave|Opera|Vivaldi)$")] private static partial Regex Tail();
}
