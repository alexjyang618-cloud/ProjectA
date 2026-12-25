namespace Cue.Core.Scenes;

/// <summary>
/// Rules for a browser that puts every page into the window it has, whatever the command line says (Dia). A scene cannot give its
/// pages a window of their own there: they join the owner's window, and the scene has to know which tabs are not its own.
/// </summary>
public static class OneWindow
{
    public static bool Is(string exe) => exe.Equals("dia.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>A part of a scene whose pages will join a window of this browser.</summary>
    public static bool Joins(SceneItem item, string exe) => Is(exe) && item.Kind is PutKind.Url or PutKind.Web && item.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase);

    /// <summary>A window of the browser while a scene's pages are on their way into one.</summary>
    /// <param name="Pages">How many of the pages it showed already.</param>
    public sealed record Candidate(long Handle, bool New, bool Front, int Pages = 0);

    /// <summary>By then the browser has shown a window of its own if it is ever going to, or has brought to the front the one it took.</summary>
    public static readonly TimeSpan Settled = TimeSpan.FromMilliseconds(1200);

    /// <summary>The window that has the pages now, topmost first in the list; null while it is too early to say, or when no window is free.</summary>
    /// <param name="started">Pages were sent to the browser. If not, all of them were open already.</param>
    public static long? Choose(IReadOnlyList<Candidate> free, bool started, TimeSpan waited)
    {
        if (started && free.FirstOrDefault(w => w.New) is { } fresh) return fresh.Handle;
        if (started && waited < Settled) return null;
        var best = started ? free.FirstOrDefault(w => w.Front) ?? free.MaxBy(w => w.Pages) : free.MaxBy(w => w.Pages);
        return best?.Handle;
    }

    /// <summary>The command line without the pages that are open already. They would come a second time.</summary>
    public static IReadOnlyList<string> Without(IReadOnlyList<string> args, IEnumerable<string> open)
    {
        var there = open.ToList();
        return [.. args.Where(a => !IsPage(a) || !there.Any(o => TabPages.SamePage(o, a)))];
    }

    public static bool HasPages(IReadOnlyList<string> args) => args.Any(IsPage);

    private static bool IsPage(string arg) => arg.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("file:", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A window as a scene sees it that joined it: tabs that were there before are set apart. The page in front always counts, because
    /// that is what the owner works on now.
    /// </summary>
    /// <param name="before">The addresses that were open before the scene's pages came.</param>
    /// <param name="unknown">How many tabs had no known address then.</param>
    public static SceneItem Apart(SceneItem seen, IReadOnlyCollection<string> before, int unknown)
    {
        if (seen.Kind != PutKind.Url || before.Count == 0 && unknown == 0) return seen;
        var not = seen.Tabs.Where(t => before.Any(b => TabPages.SamePage(b, t))).ToList();
        return seen with { Tabs = [.. seen.Tabs.Except(not)], NotOurs = not, MoreTabs = seen.MoreTabs == SceneItems.SomeTabs ? seen.MoreTabs : Math.Max(0, seen.MoreTabs - unknown) };
    }

    /// <summary>The owner asked to keep the desktop as it is: then all tabs belong, whoever opened them.</summary>
    public static SceneItem Whole(SceneItem seen) => seen.NotOurs.Count == 0 ? seen : seen with { Tabs = [.. seen.Tabs, .. seen.NotOurs], NotOurs = [] };
}
