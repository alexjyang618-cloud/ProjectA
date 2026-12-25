// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Diagnostics;
using Cue.Core;
using Cue.Core.Scenes;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Conditions;
using FlaUI.Core.Definitions;
using FlaUI.Core.Identifiers;
using FlaUI.UIA3;

namespace Cue.App.Staging;

/// <summary>What a browser window shows. Address is null when there is no address bar (an installed web app) or it holds no address.</summary>
/// <param name="Tabs">The names of all tabs in order, and which one is in front.</param>
internal sealed record BrowserPage(string? Address, bool HasBar, IReadOnlyList<(string Title, bool Front)> Tabs, bool Private)
{
    /// <summary>The pages in the window with the name and address they give themselves, the biggest first.</summary>
    public IReadOnlyList<InFront> Pages { get; init; } = [];
    /// <summary>The address the page itself gives. An installed web app has one too, so it says nothing about the kind of window.</summary>
    public string? InPage => Pages.Count > 0 ? Pages[0].Url : null;
    /// <summary>The tabs are Dia's: plain buttons, with short names that the browser made up.</summary>
    public bool ShortNames { get; init; }
    /// <summary>All that such a window can tell. A bar will not come.</summary>
    public bool Enough => HasBar || ShortNames && Pages.Count > 0;
    /// <summary>The time was over before the browser had shown its parts. That is no sign that it has none.</summary>
    public bool Late { get; init; }
    public static BrowserPage NoTime { get; } = new(null, false, [], false) { Late = true };
}

/// <summary>
/// Reads the address bar and the tab names of a browser window through UI Automation, without touching focus. It walks only
/// the browser's own frame and never goes into the page, so a heavy page does not slow it down. Blocking: call it on a worker.
/// </summary>
internal sealed class BrowserReader : IDisposable
{
    private const int BudgetMs = 1200, MostNodes = 500, MostDepth = 18;

    private readonly Lock making = new();
    private UIA3Automation? automation;
    private CacheRequest? cache;
    private ConditionBase? controls;
    private PropertyId? valueId, selectedId;

