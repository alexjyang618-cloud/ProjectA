using System.Diagnostics;
using Cue.App.Screen;
using Cue.Core;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Input;

/// <summary>
/// Rests the pointer on a control and presses nothing. The pointer stays there, so what came up stays too, and the next look reads it. A tip
/// is a window that no look reads, so its words come back with the step.
/// </summary>
public sealed partial class Hands
{
    /// <summary>Windows shows a tip after about half a second, Office after about a whole one.</summary>
    private const int TipMs = 1200;

    private StepResult Hover(Step.Hover step, ScreenState seen, CancellationToken ct)
    {
        var drawn = seen.Find(step.N) is { Role: Control.Words };
        var control = drawn ? seen.Find(step.N)! : Named(seen, step.N, step.Label);
        var front = InFront(seen, ct);
        Node? node = null;
        int x, y;
        if (drawn) (x, y) = WordsNow(control, seen, front, ct);
        else
        {
            node = Live(seen, control, front, ct, greyed: true);
            var place = Clickable(node, front, ct, out var cover);
            if (place is null && !node.Popup && IntoView(node, ct) is { } moved) { node = moved; place = Clickable(node, front, ct, out cover); }
            if (place is not { } at) throw new MissedException(cover == "out of view" ? $"{Quote(control)} is out of view. Scroll to it first" : $"{Quote(control)} is covered by {cover ?? "something"}");
            (x, y) = (at.X, at.Y);
        }

        var before = Nearby(front);
        eyes.BeforeActing();
        ct.ThrowIfCancellationRequested();
        if (!StillThere(front)) throw new MissedException("another window came to the front, so I did not point there");
        // Cue's own overlay lets the pointer through for as long as this takes.
        using var through = new LetThrough(x, y);
        Pointer?.FlyTo(x, y);
        // From beside it: a pointer that is there already tells the app nothing, and some want to see it move once more.
        Sender.Glide(x - 3, y, GlideMs, ct);
        Pause(25, ct);
        Sender.Glide(x, y, 0, ct);
        List<nint> came = [];
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < TipMs; Pause(60, ct))
        {
            if (!StillThere(front)) throw new MissedException("another window came to the front meanwhile");
            came = [.. Nearby(front).Except(before)];
            if (came.Count > 0) { Pause(150, ct); break; }
        }
        var says = new List<string>();
        void Add(string? text)
        {
            var line = Choose.Clean(text, 300);
            if (line.Length > 0 && !line.Equals(control.Label, StringComparison.OrdinalIgnoreCase) && !says.Contains(line, StringComparer.OrdinalIgnoreCase)) says.Add(line);
        }
        Add(node?.Help);
        foreach (var hwnd in came.Take(3))
            if (eyes.Uia.Root(hwnd) is { } root)
            {
                Add(Uia.Try(() => root.CachedName));
                Add(string.Join(" ", eyes.Uia.Pieces(root, false, 40).Select(p => p.Text)));
            }
        var fact = $"rested the pointer on {Quote(control)}";
        return says.Count > 0 ? StepResult.Did(fact, string.Join("\n", says)) : StepResult.Did(came.Count > 0 ? fact : fact + "; no tip came up in a window of its own");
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
