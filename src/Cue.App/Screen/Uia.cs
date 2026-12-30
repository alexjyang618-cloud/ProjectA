// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Cue.Core;
using Interop.UIAutomationClient;
using static Interop.UIAutomationClient.UIA_PropertyIds;

namespace Cue.App.Screen;

/// <summary>
/// The UI Automation client. Every call here blocks until the other app answers or a limit passes, so it only runs on
/// Cue's own worker threads, never on the UI thread: the app being read may call back into Cue's windows.
///
/// Reading asks one question for the whole window ("everything visible that is a control, with these properties"), which
/// the app answers in its own process in one round trip. Asking node by node costs a round trip each. Very large windows
/// can take too long over the one question, so there is a second way, <see cref="Walk"/>, that goes level by level and
/// can stop at any point with what it has. For web pages there is a third, <see cref="AskInParts"/>.
/// </summary>
internal sealed partial class Uia
{
    /// <summary>One call waits at most this long for the other app. Reads have their own, shorter limit around all their calls.</summary>
    public const int CallMs = 750, ConnectMs = 300;
    /// <summary>No list is read further than this.</summary>
    public const int MostEntries = 2000;

    private readonly IUIAutomation2 uia;
    private readonly IUIAutomationCacheRequest full, alone, brief, piece, extent, entry, entryAlone, mark, across;
    private readonly IUIAutomationCondition visible, shown, controls, webControls, both, texts, anything, documents, scrolls, entries, spinners;
    private readonly IUIAutomationTreeWalker walker, scrollers, dialogs;
    /// <summary>Null when Windows does not know the question: then nothing is said about columns.</summary>
    private readonly IUIAutomationTreeWalker? sideways;
    private readonly IUIAutomationCacheRequest inDialog;

    public Uia(int callMs = CallMs)
    {
        uia = (IUIAutomation2)new CUIAutomation8Class();
        uia.ConnectionTimeout = ConnectMs;
        uia.TransactionTimeout = (uint)callMs;
        walker = uia.ControlViewWalker;

        int[] everything =
        [
            UIA_ControlTypePropertyId, UIA_NamePropertyId, UIA_BoundingRectanglePropertyId, UIA_IsEnabledPropertyId,
            UIA_HelpTextPropertyId, UIA_IsPasswordPropertyId, UIA_FrameworkIdPropertyId, UIA_AriaRolePropertyId, UIA_AriaPropertiesPropertyId,
            UIA_AutomationIdPropertyId, UIA_ClassNamePropertyId, UIA_HasKeyboardFocusPropertyId, UIA_IsKeyboardFocusablePropertyId,
            UIA_IsInvokePatternAvailablePropertyId, UIA_IsTogglePatternAvailablePropertyId, UIA_IsSelectionItemPatternAvailablePropertyId,
            UIA_IsExpandCollapsePatternAvailablePropertyId, UIA_IsTextPatternAvailablePropertyId, UIA_IsValuePatternAvailablePropertyId,
            UIA_IsRangeValuePatternAvailablePropertyId, UIA_ToggleToggleStatePropertyId, UIA_SelectionItemIsSelectedPropertyId,
            UIA_ValueValuePropertyId, UIA_ValueIsReadOnlyPropertyId, UIA_RangeValueValuePropertyId, UIA_IsDialogPropertyId,
        ];
        // With its children, whose text names what has no name of its own. A browser puts names together itself, and a page is big: there the element alone will do.
        full = Request(TreeScope.TreeScope_Element | TreeScope.TreeScope_Children, everything);
        alone = Request(TreeScope.TreeScope_Element, everything);
        // Few properties: a list of 250 entries has to come within one call, and the browser needs a good while for each property.
        int[] short_ = [UIA_ControlTypePropertyId, UIA_NamePropertyId, UIA_BoundingRectanglePropertyId, UIA_IsEnabledPropertyId, UIA_IsPasswordPropertyId, UIA_HelpTextPropertyId, UIA_FrameworkIdPropertyId, UIA_RuntimeIdPropertyId];
        entry = Request(TreeScope.TreeScope_Element | TreeScope.TreeScope_Children, short_);
        entryAlone = Request(TreeScope.TreeScope_Element, short_);
        mark = Request(TreeScope.TreeScope_Element, UIA_RuntimeIdPropertyId);
        brief = Request(TreeScope.TreeScope_Element | TreeScope.TreeScope_Children, UIA_ControlTypePropertyId, UIA_NamePropertyId, UIA_BoundingRectanglePropertyId);
        piece = Request(TreeScope.TreeScope_Element, UIA_ControlTypePropertyId, UIA_NamePropertyId, UIA_BoundingRectanglePropertyId,
            UIA_AutomationIdPropertyId, UIA_ValueValuePropertyId, UIA_IsPasswordPropertyId);
        extent = Request(TreeScope.TreeScope_Element, UIA_BoundingRectanglePropertyId, UIA_ScrollVerticallyScrollablePropertyId, UIA_ScrollVerticalScrollPercentPropertyId, UIA_ScrollVerticalViewSizePropertyId);
        inDialog = Request(TreeScope.TreeScope_Element, UIA_IsDialogPropertyId);
        dialogs = uia.CreateTreeWalker(uia.CreatePropertyCondition(UIA_IsDialogPropertyId, true));
        across = Request(TreeScope.TreeScope_Element, UIA_BoundingRectanglePropertyId, UIA_ScrollHorizontallyScrollablePropertyId, UIA_ScrollHorizontalScrollPercentPropertyId, UIA_ScrollHorizontalViewSizePropertyId);
        sideways = Try(() => uia.CreateTreeWalker(uia.CreatePropertyCondition(UIA_ScrollHorizontallyScrollablePropertyId, true)), "uia sideways");
        scrollers = uia.CreateTreeWalker(uia.CreatePropertyCondition(UIA_ScrollVerticallyScrollablePropertyId, true));

        visible = uia.CreatePropertyCondition(UIA_IsOffscreenPropertyId, false);
        // Conditions are tried in order and the first miss ends the test. "On screen" goes first: on a long page it rules out nearly everything.
        controls = uia.CreateAndCondition(visible, uia.CreateOrConditionFromArray(
        [
            .. Types(Kind.Button, Kind.Link, Kind.Edit, Kind.ListItem, Kind.MenuItem, Kind.CheckBox, Kind.TabItem, Kind.ComboBox, Kind.Radio, Kind.DataItem,
                Kind.TreeItem, Kind.Document, Kind.SplitButton, Kind.Slider, Kind.Menu, Kind.Spinner),
            uia.CreateAndCondition(uia.CreateOrConditionFromArray(Types(Kind.Group, Kind.Text, Kind.Custom, Kind.Pane, Kind.Image, Kind.HeaderItem)),
                uia.CreateOrConditionFromArray(
                [
                    uia.CreatePropertyCondition(UIA_IsInvokePatternAvailablePropertyId, true),
                    uia.CreatePropertyCondition(UIA_IsTogglePatternAvailablePropertyId, true),
                    // A plain box that a web page made into a text field.
                    uia.CreateAndConditionFromArray([uia.CreatePropertyCondition(UIA_IsKeyboardFocusablePropertyId, true),
                        uia.CreatePropertyCondition(UIA_IsValuePatternAvailablePropertyId, true), uia.CreatePropertyCondition(UIA_ValueIsReadOnlyPropertyId, false)]),
                ])),
            uia.CreatePropertyCondition(UIA_IsDialogPropertyId, true),
            uia.CreatePropertyCondition(UIA_HasKeyboardFocusPropertyId, true),
        ]));
        shown = uia.CreateAndCondition(visible, uia.ControlViewCondition);
        webControls = Try(() => uia.CreateAndCondition(visible, WebControls()), "uia web question") ?? controls;
        texts = uia.CreateAndCondition(visible, uia.CreateOrConditionFromArray(Types(Kind.Text, Kind.ListItem, Kind.DataItem, Kind.TreeItem, Kind.Edit, Kind.HeaderItem)));
        both = uia.CreateOrCondition(controls, texts);
        anything = uia.CreateAndCondition(visible, uia.CreateOrConditionFromArray(Types(Kind.Text)));
        // Not only the visible ones: most of a long list is scrolled away.
        entries = uia.CreateOrConditionFromArray(Types(Kind.ListItem, Kind.MenuItem));
        documents = uia.CreatePropertyCondition(UIA_ControlTypePropertyId, Kind.Document);
        spinners = uia.CreatePropertyCondition(UIA_ControlTypePropertyId, Kind.Spinner);
        scrolls = uia.CreateAndCondition(visible, uia.CreatePropertyCondition(UIA_ScrollVerticallyScrollablePropertyId, true));
    }

