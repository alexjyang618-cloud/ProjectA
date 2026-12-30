// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Diagnostics;
using Cue.App.Screen;
using Cue.Core;
using Cue.Core.Pc;
using Cue.Core.Session;
using Interop.UIAutomationClient;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Input;

/// <summary>
/// Clicks, types, presses keys, scrolls and drags in the window that a job works in, or in the front window when there is no job. One step at a
/// time, on a thread of its own, so a hung app can hold up a step but never Cue. Every answer says in a few words what happened, or why it did not.
///
/// The pointer and the front are the owner's. A click goes to the window as a message where it takes one (<see cref="Posted"/>), else in one packet
/// that takes the pointer there and back. When the owner is in another window, a control is used without the mouse and a field filled without the
/// keyboard (Hands.Quiet.cs); what cannot be done like that borrows the front for a moment (Hands.Loan.cs).
///
/// "type 4 ..." fills field 4: a one-line field is emptied first, a longer text gets the words at its end. "type ..."
/// without a number writes where the cursor is. Drop-downs and boxes are in Hands.Pick.cs, dates in Hands.Dates.cs,
/// scrolling by one page in Hands.Page.cs.
/// </summary>
public sealed partial class Hands(Eyes eyes) : IHands
{
    /// <summary>In dwExtraInfo of every event Cue sends, so its own hooks can tell them from the owner's.</summary>
    public const nint Tag = 0x43554531;

    /// <summary>From this length on, text goes through the clipboard: as fast for a page as for a line.</summary>
    private const int PasteFrom = 80, WritePasteFrom = 40;

    /// <summary>The step did not work, for a reason the owner and Claude should hear.</summary>
    /// <param name="there">What was found instead, such as the names in a list. It comes from the app, so it is untrusted.</param>
    private sealed class MissedException(string why, string? there = null) : Exception(why) { public string? There { get; } = there; public bool Moved { get; set; } }

    private readonly SemaphoreSlim one = new(1, 1);
    /// <summary>Until then a new window in front is Cue's own doing (it pressed the Windows key), and typing may go there.</summary>
    private long openUntil;

