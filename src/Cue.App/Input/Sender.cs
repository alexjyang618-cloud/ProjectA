// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Diagnostics;
using System.Runtime.InteropServices;
using Cue.App.Screen;
using Cue.Core;
using static Cue.App.Input.InputNative;

namespace Cue.App.Input;

/// <summary>Windows did not take the input.</summary>
internal sealed class InputRefusedException() : Exception("Windows refused the input event.");

/// <summary>
/// The only place that creates mouse and keyboard events. Every event carries <see cref="Hands.Tag"/>.
///
/// The pointer belongs to the owner. A click or a turn of the wheel takes it there and back in one packet, which Windows works through in a few
/// milliseconds. Where <see cref="Posted"/> works, not even that is needed.
///
/// The owner may still hold the talk key (right Ctrl) while Cue acts, and a held key repeats. A click would then be a
/// Ctrl+click, a scroll a zoom. So every packet starts by letting go of whatever modifier is down at that moment.
/// Windows puts one packet into the input stream as a whole, so nothing can slip in between.
/// </summary>
internal static class Sender
{
    private static readonly ushort[] Modifiers = [0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C];

    /// <summary>
    /// Only for the checks, which share a desktop with somebody's own windows: asked with the window that would get a press, a turn of the wheel or a key,
    /// right before it is sent. It throws when that is not one the check has opened.
    /// </summary>
    internal static Action<nint>? Guard { get; set; }

    private static nint Under(int x, int y) => ScreenNative.GetAncestor(ScreenNative.WindowFromPoint(new() { X = x, Y = y }), ScreenNative.GA_ROOT);

    private static int sent;
    /// <summary>Goes up with every key and click of Cue, so whoever waits for the answer to one knows when another followed. From any thread.</summary>
    public static int Sent => Volatile.Read(ref sent);
    /// <summary>One more, in another way than by an event.</summary>
    public static void Count() => Interlocked.Increment(ref sent);

    private static void Send(List<INPUT> inputs)
    {
        if (inputs.Count == 0) return;
        Count();
        var all = Release();
        all.AddRange(inputs);
        SendNow(all);
    }

    private static void SendNow(List<INPUT> inputs)
    {
        if (SendInput((uint)inputs.Count, [.. inputs], Marshal.SizeOf<INPUT>()) != inputs.Count) throw new InputRefusedException();
    }

    private static List<INPUT> Release()
    {
        var list = new List<INPUT>();
        foreach (var vk in Modifiers) if ((GetAsyncKeyState(vk) & 0x8000) != 0) list.Add(Press(vk, true));
        // Letting go of Alt or the Windows key alone opens a menu. A key that no app knows, pressed before, prevents it.
        if (Modifiers.Skip(4).Any(vk => (GetAsyncKeyState(vk) & 0x8000) != 0)) list.InsertRange(0, [Key(KeyCodes.Blank, 0, 0), Key(KeyCodes.Blank, 0, KEYEVENTF_KEYUP)]);
        return list;
    }

    // ---- keys ------------------------------------------------------------------------------------------------------

