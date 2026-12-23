using System.Diagnostics;
using System.Runtime.InteropServices;
using Cue.Core;
using Cue.Core.Scenes;
using static Cue.App.Staging.StagingNative;

namespace Cue.App.Staging;

internal enum Moved { Yes, NotResponding, NotAllowed, Gone }

/// <summary>
/// Moves windows smoothly. One thread moves all of them, once per picture of the display, so a whole scene glides
/// together. The size is set once at the start: resizing on every step would make heavy apps redraw all the way.
/// Every request is posted, so a hung window costs only its own move.
/// </summary>
internal sealed class Glider : IDisposable
{
    private const double GlideMs = 260;
    private const uint Quiet = SWP_NOZORDER | SWP_NOOWNERZORDER | SWP_NOACTIVATE | SWP_ASYNC;

    private sealed class Move(nint hwnd, double fromX, double fromY, double toX, double toY)
    {
        public nint Hwnd { get; } = hwnd;
        public double FromX { get; } = fromX;
        public double FromY { get; } = fromY;
        public double ToX { get; } = toX;
        public double ToY { get; } = toY;
        public long Start { get; } = Stopwatch.GetTimestamp();
        public (int X, int Y)? Asked { get; set; }
        public int Skipped { get; set; }
        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly Lock gate = new();
    private readonly List<Move> moves = [];
    private bool running, disposed;

    /// <summary>Brings the visible frame of a window to 'frame', out of a minimised or maximised state if it has to.</summary>
    public async Task<Moved> ToAsync(nint hwnd, int pid, Box frame, Box work, bool instant, CancellationToken ct)
    {
        if (!Desk.Alive(hwnd, pid)) return Moved.Gone;
        if (OutOfReach(pid)) return Moved.NotAllowed;
        if (IsIconic(hwnd) || IsZoomed(hwnd))
        {
            if (!await RestoreAsync(hwnd, ct)) return Moved.NotResponding;
        }
        // Some windows have one size, such as a small tool or a dialog. They go to the middle of their place.
        var now = Desk.ToBox(Frame(hwnd));
        if ((GetWindowLongPtr(hwnd, GWL_STYLE) & WS_THICKFRAME) == 0) frame = SlotMath.Inside(new Box(frame.MidX - now.W / 2, frame.MidY - now.H / 2, now.W, now.H), work);
        if (Near(now, frame, 1)) return Moved.Yes;

        // From outside the screen there is nothing to see, only a window that arrives late.
        if (!Desk.Screens().Any(screen => screen.Bounds.Hits(now))) instant = true;
        var outer = Outer(hwnd, frame);
        if (!instant && (Math.Abs(now.X - frame.X) > 2 || Math.Abs(now.Y - frame.Y) > 2) && Desk.ToBox(Rect(hwnd)) is var old)
        {
            if (Math.Abs(old.W - outer.W) > 1 || Math.Abs(old.H - outer.H) > 1)
            {
                if (!SetWindowPos(hwnd, 0, 0, 0, (int)outer.W, (int)outer.H, Quiet | SWP_NOMOVE) && Marshal.GetLastWin32Error() == 5) return Moved.NotAllowed;
            }
            var move = new Move(hwnd, old.X, old.Y, outer.X, outer.Y);
            Add(move);
            using var stop = ct.Register(() => { lock (gate) moves.Remove(move); move.Done.TrySetCanceled(ct); });
            // The thread could be held up by the display driver; the last step below puts the window in place anyway.
            try { await move.Done.Task.WaitAsync(TimeSpan.FromMilliseconds(GlideMs * 4), ct); }
            catch (TimeoutException) { lock (gate) moves.Remove(move); }
        }
        return await SettleAsync(hwnd, pid, frame, work, ct);
    }

    /// <summary>
    /// Sets the final place and looks whether it holds. Another monitor's scale changes the size and the invisible border
    /// on the way, new windows sometimes put themselves where they were last time, and a busy app (Word while it starts)
    /// does what it is asked only seconds later. So this goes by what is on the screen, not by what was asked.
    /// </summary>
    private static async Task<Moved> SettleAsync(nint hwnd, int pid, Box frame, Box work, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        Box last = default;
        var refused = 0;
        while (clock.Elapsed < Patience)
        {
            if (!Desk.Alive(hwnd, pid)) return Moved.Gone;
            if (IsHungAppWindow(hwnd)) return Moved.NotResponding;
            // The owner, or a later scene, put it away in the meantime.
            if (IsIconic(hwnd)) return Moved.Yes;
            var o = Outer(hwnd, frame);
            if (!SetWindowPos(hwnd, 0, (int)o.X, (int)o.Y, (int)o.W, (int)o.H, Quiet) && Marshal.GetLastWin32Error() == 5) return Moved.NotAllowed;
            var now = await ArriveAsync(hwnd, frame, ct);
            if (Near(now, frame, 2))
            {
                // Still there a moment later, with the border of the monitor it is on now.
                await Task.Delay(30, ct);
                if (Near(Desk.ToBox(Frame(hwnd)), frame, 2)) return Moved.Yes;
                continue;
            }
            // Not there because it has not got round to it: that says nothing about whether it wants to.
            if (!await AnswersAsync(hwnd, ct)) { await Task.Delay(60, ct); continue; }
            // It answers, and still has another size: Spotify, Clock and others have a smallest one. Keep all of it on the screen.
            if (Near(now, last, 1) && ++refused >= 2)
            {
                var fits = SlotMath.Inside(now, work);
                if (Near(fits, now, 2)) return Moved.Yes;
                if (refused >= 5) return now.Hits(work) ? Moved.Yes : Moved.NotResponding;
                frame = fits;
            }
            last = now;
        }
        return Near(Desk.ToBox(Frame(hwnd)), frame, 4) ? Moved.Yes : Moved.NotResponding;
    }

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    /// <summary>Waits a moment for the window to come to the place, and gives where it is then.</summary>
    private static async Task<Box> ArriveAsync(nint hwnd, Box frame, CancellationToken ct)
    {
        Box now = default;
        for (int n = 0; n < 10; n++)
        {
            await Task.Delay(12, ct);
            if (Near(now = Desk.ToBox(Frame(hwnd)), frame, 2)) break;
        }
        return now;
    }