    public async Task<StepResult> DoAsync(Step step, ScreenState seen, Picture? picture, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // The step before may still be stuck in a hung app. It has been told to stop; it gets a moment and no more.
        var mine = await one.WaitAsync(1500, ct).ConfigureAwait(false);
        var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var clock = Stopwatch.StartNew();
        var work = Worker.Run("Cue hands", () => Do(step, seen, picture, stop.Token));
        _ = work.ContinueWith(_ => { if (mine) one.Release(); stop.Dispose(); }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        StepResult result;
        try { result = await work.WaitAsync(Limit(step), ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }
        catch (TimeoutException)
        {
            try { stop.Cancel(); } catch (ObjectDisposedException) { }
            result = StepResult.Miss($"{seen.App} did not react, so I stopped waiting for it");
        }
        catch (MissedException e) { result = new StepResult(false, e.Message, e.There, e.Moved); }
        catch (InputRefusedException) { result = StepResult.Miss("Windows did not accept the input. Another program may be blocking the keyboard and mouse"); }
        catch (Exception e) { Log.Error("hands", e); result = StepResult.Miss($"something in {seen.App} went wrong with that"); }
        Log.Info("hands", $"{step.GetType().Name} {(result.Ok ? "done" : "missed")} in {clock.ElapsedMilliseconds} ms");
        return result;
    }

    /// <summary>With a job the owner may be in another window, and some seconds can go by until their hands rest.</summary>
    private static TimeSpan Limit(Step step) => TimeSpan.FromSeconds((Workplace.On ? SideBySide.PatienceMs / 1000 + 1 : 0) + step switch
    {
        Step.Type t => 12 + t.Text.Length / 60.0,
        Step.Write w => 12 + w.Text.Length / 60.0,
        Step.PutBack b => 14 + b.What.Old.Length / 60.0,
        Step.TakeBack => 14,
        // Each of its waits is short, but a list that takes nothing goes through all of them.
        Step.Pick => 16,
        _ => 10,
    });

    private StepResult Do(Step step, ScreenState seen, Picture? picture, CancellationToken ct) => step switch
    {
        _ when Away() => throw new MissedException("Windows shows a permission question or the lock screen, and no program can click or type there. The owner has to answer it first"),
        Step.Click c => Click(c, seen, ct),
        Step.Hover h => Hover(h, seen, ct),
        Step.PutBack b => PutBack(b, seen, ct),
        Step.TakeBack b => TakeBack(b, seen, ct),
        Step.Type t => Type(t, seen, ct),
        Step.Pick p => Pick(p, seen, ct),
        Step.Check c => Check(c, seen, ct),
        Step.Key k => Press(k, seen, ct),
        Step.Scroll s => Scroll(s, seen, ct),
        Step.Drag d => Drag(d, seen, ct),
        Step.Point p => Point(p, seen, picture, ct),
        Step.Write w => Write(w, seen, ct),
        _ => StepResult.Miss("that is not something hands can do"),
    };

    // ---- the window ------------------------------------------------------------------------------------------------

    /// <summary>
    /// The window to act in. It must be the one the step was planned for, or a dialog of the same app that came up since.
    /// When only Cue or the taskbar has the keyboard, the planned window gets it back. When the owner is in another window, they stay there.
    /// </summary>
    private AppWindow InFront(ScreenState seen, CancellationToken ct)
    {
        var want = (nint)seen.Handle;
        var front = eyes.Front() ?? throw new MissedException(Workplace.On ? $"that window of {seen.App} is closed" : "no window is in front");
        var ours = Environment.TickCount64 < Volatile.Read(ref openUntil);
        if (want != 0 && front.Hwnd != want && !ours)
        {
            var sameApp = seen.Exe.Length > 0 && front.Exe == seen.Exe && !front.IsDesktop;
            var another = seen.Windows.Any(w => w.Handle == front.Hwnd);
            if (!sameApp || another && IsWindow(want))
                throw new MissedException(IsWindow(want) ? $"{Name(front, seen)} is in front now, not the window this was planned for" : $"that window of {seen.App} is closed");
        }
        if (Blocked(front.AppPid) || Blocked(front.Pid))
            throw new MissedException($"{front.App} runs as administrator, and Windows lets no normal program click or type there. Do this step by hand, or start Cue as administrator");
        if (IsHungAppWindow(front.Hwnd)) throw new MissedException($"{front.App} is not responding right now");
        var active = GetForegroundWindow();
        if (!AppWindow.Real(active) || IsIconic(active))
        {
            if (!Raise.To(front.Hwnd, ct)) throw new MissedException($"Windows did not let me bring {front.App} to the front. Click its window, then ask again");
            Pause(40, ct);
        }
        // Behind the owner's window a control must not get the keyboard: its window would come forward with it.
        var behind = Behind(front);
        eyes.Uia.MayFocus = !behind;
        if (behind)
        {
            // Should this window come forward because of what is done in it now, the owner gets the front back.
            Workplace.Returned(GetForegroundWindow());
            eyes.Uncover(front);
        }
        return front;
    }

    private static string Name(AppWindow front, ScreenState seen) => front.App == seen.App ? $"another {front.App} window" : front.App;

    /// <summary>The keyboard is in this window, or in a dialog or menu of it.</summary>
    private static bool StillThere(AppWindow front) => GetForegroundWindow() is not 0 and var now && Its(now, front);

    /// <summary>
    /// This window is the one to act in, or belongs to it. While a job stays there the owner may be in another window of the very same program, and that
    /// one is theirs: two windows of a browser are two windows. Without a job any window of the program will do, as ever.
    /// </summary>
    internal static bool Its(nint window, AppWindow front)
    {
        if (window == front.Hwnd) return true;
        var pid = Pid(window);
        if (window == 0 || AppWindow.Own(window) || pid != front.Pid && pid != front.AppPid) return false;
        return !Workplace.On || Workplace.Has(window) || AppWindow.IsMenu(window) || !AppWindow.Listed(window) && front.Popups().Contains(window);
    }

    /// <summary>Right before keys that change what is there: up to a second lies between the click into a field and them.</summary>
    private static void StillOrStop(AppWindow front)
    {
        if (!StillThere(front)) throw new MissedException("another window came to the front, so I stopped before typing");
    }

    /// <summary>
    /// Keys go to whatever is in front at that moment, so that is looked at right before every one of them, and not once for several. In a window of the
    /// owner's the same keys would be a shortcut, or words in the wrong place. Nothing in the hands sends a key in another way.
    /// </summary>
    private static void Chord(AppWindow front, params ushort[] keys) { StillOrStop(front); Sender.Chord(keys); }
    private static void Characters(AppWindow front, ReadOnlySpan<char> text) { StillOrStop(front); Sender.Characters(text); }

    // ---- the control -----------------------------------------------------------------------------------------------

    private static string Quote(string label) => label.Length == 0 ? "that control" : $"\"{Choose.Clean(label, 50)}\"";
    private static string Quote(Control c) => c.Label.Length == 0 ? $"{c.Role} {c.N}" : Quote(c.Label);

    /// <summary>The control a step names, by number. When the label in the step says something else, the label wins if it is clear.</summary>
    private static Control Named(ScreenState seen, int n, string? label)
    {
        var control = seen.Find(n);
        if (control is not null && Choose.Names(label, control.Label)) return control;
        if (!string.IsNullOrWhiteSpace(label))
        {
            var same = seen.Controls.Where(c => c.Label.Length > 0 && string.Equals(c.Label, label.Trim(), StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
            if (same.Count == 1) return same[0];
            if (control is not null) throw new MissedException($"control {n} is {Quote(control)}, not {Quote(label)}");
        }
        return control ?? throw new MissedException($"there is no control {n} on the list");
    }

    /// <summary>The control as it is now: found again when the page rebuilt it, and scrolled into view.</summary>
    /// <param name="patient">Waits a moment for one that is greyed out: the states of a country come when the country is chosen.</param>
    private Node Live(ScreenState seen, Control control, AppWindow front, CancellationToken ct, bool patient = false, bool greyed = false)
    {
        // The numbers belong to the window that was read. What came up over it since has numbers of its own.
        if (seen.Handle != 0 && front.Hwnd != (nint)seen.Handle) throw new MissedException($"{front.App} opened another window since. Look again first");
        var uia = eyes.Uia;
        var known = eyes.NodeOf(seen, control) ?? throw new MissedException($"I lost track of {Quote(control)}. Look again first");
        var now = uia.Again(known);
        // A list that scrolls reuses its rows: the same element may show another item by now.
        if (now is null || now.Type != known.Type || !(now.Type == Kind.ComboBox ? Choose.Names(Choose.Label(known, "popup"), Choose.Label(now, "popup")) : Choose.Names(known.Name, now.Name)))
        {
            var other = now;
            now = uia.Find(front.Hwnd, known);
            if (now is null) throw new MissedException(other is null || other.Name.Length == 0 ? $"{Quote(control)} is not there anymore" : $"{Quote(control)} has changed to {Quote(other.Name)}");
        }
        ct.ThrowIfCancellationRequested();
        if (Visible(now, front) is { W: < 3 } or { H: < 3 }) now = IntoView(now, ct) ?? now;
        for (var clock = Stopwatch.StartNew(); patient && !now.Enabled && clock.ElapsedMilliseconds < 600; now = uia.Again(now) ?? now) Pause(40, ct);
        if (!now.Enabled && !greyed) throw new MissedException($"{Quote(control)} is greyed out right now");
        return now;
    }

    /// <summary>Asks the list or page around a control to scroll to it. Null when it cannot.</summary>
    private Node? IntoView(Node node, CancellationToken ct)
    {
        if (Uia.Pattern<IUIAutomationScrollItemPattern>(node.Element, UIA_PatternIds.UIA_ScrollItemPatternId) is not { } scroll) return null;
        try { scroll.ScrollIntoView(); } catch (Exception e) when (Uia.Known(e)) { return null; }
        Pause(150, ct);
        return eyes.Uia.Again(node);
    }

    /// <summary>The part of a control that shows on a monitor and inside its window.</summary>
    private static Box Visible(Node node, AppWindow front)
    {
        var box = Choose.Meet(node.Box, VirtualDesktop);
        return node.Popup || front.IsDesktop ? box : Choose.Meet(box, Bounds(front.Hwnd));
    }

    /// <summary>
    /// A point where a click lands on this control and nothing else, or null with what is in the way. A link over two
    /// lines has its middle outside of itself, so a few places are tried. Sure is false when the app only said that the
    /// point is somewhere in the part around the control.
    /// </summary>
    private (int X, int Y, bool Sure)? Clickable(Node node, AppWindow front, CancellationToken ct, out string? cover)
    {
        cover = null;
        var uia = eyes.Uia;
        var box = Visible(node, front);
        if (box.W < 3 || box.H < 3) { cover = "out of view"; return null; }
        var scale = ScaleOf(front.Hwnd);
        double inset = Math.Min(box.W / 2, 12 * scale), top = Math.Min(box.H / 2, 10 * scale);
        (int X, int Y, bool Sure)? around = null;
        (double X, double Y)[] places = [(box.MidX, box.MidY), (box.X + inset, box.Y + top), (box.Right - inset, box.Bottom - top), (box.X + box.W / 4, box.MidY)];
        foreach (var (x, y) in places.Distinct())
        {
            ct.ThrowIfCancellationRequested();
            int px = (int)Math.Floor(x), py = (int)Math.Floor(y);
            var hwnd = WindowFromPoint(new POINT { X = px, Y = py });
            var pid = Pid(hwnd);
            // Cue's own overlay steps aside for the click itself, see LetThrough.
            var over = pid == Environment.ProcessId;
            if (!over && !Belongs(hwnd, pid, front, node))
            {
                var root = GetAncestor(hwnd, GA_ROOT);
                cover ??= ClassName(root) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" ? "the taskbar. snap 1 full, then look" : AppWindow.Of(root, wait: false)?.App ?? "another window";
                continue;
            }
            if (over) { cover ??= "Cue"; if (LetThrough.Can(hwnd)) return (px, py, true); continue; }
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var hit = uia.At(px, py);
                // No answer: the window itself is right, and that has to do. Windows looked through what Cue shows there, and so will the click.
                if (hit is null || uia.Within(hit, node) || Uia.Pid(hit) == Environment.ProcessId) return (px, py, true);
                // The part around it: most apps do not look deeper, but a browser does, and means it.
                if (uia.Within(node, hit))
                {
                    if (!node.Web) return (px, py, true);
                    if (attempt == 1) { around ??= (px, py, false); break; }
                    Pause(45, ct);
                    continue;
                }
                // A label or a picture drawn over a small control passes the click on.
                if (Choose.Area(hit.Box) <= 1.6 * Choose.Area(node.Box) && Choose.Overlap(hit.Box, node.Box) > 0.5 * Choose.Area(hit.Box) && hit.Type is Kind.Text or Kind.Image or Kind.Group or Kind.Custom) return (px, py, true);
                if (attempt == 1 || !node.Web) { cover ??= hit.Name.Length > 0 ? Quote(hit.Name) : "something else in the window"; break; }
                // A browser answers with what it knew last, asks its page, and knows better a moment later.
                Pause(45, ct);
            }
        }
        return around;
    }

    private static bool Belongs(nint hwnd, int pid, AppWindow front, Node node)
    {
        var root = GetAncestor(hwnd, GA_ROOT);
        return root == front.Hwnd || (pid == front.Pid || pid == front.AppPid) && Its(root, front) || node.Popup && front.Popups().Contains(root);
    }

    // ---- click -----------------------------------------------------------------------------------------------------

    private StepResult Click(Step.Click step, ScreenState seen, CancellationToken ct)
    {
        if (seen.Find(step.N) is { Role: Control.Words } words) return ClickWords(step, words, seen, ct);
        var control = Named(seen, step.N, step.Label);
        var front = InFront(seen, ct);
        if (InMenu(step, control, seen, front, ct) is { } entered) return entered;
        var node = Live(seen, control, front, ct);
        var did = Pressed(step.Kind, step.Held);
        var place = Clickable(node, front, ct, out var cover);
        // Half under the edge of its list, or under a header that stays in place: a little scrolling frees it.
        if (place is null && !node.Popup && IntoView(node, ct) is { } moved) { node = moved; place = Clickable(node, front, ct, out cover); }
        // The open list of a drop-down is a window of its own, and the page behind it claims its entries too. Chosen without the mouse,
        // an entry is only marked and not taken.
        if (place is not { Sure: true } && node.Type == Kind.ListItem && OnOpenList(node, front) is { } entry) place = (entry.X, entry.Y, true);
        // Without the mouse no key can be held: it would let go of what is chosen. While the owner is in another window this is the better way for
        // all that takes no click as a message, because the other one needs the front.
        var behind = Behind(front);
        // Not right after typing in a program that is no browser: the field has to lose the keyboard first, and only a real click does that.
        var needsClick = behind && !node.Web && typed == front.Hwnd;
        if (step is { Kind: ClickKind.Single, Held: HeldKey.None } && !needsClick && (place is not { Sure: true } spot || behind && !node.Editable && Posted.At(spot.X, spot.Y, front) is null))
        {
            eyes.BeforeActing();
            ShowPress(node, front);
            if (Use(node, ct)) return StepResult.Did($"{did} {Quote(control)}");
        }
        // The owner's own window may be what covers it.
        using var loan = behind && place is not { Sure: true } ? Borrow(front, ct) : null;
        if (loan is not null) { node = eyes.Uia.Again(node) ?? node; place = Clickable(node, front, ct, out cover); }
        if (place is { } at)
        {
            ClickAt(at.X, at.Y, step.Kind, front, ct, step.Held);
            return StepResult.Did($"{did} {Quote(control)}");
        }
        if (cover == "out of view" && !front.IsDesktop && Choose.Meet(node.Box, Bounds(front.Hwnd)) is { W: >= 3, H: >= 3 })
            throw new MissedException($"{Quote(control)} is beyond the edge of the screen, because its window hangs over it. snap 1 full, then look");
        throw new MissedException(cover == "out of view" ? $"{Quote(control)} is out of view. Scroll to it first" : $"{Quote(control)} is covered by {cover ?? "something"}");
    }

    /// <summary>The middle of an entry when a list, menu or other small window of this app lies there.</summary>
    private static (int X, int Y)? OnOpenList(Node node, AppWindow front)
    {
        var box = Choose.Meet(node.Box, VirtualDesktop);
        if (box.W < 3 || box.H < 3) return null;
        int x = (int)Math.Floor(box.MidX), y = (int)Math.Floor(box.MidY);
        return front.Popups().Contains(GetAncestor(WindowFromPoint(new POINT { X = x, Y = y }), GA_ROOT)) ? (x, y) : null;
    }

    private void ClickAt(int x, int y, ClickKind kind, AppWindow? front, CancellationToken ct, HeldKey held = HeldKey.None)
    {
        var under = WindowUnder(x, y);
        typed = 0;
        Arrive(x, y, ct);
        var idle = eyes.BeforeActing();
        ct.ThrowIfCancellationRequested();
        if (front is not null && !Workplace.On && !StillThere(front)) throw new MissedException("another window came to the front, so I did not click");
        var (count, right, key) = (kind == ClickKind.Double ? 2 : 1, kind == ClickKind.Right, held switch { HeldKey.Ctrl => KeyCodes.Ctrl, HeldKey.Shift => KeyCodes.Shift, _ => (ushort)0 });
        // The same click once more, and nothing has changed since the first: this window wants a real one.
        var again = idle && posted is var (px, py, since) && (px, py) == (x, y) && Environment.TickCount64 - since < 30_000;
        if (front is not null) Lifted(front, ct);
        if (front is not null && !again && !Sender.KeyHeld && Posted.At(x, y, front) is { } to && (key == 0 || to.Browser))
        {
            StillUnder(x, y, under, front);
            Posted.Click(to, x, y, count, right, key);
            Pointer?.Click();
            posted = (x, y, Environment.TickCount64);
            return;
        }
        posted = null;
        using var loan = front is null ? null : Borrow(front, ct);
        Free(ct);
        using (new LetThrough(x, y))
        {
            StillUnder(x, y, under, front);
            Sender.Click(x, y, count, right, key);
            Pointer?.Click();
        }
    }

    /// <summary>The last click that was sent as a message, and when.</summary>
    private (int X, int Y, long At)? posted;

    /// <summary>
    /// The owner writes a capital letter in another window, and a browser takes a click at that moment for a Shift+click, although it is behind (measured).
    /// They let go in a moment. In front, a real click lets go of the key first.
    /// </summary>
    private static void Lifted(AppWindow front, CancellationToken ct)
    {
        for (var clock = Stopwatch.StartNew(); Sender.KeyHeld && clock.ElapsedMilliseconds < SideBySide.PatienceMs && Behind(front); Pause(15, ct)) { }
    }

    /// <summary>The owner holds no mouse button. In the middle of a drag of theirs Cue's press would end it.</summary>
    private static void Free(CancellationToken ct)
    {
        for (var clock = Stopwatch.StartNew(); new[] { 0x01, 0x02, 0x04 }.Any(vk => (InputNative.GetAsyncKeyState(vk) & 0x8000) != 0); Pause(20, ct))
            if (clock.ElapsedMilliseconds > SideBySide.PatienceMs) throw new MissedException("the owner is holding a mouse button down, so I did not click. Wait 3, then try it once more");
    }

    private static nint WindowUnder(int x, int y) => GetAncestor(WindowFromPoint(new POINT { X = x, Y = y }), GA_ROOT);

    /// <summary>
    /// Cue's pointer needs a moment to get there, and a notification that comes up meanwhile never gets to the front. So one more look at what lies
    /// under the point, right before the press, when Cue's own overlay has stepped aside.
    /// </summary>
    /// <param name="was">What was there before the pointer moved.</param>
    private static void StillUnder(int x, int y, nint was, AppWindow? front)
    {
        MayClickAt(x, y, front);
        if (front is { IsDesktop: false }) return;
        // Any window was right, or the desktop: then the one that was there, or a tip or menu of the same program.
        var now = WindowUnder(x, y);
        if (now != was && !AppWindow.Own(was) && Pid(now) != Pid(was)) throw new MissedException($"{AppWindow.Of(now, wait: false)?.App ?? "another window"} came up over that spot, so I did not click");
    }

    private static string Pressed(ClickKind kind, HeldKey held) =>
        kind switch { ClickKind.Double => "double-clicked", ClickKind.Right => "right-clicked", _ => held == HeldKey.None ? "clicked" : held.ToString().ToLowerInvariant() + "+clicked" };

    /// <summary>
    /// Uses a control without the mouse. Some of these calls only return when a dialog they opened is closed again, so
    /// each gets a short time and then counts as done.
    /// </summary>
    private static bool Use(Node node, CancellationToken ct)
    {
        var work = Worker.Run("Cue press", () =>
        {
            var el = node.Element;
            Func<bool>[] ways = node.Type is Kind.CheckBox || node is { Toggles: true, Invokes: false } ? [Toggle, Invoke, Select, Expand, Default]
                : node.Type is Kind.Radio or Kind.TabItem or Kind.ListItem or Kind.TreeItem or Kind.DataItem ? [Select, Invoke, Expand, Default] : [Invoke, Toggle, Select, Expand, Default];
            foreach (var way in ways) try { if (way()) return true; } catch (Exception e) when (Uia.Known(e)) { if (Uia.TimedOut(e)) return true; }
            return false;

            bool Invoke() { if (Uia.Pattern<IUIAutomationInvokePattern>(el, UIA_PatternIds.UIA_InvokePatternId) is not { } p) return false; p.Invoke(); return true; }
            bool Toggle() { if (Uia.Pattern<IUIAutomationTogglePattern>(el, UIA_PatternIds.UIA_TogglePatternId) is not { } p) return false; p.Toggle(); return true; }
            bool Select() { if (Uia.Pattern<IUIAutomationSelectionItemPattern>(el, UIA_PatternIds.UIA_SelectionItemPatternId) is not { } p) return false; p.Select(); return true; }
            bool Expand()
            {
                if (Uia.Pattern<IUIAutomationExpandCollapsePattern>(el, UIA_PatternIds.UIA_ExpandCollapsePatternId) is not { } p) return false;
                if (p.CurrentExpandCollapseState == ExpandCollapseState.ExpandCollapseState_Expanded) p.Collapse(); else p.Expand();
                return true;
            }
            bool Default()
            {
                if (Uia.Pattern<IUIAutomationLegacyIAccessiblePattern>(el, UIA_PatternIds.UIA_LegacyIAccessiblePatternId) is not { } p || string.IsNullOrEmpty(p.CurrentDefaultAction)) return false;
                p.DoDefaultAction();
                return true;
            }
        });
        try { return !work.Wait(1200, ct) || work.Result; }
        catch (AggregateException e) { Log.Error("press", e.InnerException ?? e); return false; }
    }

    // ---- point -----------------------------------------------------------------------------------------------------

    private StepResult Point(Step.Point step, ScreenState seen, Picture? picture, CancellationToken ct)
    {
        if (picture is null) throw new MissedException("there is no picture to point at. Use see first");
        if (step.X < 0 || step.Y < 0 || step.X >= picture.Width || step.Y >= picture.Height) throw new MissedException($"{step.X} {step.Y} is outside the picture");
        var (sx, sy) = picture.ToScreen(step.X, step.Y);
        AppWindow? front = null;
        if (!picture.Whole)
        {
            front = InFront(seen, ct);
            if (front.Hwnd == (nint)seen.Handle)
            {
                // The window may have been moved since the picture. Another size means another layout.
                var now = Bounds(front.Hwnd);
                if (Math.Abs(now.W - seen.Bounds.W) > 6 || Math.Abs(now.H - seen.Bounds.H) > 6) throw new MissedException("the window changed its size since the picture. Use see again");
                sx += now.X - seen.Bounds.X;
                sy += now.Y - seen.Bounds.Y;
            }
        }
        int x = (int)Math.Floor(sx), y = (int)Math.Floor(sy);
        // A picture of the whole screen says nothing of what the owner has opened there since.
        if (front is null && Workplace.Elsewhere) throw new MissedException("the owner is in another window by now, so a place in a picture of the whole screen is not safe to click. Use see for this window");
        // The owner's own window may lie over that place.
        using var loan = front is not null && Behind(front) && !Reaches(x, y, front) ? Borrow(front, ct) : null;
        MayClickAt(x, y, front);
        // A click in another window brings that one forward, so only a click in the front window checks for it.
        ClickAt(x, y, step.Kind, front, ct, step.Held);
        var did = Pressed(step.Kind, step.Held);
        return StepResult.Did($"{did} at {step.X} {step.Y}{(step.Name.Length > 0 ? $", {Quote(step.Name)}" : "")}");
    }

    /// <summary>
    /// A line that was recognised in a picture. Windows knows nothing of it, so Cue looks at the spot once more right before: the page may
    /// have scrolled, and then the click would land on something else.
    /// </summary>
    private StepResult ClickWords(Step.Click step, Control words, ScreenState seen, CancellationToken ct)
    {
        var front = InFront(seen, ct);
        if (front.Hwnd != (nint)seen.Handle) throw new MissedException($"{front.App} opened another window since. Look again first");
        var now = Bounds(front.Hwnd);
        if (Math.Abs(now.W - seen.Bounds.W) > 6 || Math.Abs(now.H - seen.Bounds.H) > 6) throw new MissedException("the window changed its size since. Look again first");
        var was = words.Box with { X = words.Box.X + now.X - seen.Bounds.X, Y = words.Box.Y + now.Y - seen.Bounds.Y };
        if (eyes.WordsAt(front, words.Label, was) is not { } box) throw new MissedException($"{Quote(words)} is not where it was. Look again first");
        ct.ThrowIfCancellationRequested();
        int x = (int)Math.Floor(box.MidX), y = (int)Math.Floor(box.MidY);
        using var loan = Behind(front) && !Reaches(x, y, front) ? Borrow(front, ct) : null;
        MayClickAt(x, y, front);
        ClickAt(x, y, step.Kind, front, ct, step.Held);
        return StepResult.Did($"{Pressed(step.Kind, step.Held)} {Quote(words)}");
    }

    /// <summary>Nothing of another program lies over this point.</summary>
    /// <param name="front">Null: the point may be in any window.</param>
    private static void MayClickAt(int x, int y, AppWindow? front)
    {
        var under = WindowFromPoint(new POINT { X = x, Y = y });
        var pid = Pid(under);
        if (pid == Environment.ProcessId)
        {
            if (!LetThrough.Can(under)) throw new MissedException("Cue's own window is over that spot. Move it and ask again");
        }
        else if (Blocked(pid)) throw new MissedException("that window runs as administrator, and Windows lets no normal program click there");
        else if (front is not null && !front.IsDesktop && GetAncestor(under, GA_ROOT) is var root && root != front.Hwnd && !Its(root, front))
            throw new MissedException($"{AppWindow.Of(root, wait: false)?.App ?? "another window"} covers that spot now");
    }

    // ---- type and write --------------------------------------------------------------------------------------------

    private static readonly HashSet<string> Terminals = new(StringComparer.OrdinalIgnoreCase)
    {
        "windowsterminal.exe", "wt.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "conhost.exe", "openconsole.exe", "mintty.exe", "wezterm-gui.exe",
        "alacritty.exe", "warp.exe", "tabby.exe", "hyper.exe", "putty.exe", "kitty.exe", "rio.exe", "ghostty.exe",
    };

    private const string NoCursor = "there is no text cursor in {0}. Click into a text field first, or give its number";

    private StepResult Type(Step.Type step, ScreenState seen, CancellationToken ct)
    {
        var text = step.Text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (text.Length == 0 && step.N is null) return StepResult.Did("typed nothing, the text was empty");
        Loan? loan = null;
        try { return Type(step, text, seen, ref loan, ct); } finally { loan?.Dispose(); }
    }

    private StepResult Type(Step.Type step, string text, ScreenState seen, ref Loan? loan, CancellationToken ct)
    {
        AppWindow front;
        Node? field;
        var where = "";
        var replaced = false;
        if (step.N is { } n)
        {
            var control = Named(seen, n, null);
            if (control.Role == "password") throw new MissedException("that is a password field. Only the owner types passwords");
            front = InFront(seen, ct);
            var node = Live(seen, control, front, ct);
            if (node.Password) throw new MissedException("that is a password field. Only the owner types passwords");
            if (control.Role == "slider") { ShowWork(node, front); return Slide(node, control, text, ct); }
            if (Behind(front) && Quietly(node, control, text, front, ct) is { } done) return done;
            loan = Borrow(front, ct);
            if (loan.Taken) node = eyes.Uia.Again(node) ?? node;
            if (When(node, control, text, front, ct) is { } filled) return filled;
            var held = eyes.Uia.Focus() is { } f && eyes.Uia.Same(f.Element, node.Element);
            field = held ? node : IntoField(node, control, front, ct);
            where = $" into {Quote(control)}";
            ShowWork(field, front);
            // type 4 "" empties the field.
            if (text.Length == 0)
            {
                eyes.BeforeActing();
                var gone = WrittenOver(field, front, whole: true);
                SelectAll(field, front, ct);
                Chord(front, 0x2E);
                return Noted(StepResult.Did($"emptied {Quote(control)}"), gone, "");
            }
            if (control.Role != "textarea" && (field.Value.Length > 0 || field.Type != Kind.Edit && node.Value.Length > 0))
            {
                SelectAll(field, front, ct);
                replaced = true;
            }
            // The click landed somewhere in the text. The end is where more text belongs.
            else if (control.Role == "textarea" && !held && !Terminals.Contains(front.Exe)) { Chord(front, KeyCodes.Ctrl, 0x23); Pause(15, ct); }
        }
        else
        {
            front = InFront(seen, ct);
            loan = Borrow(front, ct);
            field = Cursor(front, ct);
            ShowWork(field, front);
        }
        eyes.BeforeActing();
        var under = WrittenOver(field, front, replaced);
        Enter(text, field, front, PasteFrom, ct, old: replaced ? field?.Value : null);
        var count = new System.Globalization.StringInfo(text.TrimEnd('\n')).LengthInTextElements;
        return Noted(StepResult.Did($"typed {count} character{(count == 1 ? "" : "s")}{where}{(replaced ? ", replacing what was there" : "")}{(text.EndsWith('\n') ? ", then Enter" : "")}"), under, text);
    }

    /// <summary>
    /// Selects all of a field, so that what is typed takes its place. The fields of old programs do not all know Ctrl+A, the one inside
    /// a drop-down never did, but every one of them knows the message for it.
    /// </summary>
    private static void SelectAll(Node field, AppWindow front, CancellationToken ct)
    {
        if (Uia.Window(field) is not 0 and var hwnd)
        {
            var kind = ClassName(hwnd);
            if (kind.Contains("COMBOBOX", StringComparison.OrdinalIgnoreCase) && SendMessageTimeoutW(hwnd, InputNative.CB_SETEDITSEL, 0, unchecked((nint)(int)0xFFFF0000), SMTO_ABORTIFHUNG, 300, out _) != 0) return;
            if (kind.Contains("EDIT", StringComparison.OrdinalIgnoreCase) && SendMessageTimeoutW(hwnd, InputNative.EM_SETSEL, 0, -1, SMTO_ABORTIFHUNG, 300, out _) != 0) return;
        }
        Chord(front, KeyCodes.Ctrl, 'A');
        Pause(25, ct);
    }

    /// <summary>The old text still stands there with the new one before, behind or inside of it. Null: it does not, or the field does not say.</summary>
    private string? Beside(Node field, string old, string typed, CancellationToken ct)
    {
        // The value may only be on its way, and look like this for a moment.
        for (var clock = Stopwatch.StartNew(); ; Pause(30, ct))
        {
            if (eyes.Uia.Again(field) is not { Values: true, Value: var value }) return null;
            var at = value.IndexOf(typed, StringComparison.Ordinal);
            if (at < 0 || value.Remove(at, typed.Length) != old) return null;
            if (clock.ElapsedMilliseconds > 200) return value;
        }
    }

    /// <summary>A number typed into a slider moves it there. A click could only guess the place.</summary>
    private StepResult Slide(Node node, Control control, string text, CancellationToken ct)
    {
        if (!double.TryParse(text.Trim().TrimEnd('%'), System.Globalization.CultureInfo.InvariantCulture, out var to)) throw new MissedException($"{Quote(control)} is a slider and takes a number");
        if (Uia.Pattern<IUIAutomationRangeValuePattern>(node.Element, UIA_PatternIds.UIA_RangeValuePatternId) is not { } range) throw new MissedException($"{Quote(control)} cannot be set to a number. Click it and use the arrow keys");
        try
        {
            to = Math.Clamp(to, range.CurrentMinimum, Math.Max(range.CurrentMinimum, range.CurrentMaximum));
            eyes.BeforeActing();
            range.SetValue(to);
            Pause(80, ct);
            var now = range.CurrentValue;
            return StepResult.Did(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"set {Quote(control)} to {now:0.##}"));
        }
        catch (Exception e) when (Uia.Known(e)) { throw new MissedException($"{Quote(control)} did not take a number. Click it and use the arrow keys"); }
    }

    private StepResult Write(Step.Write step, ScreenState seen, CancellationToken ct)
    {
        var text = step.Text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (text.Length == 0) return StepResult.Did("wrote nothing, the text was empty");
        if (step.Dictated) MayDictate();
        var front = InFront(seen, ct);
        using var loan = Borrow(front, ct);
        var field = Cursor(front, ct);
        ShowWork(field, front);
        if (step.Dictated) text = ForPlace(text, field, front);
        var selected = field is not null && PageText.Selection(field) is not null || seen.Selection is not null && front.Hwnd == (nint)seen.Handle;
        eyes.BeforeActing();
        var under = WrittenOver(field, front, false);
        // A last line break here is the end of the block, not an Enter that would send a message.
        Enter(step.Dictated ? text : text.TrimEnd('\n'), field, front, WritePasteFrom, ct, write: true, breaks: step.Dictated);
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        var did = Noted(StepResult.Did(selected ? $"replaced the selected text with {words} word{(words == 1 ? "" : "s")}" : $"wrote {words} word{(words == 1 ? "" : "s")} at the cursor"), under, text);
        return step.Dictated ? did with { Wrote = Left(text, field, front, under, selected) } : did;
    }

    /// <summary>Puts the cursor into a field: a click, like the owner would, and the direct way when that did not do it.</summary>
    private Node IntoField(Node node, Control control, AppWindow front, CancellationToken ct)
    {
        if (Clickable(node, front, ct, out _) is { } at)
        {
            ClickAt(at.X, at.Y, ClickKind.Single, front, ct);
            if (Wait(450) is { } clicked) return clicked;
        }
        try { ((IUIAutomationElement)node.Element!).SetFocus(); } catch (Exception e) when (Uia.Known(e)) { }
        return Wait(300) ?? throw new MissedException($"the cursor did not go into {Quote(control)}");

        // The click may open the real field somewhere else, as search buttons do. Whatever takes text now is the one.
        Node? Wait(int ms)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < ms)
            {
                if (eyes.Uia.Focus() is { } f)
                {
                    if (f.Password) throw new MissedException("that is a password field. Only the owner types passwords");
                    // What had the keyboard went away, a menu that closed for example, and until the browser comes to the click the whole page has it. The page
                    // takes text too, but it is not what was clicked: "put it back" then compared its address with the words in the field.
                    if (f is { Page: true, Editable: false } && node is { Page: false, Editable: true })
                    {
                        if (eyes.Uia.Again(node) is { Password: false, Focused: true } clicked) return clicked;
                        Pause(25, ct);
                        continue;
                    }
                    var takes = Takes(f, front);
                    // Right after a click a page can still name something else that takes text, while the field itself has the keyboard already.
                    // That one tells no value, and then nobody would know what is written over.
                    if (takes == true && !f.Values && node.Values && eyes.Uia.Again(node) is { Values: true, Password: false, Focused: true } itself) return itself;
                    if (takes == true && (f.Values || !node.Values || clock.ElapsedMilliseconds > ms / 2)) return f;
                    // An app that says little about its parts: the control itself has the keyboard.
                    if (takes is null && clock.ElapsedMilliseconds > ms / 2 && (eyes.Uia.Within(f, node, 6) || eyes.Uia.Within(node, f, 6))) return f;
                }
                Pause(25, ct);
            }
            return null;
        }
    }

