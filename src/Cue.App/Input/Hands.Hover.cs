using System.Diagnostics;
using Cue.App.Screen;
using Cue.Core;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Input;

/// <summary>
/// Rests the pointer on a control and presses nothing. Most controls say their tip when they are asked, and then no pointer is needed. The others show
/// something only to the real pointer of Windows, and so do all of them when they are asked a second time, for a menu that opens like that. Then Cue
/// borrows the owner's: for as long as it takes a tip to come up, and when something came up in the window itself, until the next look has read it. A
/// tip is a window that no look reads, so its words come back with the step.
/// </summary>
public sealed partial class Hands
{
    /// <summary>Windows shows a tip after about half a second, Office after about a whole one. The next look comes within the second.</summary>
    private const int TipMs = 1200, LookMs = 2500;

    /// <summary>What was opened by resting on it. It is closed again by the time something in it is clicked.</summary>
    private sealed record Opened(nint Window, int X, int Y, long At);
    private Opened? opened;
    /// <summary>The control that was only asked for its tip.</summary>
    private (nint Window, string Label, long At)? asked;

    private StepResult Hover(Step.Hover step, ScreenState seen, CancellationToken ct)
    {
        var drawn = seen.Find(step.N) is { Role: Control.Words };
        var control = drawn ? seen.Find(step.N)! : Named(seen, step.N, step.Label);
        var front = InFront(seen, ct);
        Node? node = null;
        if (!drawn)
        {
            node = Live(seen, control, front, ct, greyed: true);
            var twice = asked is { } last && last.Window == front.Hwnd && last.Label == control.Label && Environment.TickCount64 - last.At < 60_000;
            asked = null;
            if (!twice && Tip(node.Help) is { Length: > 0 } tip)
            {
                if (Visible(node, front) is { W: >= 3, H: >= 3 } box) Arrive((int)Math.Floor(box.MidX), (int)Math.Floor(box.MidY), ct);
                asked = (front.Hwnd, control.Label, Environment.TickCount64);
                return StepResult.Did($"asked {Quote(control)} for its tip. Should a menu open there, hover it once more", tip);
            }
        }
        using var loan = Borrow(front, ct);
        int x, y;
        if (drawn) (x, y) = WordsNow(control, seen, front, ct);
        else
        {
            if (loan.Taken) node = eyes.Uia.Again(node!) ?? node;
            var place = Clickable(node!, front, ct, out var cover);
            if (place is null && !node!.Popup && IntoView(node, ct) is { } moved) { node = moved; place = Clickable(node, front, ct, out cover); }
            if (place is not { } at) throw new MissedException(cover == "out of view" ? $"{Quote(control)} is out of view. Scroll to it first" : $"{Quote(control)} is covered by {cover ?? "something"}");
            (x, y) = (at.X, at.Y);
        }

        Arrive(x, y, ct);
        var before = Nearby(front);
        eyes.BeforeActing();
        ct.ThrowIfCancellationRequested();
        if (!StillThere(front)) throw new MissedException("another window came to the front, so I did not point there");
        var frame = Choose.Meet(Bounds(front.Hwnd), VirtualDesktop);
        using var gone = new Camera.WithoutUs();
        var was = Camera.Print(frame, gone.Stayed, front.Hwnd);
        // Cue's own overlay lets the pointer through for as long as this takes.
        using var through = new LetThrough(x, y);
        var pointer = new PointerLoan(ct);
        var menu = false;
        List<nint> came = [];
        try
        {
            // From beside it: a pointer that is there already tells the app nothing, and some want to see it move once more.
            Sender.Glide(x - 3, y, 0, ct);
            Pause(25, ct);
            Sender.Glide(x, y, 0, ct);
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < TipMs && !Owner.Pointer.Wanted; Pause(60, ct))
            {
                if (!StillThere(front)) throw new MissedException("another window came to the front meanwhile");
                came = [.. Nearby(front).Except(before)];
                if (came.Count > 0) { Pause(150, ct); break; }
                // More than a button that lights up: something opened on the page, and it is read by the next look.
                menu = clock.ElapsedMilliseconds > 350 && was is not null && Camera.Print(frame, gone.Stayed, front.Hwnd) is { } now && Differs(was, now) > Motion.Pressed;
                if (menu) break;
            }
        }
        finally { if (!menu) pointer.Dispose(); }
        if (menu) { opened = new(front.Hwnd, x, y, Environment.TickCount64); eyes.AfterLook(pointer, LookMs, () => Owner.Pointer.Wanted); }

