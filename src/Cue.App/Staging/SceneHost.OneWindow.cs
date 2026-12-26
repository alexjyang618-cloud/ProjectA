using System.Diagnostics;
using Cue.Core;
using Cue.Core.Scenes;
using static Cue.App.Staging.StagingNative;

namespace Cue.App.Staging;

/// <summary>Scenes in a browser that puts every page into the window it has (Dia). The decisions are in OneWindow.</summary>
public sealed partial class SceneHost
{
    /// <summary>For each window that a scene's pages joined: the tabs it had before. They are the owner's and not the scene's. Under claimLock.</summary>
    private readonly Dictionary<nint, (IReadOnlyList<string> Pages, int Unknown)> notOurs = [];

    /// <summary>Opens the pages that are not open yet, and takes the window they went into. Null when the browser has no window: then its first one is ours.</summary>
    /// <returns>No window and no problem: they are tabs in a window that another part of the scene has.</returns>
    private async Task<(Win? Window, string Problem)?> JoinAsync(SceneItem item, string key, Plan plan, string name, CancellationToken ct)
    {
        List<Win> Open() => [.. Desk.Windows(untitled: true).Where(w => w.Exe == plan.Window.Exe)];
        var there = Open();
        if (there.Count == 0) return null;

        var shown = new Dictionary<nint, SceneItem>();
        // A tab more or less does not change the title, and an old answer would open a page twice.
        foreach (var w in there) looker.Forget(w.Handle);
        foreach (var (w, s) in there.Take(4).Zip(await Task.WhenAll(there.Take(4).Select(w => looker.LookAsync(w, ct))))) shown[w.Handle] = Item(s) with { MoreTabs = s.MoreTabs };
        static IEnumerable<string> Pages(SceneItem i) => i.Kind == PutKind.Url ? i.Tabs.Prepend(i.What) : [];
        var args = OneWindow.Without(plan.Args, shown.Values.SelectMany(Pages));
        var start = OneWindow.HasPages(args);
        if (start && await Limited.Sta<string?>("start", TimeSpan.FromSeconds(6), null, () => Start(plan with { Args = args }, name), ct) is { } failed) return (null, failed);

        var ours = Pages(item with { Kind = PutKind.Url }).ToList();
        var clock = Stopwatch.StartNew();
        while (true)
        {
            var front = GetForegroundWindow();
            var free = Open().Where(w => !Claimed(w.Handle)).ToList();
            var settled = clock.Elapsed >= OneWindow.Settled;
            var chosen = OneWindow.Choose([.. free.Select(w => new OneWindow.Candidate(w.Handle, !shown.ContainsKey(w.Handle) && there.All(t => t.Handle != w.Handle), w.Handle == front,
                shown.TryGetValue(w.Handle, out var s) ? Pages(s).Count(p => ours.Any(o => TabPages.SamePage(o, p))) : 0))], start, clock.Elapsed);
            if (chosen is { } handle && free.First(w => w.Handle == handle) is var window && Take(key, window.Handle, window.Pid))
            {
                SetOwners(key, window.Handle, shown.GetValueOrDefault(window.Handle));
                looker.Forget(window.Handle);
                Log.Info("scenes browser", $"{args.Count(a => a.Contains("://", StringComparison.Ordinal))} of {ours.Count} pages joined a window that was {(shown.ContainsKey(window.Handle) ? "there" : "new")}");
                return (window, "");
            }
            if (settled || !start) return (null, "");
            await Task.Delay(60, ct);
        }
    }

    /// <summary>Remembers which tabs the window had before the scene's pages came.</summary>
    private void SetOwners(string key, nint hwnd, SceneItem? before)
    {
        lock (claimLock)
        {
            foreach (var gone in notOurs.Keys.Where(h => !IsWindow(h)).ToList()) notOurs.Remove(gone);
            // "Open thesis" once more within the same visit: what the owner opened since then belongs to it.
            if (earlier.GetValueOrDefault(key)?.Handle == hwnd) return;
            var ours = wanted.SelectMany(i => i.Tabs.Prepend(i.What)).ToList();
            var pages = before is { Kind: PutKind.Url } ? before.Tabs.Prepend(before.What).Where(p => !ours.Any(o => TabPages.SamePage(o, p))).ToList() : [];
            notOurs[hwnd] = (pages, before is { MoreTabs: < SceneItems.SomeTabs } b ? b.MoreTabs : 0);
        }
    }

    private bool HasOthersTabs(nint hwnd) { lock (claimLock) return notOurs.TryGetValue(hwnd, out var o) && (o.Pages.Count > 0 || o.Unknown > 0); }

    private SceneItem SetApart(nint hwnd, SceneItem seen)
    {
        lock (claimLock) return notOurs.TryGetValue(hwnd, out var o) ? OneWindow.Apart(seen, o.Pages, o.Unknown) : seen;
    }
}