    /// <summary>Whether keys end up as text here: true, false, or null when the app does not say.</summary>
    private static bool? Takes(Node f, AppWindow front)
    {
        if (f.Editable) return true;
        var control = f.Type is Kind.Button or Kind.CheckBox or Kind.Radio or Kind.Link or Kind.Slider or Kind.TabItem or Kind.MenuItem or Kind.SplitButton;
        if (!f.Web) return control ? false : null;
        // A page can make any box a text box without saying so. Its blinking cursor gives it away.
        var caret = Wake.Caret(front.Hwnd);
        if (caret == true) return true;
        var box = f.Type is Kind.Group or Kind.Custom or Kind.Pane or Kind.Text;
        // In Chrome only text boxes and whole pages have a text interface. Firefox gives one to every paragraph.
        return !box ? false : f.Texts && f.Framework == "Chrome" ? true : caret;
    }

    /// <summary>
    /// The place where the cursor is. Typing without one is worse than useless: a mail page takes single letters as
    /// commands, and "e" archives the mail.
    /// </summary>
    private Node? Cursor(AppWindow front, CancellationToken ct)
    {
        // Start and Search take what is typed wherever their keyboard focus is.
        if (front.Exe is "startmenuexperiencehost.exe" or "searchhost.exe" or "searchapp.exe") return null;
        var clock = Stopwatch.StartNew();
        while (true)
        {
            var f = eyes.Uia.Focus();
            if (f is { Password: true }) throw new MissedException("the cursor is in a password field. Only the owner types passwords");
            var takes = f is null ? null : Takes(f, front);
            if (takes == true) return f;
            // The step before may still be moving the cursor.
            if (clock.ElapsedMilliseconds > (takes is null ? 180 : 420)) return takes is null ? f : throw new MissedException(string.Format(NoCursor, front.App));
            Pause(30, ct);
        }
    }