    /// <summary>
    /// The same choice for a window of a browser, asked in another order. Every single test is a call inside the browser, and
    /// most of a page is text, boxes and pictures: written like this they are ruled out after 3 to 7 calls and not after 25.
    /// Table cells and plain bullets never become controls (see <see cref="Choose.Role"/>), so they are not fetched at all.
    /// </summary>
    private IUIAutomationCondition WebControls()
    {
        IUIAutomationCondition Is(int property, object value) => uia.CreatePropertyCondition(property, value);
        IUIAutomationCondition Not(IUIAutomationCondition c) => uia.CreateNotCondition(c);
        IUIAutomationCondition All(params IUIAutomationCondition[] c) => uia.CreateAndConditionFromArray(c);
        IUIAutomationCondition Any(params IUIAutomationCondition[] c) => uia.CreateOrConditionFromArray(c);
        return Any(Is(UIA_IsInvokePatternAvailablePropertyId, true),
            All(Not(Is(UIA_ControlTypePropertyId, Kind.Text)), Any(
                Is(UIA_IsDialogPropertyId, true),
                // A plain box that the page made into a text field.
                All(Is(UIA_IsKeyboardFocusablePropertyId, true), Is(UIA_IsValuePatternAvailablePropertyId, true), Is(UIA_ValueIsReadOnlyPropertyId, false)),
                All([.. Types(Kind.Group, Kind.Image, Kind.Pane, Kind.List).Select(Not), Any(
                    All(Is(UIA_ControlTypePropertyId, Kind.ListItem), Any(Is(UIA_AriaRolePropertyId, "option"), Is(UIA_IsSelectionItemPatternAvailablePropertyId, true), Is(UIA_IsTogglePatternAvailablePropertyId, true))),
                    All(Is(UIA_ControlTypePropertyId, Kind.DataItem), Not(Is(UIA_AriaRolePropertyId, "gridcell")), Not(Is(UIA_AriaRolePropertyId, "cell"))),
                    All([.. Types(Kind.ListItem, Kind.DataItem).Select(Not), Any(Types(Kind.Button, Kind.Link, Kind.Edit, Kind.TabItem, Kind.MenuItem, Kind.ComboBox, Kind.CheckBox, Kind.TreeItem, Kind.Radio,
                        Kind.Document, Kind.SplitButton, Kind.Slider, Kind.Spinner, Kind.Menu))]))]))));
    }

