using System.Collections.Concurrent;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Cue.Core;
using Cue.Core.Sight;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Screen;

/// <summary>
/// Takes pictures of the screen, for Claude and for telling whether the screen still moves.
///
/// The picture is what the owner sees: the composed desktop, menus and pop-ups included, so a place in it is a place to
/// click. (Windows.Graphics.Capture would draw a yellow frame around the window, leave out its menus and take longer to
/// start.) When Windows refuses that copy, the window draws itself through PrintWindow. It also does when a job stays in it and another program's
/// window lies over it: the owner is working in that one, and nothing of it may get into a picture.
/// </summary>
internal static class Camera
{
    public const int Longest = 1280;
    private const long Quality = 70;

    /// <summary>32-bit pixels in memory that GDI can draw into.</summary>
    private sealed class Canvas : IDisposable
    {
        public readonly nint Dc;
        public readonly nint Bits;
        public readonly int W, H;
        private readonly nint bitmap, old;

        public Canvas(int w, int h)
        {
            W = w; H = h;
            var info = new BITMAPINFOHEADER { biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            Dc = CreateCompatibleDC(0);
            bitmap = CreateDIBSection(Dc, ref info, 0, out Bits, 0, 0);
            if (Dc == 0 || bitmap == 0) { Dispose(); throw new OutOfMemoryException(); }
            old = SelectObject(Dc, bitmap);
        }

        public unsafe Span<uint> Pixels => new((void*)Bits, W * H);

        public void Dispose()
        {
            if (old != 0) SelectObject(Dc, old);
            if (bitmap != 0) DeleteObject(bitmap);
            if (Dc != 0) DeleteDC(Dc);
        }
    }

    /// <summary>Copies a part of the desktop. False when Windows refuses, for example while the screen is locked.</summary>
    private static bool Copy(Canvas to, Box area)
    {
        var screen = GetDC(0);
        if (screen == 0) return false;
        try { return BitBlt(to.Dc, 0, 0, to.W, to.H, screen, (int)area.X, (int)area.Y, SRCCOPY) && GdiFlush(); }
        finally { ReleaseDC(0, screen); }
    }

    private static Box Whole(Box b)
    {
        var x = Math.Floor(b.X);
        var y = Math.Floor(b.Y);
        return new Box(x, y, Math.Ceiling(b.Right) - x, Math.Ceiling(b.Bottom) - y);
    }

    private static bool OneColour(Canvas c)
    {
        var p = c.Pixels;
        var first = p[0] & 0xFFFFFF;
        for (int i = 0; i < p.Length; i += 97) if ((p[i] & 0xFFFFFF) != first) return false;
        return true;
    }

    // ---- a picture for Claude --------------------------------------------------------------------------------------

    /// <param name="hwnd">The window to fall back on when the desktop cannot be copied; 0 for none.</param>
    /// <param name="hidden">Places to paint over: windows that must never be in a picture.</param>
    /// <param name="popups">Its open menus, for when it has to draw itself.</param>
    public static Picture? Take(Box wanted, nint hwnd, IReadOnlyList<Box> hidden, bool whole, IReadOnlyList<nint>? popups = null)
    {
        var area = Whole(Choose.Meet(wanted, VirtualDesktop));
        if (area.W < 8 || area.H < 8) return null;
        using var canvas = new Canvas((int)area.W, (int)area.H);
        if (!Grab(canvas, area, hwnd, hidden, whole, popups)) return null;

        var scale = Math.Min(1, Longest / Math.Max(area.W, area.H));
        int w = Math.Max(1, (int)Math.Round(area.W * scale)), h = Math.Max(1, (int)Math.Round(area.H * scale));
        if (w == canvas.W && h == canvas.H) return new Picture(Jpeg(canvas), w, h, area, whole);
        using var smaller = new Canvas(w, h);
        return Stretch(canvas, smaller) ? new Picture(Jpeg(smaller), w, h, area, whole) : null;
    }