    private static INPUT Key(ushort vk, ushort scan, uint flags) => new()
    {
        type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags, dwExtraInfo = Hands.Tag } },
    };

    private static INPUT Press(ushort vk, bool up) =>
        Key(vk, (ushort)MapVirtualKeyW(vk, 0), (up ? KEYEVENTF_KEYUP : 0) | (KeyCodes.Extended(vk) ? KEYEVENTF_EXTENDEDKEY : 0));

    /// <summary>All keys down in order and up again in reverse, in one packet.</summary>
    public static void Chord(params ushort[] keys)
    {
        var list = new List<INPUT>();
        foreach (var k in keys) list.Add(Press(k, false));
        foreach (var k in keys.Reverse()) list.Add(Press(k, true));
        Guard?.Invoke(ScreenNative.GetForegroundWindow());
        Send(list);
    }

    /// <summary>Characters as themselves, whatever keyboard layout, input method or Caps Lock the owner uses.</summary>
    public static void Characters(ReadOnlySpan<char> text)
    {
        var list = new List<INPUT>(text.Length * 2);
        foreach (var c in text) { list.Add(Key(0, c, KEYEVENTF_UNICODE)); list.Add(Key(0, c, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP)); }
        Guard?.Invoke(ScreenNative.GetForegroundWindow());
        Send(list);
    }

    /// <summary>Alt held around <paramref name="act"/>: Windows then counts Cue as the app in use, which lets it bring a window forward.</summary>
    public static void WithAlt(Action act)
    {
        try { SendNow([Press(KeyCodes.Alt, false)]); } catch (InputRefusedException) { }
        try { act(); }
        finally { try { SendNow([Key(KeyCodes.Blank, 0, 0), Key(KeyCodes.Blank, 0, KEYEVENTF_KEYUP), Press(KeyCodes.Alt, true)]); } catch (InputRefusedException) { } }
    }

    /// <summary>
    /// A key that no program knows, for the window that is in front. Windows lets the program that got the last input bring itself forward whenever it
    /// likes. After a step in a borrowed front that is the one Cue worked in, and it would come up again at the next click it gets as a message.
    /// </summary>
    public static void LastWord() { try { SendNow([Key(KeyCodes.Blank, 0, 0), Key(KeyCodes.Blank, 0, KEYEVENTF_KEYUP)]); } catch (InputRefusedException) { } }

    // ---- mouse -----------------------------------------------------------------------------------------------------

    private static INPUT Mouse(uint flags, int dx = 0, int dy = 0, int data = 0) => new()
    {
        type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = data, dwFlags = flags, dwExtraInfo = Hands.Tag } },
    };

    /// <summary>Absolute input runs from 0 to 65535 over all monitors together. A quarter pixel in, so rounding always lands on the pixel meant.</summary>
    internal static (int X, int Y) Absolute(int x, int y, int left, int top, int width, int height) =>
        ((int)Math.Round((x - left + 0.25) * 65536 / Math.Max(1, width)), (int)Math.Round((y - top + 0.25) * 65536 / Math.Max(1, height)));

    private static long put = long.MinValue;

    /// <summary>The pointer is where Cue has put it, so it says nothing about the owner. From any thread.</summary>
    public static bool Mine(int x, int y)
    {
        var at = Interlocked.Read(ref put);
        return at != long.MinValue && Math.Abs((int)(at >> 32) - x) <= 2 && Math.Abs((int)at - y) <= 2;
    }

    /// <summary>A place of Cue's, not of the owner's: see <see cref="Mine"/>.</summary>
    private static INPUT MoveTo(int x, int y)
    {
        Interlocked.Exchange(ref put, (long)x << 32 | (uint)y);
        return To(x, y);
    }

    private static INPUT To(int x, int y)
    {
        var (dx, dy) = Absolute(x, y, GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_YVIRTUALSCREEN), GetSystemMetrics(SM_CXVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));
        return Mouse(MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK, dx, dy);
    }

    public static (int X, int Y) Pointer => GetCursorPos(out var p) ? (p.X, p.Y) : (0, 0);

    /// <summary>With the mouse buttons swapped for a left-handed owner, Windows swaps Cue's events too.</summary>
    private static (uint Down, uint Up) Button(bool right) =>
        right != (GetSystemMetrics(SM_SWAPBUTTON) != 0) ? (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP) : (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP);

    /// <summary>The owner's pointer goes back to them, and what it rests on is their business again. Only ever a move.</summary>
    public static void Return(int x, int y)
    {
        try { SendNow([To(x, y)]); } catch (InputRefusedException) { }
        // Without a wait, and also when Windows took no input: it must never stay away.
        if (Pointer is var now && (Math.Abs(now.X - x) > 1 || Math.Abs(now.Y - y) > 1)) SetCursorPos(x, y);
        Interlocked.Exchange(ref put, long.MinValue);
    }

    /// <summary>A quick, smooth move of the real pointer, for a drag: apps see one only when it comes in small steps.</summary>
    public static void Glide(int x, int y, int ms, CancellationToken ct)
    {
        var (fromX, fromY) = Pointer;
        var far = Math.Sqrt(Math.Pow(x - fromX, 2) + Math.Pow(y - fromY, 2));
        if (far < 60) ms = Math.Min(ms, 50);
        var clock = Stopwatch.StartNew();
        while (ms > 0 && clock.ElapsedMilliseconds < ms)
        {
            var t = clock.Elapsed.TotalMilliseconds / ms;
            var done = 1 - Math.Pow(1 - t, 3);
            SendNow([MoveTo((int)Math.Round(fromX + (x - fromX) * done), (int)Math.Round(fromY + (y - fromY) * done))]);
            Hands.Pause(8, ct);
        }
        ct.ThrowIfCancellationRequested();
        SendNow([MoveTo(x, y)]);
        for (int n = 0; n < 10; n++)
        {
            var now = Pointer;
            if (Math.Abs(now.X - x) <= 1 && Math.Abs(now.Y - y) <= 1) return;
            Hands.Pause(2, ct);
        }
        SetCursorPos(x, y);
    }

    /// <summary>
    /// Presses at the place given and puts the pointer back where the owner has it, all in one packet: a hand on the mouse cannot pull the click away,
    /// and the pointer is gone for less than a picture of the screen takes.
    /// </summary>
    /// <param name="count">With two the pointer rests there for a moment first: on a slow server a WPF window made nothing of a double click whose pointer had left at once.</param>
    /// <param name="held">Ctrl or Shift, down around the click. It goes down and up in this same packet, so nothing that stops Cue in between can leave it down.</param>
    public static void Click(int x, int y, int count, bool right, ushort held = 0)
    {
        var (down, up) = Button(right);
        var home = Pointer;
        var list = new List<INPUT> { MoveTo(x, y) };
        for (int n = 0; n < count; n++) { list.Add(Mouse(down)); list.Add(Mouse(up)); }
        if (held != 0) { list.Insert(0, Press(held, false)); list.Add(Press(held, true)); }
        if (count == 1) list.Add(To(home.X, home.Y));
        Guard?.Invoke(Under(x, y));
        try
        {
            Send(list);
            if (count > 1) { Thread.Sleep(Twice); Return(home.X, home.Y); }
        }
        catch (InputRefusedException)
        {
            // Windows may have taken the first part of it: neither the key nor the button may stay down, nor the pointer away.
            try { SendNow(held == 0 ? [Mouse(up)] : [Mouse(up), Press(held, true)]); } catch (InputRefusedException) { }
            Return(home.X, home.Y);
            throw;
        }
        Interlocked.Exchange(ref put, long.MinValue);
    }

    /// <summary>Two pictures of the screen.</summary>
    private static readonly TimeSpan Twice = TimeSpan.FromMilliseconds(35);

    public static void Hold(int x, int y) { Guard?.Invoke(Under(x, y)); Send([MoveTo(x, y), Mouse(Button(false).Down)]); }
    public static void LetGo() => Send([Mouse(Button(false).Up)]);

    /// <summary>A program turns what it last saw the pointer over, so it has to have seen it: measured with WPF, two milliseconds do.</summary>
    private static readonly TimeSpan Notice = TimeSpan.FromMilliseconds(3);

    /// <summary>Turns the wheel at a place, notch by notch, and puts the pointer back. One notch is 120. Positive scrolls down.</summary>
    public static void Wheel(int x, int y, int notches)
    {
        var home = Pointer;
        // Many notches at once are one long turn, or it would take too long.
        var turns = Math.Clamp(Math.Abs(notches), 1, 5);
        List<INPUT> list = [.. Enumerable.Range(0, turns).Select(n => Mouse(MOUSEEVENTF_WHEEL, data: -120 * (notches * (n + 1) / turns - notches * n / turns)))];
        Guard?.Invoke(Under(x, y));
        if (home == (x, y)) { Send(list); return; }
        try
        {
            Send([MoveTo(x, y)]);
            for (var clock = Stopwatch.StartNew(); clock.Elapsed < Notice;) Thread.SpinWait(50);
            // Back to where it was. If it is somewhere else altogether by now, then that is where the owner's pen or remote desktop has put it.
            var now = Pointer;
            var (toX, toY) = Math.Abs(now.X - x) <= 40 && Math.Abs(now.Y - y) <= 40 ? home : now;
            list.Add(To(toX, toY));
            Send(list);
        }
        catch (InputRefusedException) { Return(home.X, home.Y); throw; }
        Interlocked.Exchange(ref put, long.MinValue);
    }

    /// <summary>A key that changes what a click means is down right now, by the owner's hand.</summary>
    public static bool KeyHeld => Modifiers.Any(vk => (GetAsyncKeyState(vk) & 0x8000) != 0);
}