    private IUIAutomationCondition[] Types(params int[] types) => [.. types.Select(t => uia.CreatePropertyCondition(UIA_ControlTypePropertyId, t))];

    private IUIAutomationCacheRequest Request(TreeScope scope, params int[] properties)
    {
        var r = uia.CreateCacheRequest();
        r.TreeScope = scope;
        r.TreeFilter = uia.ControlViewCondition;
        foreach (var p in properties) try { r.AddProperty(p); } catch (Exception e) when (Known(e)) { Log.Error("uia property", e); }
        return r;
    }

    /// <summary>
    /// Whether using a control may also give it the keyboard, as UI Automation does by itself. That brings its window to the front, so not while the
    /// owner is in another one: then a button can be pressed behind it and nobody notices.
    /// </summary>
    public bool MayFocus { set { try { uia.AutoSetFocus = value ? 1 : 0; } catch (Exception e) when (Known(e)) { Log.Error("uia focus", e); } } }

    // ---- failures --------------------------------------------------------------------------------------------------

    /// <summary>What the other app can do to a call: be gone, be busy, refuse, or not know the question.</summary>
    public static bool Known(Exception e) => e is COMException or TimeoutException or InvalidOperationException or UnauthorizedAccessException
        or ArgumentException or NotImplementedException or NotSupportedException or InvalidCastException or NullReferenceException or ExternalException;

    /// <summary>UIA_E_TIMEOUT.</summary>
    public static bool TimedOut(Exception e) => e is TimeoutException || unchecked((uint)e.HResult) == 0x80131505;

    public static T? Try<T>(Func<T?> ask, string? what = null) where T : class
    {
        try { return ask(); }
        catch (Exception e) when (Known(e)) { if (what is not null) Log.Error(what, e); return null; }
    }

    // ---- elements --------------------------------------------------------------------------------------------------

    /// <summary>The window itself, without its children: with them it takes 18 ms and not 2, on every read.</summary>
    public IUIAutomationElement? Root(nint hwnd) => Try(() => uia.ElementFromHandleBuildCache(hwnd, alone), "uia root");

    public Node? Focus()
    {
        var el = Try(() => uia.GetFocusedElementBuildCache(full));
        return el is null ? null : ToNode(el, false);
    }

    public Node? At(int x, int y)
    {
        var el = Try(() => uia.ElementFromPointBuildCache(new tagPOINT { x = x, y = y }, full));
        return el is null ? null : ToNode(el, false);
    }

    /// <summary>The same control asked again. Null when it is gone.</summary>
    public Node? Again(Node node)
    {
        var el = Try(() => ((IUIAutomationElement)node.Element!).BuildUpdatedCache(full));
        return el is null ? null : ToNode(el, node.Popup);
    }

    /// <param name="gone">It is not there any more. False together with null: the app did not answer in time, which says nothing about it.</param>
    public Node? Again(Node node, out bool gone)
    {
        gone = false;
        try
        {
            // No error and still nothing in the answer: the best reading of a check in which an entry that its page had taken away was not known as gone.
            var now = ToNode(((IUIAutomationElement)node.Element!).BuildUpdatedCache(full), node.Popup);
            gone = now is null;
            return now;
        }
        catch (Exception e) when (Known(e)) { gone = !TimedOut(e); return null; }
    }

    public static int Pid(Node node) { try { return ((IUIAutomationElement)node.Element!).CurrentProcessId; } catch (Exception e) when (Known(e)) { return 0; } }

    public bool Same(object? a, object? b)
    {
        if (a is null || b is null) return false;
        try { return uia.CompareElements((IUIAutomationElement)a, (IUIAutomationElement)b) != 0; }
        catch (Exception e) when (Known(e)) { return false; }
    }

    public Node? Parent(Node node)
    {
        var el = Try(() => walker.GetParentElementBuildCache((IUIAutomationElement)node.Element!, full));
        return el is null ? null : ToNode(el, false);
    }

    /// <summary><paramref name="inner"/> is <paramref name="outer"/> or lies somewhere inside it.</summary>
    public bool Within(Node inner, Node outer, int most = 14)
    {
        if (Same(inner.Element, outer.Element)) return true;
        var el = inner.Element as IUIAutomationElement;
        for (int n = 0; n < most && el is not null; n++)
        {
            var from = el;
            el = Try(() => walker.GetParentElement(from));
            if (Same(el, outer.Element)) return true;
        }
        return false;
    }

    public static T? Pattern<T>(object? element, int id) where T : class =>
        element is IUIAutomationElement el ? Try(() => el.GetCurrentPattern(id) as T) : null;

    // ---- reading ---------------------------------------------------------------------------------------------------

    /// <summary>The one question. Null when the app could not answer in time.</summary>
    /// <param name="web">The window is a browser, or built like one. See <see cref="WebControls"/>.</param>
    /// <param name="window">Whose controls these are, when they may come without their children: that is a third faster.</param>
    /// <param name="words">What is written in the window goes in here, from the same answer: to ask for it afterwards takes nearly as long again. Not for the web.</param>
    public List<Node>? Ask(IUIAutomationElement root, bool popup, bool web, nint window = 0, List<(string Text, Box Box, object Element)>? words = null)
    {
        try
        {
            var light = web || window != 0 && !nameless.ContainsKey(window);
            var found = root.FindAllBuildCache(TreeScope.TreeScope_Subtree, web ? webControls : words is null ? controls : both, light ? alone : full);
            var list = new List<Node>();
            for (int i = 0, n = Math.Min(found?.Length ?? 0, 4000); i < n; i++)
            {
                if (Try(() => found!.GetElement(i)) is not { } el || ToNode(el, popup) is not { } node) continue;
                if (words is null) { list.Add(node); continue; }
                if (Choose.Asked(node)) list.Add(node);
                if (words.Count < MostPieces && !node.Password && Written(node.Type, node.Name, node.Value, node.Id) is { Length: > 0 } text) words.Add((text, node.Box, el));
            }
            if (web) HasPage(list);
            else if (light && !WithInside(list))
            {
                if (nameless.Count > 200) nameless.Clear();
                nameless[window] = true;
                words?.Clear();
                return Ask(root, popup, web, window, words);
            }
            return list;
        }
        catch (Exception e) when (Known(e)) { Log.Error("uia ask", e); return null; }
    }

