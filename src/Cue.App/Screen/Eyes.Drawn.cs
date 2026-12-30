using System.Diagnostics;
using Cue.Core;
using Cue.Core.Sight;
using Interop.UIAutomationClient;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Screen;

/// <summary>
/// Words of windows that draw their own content. When the controls leave a large hole and there is little to read (<see cref="Thin"/>), a
/// picture of the window is recognised on this PC beside the rest of the read, and thrown away. Never sent anywhere: only the words go on.
/// </summary>
public sealed partial class Eyes
{
    /// <summary>The read waits no longer than this for the words. What comes later is there for the next read of the same picture.</summary>
    internal const int DrawnMs = 400;
    private const int LongestMs = 2000;
    private int recognising;
    /// <summary>The owner talks for some seconds and the window mostly stands still: the same picture is not recognised twice.</summary>
    private sealed record Spotted(ulong Print, Box Area, IReadOnlyList<IReadOnlyList<Word>> Lines);
    private volatile Spotted? spotted;

    /// <summary>Starts the recognition when this window needs it. Null for nearly every window.</summary>
    private Task<Recognised.Kept>? Recognise(Draft d, Uia ui, AppWindow front, IUIAutomationElement root, List<Node> nodes, Node? page)
    {
        // The owner's switch is about sending pictures. Who has turned it off does not expect Cue to take any.
        if (!Settings.Pictures || front.IsDesktop || AppNames.IsSecret(front.Exe)) return null;
        var url = AppNames.IsBrowser(front.Exe) ? Address(nodes, page, d) : null;
        // A browser that does not say where it is could show its list of passwords.
        if (AppNames.IsBrowser(front.Exe) && url is null || AppNames.IsSecretPage(front.Exe, front.Title, url) || !Thin.Allowed(front.Exe, front.Title, url)) return null;
        // Google's editors never have their page in there, however much stands beside it, and a hidden field for the keyboard says nothing of it.
        var pageDrawn = page is not null && AppNames.IsDrawn(page.Value);
        var frame = Choose.Meet(d.Frame, VirtualDesktop);
        List<Told> told = [.. Choose.Pick(nodes, d.Frame, d.Scale).Controls.Select(c => new Told(c.Box, c.Label.Length + (c.Value?.Length ?? 0), c.Role is "row" or "listitem" or "treeitem" or "link")),
            .. nodes.Where(n => n is { Editable: true, Page: false } && !pageDrawn).Select(n => new Told(n.Box, 0, false, Editor: true))];
        if (!Thin.Maybe(frame, d.Scale, told) || Interlocked.CompareExchange(ref recognising, 1, 0) != 0) return null;
        return Worker.Run("Cue eyes recognise", () =>
        {
            try
            {
                var clock = Stopwatch.StartNew();
                told.AddRange((page is not null && d.Parts is { } parts ? ui.Pieces(parts, 1500) : ui.Pieces(page?.Element ?? root, page is not null, 1500)).Select(p => new Told(p.Box, p.Text.Length, true)));
                // A terminal or a viewer knows its own text, and says it when it is asked to read.
                told.AddRange(nodes.Where(n => n is { Texts: true, Password: false, Page: false, Editable: false } && Choose.Overlap(n.Box, frame) > 0.12 * Choose.Area(frame)).Take(3).Select(n => new Told(n.Box, PageText.InField(n).Length, true)));
                if (pageDrawn ? !Thin.Maybe(frame, d.Scale, told) : !Thin.Is(frame, d.Scale, told)) return Recognised.Kept.Nothing;
                if (!Recogniser.There) return Recognised.Kept.Nothing;

                List<Box> secret = [.. d.Vaults, .. nodes.Where(Choose.Private).Select(n => new Box(n.Box.X - 4, n.Box.Y - 4, n.Box.W + 8, n.Box.H + 8))];
                if (Camera.Raw(frame, front.Hwnd, [.. Camera.Alone(front.Hwnd, frame) ? [] : SecretWindows(), .. secret]) is not { } picture) return Recognised.Kept.Nothing;
                var known = spotted is { } s && s.Print == picture.Print && s.Area == picture.Area ? s.Lines : null;
                if ((known ?? Recogniser.Read(picture, LongestMs)) is not { } lines) return Recognised.Kept.Nothing;
                spotted = new(picture.Print, picture.Area, lines);
                var kept = Recognised.Keep(lines, told, secret, frame);
                Log.Info("recognise", $"{kept.Lines.Count} of {lines.Count} lines, {picture.W}x{picture.H}, {(known is null ? "" : "the same picture, ")}{clock.ElapsedMilliseconds} ms");
                return kept;
            }
            catch (Exception e) { Log.Error("recognise", e); return Recognised.Kept.Nothing; }
            finally { Volatile.Write(ref recognising, 0); }
        });
    }

    /// <summary>For Hands: where a recognised line stands now. Null: it is not there, or nobody can tell, and then it is not clicked.</summary>
    /// <param name="was">Its place, as the window stands now.</param>
    internal Box? WordsAt(AppWindow front, string text, Box was)
    {
        double side = 3 * was.H + 0.1 * was.W, up = Math.Max(1.5 * was.H, 40);
        var around = Choose.Meet(new Box(was.X - side, was.Y - up, was.W + 2 * side, was.H + 2 * up), Bounds(front.Hwnd));
        var clock = Stopwatch.StartNew();
        List<Box> hidden = [.. Camera.Alone(front.Hwnd, around) ? [] : SecretWindows(), .. newest is { } r && r.Front?.Hwnd == front.Hwnd ? r.Vaults : []];
        var found = In(around);
        // In a small picture with little in it one word alone is sometimes not seen at all. In the whole window it was read before.
        var whole = found is null;
        if (whole) found = In(Choose.Meet(Bounds(front.Hwnd), VirtualDesktop));
        Log.Info("recognise", $"looked for a line again: {(found is null ? "not there" : "there")}{(whole ? ", in the whole window" : "")}, {clock.ElapsedMilliseconds} ms");
        return found;

        Box? In(Box part) => Camera.Raw(part, front.Hwnd, hidden) is { } picture && Recogniser.Read(picture, 1000) is { } lines ? Recognised.Still(text, was, lines) : null;
    }
}