    /// <summary>The app takes messages right now.</summary>
    private static Task<bool> AnswersAsync(nint hwnd, CancellationToken ct) => Task.Run(() => SendMessageTimeoutW(hwnd, 0, 0, null, SMTO_ABORTIFHUNG, 150, out _) != 0, ct);

    private static async Task<bool> RestoreAsync(nint hwnd, CancellationToken ct)
    {
        var p = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (GetWindowPlacement(hwnd, ref p))
        {
            // Without activating it: the owner may be typing somewhere else.
            p.flags = WPF_ASYNCWINDOWPLACEMENT;
            p.showCmd = SW_SHOWNOACTIVATE;
            SetWindowPlacement(hwnd, ref p);
        }
        else ShowWindowAsync(hwnd, SW_SHOWNOACTIVATE);
        for (int n = 0; n < 80; n++)
        {
            if (!IsIconic(hwnd) && !IsZoomed(hwnd)) return true;
            await Task.Delay(15, ct);
            // A window that was maximised before it was minimised comes back maximised, and needs a second push.
            if (n % 14 == 7) ShowWindowAsync(hwnd, IsZoomed(hwnd) ? SW_RESTORE : SW_SHOWNOACTIVATE);
        }
        return !IsIconic(hwnd) && !IsZoomed(hwnd);
    }

    private static RECT Rect(nint hwnd) => GetWindowRect(hwnd, out var r) ? r : default;

    /// <summary>The rectangle to ask for so that the visible frame ends up at 'frame'.</summary>
    private static Box Outer(nint hwnd, Box frame)
    {
        RECT all = Rect(hwnd), seen = Frame(hwnd);
        int l = seen.Left - all.Left, t = seen.Top - all.Top, r = all.Right - seen.Right, b = all.Bottom - seen.Bottom;
        // In the middle of a restore the two can disagree wildly; no border is that wide.
        static int Sane(int v) => v is < 0 or > 40 ? 0 : v;
        l = Sane(l); t = Sane(t); r = Sane(r); b = Sane(b);
        return new Box(frame.X - l, frame.Y - t, frame.W + l + r, frame.H + t + b);
    }

    internal static bool Near(Box a, Box b, double px) => Math.Abs(a.X - b.X) <= px && Math.Abs(a.Y - b.Y) <= px && Math.Abs(a.Right - b.Right) <= px && Math.Abs(a.Bottom - b.Bottom) <= px;

    private void Add(Move move)
    {
        lock (gate)
        {
            if (disposed) { move.Done.TrySetResult(); return; }
            foreach (var old in moves.Where(m => m.Hwnd == move.Hwnd).ToList()) { moves.Remove(old); old.Done.TrySetResult(); }
            moves.Add(move);
            if (running) return;
            running = true;
            new Thread(Run) { IsBackground = true, Name = "Cue glide", Priority = ThreadPriority.AboveNormal }.Start();
        }
    }

    private void Run()
    {
        while (true)
        {
            Move[] all;
            lock (gate)
            {
                if (moves.Count == 0) { running = false; return; }
                all = [.. moves];
            }
            var now = Stopwatch.GetTimestamp();
            foreach (var m in all)
            {
                try { if (Step(m, now)) { lock (gate) moves.Remove(m); m.Done.TrySetResult(); } }
                catch (Exception e) { Log.Error("scenes glide", e); lock (gate) moves.Remove(m); m.Done.TrySetResult(); }
            }
            // Wait for the next picture. Without composition that returns at once, so sleep a frame instead.
            var before = Stopwatch.GetTimestamp();
            if (DwmFlush() != 0 || Stopwatch.GetElapsedTime(before).TotalMilliseconds < 0.5) Thread.Sleep(12);
        }
    }

    /// <summary>One step of one window. True when it has arrived.</summary>
    private static bool Step(Move m, long now)
    {
        var t = Math.Clamp(Stopwatch.GetElapsedTime(m.Start, now).TotalMilliseconds / GlideMs, 0, 1);
        // An app that has not even done the last step gets no new one, or the steps would queue up and play too late.
        if (t < 1 && m.Asked is { } asked && m.Skipped < 6 && GetWindowRect(m.Hwnd, out var at) && (at.Left != asked.X || at.Top != asked.Y)) { m.Skipped++; return false; }
        m.Skipped = 0;
        var eased = 1 - Math.Pow(1 - t, 3);
        var (x, y) = ((int)Math.Round(m.FromX + (m.ToX - m.FromX) * eased), (int)Math.Round(m.FromY + (m.ToY - m.FromY) * eased));
        if (m.Asked != (x, y)) SetWindowPos(m.Hwnd, 0, x, y, 0, 0, Quiet | SWP_NOSIZE);
        m.Asked = (x, y);
        return t >= 1;
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            foreach (var m in moves) m.Done.TrySetResult();
            moves.Clear();
        }
    }
}