    /// <summary>Windows where many controls have no name of their own: there all of them bring their children, as asking for each one would take longer.</summary>
    private readonly ConcurrentDictionary<nint, bool> nameless = new();
    private const int FewNameless = 12;

    /// <summary>The few controls whose children matter are asked once more, with them. False: they are not few.</summary>
    private bool WithInside(List<Node> list)
    {
        var which = Enumerable.Range(0, list.Count).Where(i => Choose.NeedsInside(list[i])).ToList();
        if (which.Count > FewNameless) return false;
        foreach (var i in which) if (Again(list[i]) is { } known) list[i] = known;
        return true;
    }

    private const int MostKids = 3000;

    // Parts of these are never controls of their own, so looking inside only costs time.
    private static readonly HashSet<int> Leaves =
    [
        Kind.Text, Kind.Edit, Kind.Link, Kind.CheckBox, Kind.Radio, Kind.Button, Kind.Image, Kind.ScrollBar, Kind.Thumb, Kind.ProgressBar, Kind.Slider,
        Kind.Separator, Kind.ToolTip, Kind.HeaderItem,
    ];

    /// <summary>
    /// Level by level from the top, into <paramref name="into"/> as it goes. One round trip brings an element with its
    /// children, so only elements that have children of their own cost one. Returns true when it saw everything.
    /// </summary>
    public bool Walk(IUIAutomationElement root, Box frame, List<Node> into, Func<bool> stop)
    {
        var queue = new Queue<(IUIAutomationElement El, bool Top)>();
        queue.Enqueue((root, true));
        int seen = 0, failed = 0;
        var cut = false;
        while (queue.Count > 0)
        {
            if (stop() || seen > 3000 || failed > 2) return false;
            var (el, top) = queue.Dequeue();
            if (ToNode(el, false) is not { } node) continue;
            seen++;
            // Outside the window: skip it and everything in it. What is scrolled away was not even fetched.
            if (!top && !node.Box.Empty && !node.Box.Hits(frame)) continue;
            if (node.Box.W > 2 && node.Box.H > 2) lock (into) { node.Order = into.Count; into.Add(node); }
            if (Leaves.Contains(node.Type) || node.Type == Kind.Document && !node.Page && node.Texts) continue;
            // It came with its children, and says so when there are none.
            if (!top && !Kids(el).Any()) continue;
            IUIAutomationElementArray? kids = null;
            try { kids = el.FindAllBuildCache(TreeScope.TreeScope_Children, shown, full); }
            catch (Exception e) when (Known(e)) { if (TimedOut(e)) failed++; }
            if (node.Page) node.HasKids = kids is { Length: > 0 };
            // All of them, or it did not see everything: a list with four hundred of its rows looks complete.
            if (kids is { Length: > MostKids }) cut = true;
            for (int i = 0, n = Math.Min(kids?.Length ?? 0, MostKids); i < n; i++)
                if (Try(() => kids!.GetElement(i)) is { } kid) queue.Enqueue((kid, false));
        }
        // A part that did not answer in time may have held anything, up to the whole window.
        return !cut && failed == 0;
    }

    /// <summary>The properties that came with the element. No call to the app.</summary>
    public static Node? ToNode(IUIAutomationElement el, bool popup)
    {
        try
        {
            var type = el.CachedControlType;
            var r = el.CachedBoundingRectangle;
            var password = el.CachedIsPassword != 0;
            bool toggles = Flag(el, UIA_IsTogglePatternAvailablePropertyId), selects = Flag(el, UIA_IsSelectionItemPatternAvailablePropertyId);
            bool values = Flag(el, UIA_IsValuePatternAvailablePropertyId), ranges = type == Kind.Slider && Flag(el, UIA_IsRangeValuePatternAvailablePropertyId);
            var name = el.CachedName ?? "";
            var classic = type == Kind.ComboBox && (el.CachedFrameworkId ?? "") is not ("Chrome" or "Gecko" or "WPF") && Classic(el) is not 0 and var combo ? ScreenNative.Style(combo) & 3 : 0;
            var node = new Node
            {
                // The three kinds of the old control: with a field and an open list, with a field, and only a list.
                Open = classic is 1 or 2, Fixed = classic == 3,
                Element = el, Popup = popup, Type = type, Name = name, Help = el.CachedHelpText ?? "", Aria = el.CachedAriaRole ?? "",
                AriaProps = type is Kind.Edit ? el.CachedAriaProperties ?? "" : "", Framework = el.CachedFrameworkId ?? "",
                Id = el.CachedAutomationId ?? "", Class = el.CachedClassName ?? "", Box = new Box(r.left, r.top, r.right - r.left, r.bottom - r.top),
                Enabled = el.CachedIsEnabled != 0, Password = password, Focused = el.CachedHasKeyboardFocus != 0, Focusable = el.CachedIsKeyboardFocusable != 0,
                Invokes = Flag(el, UIA_IsInvokePatternAvailablePropertyId), Toggles = toggles, Selects = selects,
                Expands = Flag(el, UIA_IsExpandCollapsePatternAvailablePropertyId), Texts = Flag(el, UIA_IsTextPatternAvailablePropertyId),
                Values = values, ReadOnly = values && Flag(el, UIA_ValueIsReadOnlyPropertyId), Ranges = ranges,
                Toggle = toggles && Get(el, UIA_ToggleToggleStatePropertyId) is int t ? t : 2,
                Selected = selects && Flag(el, UIA_SelectionItemIsSelectedPropertyId),
                Value = values && !password ? Get(el, UIA_ValueValuePropertyId) as string ?? "" : "",
                Range = ranges && Get(el, UIA_RangeValueValuePropertyId) is double d ? d : 0,
                Dialog = type != Kind.Document && Flag(el, UIA_IsDialogPropertyId),
                HasKids = type is Kind.Document && Kids(el).Any(),
            };
            // A window's own root is a dialog too. Only one drawn inside the window matters.
            if (name.Length == 0 || name.Contains('.')) node.Inside = Inside(el, type);
            return node;
        }
        catch (Exception e) when (Known(e)) { return null; }
    }