    /// <summary>The plain pixels, only for text recognition on this PC. Print: equal for equal pictures.</summary>
    public sealed record Pixels(byte[] Bgra, int W, int H, Box Area, ulong Print);

    /// <summary>Small letters are read better when they are larger, but a big window would take too long.</summary>
    private const double Larger = 1.5, MostPixels = 4_000_000;

    /// <summary>A picture for text recognition. It is never encoded, kept or sent.</summary>
    public static Pixels? Raw(Box wanted, nint hwnd, IReadOnlyList<Box> hidden)
    {
        var area = Whole(Choose.Meet(wanted, VirtualDesktop));
        if (area.W < 8 || area.H < 8) return null;
        using var canvas = new Canvas((int)area.W, (int)area.H);
        if (!Grab(canvas, area, hwnd, hidden, false)) return null;
        var print = 14695981039346656037UL;
        foreach (var p in canvas.Pixels) print = (print ^ (p & 0xFFFFFF)) * 1099511628211UL;
        var scale = Math.Clamp(Math.Sqrt(MostPixels / (area.W * area.H)), 1, ScaleOf(hwnd) >= Larger ? 1 : Larger);
        if (scale < 1.05) return new(Opaque(canvas), canvas.W, canvas.H, area, print);
        using var larger = new Canvas((int)Math.Round(area.W * scale), (int)Math.Round(area.H * scale));
        return Stretch(canvas, larger) ? new(Opaque(larger), larger.W, larger.H, area, print) : null;
    }

    /// <summary>
    /// The pixels of a small place as they are on the screen, to find the shape of a control in them: 0x00RRGGBB, row by row. Null when Windows
    /// refuses, or when a window of Cue lies over it that cannot be left out. It is never encoded, kept or sent.
    /// </summary>
    public static (uint[] Pixels, int W, int H, Box Area)? Crop(Box wanted)
    {
        var area = Whole(Choose.Meet(wanted, VirtualDesktop));
        if (area.W < 8 || area.H < 8 || area.W * area.H > MostPixels) return null;
        using var canvas = new Canvas((int)area.W, (int)area.H);
        using var gone = new WithoutUs();
        if (gone.Stayed.Any(b => b.Hits(area)) || !Copy(canvas, area)) return null;
        var pixels = new uint[canvas.W * canvas.H];
        var from = canvas.Pixels;
        for (var i = 0; i < pixels.Length; i++) pixels[i] = from[i] & 0xFFFFFF;
        return (pixels, canvas.W, canvas.H, area);
    }

    /// <summary>GDI leaves the fourth byte empty, which others read as "nothing to see here".</summary>
    private static byte[] Opaque(Canvas c)
    {
        var bytes = new byte[c.W * c.H * 4];
        var to = MemoryMarshal.Cast<byte, uint>(bytes.AsSpan());
        var from = c.Pixels;
        for (int i = 0; i < from.Length; i++) to[i] = from[i] | 0xFF000000;
        return bytes;
    }

    private static bool Stretch(Canvas from, Canvas to)
    {
        SetStretchBltMode(to.Dc, HALFTONE);
        SetBrushOrgEx(to.Dc, 0, 0, 0);
        return StretchBlt(to.Dc, 0, 0, to.W, to.H, from.Dc, 0, 0, from.W, from.H, SRCCOPY) && GdiFlush();
    }

    /// <summary>A job stays in this window and another program's window lies over this part of it, so it has to draw itself.</summary>
    public static bool Alone(nint hwnd, Box part) => hwnd != 0 && Workplace.On && AppWindow.Overlaid(hwnd, part);

    /// <summary>The window as it draws itself, with its menus, whatever lies over it. False when it does not.</summary>
    private static bool Drawn(Canvas canvas, Box area, nint hwnd, IReadOnlyList<nint>? popups)
    {
        if (!Answers(hwnd, 200)) return false;
        // Its frame starts at the window rectangle, border included.
        bool One(nint window)
        {
            GetWindowRect(window, out var r);
            var full = ToBox(r);
            using var own = new Canvas(Math.Max(1, (int)full.W), Math.Max(1, (int)full.H));
            if (!PrintWindow(window, own.Dc, PW_RENDERFULLCONTENT) || !GdiFlush() || OneColour(own)) return false;
            // A canvas only takes what lies on it.
            return BitBlt(canvas.Dc, (int)(full.X - area.X), (int)(full.Y - area.Y), own.W, own.H, own.Dc, 0, 0, SRCCOPY) && GdiFlush();
        }
        if (!One(hwnd)) return false;
        foreach (var popup in popups ?? []) One(popup);
        return true;
    }