    /// <summary>Line breaks at the end are the Enter key. Those inside the text are line breaks, never "send".</summary>
    /// <param name="old">What the field held and the text has to replace.</param>
    /// <param name="breaks">The line breaks at the end are part of the text, too: they are pasted with it, and nothing is sent.</param>
    private void Enter(string text, Node? field, AppWindow front, int pasteFrom, CancellationToken ct, bool write = false, string? old = null, bool breaks = false)
    {
        typed = front.Hwnd;
        var body = breaks ? text : text.TrimEnd('\n');
        var enters = Math.Min(text.Length - body.Length, 3);
        var terminal = Terminals.Contains(front.Exe);
        var before = field?.Value;
        var paste = body.Length > pasteFrom || body.Contains('\n');
        // In a terminal each line is a command of its own, and pasting several asks a question first.
        if (terminal && !write) paste = body.Length > 400 && !body.Contains('\n');
        if (body.Length > 0)
        {
            var done = false;
            if (paste)
            {
                using var trip = Paster.Paste(body, front, () => { if (terminal) Chord(front, KeyCodes.Shift, KeyCodes.Insert); else Chord(front, KeyCodes.Ctrl, 'V'); }, ct);
                var result = trip.Result;
                Log.Info("hands", $"paste {result}");
                // Typing it after all when it did arrive would write it twice, so a doubtful paste gets the full time to show.
                done = result == Pasted.Taken || result == Pasted.Perhaps && !Unchanged(field, before, body, front, ct);
                // A busy app may still come to the paste keys. First that must bring nothing, whatever happens next.
                var left = done || result == Pasted.Unavailable ? Withdrawn.Safe : trip.Withdraw();
                done |= left == Withdrawn.Taken;
                if (!StillThere(front)) throw new MissedException("another window came to the front while I was writing");
                if (left == Withdrawn.Unsure) throw new MissedException($"{front.App} is busy, and the text may still arrive there. Wait a moment, then look before you write it again") { Moved = true };
                if (!done && result == Pasted.Ignored && field is null && write) throw new MissedException($"{front.App} did not take the text. Click where it should go, then ask again");
                if (!done && body.Length > 4000) throw new MissedException($"{front.App} did not take the text, and it is too long to type");
            }
            // Typed, a line break at the end is the Enter key, and that sends.
            if (!done) Keys(breaks ? body.TrimEnd('\n') : body, front, terminal, ct);
            if (!paste && Unchanged(field, before, body, front, ct)) throw new MissedException(field is { Type: Kind.Spinner } ? "I typed, but the field takes only numbers and did not take that" : "I typed, but the field still shows what it had before");
        }
        if (field is not null && old is { Length: > 0 } && body.Length > 0 && Beside(field, old, body, ct) is not null)
        {
            // Before anything is sent off with Enter: once more, with the keys that every field knows.
            Log.Info("hands", "the old text was still there");
            Chord(front, 0x24);
            Chord(front, KeyCodes.Shift, 0x23);
            Pause(25, ct);
            Keys(body, front, terminal, ct);
            if (Beside(field, old, body, ct) is not null || eyes.Uia.Again(field) is { Values: true, Value: var now } && now.Contains(body + body, StringComparison.Ordinal))
                throw new MissedException("I typed, but the old text did not go away. Empty the field first, then look");
        }
        for (int i = 0; i < enters; i++)
        {
            Pause(i == 0 ? 60 : 30, ct);
            if (!StillThere(front)) throw new MissedException("another window came to the front before I could press Enter");
            Chord(front, KeyCodes.Enter);
        }
    }