    private static object? Get(IUIAutomationElement el, int id) { try { return el.GetCachedPropertyValue(id); } catch (Exception e) when (Known(e)) { return null; } }
    private static bool Flag(IUIAutomationElement el, int id) => Get(el, id) is true;

    private static IEnumerable<IUIAutomationElement> Kids(IUIAutomationElement el)
    {
        IUIAutomationElementArray? kids = null;
        try { kids = el.GetCachedChildren(); } catch (Exception e) when (Known(e)) { }
        for (int i = 0, n = Math.Min(kids?.Length ?? 0, 12); i < n; i++)
            if (Try(() => kids!.GetElement(i)) is { } kid) yield return kid;
    }

    /// <summary>The text of an element's parts, from what came with it. Never from fields.</summary>
    private static string Inside(IUIAutomationElement el, int type)
    {
        if (type is Kind.Edit or Kind.Document or Kind.Window) return "";
        var several = type is Kind.ListItem or Kind.DataItem or Kind.TreeItem;
        var found = new List<string>();
        foreach (var kid in Kids(el))
        {
            try { if (kid.CachedIsPassword != 0 || kid.CachedControlType is Kind.Edit or Kind.Document) continue; } catch (Exception e) when (Known(e)) { continue; }
            var name = Choose.Clean(Try(() => kid.CachedName), 60);
            if (name.Length == 0 || found.Contains(name)) continue;
            found.Add(name);
            if (!several || found.Count == 4) break;
        }
        return string.Join(", ", found);
    }

    /// <summary>
    /// Names for the controls that still have none: a look one level deeper inside, for as long as there is time. Icon
    /// buttons on web pages keep their name on a picture two levels down.
    /// </summary>
    public void NameTheNameless(List<Node> nodes, Func<bool> stop, int most = 24)
    {
        foreach (var node in nodes)
        {
            if (most <= 0 || stop()) return;
            if (node.Inside.Length > 0 || Choose.Clean(node.Name, 8).Length > 0 || Choose.Clean(node.Help, 8).Length > 0 || node.Box.W <= 2) continue;
            if (node.Type is not (Kind.Button or Kind.Link or Kind.ListItem or Kind.DataItem or Kind.TreeItem or Kind.MenuItem or Kind.TabItem)) continue;
            most--;
            var found = Try(() => ((IUIAutomationElement)node.Element!).FindAllBuildCache(TreeScope.TreeScope_Descendants, uia.ControlViewCondition, piece));
            var names = new List<string>();
            for (int i = 0, n = Math.Min(found?.Length ?? 0, 20); i < n && names.Count < 4; i++)
            {
                var name = Try(() => found!.GetElement(i)) is { } kid && !Secret(kid) ? Choose.Clean(Try(() => kid.CachedName), 60) : "";
                if (name.Length > 0 && !names.Contains(name)) names.Add(name);
                if (names.Count > 0 && node.Type is Kind.Button or Kind.Link or Kind.TabItem) break;
            }
            node.Inside = string.Join(", ", names);
        }
    }

    private static bool Secret(IUIAutomationElement el) { try { return el.CachedIsPassword != 0 || el.CachedControlType == Kind.Edit; } catch (Exception e) when (Known(e)) { return true; } }

    /// <summary>The web page in a browser part is there: its document has something in it.</summary>
    public bool PageReady(nint webView)
    {
        var el = Try(() => uia.ElementFromHandleBuildCache(webView, brief));
        if (el is null) return false;
        // The part's root is the page itself, or a pane that holds it.
        if (Try(() => el.GetCachedChildren()) is not { Length: > 0 } kids) return Type(el) == Kind.Document && HasLiveKids(el);
        if (Type(el) == Kind.Document) return true;
        for (int i = 0; i < Math.Min(kids.Length, 4); i++)
            if (Try(() => kids.GetElement(i)) is { } kid && Type(kid) == Kind.Document) return HasLiveKids(kid);
        return kids.Length > 1;
    }

    private bool HasLiveKids(IUIAutomationElement el) => Try(() => el.FindFirst(TreeScope.TreeScope_Children, uia.ControlViewCondition)) is not null;

    /// <summary>One of these is a web page with something in it. Asks again for one that came empty: it may have filled since.</summary>
    public bool HasPage(IEnumerable<Node> nodes)
    {
        var pages = nodes.Where(n => n.Page).ToList();
        if (pages.Any(n => n.HasKids)) return true;
        foreach (var page in pages.OrderByDescending(n => Choose.Area(n.Box)).Take(3)) page.HasKids = HasLiveKids((IUIAutomationElement)page.Element!);
        return pages.Any(n => n.HasKids);
    }