        var says = new List<string>();
        void Add(string? text) { if (Tip(text) is { Length: > 0 } line && !says.Contains(line, StringComparer.OrdinalIgnoreCase)) says.Add(line); }
        foreach (var hwnd in came.Take(3))
            if (eyes.Uia.Root(hwnd) is { } root)
            {
                Add(Uia.Try(() => root.CachedName));
                Add(string.Join(" ", eyes.Uia.Pieces(root, false, 40).Select(p => p.Text)));
            }
        var fact = $"rested the pointer on {Quote(control)}";
        return says.Count > 0 ? StepResult.Did(fact, string.Join("\n", says)) : StepResult.Did(came.Count > 0 || menu ? fact : fact + "; no tip came up in a window of its own");

        // The name again is no tip.
        string Tip(string? text) => Choose.Clean(text, 300) is var line && line.Equals(control.Label, StringComparison.OrdinalIgnoreCase) ? "" : line;
    }

    /// <summary>
    /// Something in a menu that only shows while the pointer rests on its button. It is closed since Cue gave the pointer back, so the pointer goes
    /// there once more, down to the entry, and back. Null: it does not belong to such a menu, or needs none of this.
    /// </summary>
    private StepResult? InMenu(Step.Click step, Control control, ScreenState seen, AppWindow front, CancellationToken ct)
    {
        if (opened is not { } menu || menu.Window != front.Hwnd || Environment.TickCount64 - menu.At > 60_000 || step is not { Kind: ClickKind.Single, Held: HeldKey.None }) return null;
        if (eyes.NodeOf(seen, control) is not { } known || eyes.Uia.Again(known) is { } still && Visible(still, front) is { W: >= 3, H: >= 3 } && !Uia.Hidden(still)) return null;
        using var loan = Borrow(front, ct);
        using var through = new LetThrough(menu.X, menu.Y);
        using var pointer = new PointerLoan(ct);
        Sender.Glide(menu.X - 3, menu.Y, 0, ct);
        Pause(25, ct);
        Sender.Glide(menu.X, menu.Y, 0, ct);
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 700; Pause(40, ct))
        {
            if ((eyes.Uia.Again(known) ?? eyes.Uia.Find(front.Hwnd, known)) is not { } entry || Clickable(entry, front, ct, out _) is not { Sure: true } at) continue;
            var under = WindowUnder(at.X, at.Y);
            Pointer?.FlyTo(at.X, at.Y);
            // On its way it must not leave the menu, so it takes the straight one.
            Sender.Glide(at.X, at.Y, 90, ct);
            eyes.BeforeActing();
            StillUnder(at.X, at.Y, under, front);
            Sender.Click(at.X, at.Y, 1, false);
            Pointer?.Click();
            return StepResult.Did($"clicked {Quote(control)}");
        }
        throw new MissedException($"{Quote(control)} did not come up again. Rest the pointer on its menu once more, then look");
    }

    /// <summary>All small windows of this app, tips too.</summary>
    private static HashSet<nint> Nearby(AppWindow front)
    {
        var all = new HashSet<nint>();
        EnumWindows((h, _) =>
        {
            if (h == front.Hwnd || !IsWindowVisible(h) || AppWindow.Own(h) || Cloaked(h)) return true;
            var pid = Pid(h);
            if ((pid == front.Pid || pid == front.AppPid) && Bounds(h) is { W: > 8, H: > 8 }) all.Add(h);
            return all.Count < 100;
        }, 0);
        return all;
    }

    /// <summary>Where words that were recognised in a picture stand now, as for a click on them.</summary>
    private (int X, int Y) WordsNow(Control words, ScreenState seen, AppWindow front, CancellationToken ct)
    {
        if (front.Hwnd != (nint)seen.Handle) throw new MissedException($"{front.App} opened another window since. Look again first");
        var now = Bounds(front.Hwnd);
        if (Math.Abs(now.W - seen.Bounds.W) > 6 || Math.Abs(now.H - seen.Bounds.H) > 6) throw new MissedException("the window changed its size since. Look again first");
        var was = words.Box with { X = words.Box.X + now.X - seen.Bounds.X, Y = words.Box.Y + now.Y - seen.Bounds.Y };
        if (eyes.WordsAt(front, words.Label, was) is not { } box) throw new MissedException($"{Quote(words)} is not where it was. Look again first");
        ct.ThrowIfCancellationRequested();
        var (x, y) = ((int)Math.Floor(box.MidX), (int)Math.Floor(box.MidY));
        MayClickAt(x, y, front);
        return (x, y);
    }
}