/// <summary>Brings a window of another app to the front.</summary>
internal static class Raise
{
    /// <summary>
    /// Windows lets only the app that had the last input do that. Tried in order: just asking; asking while Alt is held;
    /// sharing the front app's input for a moment, never with a hung app. Runs on a thread of its own, since a hung window
    /// can hold these calls up.
    /// </summary>
    public static bool To(nint hwnd, CancellationToken ct)
    {
        var work = Worker.Run("Cue raise", () => Try(hwnd));
        try { return work.Wait(1500, ct) && work.Result; }
        catch (AggregateException e) { Log.Error("raise", e.InnerException ?? e); return false; }
    }

    private static bool IsFront(nint hwnd)
    {
        // The switch takes a few milliseconds to show.
        for (int n = 0; n < 8; n++) { if (ScreenNative.GetForegroundWindow() == hwnd) return true; Thread.Sleep(10); }
        return false;
    }

    private static bool Try(nint hwnd)
    {
        if (!ScreenNative.IsWindow(hwnd)) return false;
        if (ScreenNative.IsIconic(hwnd)) ShowWindowAsync(hwnd, SW_RESTORE);
        if (ScreenNative.GetForegroundWindow() == hwnd) return true;
        if (SetForegroundWindow(hwnd) && IsFront(hwnd)) return true;
        Sender.WithAlt(() => SetForegroundWindow(hwnd));
        if (IsFront(hwnd)) return true;
        var front = ScreenNative.GetForegroundWindow();
        if (front == 0 || ScreenNative.IsHungAppWindow(front) || ScreenNative.IsHungAppWindow(hwnd)) return false;
        // A thread needs a message queue before it can share another's input.
        PeekMessageW(out _, 0, 0, 0, 0);
        var other = ScreenNative.GetWindowThreadProcessId(front, out _);
        var me = ScreenNative.GetCurrentThreadId();
        var joined = other != 0 && other != me && AttachThreadInput(me, other, true);
        try { BringWindowToTop(hwnd); SetForegroundWindow(hwnd); }
        finally { if (joined) AttachThreadInput(me, other, false); }
        return IsFront(hwnd);
    }
}
