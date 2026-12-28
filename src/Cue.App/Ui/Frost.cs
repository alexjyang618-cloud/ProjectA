using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Cue.Core;
using static Cue.App.Ui.UiNative;

namespace Cue.App.Ui;

/// <summary>
/// What is behind the overlay, blurred, for the glass, where Windows does not do that itself (<see cref="Lens"/>): on Windows 10,
/// without a graphics card, over a remote connection, and while Windows saves energy.
/// WPF cannot blur what other programs show, so this takes a picture of the small piece of screen behind it some times a second, makes
/// it tiny, blurs that and hands it over; drawn large again it looks like frosted glass. Cue's own windows are left out of every
/// screenshot, or the glass would show itself. Where Windows cannot do that, one picture is taken before the overlay comes up, and kept.
/// The pictures stay in memory, are written over by the next one, and go nowhere.
/// </summary>
internal sealed class Frost : IDisposable
{
    /// <summary>The blur, as the standard deviation that CSS means by it, in units.</summary>
    private const double Blur = 26;
    private const int Lively = 66, Still = 220, Tired = 400, Rare = 1500;        // ms between two pictures

    private readonly Dispatcher ui;
    private readonly object gate = new();
    private readonly AutoResetEvent wake = new(false);
    private Thread? worker;
    private RECT want;
    private double scale = 1;
    private bool on, gone, still = true, spares;
    private bool owed;        // owed: the next picture is handed over even if it looks like the last one

    public Frost(Dispatcher ui) => this.ui = ui;

    /// <summary>For the checks: how often the screen was read. While something moves on it, each time costs a frame.</summary>
    internal static int Reads => Volatile.Read(ref reads);
    private static int reads;

    /// <summary>The blurred picture, or null while there is none.</summary>
    public BitmapSource? Picture { get; private set; }
    /// <summary>The piece of screen it shows, in pixels.</summary>
    public RECT Where { get; private set; }
    /// <summary>There is a new picture. On the UI thread.</summary>
    public event Action? Changed;

    /// <summary>Keeps this piece of the screen in the glass until <see cref="Rest"/>. Only when Cue's windows are left out of screenshots.</summary>
    /// <param name="still">Nothing of the overlay moves. While it does, one picture has to do: reading the screen would cost it frames.</param>
    /// <param name="spare">The orb turns. Each look at the screen costs Windows one of its frames (measured), so there are few.</param>
    public void Watch(RECT place, double scale, bool still = true, bool spare = false)
    {
        lock (gate)
        {
            spares = spare;
            var goOn = still && !this.still;
            this.still = still;
            if (gone || on && Same(place, want) && scale == this.scale) { if (goOn) wake.Set(); return; }
            owed |= !on;
            (want, this.scale, on) = (place, scale, true);
            worker ??= Begin();
        }
        wake.Set();
    }

    /// <summary>One picture now, on this thread, before the overlay is on the screen.</summary>
    public void Once(RECT place, double scale)
    {
        lock (gate) (on, this.scale) = (false, scale);
        using var camera = new Camera();
        (Picture, Where) = camera.Take(place, scale) is { } p ? (p.Picture, p.Where) : (null, default);
    }

    /// <summary>For pictures: this ground as it looks through the glass.</summary>
    internal static BitmapSource? Of(BitmapSource ground, double scale) { using var camera = new Camera(); return camera.Of(ground, scale); }

    /// <summary>The overlay is gone. The last picture is thrown away.</summary>
    public void Rest()
    {
        lock (gate) on = false;
        Picture = null;
        wake.Set();         // it may be waiting for something to come to rest, and must not keep its picture until then
    }

    private Thread Begin()
    {
        var t = new Thread(Work) { IsBackground = true, Name = "Cue glass", Priority = ThreadPriority.BelowNormal };
        t.Start();
        return t;
    }

