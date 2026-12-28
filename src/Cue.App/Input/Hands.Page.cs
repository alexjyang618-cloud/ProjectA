using System.Diagnostics;
using Cue.App.Pc;
using Cue.App.Screen;
using Cue.Core;
using Interop.UIAutomationClient;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Input;

/// <summary>
/// scroll down page: as far as nothing between two looks is passed over, and little is shown twice. A list that is copied from one
/// window into another is read like this, and a row that was never on screen would be missing at the end without anybody noticing.
/// </summary>
public sealed partial class Hands
{
    /// <summary>The place a part was sent to is reached in this time, smoothly or not.</summary>
    private const int RestMs = 600, LateMs = 2000;
    /// <summary>For counting rows and turning back; a sheet that is slower than this keeps what it has.</summary>
    private const int SheetMs = 4000;
    private const uint SPI_GETWHEELSCROLLLINES = 0x68;

    private StepResult Page(bool down, ScreenState seen, AppWindow front, Box area, CancellationToken ct)
    {
        var way = down ? "down" : "up";
        var reading = front.Hwnd == (nint)seen.Handle ? eyes.ReadingOf(seen) : null;
        var hangs = Hangs(front);
        if (hangs is { } goal && Pulled(front, goal, ct))
        {
            hangs = null;
            // A list that ended early is given once more, from the top of this screen: what stood where has changed.
            if (eyes.ShowAll() | reading?.Rest is not null) return StepResult.Did("the window hung over the edge of the screen, so it was pulled onto it, and nothing was scrolled yet: look, then go on");
            area = Choose.Meet(area, Bounds(front.Hwnd)) is { Empty: false } still ? still : area;
        }
        // A crowded screen first: what did not fit on the list is on the next one, and nothing has to move.
        if (down ? reading is not null && eyes.ShowRest(front.Hwnd, reading) : eyes.ShowAll())
            return StepResult.Did(down ? "went on one page: the rest of this screen, which did not fit on the list" : "went back one page: the beginning of this screen");
        var (edges, cut) = (reading?.Edges, down ? null : reading?.Rest?.From);
        if (edges is { Sheet: true }) return PageSheet(down, front, area, cut, () => End(hangs is not null), ct);

        var element = edges?.Element ?? eyes.Uia.Scrollable(front.Hwnd, area)?.Element;
        if (element is not null && eyes.Uia.Measure(element) is { } was && Extent.Of(was) is { } at)
        {
            if (!(down ? at.Below : at.Above)) return End(hangs is not null);
            area = Choose.Meet(was.Box, Bounds(front.Hwnd)) is { Empty: false } inside ? inside : area;
            var overlap = Extent.Overlap(was.Box, ScaleOf(front.Hwnd), cut);
            if (PageTo(element, was, was, down, overlap, ct) is { } now)
            {
                // The page got longer on the way, so the same percent is another place.
                if (Extent.Moved(was, now) > 1.02) now = PageTo(element, was, now, down, overlap, ct) ?? now;
                return StepResult.Did(Extent.Moved(was, now) > 1.02 ? TooFar(down) : $"scrolled {way} one page");
            }
        }

        // It does not say how long it is, or cannot be told where to go. A notch is a hundred pixels in a browser and less elsewhere.
        var lines = Lines();
        var notches = lines < 0 ? 1 : Math.Clamp((int)(0.8 * area.H / (100 * ScaleOf(front.Hwnd) * lines / 3)), 1, 30);
        return Turn(new Step.Scroll(down ? notches : -notches), area, front, ct) ? StepResult.Did($"scrolled {way} about a page")
            : StepResult.Did($"nothing was scrolled: this is the {(down ? "end" : "beginning")}, or this part does not scroll");

        // "The end" is the last word on a list, so it is asked once more whether all of its rows were on it.
        StepResult End(bool hanging)
        {
            if (!down) return StepResult.Did("nothing was scrolled: this is the beginning");
            if (hanging) return StepResult.Did("nothing was scrolled, and the last rows may be missing: the window hangs over the edge of the screen and did not let itself be moved. snap 1 full, then look");
            if (reading?.Rest is not null) return StepResult.Did("nothing was scrolled: the page ends here, but not all of its controls fit on the list");
            var frame = Bounds(front.Hwnd);
            var now = eyes.Uia.Root(front.Hwnd) is { } root ? eyes.Uia.Ask(root, false, reading?.Page is not null) : null;
            var sure = reading is not null && (now is null ? !seen.Partial : Choose.AllListed(reading.Nodes, now, reading.Edges?.Box ?? area, reading.After, frame, ScaleOf(front.Hwnd)));
            return StepResult.Did(sure ? "nothing was scrolled: this is the end" : "nothing was scrolled: the page ends here, but not all of its rows were on the list. look, then go on");
        }
    }