    private static int Type(IUIAutomationElement el) { try { return el.CachedControlType; } catch (Exception e) when (Known(e)) { return 0; } }

    // ---- text ------------------------------------------------------------------------------------------------------

    /// <summary>The visible pieces of text under an element, in the order the app keeps them. <paramref name="page"/>: only plain text, as on web pages.</summary>
    public List<(string Text, Box Box, object Element)> Pieces(object root, bool page, int most, TreeScope scope = TreeScope.TreeScope_Descendants)
    {
        var output = new List<(string, Box, object)>();
        try
        {
            var found = ((IUIAutomationElement)root).FindAllBuildCache(scope, page ? anything : texts, piece);
            for (int i = 0, n = Math.Min(found?.Length ?? 0, most); i < n; i++)
            {
                if (Try(() => found!.GetElement(i)) is not { } el) continue;
                try
                {
                    if (el.CachedIsPassword != 0) continue;
                    var type = el.CachedControlType;
                    var name = Written(type, el.CachedName ?? "", type is Kind.Edit or Kind.DataItem ? Get(el, UIA_ValueValuePropertyId) as string ?? "" : "", el.CachedAutomationId ?? "");
                    var r = el.CachedBoundingRectangle;
                    if (name.Length > 0) output.Add((name, new Box(r.left, r.top, r.right - r.left, r.bottom - r.top), el));
                }
                catch (Exception e) when (Known(e)) { }
            }
        }
        catch (Exception e) when (Known(e)) { Log.Error("uia text", e); }
        return output;
    }

    /// <summary>No window has more pieces of text than this read.</summary>
    public const int MostPieces = 1500;

    /// <summary>What is written in one element, as a piece of text. "" when it is none, or stands in the list of controls already.</summary>
    private static string Written(int type, string name, string value, string id) => type switch
    {
        // The columns of a file list are fields that only show text. Other fields already stand in the control list.
        Kind.Edit => id.StartsWith("System.", StringComparison.Ordinal) ? value : "",
        Kind.DataItem when value.Length > 0 && value != name => $"{name}: {value}",
        Kind.DataItem => id.Length is > 0 and < 8 && value.Length == 0 && name.Length < 8 ? "" : name,
        Kind.Text or Kind.ListItem or Kind.TreeItem or Kind.HeaderItem => name,
        _ => "",
    };

    /// <summary>The largest part of the window that scrolls up and down.</summary>
    public Node? Scrollable(nint hwnd, Box frame)
    {
        if (Root(hwnd) is not { } root) return null;
        var found = Try(() => root.FindAllBuildCache(TreeScope.TreeScope_Subtree, scrolls, full), "uia scroll");
        Node? best = null;
        for (int i = 0, n = Math.Min(found?.Length ?? 0, 60); i < n; i++)
            if (Try(() => found!.GetElement(i)) is { } el && ToNode(el, false) is { } node && (best is null || Choose.Overlap(node.Box, frame) > Choose.Overlap(best.Box, frame))) best = node;
        return best;
    }

    /// <summary>The nearest part around a control, or the control itself, that scrolls up and down. One question, however deep the page is.</summary>
    public Part? ScrollsAround(Node node) => ToPart(Try(() => scrollers.NormalizeElementBuildCache((IUIAutomationElement)node.Element!, extent)));

    /// <summary>The nearest part around a control that scrolls to the side, with its place and size in that direction. One question.</summary>
    public Part? SideOf(Node node)
    {
        if (sideways is null || Try(() => sideways.NormalizeElementBuildCache((IUIAutomationElement)node.Element!, across)) is not { } el || !Flag(el, UIA_ScrollHorizontallyScrollablePropertyId)) return null;
        try
        {
            var r = el.CachedBoundingRectangle;
            return Get(el, UIA_ScrollHorizontalScrollPercentPropertyId) is double at && Get(el, UIA_ScrollHorizontalViewSizePropertyId) is double view
                ? new Part(new Box(r.left, r.top, r.right - r.left, r.bottom - r.top), at, view) : null;
        }
        catch (Exception e) when (Known(e)) { return null; }
    }

    /// <summary>The same part as it is now.</summary>
    public Part? Measure(object element) => ToPart(Try(() => ((IUIAutomationElement)element).BuildUpdatedCache(extent)));

    private static Part? ToPart(IUIAutomationElement? el)
    {
        if (el is null || !Flag(el, UIA_ScrollVerticallyScrollablePropertyId)) return null;
        try
        {
            var r = el.CachedBoundingRectangle;
            return Get(el, UIA_ScrollVerticalScrollPercentPropertyId) is double at && Get(el, UIA_ScrollVerticalViewSizePropertyId) is double view
                ? new Part(new Box(r.left, r.top, r.right - r.left, r.bottom - r.top), at, view, el) : null;
        }
        catch (Exception e) when (Known(e)) { return null; }
    }