    private void Work()
    {
        using var camera = new Camera();
        var (same, failed) = (0, 0);
        var given = false;
        while (true)
        {
            RECT place;
            double units;
            lock (gate)
            {
                if (gone) return;
                (place, units) = (want, scale);
                if (!on) place = default;
                else if (owed) { camera.Forget(); (owed, given) = (false, false); }
                if (on && given && !still) units = 0;
            }
            if (units == 0) { wake.WaitOne(); continue; }
            if (place.Width <= 0) { camera.Forget(); same = failed = 0; wake.WaitOne(); continue; }
            var began = Environment.TickCount64;
            try
            {
                if (camera.Take(place, units) is { } p)
                {
                    failed = 0;
                    given = true;
                    same = p.New ? 0 : same + 1;
                    if (p.New) ui.BeginInvoke(DispatcherPriority.Render, () => Hand(p.Picture, p.Where));
                }
                else if (++failed == 1) Log.Info("glass", $"the screen could not be read ({Marshal.GetLastWin32Error()})");
            }
            catch (Exception e) { if (++failed == 1) Log.Error("glass", e); }
            // A screen that stands still, or one that is slow to read, is looked at less often.
            var took = Environment.TickCount64 - began;
            wake.WaitOne(Volatile.Read(ref spares) ? Rare : (int)Math.Min(Tired, Math.Max(took * 5, failed > 0 ? Tired : same > 4 ? Still : Lively)));
        }
    }

    private void Hand(BitmapSource picture, RECT where)
    {
        lock (gate) if (!on) return;        // it came after the overlay went
        (Picture, Where) = (picture, where);
        Changed?.Invoke();
    }

    public void Dispose()
    {
        lock (gate) (gone, on) = (true, false);
        wake.Set();
    }

    private static bool Same(RECT a, RECT b) => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    /// <summary>Takes the pictures and blurs them. Used by one thread.</summary>
    private sealed class Camera : IDisposable
    {
        private nint dc, bitmap, before, bits;
        private int wide, high;
        private int[] small = [], swap = [], last = [];
        private bool known;             // there is a last picture, and it was of the place below
        private RECT was;
        private bool wasDark;
        private byte[] pixels = [];

        /// <summary>The place with some of what is around it, since a blur brings in the neighbours. Null when the screen cannot be read.</summary>
        public unsafe (BitmapSource Picture, RECT Where, bool New)? Take(RECT place, double scale)
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            var middle = new POINT { X = (place.Left + place.Right) / 2, Y = (place.Top + place.Bottom) / 2 };
            if (!GetMonitorInfoW(MonitorFromPoint(middle, MONITOR_DEFAULTTONEAREST), ref info)) return null;
            var around = (int)(1.6 * Blur * scale);
            var m = info.rcMonitor;
            var r = new RECT { Left = Math.Max(m.Left, place.Left - around), Top = Math.Max(m.Top, place.Top - around), Right = Math.Min(m.Right, place.Right + around), Bottom = Math.Min(m.Bottom, place.Bottom + around) };
            // One small pixel is this many of the screen. A blur of 4 small pixels hides that they are few.
            var cell = Math.Max(1, (int)Math.Round(Blur * scale / 4));
            int w = r.Width / cell, h = r.Height / cell;
            if (w < 2 || h < 2 || !Room(w * cell, h * cell)) return null;
            (r.Right, r.Bottom) = (r.Left + w * cell, r.Top + h * cell);
            var screen = GetDC(0);
            if (screen == 0) return null;
            bool ok;
            Interlocked.Increment(ref reads);
            try { ok = BitBlt(dc, 0, 0, w * cell, h * cell, screen, r.Left, r.Top, SRCCOPY); GdiFlush(); }
            finally { ReleaseDC(0, screen); }
            return ok ? Frosted(r, w, h, cell, scale) : null;
        }

        /// <summary>For pictures: a ground that is no screen.</summary>
        public unsafe BitmapSource? Of(BitmapSource ground, double scale)
        {
            var cell = Math.Max(1, (int)Math.Round(Blur * scale / 4));
            int w = ground.PixelWidth / cell, h = ground.PixelHeight / cell;
            if (w < 2 || h < 2 || !Room(w * cell, h * cell)) return null;
            new FormatConvertedBitmap(ground, PixelFormats.Bgr32, null, 0).CopyPixels(new(0, 0, w * cell, h * cell), bits, wide * high * 4, wide * 4);
            return Frosted(new() { Right = w * cell, Bottom = h * cell }, w, h, cell, scale).Picture;
        }