    /// <summary>What the owner sees there, without Cue and with the hidden places painted over.</summary>
    private static bool Grab(Canvas canvas, Box area, nint hwnd, IReadOnlyList<Box> hidden, bool whole, IReadOnlyList<nint>? popups = null)
    {
        var painted = hidden.ToList();
        if (!whole && Alone(hwnd, area))
        {
            // No picture is better than one of the owner's own window.
            if (!Drawn(canvas, area, hwnd, popups)) return false;
            foreach (var box in painted) Paint(canvas, area, box);
            return true;
        }
        bool copied, covered;
        using (var gone = new WithoutUs())
        {
            copied = Copy(canvas, area);
            // Claude must not read Cue's own words back. A small window is painted over; under a big one the app has to draw itself.
            var small = gone.Stayed.Where(b => Choose.Overlap(b, area) is > 0 and var o && o < 0.25 * Choose.Area(area)).ToList();
            covered = gone.Stayed.Count(b => b.Hits(area)) > small.Count;
            painted.AddRange(small);
        }
        if ((!copied || covered || OneColour(canvas)) && hwnd != 0 && !whole) copied |= Drawn(canvas, area, hwnd, popups);
        if (!copied) return false;
        foreach (var box in painted) Paint(canvas, area, box);
        return true;
    }

    private static void Paint(Canvas canvas, Box area, Box box)
    {
        var m = Choose.Meet(Whole(box), area);
        if (m.Empty) return;
        int x = (int)(m.X - area.X), y = (int)(m.Y - area.Y), w = (int)m.W, h = (int)m.H;
        var p = canvas.Pixels;
        for (int row = y; row < y + h; row++) p.Slice(row * canvas.W + x, w).Fill(0x808080);
    }

    private static byte[] Jpeg(Canvas c)
    {
        using var bitmap = new System.Drawing.Bitmap(c.W, c.H, c.W * 4, PixelFormat.Format32bppRgb, c.Bits);
        using var options = new EncoderParameters(1);
        options.Param[0] = new EncoderParameter(Encoder.Quality, Quality);
        using var stream = new MemoryStream(200_000);
        bitmap.Save(stream, ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == ImageFormat.Jpeg.Guid), options);
        return stream.ToArray();
    }

    /// <summary>
    /// Leaves Cue's own windows out of every copy of the screen for as long as one of these lives. The owner sees no
    /// change. A window that Windows does not leave out is in <see cref="Stayed"/>.
    /// </summary>
    public sealed class WithoutUs : IDisposable
    {
        private static readonly Lock Gate = new();
        private static readonly Dictionary<nint, uint> Changed = [];
        private static int users;
        private static readonly ConcurrentDictionary<nint, IReadOnlyList<Box>> Parts = [];

        /// <summary>Where a window of Cue draws, in pixels of the screen, when it is much larger than that. For any thread.</summary>
        public static void Covers(nint hwnd, IReadOnlyList<Box> parts) => Parts[hwnd] = parts;