    /// <summary>A visible control with this name and type, closest to where it was: pages rebuild their parts all the time.</summary>
    public Node? Find(nint hwnd, Node like)
    {
        if (like.Name.Length == 0 || Root(hwnd) is not { } root) return null;
        // What a drop-down shows can be a part of its name, and that changes.
        var list = like.Type == Kind.ComboBox;
        var type = uia.CreatePropertyCondition(UIA_ControlTypePropertyId, like.Type);
        var condition = list ? uia.CreateAndCondition(visible, type) : uia.CreateAndConditionFromArray([visible, type, uia.CreatePropertyCondition(UIA_NamePropertyId, like.Name)]);
        var found = Try(() => root.FindAllBuildCache(TreeScope.TreeScope_Subtree, condition, full), "uia find");
        Node? best = null;
        double near = double.MaxValue;
        for (int i = 0, n = Math.Min(found?.Length ?? 0, 40); i < n; i++)
        {
            if (Try(() => found!.GetElement(i)) is not { } el || ToNode(el, like.Popup) is not { Box.Empty: false } node) continue;
            if (list && Choose.Label(node, "popup") != Choose.Label(like, "popup")) continue;
            var far = Math.Abs(node.Box.MidX - like.Box.MidX) + Math.Abs(node.Box.MidY - like.Box.MidY);
            if (far < near) { near = far; best = node; }
        }
        return best;
    }

    // ---- lists that open -------------------------------------------------------------------------------------------