    /// <summary>
    /// A field that tells its value still has the old one. A field that says nothing gets the benefit of the doubt. A busy
    /// page shows new text a good while before it tells: 0.4 s late was seen. Only a field that got nothing costs the whole time.
    /// </summary>
    private bool Unchanged(Node? field, string? before, string typed, AppWindow front, CancellationToken ct)
    {
        if (field is not { Type: Kind.Edit or Kind.Spinner, Values: true } || before is null || before == typed || string.IsNullOrWhiteSpace(typed)) return false;
        // Google Docs, VS Code and terminals on a page draw their text themselves. They take the keys in a tiny or invisible field and empty it at once.
        if (field.Box.W < 40 || field.Box.H < 12 || eyes.PageIn(front) is { } page && AppNames.IsDrawn(page)) return false;
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 1500; Pause(40, ct))
        {
            if (eyes.Uia.Again(field) is not { } now) return false;
            // A number field of a page throws letters away, and what was selected with them. Then it shows nothing at all.
            if (now.Value != before && !(field.Type == Kind.Spinner && now.Value.Length == 0)) return false;
            if (clock.ElapsedMilliseconds < 300) continue;
            // A field with suggestions was seen to keep its old value there. The one with the keyboard and its text know more.
            if (eyes.Uia.Focus() is { Password: false } focus && focus.Value != before && Has(focus.Value) || Has(PageText.InField(field))) return false;
        }
        return true;
        bool Has(string text) => !before.Contains(typed.Trim(), StringComparison.OrdinalIgnoreCase) && text.Contains(typed.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Types as Unicode characters. Browsers, terminals and apps built like browsers lose or swap characters that come too
    /// fast, so they get smaller groups.
    /// </summary>
    private void Keys(string text, AppWindow front, bool terminal, CancellationToken ct)
    {
        var web = front.WebViews().Count > 0 || AppNames.IsBrowser(front.Exe);
        // Windows 11's Notepad reads a character only when it gets to it, and of several in one packet it then finds the last one each time: "a word"
        // came out as "a dd". So it gets them one by one.
        var one = ClassName(front.Hwnd) == "Notepad";
        var (group, gap) = one ? (1, 20) : web || terminal ? (4, 12) : (10, 8);
        var part = new List<char>(group + 1);
        foreach (var c in text)
        {
            if (c is '\n' or '\t')
            {
                Flush();
                Check();
                // In a chat, Enter alone would send the message.
                if (c == '\t') Chord(front, KeyCodes.Tab); else if (web) Chord(front, KeyCodes.Shift, KeyCodes.Enter); else Chord(front, KeyCodes.Enter);
                Pause(terminal ? 40 : 15, ct);
                if (c == '\t' && eyes.Uia.Focus() is { Password: true }) throw new MissedException("the next field is a password field. Only the owner types passwords");
                continue;
            }
            if (char.IsControl(c)) continue;
            part.Add(c);
            // Never half of a pair in one packet.
            if (part.Count >= group && !char.IsHighSurrogate(c)) Flush();
        }
        Flush();

        void Check()
        {
            ct.ThrowIfCancellationRequested();
            if (!StillThere(front)) throw new MissedException("another window came to the front while I was typing, so I stopped");
        }
        void Flush()
        {
            if (part.Count == 0) return;
            Check();
            Characters(front, part.ToArray());
            part.Clear();
            Pause(gap, ct);
        }
    }

    // ---- keys ------------------------------------------------------------------------------------------------------

    private StepResult Press(Step.Key step, ScreenState seen, CancellationToken ct)
    {
        var layout = InputNative.GetKeyboardLayout(GetWindowThreadProcessId(Workplace.On && eyes.Front() is { } its ? its.Hwnd : GetForegroundWindow(), out _));
        var keys = new List<ushort>();
        foreach (var name in step.Keys)
        {
            if (KeyCodes.Find(name, c => InputNative.VkKeyScanExW(c, layout)) is not { } key) throw new MissedException($"there is no key called {Quote(name)}");
            if (key.Shift && !keys.Contains(KeyCodes.Shift)) keys.Add(KeyCodes.Shift);
            keys.Add(key.Vk);
        }
        if (keys.Count == 0) throw new MissedException("no key was named");
        // Modifiers go down first, whatever order they were named in.
        keys = [.. keys.OrderBy(k => KeyCodes.Modifier(k) ? 0 : 1)];
        bool Has(ushort vk) => keys.Contains(vk);
        if (Has(KeyCodes.Ctrl) && Has(KeyCodes.Alt) && Has(0x2E)) throw new MissedException("Windows lets only a real keyboard press Ctrl+Alt+Delete");
        if (Has(KeyCodes.Win) && Has('L')) throw new MissedException("Windows does not take Win+L from a program. Use system lock");

        // The Windows key, Alt+Tab, media keys and Print Screen mean the same whatever is in front.
        var everywhere = Has(KeyCodes.Win) || Has(0x5C) || Has(KeyCodes.Alt) && Has(KeyCodes.Tab) || Has(KeyCodes.Ctrl) && Has(KeyCodes.Escape) || keys.All(k => k is (>= 0xAD and <= 0xB7) or 0x2C);
        if (!everywhere) InFront(seen, ct);
        else if (GetForegroundWindow() is var other && Blocked(Pid(other)) && !AppWindow.Own(other)) throw new MissedException("the app in front runs as administrator, and Windows ignores my keys while it is");
        if ((Has(KeyCodes.Ctrl) || Has(KeyCodes.Shift)) && (Has('C') || Has('X') || Has('V') || Has(KeyCodes.Insert))) Paster.Rest(2500, ct);
        var front = everywhere ? null : InFront(seen, ct);
        using var loan = front is null ? null : Borrow(front, ct);
        var before = GetForegroundWindow();
        eyes.BeforeActing();
        ct.ThrowIfCancellationRequested();
        if (front is null) Sender.Chord([.. keys]); else Chord(front, [.. keys]);
        if (everywhere && !keys.All(k => k is >= 0xAD and <= 0xB7))
        {
            // Start, Run, the clipboard history: what opens now is where the next step wants to type.
            Volatile.Write(ref openUntil, Environment.TickCount64 + 6000);
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 500 && (GetForegroundWindow() == before || GetForegroundWindow() == 0)) Pause(20, ct);
            Pause(80, ct);
        }
        return StepResult.Did("pressed " + string.Join("+", step.Keys));
    }