        /// <summary>
        /// A window of Cue comes up and says whether copies of the screen may have it. When somebody is copying without Cue just now, one that may
        /// be in them has to wait until that is over: a window that became visible in the middle of it was taken for a change of the app below.
        /// </summary>
        /// <returns>True when Windows really leaves it out from now on.</returns>
        public static bool Say(nint hwnd, bool hide)
        {
            lock (Gate)
            {
                if (hide)
                {
                    // Its own wish now, which the end of a copy must not undo.
                    Changed.Remove(hwnd);
                    return SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE) && GetWindowDisplayAffinity(hwnd, out var now) && now == WDA_EXCLUDEFROMCAPTURE;
                }
                if (users == 0) SetWindowDisplayAffinity(hwnd, 0);
                else if (Changed.ContainsKey(hwnd) || SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)) Changed[hwnd] = 0;
                return false;
            }
        }

        /// <summary>
        /// What of Cue could be in a copy that is taken now. Nothing, as the owner has it: there its windows are left out from before they are first
        /// shown. One that is left out only for this moment is not trusted where it says what it draws, and one that is not left out at all counts whole.
        /// </summary>
        internal static List<Box> Showing()
        {
            var places = new List<Box>();
            lock (Gate)
                foreach (var (hwnd, box) in AppWindow.Ours())
                {
                    var left = GetWindowDisplayAffinity(hwnd, out var now) && now == WDA_EXCLUDEFROMCAPTURE;
                    var says = Parts.TryGetValue(hwnd, out var parts);
                    if (left && !(says && Changed.ContainsKey(hwnd))) continue;
                    if (says) places.AddRange(parts!); else places.Add(box);
                }
            return places;
        }

        public List<Box> Stayed { get; } = [];

        public WithoutUs()
        {
            var fresh = false;
            lock (Gate)
            {
                users++;
                foreach (var (hwnd, box) in AppWindow.Ours())
                {
                    if (!GetWindowDisplayAffinity(hwnd, out var was)) was = 0;
                    if (was == WDA_EXCLUDEFROMCAPTURE) continue;
                    if (SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)) { Changed.TryAdd(hwnd, was); fresh = true; } else Stayed.Add(box);
                }
            }
            // The next frame is drawn without them.
            if (fresh) { DwmFlush(); DwmFlush(); }
        }

        public void Dispose()
        {
            lock (Gate)
            {
                if (--users > 0) return;
                foreach (var (hwnd, was) in Changed) SetWindowDisplayAffinity(hwnd, was);
                Changed.Clear();
            }
        }
    }

    // ---- does it still move ----------------------------------------------------------------------------------------

    public const int Columns = ScreenPrint.Columns, Rows = ScreenPrint.Rows;

    /// <summary>
    /// A number for each of 640 parts of the area. Two prints differ exactly where something changed on screen. Call it
    /// inside a <see cref="WithoutUs"/>, since Cue's overlay moves all the time. What Cue draws is no change, also where it could not be left out
    /// in time. Null when the screen cannot be copied.
    /// </summary>
    /// <param name="ours">Windows of Cue that could not be left out. They count as nothing, unless they cover most of the area.</param>
    /// <param name="hwnd">The window that is looked at. What the owner does in another one that lies over it is no change of this one.</param>
    public static uint[]? Print(Box wanted, IReadOnlyList<Box> ours, nint hwnd = 0, IReadOnlyList<nint>? popups = null)
    {
        var area = Whole(Choose.Meet(wanted, VirtualDesktop));
        if (area.W < 64 || area.H < 40) return null;
        try
        {
            using var canvas = new Canvas((int)area.W, (int)area.H);
            // A copy is fast, and what lies over a part of it counts as nothing. Only what is covered for the most part has to draw itself: that takes
            // some programs a quarter of a second, and settling looks many times.
            var over = hwnd != 0 && Workplace.On ? AppWindow.Over(hwnd, area) : [];
            var draws = over.Sum(Choose.Area) > 0.4 * Choose.Area(area);
            // Before and after: a window may come up while the copy is taken.
            var us = draws ? [] : WithoutUs.Showing();
            if (!(draws ? Drawn(canvas, area, hwnd, popups) : Copy(canvas, area))) return null;
            if (!draws) us.AddRange(WithoutUs.Showing());
            var cells = ScreenPrint.Of(canvas.Pixels, canvas.W, canvas.H);
            ScreenPrint.Blank(cells, area, ours.Concat(draws ? [] : over).Concat(us));
            return cells;
        }
        catch (OutOfMemoryException) { return null; }
    }
}