    /// <summary>
    /// The entries of lists and menus somewhere inside an element, also those that are scrolled away. The id tells one from another
    /// across calls. Null: the app did not answer in time, which is not the same as an empty list.
    /// </summary>
    /// <param name="name">Only those called this, whatever the capitals. In a long list that is many times faster than asking for all.</param>
    public List<(Node Node, string Id)>? Entries(object root, bool web, bool popup, string? name = null)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            var which = name is null ? entries : uia.CreateAndCondition(entries, uia.CreatePropertyConditionEx(UIA_NamePropertyId, name, PropertyConditionFlags.PropertyConditionFlags_IgnoreCase));
            var found = ((IUIAutomationElement)root).FindAllBuildCache(TreeScope.TreeScope_Descendants, which, web ? entryAlone : entry);
            var output = new List<(Node, string)>();
            for (int i = 0, n = Math.Min(found?.Length ?? 0, MostEntries); i < n; i++)
                if (Try(() => found!.GetElement(i)) is { } el && ToEntry(el, popup) is { } node) output.Add((node, Id(el)));
            if (clock.ElapsedMilliseconds > 200) Log.Info("uia", $"{output.Count} entries in {clock.ElapsedMilliseconds} ms");
            return output;
        }
        catch (Exception e) when (Known(e)) { Log.Error($"uia entries after {clock.ElapsedMilliseconds} ms", e); return null; }
    }

    private static Node? ToEntry(IUIAutomationElement el, bool popup)
    {
        try
        {
            var r = el.CachedBoundingRectangle;
            var node = new Node
            {
                Element = el, Popup = popup, Type = el.CachedControlType, Name = el.CachedName ?? "", Help = el.CachedHelpText ?? "", Framework = el.CachedFrameworkId ?? "",
                Enabled = el.CachedIsEnabled != 0, Box = new Box(r.left, r.top, r.right - r.left, r.bottom - r.top),
            };
            if (node.Name.Length == 0 || node.Name.Contains('.')) node.Inside = Inside(el, node.Type);
            return node;
        }
        catch (Exception e) when (Known(e)) { return null; }
    }

    /// <summary>Which entries are there already, before a list is opened. Null when the app did not say.</summary>
    public HashSet<string>? EntryIds(object root)
    {
        if (Try(() => ((IUIAutomationElement)root).FindAllBuildCache(TreeScope.TreeScope_Descendants, entries, mark)) is not { } found) return null;
        var ids = new HashSet<string>();
        for (int i = 0, n = Math.Min(found.Length, 4000); i < n; i++) if (Try(() => found.GetElement(i)) is { } el) ids.Add(Id(el));
        return ids;
    }

    private static string Id(IUIAutomationElement el) => Get(el, UIA_RuntimeIdPropertyId) is int[] id ? string.Join('.', id) : Guid.NewGuid().ToString();

    /// <summary>The parts that an element says it controls: a page names the list of its drop-down like that, wherever it stands.</summary>
    public List<object> Controlled(Node node)
    {
        var output = new List<object>();
        var found = Try(() => ((IUIAutomationElement)node.Element!).CurrentControllerFor);
        for (int i = 0, n = Math.Min(found?.Length ?? 0, 4); i < n; i++) if (Try(() => found!.GetElement(i)) is { } el) output.Add(el);
        return output;
    }

    /// <summary>An entry that a long list has not built yet, because nobody has scrolled there. Null: there is none with just this name.</summary>
    public Node? Stored(Node owner, string name)
    {
        if (Pattern<IUIAutomationItemContainerPattern>(owner.Element, UIA_PatternIds.UIA_ItemContainerPatternId) is not { } store) return null;
        return Try(() => store.FindItemByProperty(null!, UIA_NamePropertyId, name)) is { } el ? Built(el) : null;
    }

    /// <summary>
    /// The names of all entries of such a list, one after the other, for as long as there is time. They are not built for it when
    /// that can be avoided: it scrolls the list and takes ten times as long.
    /// </summary>
    public List<string> AllStored(Node owner, int most, Func<bool> stop)
    {
        var output = new List<string>();
        if (Pattern<IUIAutomationItemContainerPattern>(owner.Element, UIA_PatternIds.UIA_ItemContainerPatternId) is not { } store) return output;
        IUIAutomationElement? last = null;
        while (output.Count < most && !stop() && Try(() => store.FindItemByProperty(last!, 0, null!)) is { } el)
        {
            var name = Try(() => el.CurrentName);
            // Should one not even tell its name before it is built, it has to be.
            if (string.IsNullOrEmpty(name)) name = Built(el)?.Name;
            if (!string.IsNullOrEmpty(name)) output.Add(name);
            last = el;
        }
        return output;
    }

    private Node? Built(IUIAutomationElement el)
    {
        if (Pattern<IUIAutomationVirtualizedItemPattern>(el, UIA_PatternIds.UIA_VirtualizedItemPatternId) is { } hidden) try { hidden.Realize(); } catch (Exception e) when (Known(e)) { }
        return Try(() => el.BuildUpdatedCache(full)) is { } now ? ToNode(now, false) : null;
    }

    /// <summary>The chosen entry of a list or drop-down, by name. Empty when there is none or it does not say.</summary>
    public string Chosen(Node node)
    {
        // Only the name is asked for. A list of WPF that was not opened yet has not built its chosen entry, and asked for a place, a state
        // and all the rest such an entry gives nothing at all.
        static string Name(IUIAutomationElement? el) => el is null ? "" : Choose.Clean(Try(() => el.CurrentName), Choose.LabelMax) is var name && name.StartsWith("System.", StringComparison.Ordinal) ? "" : name;
        var found = -1;
        var name = "";
        if (Pattern<IUIAutomationSelectionPattern>(node.Element, UIA_PatternIds.UIA_SelectionPatternId) is { } pattern && Try(() => pattern.GetCurrentSelection()) is { } chosen)
        {
            found = Try(() => (object)chosen.Length) is int n ? n : -2;
            if (found == 1) name = Name(Try(() => chosen.GetElement(0)));
        }
        var way = "selection";
        if (name.Length == 0 && found != 0 && Pattern<IUIAutomationItemContainerPattern>(node.Element, UIA_PatternIds.UIA_ItemContainerPatternId) is { } store)
        {
            way = "container";
            name = Name(Try(() => store.FindItemByProperty(null!, UIA_SelectionItemIsSelectedPropertyId, true)));
        }
        // No names in the log, only whether there was one.
        if (name.Length == 0 && found != 0) Log.Info("uia", $"a drop-down does not say what is chosen: {found} selected, asked the {way}");
        return name;
    }

    /// <summary>
    /// The window of a drop-down of Windows' own kind, also when the element is the field inside of it. 0: it is none. Programs give the
    /// class a name of their own around the old one: "WindowsForms10.COMBOBOX.app.0", "TComboBox".
    /// </summary>
    public nint Classic(Node node)
    {
        if (node.Web) return 0;
        var el = node.Element as IUIAutomationElement;
        for (var n = 0; n < 2 && el is not null; n++)
        {
            var from = el;
            if (Classic(from) is not 0 and var hwnd) return hwnd;
            if (node.Type != Kind.Edit) return 0;
            el = Try(() => walker.GetParentElement(from));
        }
        return 0;
    }

    /// <summary>Scrolled out of its list, or on a page that is not in front. An app that does not say so is believed.</summary>
    public static bool Hidden(Node node) { try { return ((IUIAutomationElement)node.Element!).CurrentIsOffscreen != 0; } catch (Exception e) when (Known(e)) { return false; } }

    /// <summary>The window of its own that a control of an old program has. 0: it is drawn by a page or a newer program.</summary>
    public static nint Window(Node node) { try { return ((IUIAutomationElement)node.Element!).CurrentNativeWindowHandle; } catch (Exception e) when (Known(e)) { return 0; } }

    private static nint Classic(IUIAutomationElement el)
    {
        nint hwnd = 0;
        try { hwnd = el.CurrentNativeWindowHandle; } catch (Exception e) when (Known(e)) { }
        return hwnd != 0 && ScreenNative.ClassName(hwnd) is var name && name.Contains("COMBOBOX", StringComparison.OrdinalIgnoreCase) && !name.Contains("COMBOBOXEX", StringComparison.OrdinalIgnoreCase) ? hwnd : 0;
    }

    /// <summary>The dialog the keyboard is in, drawn in a page or a window of its own. Null: none, or it is not known.</summary>
    public object? DialogAround()
    {
        if (Try(() => uia.GetFocusedElement()) is not { } focus || Try(() => dialogs.NormalizeElementBuildCache(focus, inDialog)) is not { } around) return null;
        return Flag(around, UIA_IsDialogPropertyId) ? around : null;
    }

    /// <summary>What drop-downs show that have no value of their own, as those of WPF.</summary>
    public void NameTheChosen(List<Node> nodes, Func<bool> stop, int most = 16)
    {
        foreach (var node in nodes)
        {
            if (node is not { Type: Kind.ComboBox, Web: false, Password: false } || node.Value.Length > 0) continue;
            if (most-- <= 0 || stop()) { Log.Info("uia", "no time to ask what is chosen in a drop-down"); return; }
            node.Value = Chosen(node);
        }
    }

    /// <summary>The parts of a date or time field on a web page, in their order, each with the largest number it takes.</summary>
    public List<(Node Node, double Most)> Spinners(Node field)
    {
        var output = new List<(Node, double)>();
        var found = Try(() => ((IUIAutomationElement)field.Element!).FindAllBuildCache(TreeScope.TreeScope_Descendants, spinners, alone));
        for (int i = 0, n = Math.Min(found?.Length ?? 0, 8); i < n; i++)
        {
            if (Try(() => found!.GetElement(i)) is not { } el || ToNode(el, false) is not { } node) continue;
            var most = 0.0;
            try { most = Pattern<IUIAutomationRangeValuePattern>(el, UIA_PatternIds.UIA_RangeValuePatternId)?.CurrentMaximum ?? 0; } catch (Exception e) when (Known(e)) { }
            output.Add((node, most));
        }
        return output;
    }
}