    // ---- scroll ----------------------------------------------------------------------------------------------------

    private StepResult Scroll(Step.Scroll step, ScreenState seen, CancellationToken ct)
    {
        var front = InFront(seen, ct);
        if (front.IsDesktop) throw new MissedException("there is nothing to scroll on the desktop");
        var down = step.Notches >= 0;
        var way = step.ToEnd ? down ? "to the bottom" : "to the top" : down ? "down" : "up";
        var area = Content(seen, front);
        var frame = Choose.Meet(area, VirtualDesktop);
        if (frame.Empty) throw new MissedException($"{front.App} is not visible");
        eyes.BeforeActing();
        if (step.ToEnd && !down) eyes.ShowAll();
        if (step.Page) return Page(down, seen, front, area, ct);

        if (step.ToEnd && eyes.Uia.Scrollable(front.Hwnd, area) is { } part && Uia.Pattern<IUIAutomationScrollPattern>(part.Element, UIA_PatternIds.UIA_ScrollPatternId) is { } pattern)
        {
            try
            {
                var was = pattern.CurrentVerticalScrollPercent;
                if (down ? was >= 99.5 : was is >= 0 and <= 0.5) return StepResult.Did($"it is already scrolled {way}");
                pattern.SetScrollPercent(-1, down ? 100 : 0);
                // Some pages load more as they go, and some only pretend to have moved. One that nobody is in says it later.
                for (var n = 0; n < 5; n++)
                {
                    Pause(n == 0 ? 140 : 90, ct);
                    if (Math.Abs(pattern.CurrentVerticalScrollPercent - was) > 0.1) return StepResult.Did($"scrolled {way}");
                }
            }
            catch (Exception e) when (Uia.Known(e)) { }
        }

        return Turn(step, area, front, ct) ? StepResult.Did(step.ToEnd ? $"scrolled {way}" : $"scrolled {way} {Math.Abs(step.Notches)}")
            : StepResult.Did($"scrolled {way}, but nothing moved: that is the end, or this part does not scroll");
    }

