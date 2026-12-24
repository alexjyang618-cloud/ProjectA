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
    private const int RestMs = 600;
    /// <summary>For counting rows and turning back; a sheet that is slower than this keeps what it has.</summary>
    private const int SheetMs = 4000;
    private const uint SPI_GETWHEELSCROLLLINES = 0x68;

    private StepResult Page(bool down, ScreenState seen, AppWindow front, Box area, CancellationToken ct)
    {
        var way = down ? "down" : "up";
        var end = StepResult.Did($"nothing was scrolled: this is the {(down ? "end" : "beginning")}");
        var reading = front.Hwnd == (nint)seen.Handle ? eyes.ReadingOf(seen) : null;
        if (Pulled(front, ct))
        {
            // A list that ended early is given once more, from the top of this screen: what stood where has changed.
            if (eyes.ShowAll() | reading?.Rest is not null) return StepResult.Did("the window hung over the edge of the screen, so it was pulled onto it, and nothing was scrolled yet: look, then go on");
            area = Choose.Meet(area, Bounds(front.Hwnd)) is { Empty: false } still ? still : area;
        }
        // A crowded screen first: what did not fit on the list is on the next one, and nothing has to move.
        if (down ? reading is not null && eyes.ShowRest(front.Hwnd, reading) : eyes.ShowAll())
            return StepResult.Did(down ? "went on one page: the rest of this screen, which did not fit on the list" : "went back one page: the beginning of this screen");
        var (edges, cut) = (reading?.Edges, down ? null : reading?.Rest?.From);
        if (edges is { Sheet: true }) return PageSheet(down, front, area, cut, end, ct);

        var element = edges?.Element ?? eyes.Uia.Scrollable(front.Hwnd, area)?.Element;
        if (element is not null && eyes.Uia.Measure(element) is { } was && Extent.Of(was) is { } at)
        {
            if (!(down ? at.Below : at.Above)) return down && reading?.Rest is not null ? StepResult.Did("nothing was scrolled: the page ends here, but not all of its controls fit on the list") : end;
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
    }

    /// <summary>
    /// What hangs over the edge, or lies under the taskbar, can neither be clicked nor, in some apps, be read. In a list that is the last
    /// rows, and no scrolling brings them up. True: the window was moved.
    /// </summary>
    private static bool Pulled(AppWindow front, CancellationToken ct)
    {
        if (front.IsDesktop || PcNative.IsZoomed(front.Hwnd)) return false;
        var work = PcNative.WorkArea(front.Hwnd);
        var frame = Bounds(front.Hwnd);
        if (Extent.OnScreen(frame, new Box(work.Left, work.Top, work.Width, work.Height)) is not { } goal) return false;
        // It goes on on another monitor, and can be seen there.
        if (GetAncestor(WindowFromPoint(new POINT { X = (int)frame.MidX, Y = (int)(frame.Bottom > work.Bottom ? frame.Bottom - 6 : frame.Y + 6) }), GA_ROOT) == front.Hwnd) return false;
        if (Desk.FitAsync(front.Hwnd, goal, work, ct).GetAwaiter().GetResult() is not { } got || got == frame) return false;
        Rest(Choose.Meet(got, VirtualDesktop), ct);
        return true;
    }

    private static string TooFar(bool down) => $"scrolled {(down ? "down" : "up")} by more than one page, so some of it was passed over and not shown: scroll {(down ? "up" : "down")} page, then look, shows that";

    /// <summary>Sends the part one page on from where it was, and waits until it stands still. Null: it did not move.</summary>
    private Part? PageTo(object element, Part was, Part now, bool down, double overlap, CancellationToken ct)
    {
        if (Uia.Pattern<IUIAutomationScrollPattern>(element, UIA_PatternIds.UIA_ScrollPatternId) is not { } pattern) return null;
        try { pattern.SetScrollPercent(-1, Extent.Next(was, now, down, overlap)); }
        catch (Exception e) when (Uia.Known(e)) { return null; }
        Part? last = null;
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < RestMs;)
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
    private StepResult PageSheet(bool down, AppWindow front, Box area, double? cut, StepResult end, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var frame = Bounds(front.Hwnd);
        List<Node> Look() => eyes.Uia.Root(front.Hwnd) is { } root ? eyes.Uia.Ask(root, false, false) ?? [] : [];
        var nodes = Look();
        var all = Extent.Rows(nodes);
        var was = Extent.Rows(nodes, cut) is { Count: > 0 } shown ? shown : all;
        if (was.Count == 0) throw new MissedException("the rows of the sheet could not be read, so it was not scrolled");
        if (down && was.Count == all.Count && Extent.Sheet(nodes, frame, ScaleOf(front.Hwnd)) is { Below: false } || !down && was[0] == 1 && Extent.Unfrozen(was).Count == was.Count) return end;

        var now = Extent.PageSheet(was, all, down, Lines(), notches =>
        {
            Turn(new Step.Scroll(notches), area, front, ct);
            Rest(Choose.Meet(area, VirtualDesktop), ct);
            return Extent.Rows(Look());
        }, () => clock.ElapsedMilliseconds > SheetMs);
        if (now.Count == 0) return StepResult.Did($"scrolled {(down ? "down" : "up")}, but how far could not be seen");
        if (now.SequenceEqual(all)) return end;
        return StepResult.Did(Extent.Skipped(was, Extent.Shown(was, all, now, down), down) ? TooFar(down) : $"scrolled {(down ? "down" : "up")} one page");
    }

    /// <summary>Until two glances are the same.</summary>
    private static void Rest(Box frame, CancellationToken ct)
    {
        using var gone = new Camera.WithoutUs();
        var last = Camera.Print(frame, gone.Stayed);
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < RestMs;)
        {
            Pause(70, ct);
            var now = Camera.Print(frame, gone.Stayed);
            if (last is null || now is null || Differs(last, now) <= Motion.Tiny) return;
            last = now;
        }
    }

    /// <summary>What the owner set for one notch of the wheel. -1: a whole page.</summary>
    private static int Lines() => SystemParametersInfoGet(SPI_GETWHEELSCROLLLINES, 0, out var lines, 0) && lines != 0 ? lines : 3;
}