    /// <summary>Made on the first worker thread that needs it; it loads COM parts and takes a moment.</summary>
    private UIA3Automation Automation()
    {
        lock (making)
        {
            if (automation is not null) return automation;
            var a = new UIA3Automation { ConnectionTimeout = TimeSpan.FromMilliseconds(500), TransactionTimeout = TimeSpan.FromMilliseconds(400) };
            var e = a.PropertyLibrary.Element;
            valueId = a.PropertyLibrary.Value.Value;
            selectedId = a.PropertyLibrary.SelectionItem.IsSelected;
            controls = new PropertyCondition(e.IsControlElement, true);
            // One call to the browser brings an element's children with all that is read below.
            cache = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full, TreeFilter = controls };
            foreach (var p in new[] { e.ControlType, e.Name, e.ClassName, e.AutomationId, valueId, selectedId, e.BoundingRectangle }) cache.Add(p);
            return automation = a;
        }
    }

    public BrowserPage? Read(nint hwnd)
    {
        var uia = Automation();
        var clock = Stopwatch.StartNew();
        BrowserPage? best = null;
        var hung = false;
        // A browser builds this tree when somebody first asks, so the first look can come back almost empty.
        for (int n = 0; n < 5 && clock.ElapsedMilliseconds < BudgetMs; n++)
        {
            if (n > 0) Thread.Sleep(120);
            if (hung = StagingNative.IsHungAppWindow(hwnd)) break;
            var page = Walk(uia, hwnd, clock);
            if (page is null) continue;
            best = page;
            if (page.Enough || n >= 2 && (page.Tabs.Count == 0 || page.ShortNames)) break;
        }
        // One that shows no bar after three looks has none to show, and says so quickly. Here it was the time that ended it.
        var late = best is not { Enough: true } && (hung || clock.ElapsedMilliseconds >= BudgetMs);
        return late ? (best ?? BrowserPage.NoTime) with { Late = true } : best;
    }

    private BrowserPage? Walk(UIA3Automation uia, nint hwnd, Stopwatch clock)
    {
        string? address = null;
        bool bar = false, sure = false, hidden = false, brief = false;
        var tabs = new List<(string, bool)>();
        var pages = new List<(InFront Page, double Size)>();
        var winUi = StagingNative.ClassName(hwnd) == "WinUIDesktopWin32WindowClass";
        try
        {
            using (cache!.Activate())
            {
                var root = uia.FromHandle(hwnd);
                hidden = PrivateWords.InTitle(Name(root));
                var queue = new Queue<(AutomationElement El, int Depth)>();
                queue.Enqueue((root, 0));
                for (int seen = 0; queue.Count > 0 && seen < MostNodes && clock.ElapsedMilliseconds < BudgetMs;)
                {
                    var (node, depth) = queue.Dequeue();
                    AutomationElement[] kids;
                    try { kids = node.FindAllChildren(controls!); }
                    catch (Exception e) when (e is not OutOfMemoryException) { continue; }
                    foreach (var kid in kids)
                    {
                        seen++;
                        var type = kid.Properties.ControlType.ValueOrDefault;
                        // The page itself knows its address too. That counts where the browser has no bar that can be read.
                        if (type == ControlType.Document)
                        {
                            // A page beside it, such as a chat in the browser's sidebar, is one too, but smaller.
                            if (pages.Count < 6 && Get(kid, valueId!, "") is var at && (at.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || at.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                                pages.Add((new(Name(kid), at), kid.Properties.BoundingRectangle.ValueOrDefault is { Width: > 0, Height: > 0 } box ? (double)box.Width * box.Height : 0));
                            continue;
                        }
                        if (type == ControlType.TabItem) { tabs.Add((Name(kid), Get(kid, selectedId!, false))); continue; }
                        if (type is ControlType.Edit or ControlType.ComboBox)
                        {
                            var cls = kid.Properties.ClassName.ValueOrDefault ?? "";
                            var id = kid.Properties.AutomationId.ValueOrDefault ?? "";
                            var isBar = cls.Contains("Omnibox", StringComparison.Ordinal) || id == "urlbar-input" || Name(kid).Contains("Address and search", StringComparison.OrdinalIgnoreCase);
                            var shown = Addresses.FromBar(Get(kid, valueId!, ""));
                            if (isBar || !sure && shown is not null) { address = shown; bar = true; sure = isBar; }
                            if (type == ControlType.Edit) continue;
                        }
                        // The profile button of a private window says so in every browser.
                        if (type == ControlType.Button)
                        {
                            if (winUi && kid.Properties.AutomationId.ValueOrDefault == TabButton) { tabs.Add((Name(kid), Get(kid, selectedId!, false))); brief = true; }
                            else hidden |= PrivateWords.InButton(Name(kid), kid.Properties.ClassName.ValueOrDefault ?? "");
                            continue;
                        }
                        if (type is ControlType.Text or ControlType.Image or ControlType.MenuItem or ControlType.ScrollBar or ControlType.TitleBar) continue;
                        if (depth < MostDepth) queue.Enqueue((kid, depth + 1));
                    }
                    // The address bar lies deepest: when it is found, the profile button was seen before it.
                    if (sure && tabs.Count > 0) break;
                }
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log.Error("scenes browser", e);
            if (!bar && tabs.Count == 0) return null;
        }
        return new BrowserPage(address, bar, tabs, hidden) { Pages = [.. pages.OrderByDescending(p => p.Size).Select(p => p.Page)], ShortNames = brief };
    }

    /// <summary>What Dia calls each of its tabs for other programs. The buttons to close them have names of their own.</summary>
    internal const string TabButton = "ItemButton";

    private static string Name(AutomationElement el) => el.Properties.Name.ValueOrDefault ?? "";

    private static T Get<T>(AutomationElement el, PropertyId id, T other) =>
        el.FrameworkAutomationElement.TryGetPropertyValue<T>(id, out var v) && v is not null ? v : other;

    public void Dispose() { lock (making) { automation?.Dispose(); automation = null; } }
}
