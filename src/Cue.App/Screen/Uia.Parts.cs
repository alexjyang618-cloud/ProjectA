using Cue.Core;
using Interop.UIAutomationClient;
using static Interop.UIAutomationClient.UIA_PropertyIds;

namespace Cue.App.Screen;

/// <summary>
/// A third way to read, for web pages. The one question makes the browser test every element of a page, also the thousands that are scrolled
/// away, and on a long article that takes a second. So Cue goes down only through what is larger than what shows, where whole branches out of
/// sight fall away with one test each, and asks the one question for every small part that can be seen.
/// </summary>
internal sealed partial class Uia
{
    /// <summary>From so many screens on a page is read in parts. With 3 the one question is faster (230 against 330 ms), with 13 the parts are (300 against 410), with 60 by far (240 against 1170).</summary>
    public const double LongPage = 10;
    private const int MostTrips = 500;

    /// <summary>How many screens long the page in this part of a browser is. 0: it does not scroll as a whole, or does not say. One quick question.</summary>
    public double Screens(nint webView)
    {
        if (Try(() => uia.ElementFromHandle(webView)) is not { } top) return 0;
        // The first one is the page: it stands before everything that is in it.
        return ToPart(Try(() => top.FindFirstBuildCache(TreeScope.TreeScope_Subtree, documents, extent))) is { View: > 0 } page ? 100 / page.View : 0;
    }

    /// <param name="view">Where the page is shown.</param>
    /// <param name="parts">The small parts of the page, for its text: see <see cref="Pieces(IReadOnlyList{object}, int)"/>.</param>
    /// <returns>True when it saw everything.</returns>
    public bool AskInParts(IUIAutomationElement root, Box view, Box frame, List<Node> into, List<object> parts, Func<bool> stop)
    {
        var trips = 0;
        return ToNode(root, false) is { } top && Down(root, top, false);

        void Add(Node node) { if (node.Box.W > 2 && node.Box.H > 2) lock (into) { node.Order = into.Count; into.Add(node); } }

        // In the order of the page.
        bool Down(IUIAutomationElement el, Node self, bool inPage)
        {
            Add(self);
            if (stop() || ++trips > MostTrips) return false;
            IUIAutomationElementArray? kids = null;
            // Not only controls: a paragraph is none for a browser, and may hold the fields of a form.
            try { kids = el.FindAllBuildCache(TreeScope.TreeScope_Children, visible, alone); }
            catch (Exception e) when (Known(e)) { if (TimedOut(e)) return false; }
            if (self.Page) { self.HasKids = kids is { Length: > 0 }; inPage = true; }
            if (kids is { Length: > MostKids }) return false;
            for (int i = 0, n = kids?.Length ?? 0; i < n; i++)
            {
                if (Try(() => kids!.GetElement(i)) is not { } kid || ToNode(kid, false) is not { } node || !node.Box.Empty && !node.Box.Hits(frame)) continue;
                if (Large(node.Box, view)) { if (!Down(kid, node, inPage)) return false; continue; }
                if (stop() || ++trips > MostTrips) return false;
                try
                {
                    var found = kid.FindAllBuildCache(TreeScope.TreeScope_Subtree, webControls, alone);
                    for (int k = 0, m = found?.Length ?? 0; k < m; k++) if (Try(() => found!.GetElement(k)) is { } one && ToNode(one, false) is { } inner) Add(inner);
                    if (inPage) parts.Add(kid);
                }
                catch (Exception e) when (Known(e)) { if (TimedOut(e)) return false; }
            }
            return true;
        }
    }

    /// <summary>It may hold far more than can be seen: it is higher than what shows, or a good part of it.</summary>
    private static bool Large(Box box, Box view) => box.Empty || box.H > view.H || Choose.Overlap(box, view) > 0.3 * Choose.Area(view);

    /// <summary>The visible pieces of plain text in the parts of a page, in their order.</summary>
    public List<(string Text, Box Box, object Element)> Pieces(IReadOnlyList<object> parts, int most)
    {
        var output = new List<(string, Box, object)>();
        foreach (var part in parts)
            if (output.Count < most) output.AddRange(Pieces(part, true, most - output.Count, TreeScope.TreeScope_Subtree));
        return output;
    }
}