    /// <summary>Turns the wheel somewhere in this area, or does the same without it. False when nothing moved.</summary>
    /// <param name="sheet">A spreadsheet: what its scroll bar says is not how far its rows go, so only the wheel will do.</param>
    private bool Turn(Step.Scroll step, Box area, AppWindow front, CancellationToken ct, bool sheet = false)
    {
        var frame = Choose.Meet(area, VirtualDesktop);
        var down = step.Notches >= 0;
        // Where the owner points is most often what they read, and the pointer is there already.
        var home = Sender.Pointer;
        if (home.X >= area.X && home.X < area.Right && home.Y >= area.Y && home.Y < area.Bottom && Reaches(home.X, home.Y, front) && Wheel(step, down, home, frame, front, ct)) return true;
        // Then the middle of the content. A browser takes the wheel as a message, and most programs let themselves be scrolled without one.
        var spot = Spot(frame, front);
        if (spot is { } page && Posted.At(page.X, page.Y, front) is { Browser: true }) return Wheel(step, down, page, frame, front, ct);
        if (!sheet && WithoutWheel(step, area, front, ct) is { } went) return went;
        // The wheel goes to what lies on top there, and that may be the owner's own window.
        using var loan = spot is null && Behind(front) ? Borrow(front, ct) : null;
        if ((spot ?? (loan is null ? null : Spot(frame, front))) is not { } place) throw new MissedException("another window covers the part that scrolls");
        return Wheel(step, down, place, frame, front, ct);
    }