    /// <summary>
    /// What hangs over the edge, or lies under the taskbar, can neither be clicked nor, in some apps, be read. In a list that is the last
    /// rows, and no scrolling brings them up. Where the window has to go, or null when it stands well.
    /// </summary>
    private static Box? Hangs(AppWindow front)
    {
        if (front.IsDesktop || PcNative.IsZoomed(front.Hwnd)) return null;
        var work = PcNative.WorkArea(front.Hwnd);
        var frame = Bounds(front.Hwnd);
        if (Extent.OnScreen(frame, new Box(work.Left, work.Top, work.Width, work.Height)) is not { } goal) return null;
        // It goes on on another monitor, and can be seen there. Windows finds a window also at a place that no monitor shows.
        var edge = new POINT { X = (int)frame.MidX, Y = (int)(frame.Bottom > work.Bottom ? frame.Bottom - 6 : frame.Y + 6) };
        return MonitorFromPoint(edge, 0) != 0 && GetAncestor(WindowFromPoint(edge), GA_ROOT) == front.Hwnd ? null : goal;
    }

    /// <summary>Moves the window there, and looks whether it stands well then.</summary>
    private static bool Pulled(AppWindow front, Box goal, CancellationToken ct)
    {
        if (Desk.FitAsync(front.Hwnd, goal, PcNative.WorkArea(front.Hwnd), ct).GetAwaiter().GetResult() is null) return false;
        Rest(Choose.Meet(Bounds(front.Hwnd), VirtualDesktop), front, ct);
        var well = Hangs(front) is null;
        Log.Info("hands", well ? "pulled a window onto its screen" : "a window did not let itself be pulled onto its screen");
        return well;
    }

    private static string TooFar(bool down) => $"scrolled {(down ? "down" : "up")} by more than one page, so some of it was passed over and not shown: scroll {(down ? "up" : "down")} page, then look, shows that";

    /// <summary>Sends the part one page on from where it was, and waits until it stands still. Null: it did not move.</summary>
    private Part? PageTo(object element, Part was, Part now, bool down, double overlap, CancellationToken ct)
    {
        if (Uia.Pattern<IUIAutomationScrollPattern>(element, UIA_PatternIds.UIA_ScrollPatternId) is not { } pattern) return null;
        try { pattern.SetScrollPercent(-1, Extent.Next(was, now, down, overlap)); }
        catch (Exception e) when (Uia.Known(e)) { return null; }
        Part? last = null;
        // Nothing yet does not mean that it will not come: a busy page moved after more than 0.6 s, the wheel had been turned as well by then, and rows were passed over.
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < RestMs || clock.ElapsedMilliseconds < LateMs && (last is null || last.At == now.At && last.View == now.View);)
        {
            Pause(50, ct);
            var here = eyes.Uia.Measure(element);
            if (here is not null && last is not null && here.At == last.At && here.View == last.View && (here.At != now.At || here.View != now.View)) return here;
            last = here;
        }
        return last is not null && Extent.Moved(was, last) > 0.02 ? last : null;
    }

    /// <summary>
    /// The scroll bar of a sheet is as long as the sheet and not as its list, and Page Down would move the chosen cell. So the wheel is
    /// turned, and the numbers of the rows say how far that was.
    /// </summary>
    /// <param name="cut">Going up: rows from this height on did not fit on the list, and will not on the next screen.</param>
    private StepResult PageSheet(bool down, AppWindow front, Box area, double? cut, Func<StepResult> end, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var frame = Bounds(front.Hwnd);
        List<Node> Look() => eyes.Uia.Root(front.Hwnd) is { } root ? eyes.Uia.Ask(root, false, false) ?? [] : [];
        var nodes = Look();
        var all = Extent.Rows(nodes);
        var was = Extent.Rows(nodes, cut) is { Count: > 0 } shown ? shown : all;
        if (was.Count == 0) throw new MissedException("the rows of the sheet could not be read, so it was not scrolled");
        if (down && was.Count == all.Count && Extent.Sheet(nodes, frame, ScaleOf(front.Hwnd)) is { Below: false } || !down && was[0] == 1 && Extent.Unfrozen(was).Count == was.Count) return end();

        var now = Extent.PageSheet(was, all, down, Lines(), notches =>
        {
            Turn(new Step.Scroll(notches), area, front, ct, sheet: true);
            Rest(Choose.Meet(area, VirtualDesktop), front, ct);
            return Extent.Rows(Look());
        }, () => clock.ElapsedMilliseconds > SheetMs);
        if (now.Count == 0) return StepResult.Did($"scrolled {(down ? "down" : "up")}, but how far could not be seen");
        if (now.SequenceEqual(all)) return end();
        return StepResult.Did(Extent.Skipped(was, Extent.Shown(was, all, now, down), down) ? TooFar(down) : $"scrolled {(down ? "down" : "up")} one page");
    }

    /// <summary>Until two glances are the same.</summary>
    private static void Rest(Box frame, AppWindow front, CancellationToken ct)
    {
        using var gone = new Camera.WithoutUs();
        var last = Camera.Print(frame, gone.Stayed, front.Hwnd);
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < RestMs;)
        {
            Pause(70, ct);
            var now = Camera.Print(frame, gone.Stayed, front.Hwnd);
            if (last is null || now is null || Differs(last, now) <= Motion.Tiny) return;
            last = now;
        }
    }

    /// <summary>What the owner set for one notch of the wheel. -1: a whole page.</summary>
    private static int Lines() => SystemParametersInfoGet(SPI_GETWHEELSCROLLLINES, 0, out var lines, 0) && lines != 0 ? lines : 3;
}