        /// <summary>What was read, made tiny, blurred, and toned as Windows' own glass is.</summary>
        private unsafe (BitmapSource Picture, RECT Where, bool New) Frosted(RECT r, int w, int h, int cell, double scale)
        {
            var n = w * h * 3;
            if (small.Length != n) (small, swap, last, pixels, known) = (new int[n], new int[n], new int[n], new byte[w * h * 4], false);
            Shrink((byte*)bits, w, h, cell);
            // Three box blurs in a row are as good as a Gaussian one.
            var radius = Math.Max(1, (int)Math.Round((Math.Sqrt(4 * Math.Pow(Blur * scale / cell, 2) + 1) - 1) / 2));
            for (var i = 0; i < 3; i++) { Along(small, swap, w, h, 3, w * 3, radius); Along(swap, small, h, w, w * 3, 3, radius); }

            var differs = !known || !Same(r, was);
            (known, was) = (true, r);
            for (var i = 0; i < n && !differs; i++) if (Math.Abs(small[i] - last[i]) > 256) { differs = true; break; }
            var dark = Theme.Now.Dark;
            differs |= dark != wasDark;
            wasDark = dark;
            if (differs) small.CopyTo(last, 0);
            for (int i = 0, o = 0; i < n; i += 3, o += 4)
            {
                var (red, green, blue) = Core.Look.GlassTone.Of(small[i + 2] / 65280.0, small[i + 1] / 65280.0, small[i] / 65280.0, dark);
                (pixels[o], pixels[o + 1], pixels[o + 2], pixels[o + 3]) = (Byte(blue), Byte(green), Byte(red), 255);
            }
            var picture = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, w * 4);
            picture.Freeze();
            return (picture, r, differs);
        }

        private static byte Byte(double v) => (byte)(v * 255 + 0.5);

        /// <summary>The average of each cell, times 256. Of a large cell every other pixel is enough.</summary>
        private unsafe void Shrink(byte* from, int w, int h, int cell)
        {
            var step = cell >= 6 ? 2 : 1;
            var count = (cell + step - 1) / step;
            for (int y = 0, o = 0; y < h; y++)
                for (var x = 0; x < w; x++, o += 3)
                {
                    int b = 0, g = 0, r = 0;
                    for (var v = 0; v < cell; v += step)
                    {
                        var p = from + ((long)(y * cell + v) * wide + x * cell) * 4;
                        for (var u = 0; u < cell; u += step, p += 4 * step) { b += p[0]; g += p[1]; r += p[2]; }
                    }
                    var all = count * count;
                    small[o] = (b << 8) / all; small[o + 1] = (g << 8) / all; small[o + 2] = (r << 8) / all;
                }
        }

        /// <summary>The average over 2 × radius + 1 neighbours along each line. The edge goes on for ever.</summary>
        private static void Along(int[] from, int[] to, int length, int lines, int next, int line, int radius)
        {
            var many = 2 * radius + 1;
            for (var l = 0; l < lines; l++)
                for (var c = 0; c < 3; c++)
                {
                    int start = l * line + c, end = start + (length - 1) * next;
                    long sum = 0;
                    for (var i = -radius; i <= radius; i++) sum += from[start + Math.Clamp(i, 0, length - 1) * next];
                    for (var i = 0; i < length; i++)
                    {
                        to[start + i * next] = (int)(sum / many);
                        sum += from[Math.Min(end, start + (i + radius + 1) * next)] - from[Math.Max(start, start + (i - radius) * next)];
                    }
                }
        }

        private bool Room(int w, int h)
        {
            if (bitmap != 0 && w <= wide && h <= high) return true;
            Free();
            dc = CreateCompatibleDC(0);
            if (dc == 0) return false;
            var head = new BITMAPINFOHEADER { biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            bitmap = CreateDIBSection(dc, ref head, 0, out bits, 0, 0);
            if (bitmap == 0) { Free(); return false; }
            before = SelectObject(dc, bitmap);
            (wide, high) = (w, h);
            return true;
        }

        /// <summary>Nothing of the screen is kept while the overlay is away.</summary>
        public void Forget() { Free(); (small, swap, last, pixels, known) = ([], [], [], [], false); }

        private void Free()
        {
            if (before != 0) SelectObject(dc, before);
            if (bitmap != 0) DeleteObject(bitmap);
            if (dc != 0) DeleteDC(dc);
            (dc, bitmap, before, bits, wide, high) = (0, 0, 0, 0, 0, 0);
        }

        public void Dispose() => Free();
    }
}