    /// <summary>
    /// Scrolls the content as far as so many notches of the wheel would, as a screen reader does: also where the window is covered, and without the
    /// pointer. False: it is at its end. Null: it does not say how far it goes.
    /// </summary>
    private bool? WithoutWheel(Step.Scroll step, Box area, AppWindow front, CancellationToken ct)
    {
        if (Spot(Choose.Meet(area, VirtualDesktop), front) is { } at) Arrive(at.X, at.Y, ct);
        // A notch is a hundred pixels in a browser, and three lines elsewhere, before the scale of the screen.
        var notch = ClassName(front.Hwnd).StartsWith("Chrome_", StringComparison.Ordinal) ? 100 : 54;
        if (eyes.Uia.Scrollable(front.Hwnd, area)?.Element is not { } element || eyes.Uia.Measure(element) is not { View: > 0 and < 100 } was
            || Uia.Pattern<IUIAutomationScrollPattern>(element, UIA_PatternIds.UIA_ScrollPatternId) is not { } pattern) return null;
        var hidden = was.Box.H * (100 / was.View - 1);
        var to = step.ToEnd ? step.Notches >= 0 ? 100 : 0 : Math.Clamp(was.At + 100 * step.Notches * notch * ScaleOf(front.Hwnd) / Math.Max(1, hidden), 0, 100);
        if (Math.Abs(to - was.At) < 0.05) return false;
        try { pattern.SetScrollPercent(-1, to); } catch (Exception e) when (Uia.Known(e)) { return null; }
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 700; Pause(40, ct))
            if (eyes.Uia.Measure(element) is { } now && Math.Abs(now.At - was.At) > 0.05) return true;
        return false;
    }

    /// <summary>Turns the wheel at one place. False when nothing in the window moved.</summary>
    private bool Wheel(Step.Scroll step, bool down, (int X, int Y) at, Box frame, AppWindow front, CancellationToken ct)
    {
        using var gone = new Camera.WithoutUs();
        var ours = gone.Stayed;
        Arrive(at.X, at.Y, ct);
        Lifted(front, ct);
        var to = !Sender.KeyHeld && Posted.At(at.X, at.Y, front) is { Browser: true } browser ? browser : (Posted.To?)null;
        uint[]? Print() => Camera.Print(frame, ours, front.Hwnd);
        var start = Print();
        var last = start;
        using var through = new LetThrough(at.X, at.Y);
        var left = step.ToEnd ? 400 : Math.Clamp(Math.Abs(step.Notches), 1, 60);
        for (int n = 1; left > 0; n++)
        {
            ct.ThrowIfCancellationRequested();
            // This may wait for the owner's hand, so what lies there is looked at after it.
            if (to is null) Free(ct);
            if (Workplace.On ? !Reaches(at.X, at.Y, front) : !StillThere(front)) throw new MissedException($"another window came {(Workplace.On ? "over that place" : "to the front")} while I was scrolling");
            // A real turn takes the owner's pointer there and back each time, so it is a longer one, and mostly there is only one.
            var part = Math.Min(left, step.ToEnd ? 10 : to is null ? 5 : left > 12 ? 3 : 1);
            if (to is { } window) Posted.Wheel(window, at.X, at.Y, down ? part : -part);
            else Sender.Wheel(at.X, at.Y, down ? part : -part);
            left -= part;
            Pause(step.ToEnd ? 20 : 12, ct);
            // To the end: every fifty notches, see whether anything still moves.
            if (!step.ToEnd || n % 5 != 0) continue;
            Pause(150, ct);
            var now = Print();
            if (last is not null && now is not null && Differs(last, now) <= Motion.Tiny) break;
            last = now;
        }
        if (start is null) return true;
        // Smooth scrolling starts slowly.
        for (int n = 0; n < 5; n++)
        {
            if (Print() is not { } after || Differs(start, after) > Motion.Tiny) return true;
            Pause(60, ct);
        }
        return false;
    }

    private static int Differs(uint[] a, uint[] b) => Cue.Core.Sight.ScreenPrint.Changed(a, b).Count;

    /// <summary>The page or document in the window, else the window without its top edge.</summary>
    private Box Content(ScreenState seen, AppWindow front)
    {
        var frame = Bounds(front.Hwnd);
        if (front.Hwnd == (nint)seen.Handle && eyes.ReadingOf(seen) is { } r)
        {
            if (r.Page is { } page && Choose.Meet(page.Box, frame) is { Empty: false } p) return p;
            var text = seen.Controls.Where(c => c.Role == "textarea").Select(c => Choose.Meet(c.Box, frame)).Where(b => Choose.Area(b) > 0.3 * Choose.Area(frame)).OrderByDescending(Choose.Area).FirstOrDefault();
            if (!text.Empty) return text;
        }
        return new Box(frame.X, frame.Y + frame.H * 0.15, frame.W, frame.H * 0.83);
    }

    private static bool Reaches(double x, double y, AppWindow front)
    {
        var hwnd = WindowFromPoint(new POINT { X = (int)x, Y = (int)y });
        return Its(GetAncestor(hwnd, GA_ROOT), front) || AppWindow.Own(hwnd) && LetThrough.Can(hwnd);
    }

    private static (int X, int Y)? Spot(Box area, AppWindow front)
    {
        foreach (var (fx, fy) in new[] { (0.5, 0.5), (0.5, 0.3), (0.7, 0.5), (0.3, 0.5), (0.5, 0.75), (0.85, 0.3) })
            if (Reaches(area.X + area.W * fx, area.Y + area.H * fy, front)) return ((int)(area.X + area.W * fx), (int)(area.Y + area.H * fy));
        return null;
    }

    // ---- drag ------------------------------------------------------------------------------------------------------

    private StepResult Drag(Step.Drag step, ScreenState seen, CancellationToken ct)
    {
        Control from = Named(seen, step.From, null), to = Named(seen, step.To, null);
        var front = InFront(seen, ct);
        // Windows asks its one pointer all through a drag, so this is done with the owner's: about 0.7 s.
        using var loan = Borrow(front, ct);
        var a = Live(seen, from, front, ct);
        var b = Live(seen, to, front, ct);
        // Scrolling the second into view may have moved the first.
        a = eyes.Uia.Again(a) ?? a;
        if (Clickable(a, front, ct, out var over) is not { } start) throw new MissedException($"{Quote(from)} is covered by {over ?? "something"}");
        var end = Visible(b, front);
        if (end.W < 3 || end.H < 3) throw new MissedException($"{Quote(to)} is out of view");
        int ex = (int)Math.Floor(end.MidX), ey = (int)Math.Floor(end.MidY);
        var under = WindowUnder(start.X, start.Y);
        Arrive(start.X, start.Y, ct);
        eyes.BeforeActing();
        var held = false;
        using var through = new LetThrough(start.X, start.Y);
        // Given back last, when nothing is held any more.
        using var pointer = new PointerLoan(ct);
        try
        {
            Sender.Glide(start.X, start.Y, 0, pointer.Ends);
            Pause(12, pointer.Ends);
            StillUnder(start.X, start.Y, under, front);
            Sender.Hold(start.X, start.Y);
            held = true;
            Pointer?.Click();
            Pause(120, pointer.Ends);
            // Apps see a drag only after a few pixels, and only when the pointer comes in small steps.
            var sign = ex >= start.X ? 1 : -1;
            Sender.Glide(start.X + 6 * sign, start.Y + (ey >= start.Y ? 4 : -4), 40, pointer.Ends);
            Pause(40, pointer.Ends);
            Pointer?.Follow(ex, ey, 320);
            Sender.Glide(ex, ey, 320, pointer.Ends);
            // The target needs a moment to notice what hovers over it.
            Pause(160, pointer.Ends);
            if (!StillThere(front)) throw new MissedException("another window came to the front during the drag");
            // What is let go here lands on what lies here now.
            MayClickAt(ex, ey, front);
            Sender.LetGo();
            held = false;
            Pointer?.Click();
        }
        // The owner goes first: they pressed a button, so they get their pointer, and what is held goes back.
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new MissedException("the owner needed the mouse in the middle of the drag, so it was called off and nothing was moved. Wait 3, then try it once more"); }
        finally
        {
            if (held)
            {
                // Escape calls off most drags. Then letting go drops nothing. In another window it would close something of the owner's.
                try { if (StillThere(front)) Chord(front, KeyCodes.Escape); }
                catch (Exception e) when (e is InputRefusedException or MissedException) { }
                finally { try { Sender.LetGo(); } catch (InputRefusedException) { } }
            }
        }
        return StepResult.Did($"dragged {Quote(from)} to {Quote(to)}");
    }

    // ---- small things ----------------------------------------------------------------------------------------------

    /// <summary>Waits, and stops waiting at once when the request is called off.</summary>
    internal static void Pause(int ms, CancellationToken ct)
    {
        if (ct.WaitHandle.WaitOne(ms)) ct.ThrowIfCancellationRequested();
    }
}

/// <summary>
/// Lets one click pass through Cue's overlay when it lies over the target. Only see-through (layered) windows can do that.
/// Nothing happens when no window of Cue is there.
/// </summary>
internal sealed class LetThrough : IDisposable
{
    private readonly List<(nint Hwnd, nint Was)> changed = [];

    public static bool Can(nint hwnd) => (ExStyle(GetAncestor(hwnd, GA_ROOT)) & InputNative.WS_EX_LAYERED) != 0;

    public LetThrough(int x, int y)
    {
        for (int n = 0; n < 4; n++)
        {
            var hwnd = GetAncestor(WindowFromPoint(new POINT { X = x, Y = y }), GA_ROOT);
            if (hwnd == 0 || !AppWindow.Own(hwnd) || !Can(hwnd)) return;
            var was = InputNative.GetWindowLongPtr(hwnd, InputNative.GWL_EXSTYLE);
            if ((was & (nint)InputNative.WS_EX_TRANSPARENT) != 0) return;
            InputNative.SetWindowLongPtr(hwnd, InputNative.GWL_EXSTYLE, was | (nint)InputNative.WS_EX_TRANSPARENT);
            changed.Add((hwnd, was));
        }
    }

    public void Dispose()
    {
        if (changed.Count == 0) return;
        // The click is in the queue, but Windows decides who gets it a moment later.
        Thread.Sleep(30);
        foreach (var (hwnd, was) in changed) InputNative.SetWindowLongPtr(hwnd, InputNative.GWL_EXSTYLE, was);
    }
}
