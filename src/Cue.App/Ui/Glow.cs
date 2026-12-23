using System.Runtime.InteropServices;
using System.Windows.Threading;
using Cue.Core;
using static Cue.App.Ui.UiNative;

namespace Cue.App.Ui;

/// <summary>
/// The faint light blue glow on the border of the screen while Cue works. Four narrow windows, one on each edge, that Windows
/// itself blends over the desktop: their pictures are made once for a screen, and coming and going only changes one number.
/// The pointer goes through them, and they are left out of screenshots.
/// </summary>
internal sealed class Glow(Dispatcher ui) : IDisposable
{
    private const string Class = "CueGlow";
    private const double Reach = 84, Coming = 0.7;       // units, seconds
    private delegate nint WndProc(nint hwnd, uint message, nint w, nint l);
    private static readonly WndProc Proc = DefWindowProcW;      // kept, or it would be collected while Windows still calls it
    private static bool registered;

    private readonly nint[] edges = new nint[4];
    private Area? drawn;                // the screen the pictures were made for
    private Area where;
    private double share;               // 0 dark, 1 there; the way there is eased
    private bool on, seen, still, drawing, failed;
    private byte shown;
    private nint above;                 // the overlay: the light stays behind it

    /// <summary>It can be seen, or is about to be.</summary>
    public bool Up => on || seen;
    /// <summary>The pictures are there and it came up: frames are needed.</summary>
    public event Action? Began;

    /// <summary>It comes up on this screen, as soon as its pictures are there.</summary>
    /// <param name="under">The window that it stays behind.</param>
    public void Come(Area screen, bool calm, nint under)
    {
        above = under;
        if (failed || Theme.Now.HighContrast) return;
        if (seen && !Same(screen, where)) Hide();
        (on, where, still) = (true, screen, calm);
        if (seen) { if (calm) { share = 1; Fade(); } return; }
        if (drawn is { } d && Same(d, screen)) Show(); else Prepare(screen);
    }

    /// <summary>Right behind the overlay, above whatever came up since.</summary>
    public void Raise() { if (seen) foreach (var e in edges) SetWindowPos(e, above != 0 ? above : HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE); }

    public void Go(bool calm)
    {
        on = false;
        if (calm) Hide();
    }

    /// <summary>Makes the pictures for a screen, away from the UI thread: on a large screen that takes some frames.</summary>
    public void Prepare(Area screen)
    {
        if (failed || drawing || drawn is { } d && Same(d, screen) || !Windows()) return;
        (drawing, drawn) = (true, null);
        Task.Run(() =>
        {
            var ok = false;
            try { ok = Draw(screen); } catch (Exception e) { Log.Error("glow", e); }
            ui.BeginInvoke(() =>
            {
                drawing = false;
                if (failed) return;                                             // closed meanwhile
                if (!ok) { Log.Info("glow", "it could not be drawn"); Dispose(); return; }
                (drawn, shown) = (screen, 0);
                if (on && !seen) { if (Same(where, screen)) Show(); else Prepare(where); }
            });
        });
    }

    private void Show()
    {
        foreach (var e in edges) { UiNative.Hide(e, Stage.HideFromCapture); ShowWindow(e, SW_SHOWNA); }
        seen = true;
        Raise();
        if (still) { share = 1; Fade(); }
        Began?.Invoke();
    }

    /// <summary>One frame. True while it comes or goes.</summary>
    public bool Step(double dt)
    {
        if (!seen) return false;
        if (share == (on ? 1 : 0)) { if (!on) Hide(); return false; }
        share = Math.Clamp(share + (on ? dt : -dt) / Coming, 0, 1);
        if (share <= 0) { Hide(); return false; }
        Fade();
        return true;
    }

    /// <summary>The screens changed: what was drawn may not fit any more.</summary>
    public void Forget() { Hide(); drawn = null; on = false; }

    /// <summary>For the checks: how strong it is, and where its windows are.</summary>
    internal string State => $"{share:0.00} of the light at strength {shown}, " + string.Join(" ", edges.Select(e => { GetWindowRect(e, out var r); return $"[{r.Left},{r.Top} {r.Width}x{r.Height}]"; }));

    private void Hide()
    {
        share = 0;
        if (!seen) return;
        seen = false;
        Fade();
        foreach (var e in edges) ShowWindow(e, SW_HIDE);
    }

    private void Fade()
    {
        var alpha = (byte)Math.Round(255 * Ease.Between(0, 1, share));
        if (alpha == shown) return;
        shown = alpha;
        var blend = new BLENDFUNCTION { SourceConstantAlpha = alpha, AlphaFormat = 1 };
        foreach (var e in edges) FadeLayeredWindow(e, 0, 0, 0, 0, 0, 0, ref blend, ULW_ALPHA);
    }

    private static bool Same(Area a, Area b) => a.Whole.Left == b.Whole.Left && a.Whole.Top == b.Whole.Top && a.Whole.Right == b.Whole.Right && a.Whole.Bottom == b.Whole.Bottom && a.Scale == b.Scale;

    // ---- the pictures ----

    private bool Windows()
    {
        if (!registered)
        {
            var c = new WNDCLASSEXW { cbSize = Marshal.SizeOf<WNDCLASSEXW>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc), hInstance = GetModuleHandleW(null), lpszClassName = Class };
            registered = RegisterClassExW(ref c) != 0;
        }
        for (var i = 0; i < 4; i++)
            if (edges[i] == 0)
                edges[i] = CreateWindowExW((uint)(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST), Class, "", unchecked((uint)WS_POPUP), 0, 0, 1, 1, 0, 0, GetModuleHandleW(null), 0);
        if (!edges.Contains(0)) return true;
        Log.Info("glow", $"no window ({Marshal.GetLastWin32Error()})");
        Dispose();
        return false;
    }

    private bool Draw(Area screen)
    {
        var s = screen.Whole;
        int deep = Math.Min((int)Math.Ceiling(Reach * screen.Scale), Math.Min(s.Width, s.Height) / 2), tall = s.Height - 2 * deep;
        // How much of the light there is at each distance, for both layers: a wide one and a tight one, as drawn on the canvas.
        double[][] across = [Falls(s.Width, 32, 2, screen.Scale), Falls(s.Width, 7, 0, screen.Scale)], along = [Falls(s.Height, 32, 2, screen.Scale), Falls(s.Height, 7, 0, screen.Scale)];
        (int X, int Y, int W, int H)[] places = [(0, 0, s.Width, deep), (0, s.Height - deep, s.Width, deep), (0, deep, deep, tall), (s.Width - deep, deep, deep, tall)];
        var ok = true;
        for (var i = 0; i < 4; i++)
        {
            var (x, y, w, h) = places[i];
            if (w > 0 && h > 0) ok &= Paint(edges[i], s.Left + x, s.Top + y, w, h, x, y, across, along);
        }
        return ok;
    }

    /// <summary>For each pixel of a line: how much of a blurred box, drawn in by <paramref name="inset"/>, covers it.</summary>
    private static double[] Falls(int length, double soft, double inset, double scale)
    {
        var f = new double[length];
        // The S-curve that is within 1% of the Gaussian integral.
        double Under(double z) => 1 / (1 + Math.Exp(-1.702 * z));
        for (var i = 0; i < length; i++)
        {
            double a = (i + 0.5) / scale, b = length / scale - a;
            f[i] = Math.Max(0, Under((a - inset) / soft) + Under((b - inset) / soft) - 1);
        }
        return f;
    }

    private static unsafe bool Paint(nint hwnd, int left, int top, int w, int h, int fromX, int fromY, double[][] across, double[][] along)
    {
        var dc = CreateCompatibleDC(0);
        var head = new BITMAPINFOHEADER { biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        var bitmap = CreateDIBSection(dc, ref head, 0, out var bits, 0, 0);
        if (dc == 0 || bitmap == 0) { if (dc != 0) DeleteDC(dc); return false; }
        var before = SelectObject(dc, bitmap);
        try
        {
            var p = (uint*)bits;
            Parallel.For(0, h, y =>
            {
                double wideY = along[0][fromY + y], tightY = along[1][fromY + y];
                var noise = (uint)(y * 7919 + 17);
                for (var x = 0; x < w; x++)
                {
                    double a = 0.30 * (1 - across[0][fromX + x] * wideY), b = 0.34 * (1 - across[1][fromX + x] * tightY), all = a + b * (1 - a);
                    // So faint a light has few steps, and they would show as lines. A little noise hides them.
                    noise = noise * 1664525 + 1013904223;
                    var alpha = all * 255 + (noise >> 24) / 256.0 - 0.5;
                    if (alpha < 0.5) { p[(long)y * w + x] = 0; continue; }
                    var k = alpha / 255;
                    // Between the two blues by their shares, and premultiplied as Windows wants it.
                    double part = b * (1 - a) / Math.Max(1e-9, all);
                    uint r = (uint)((120 + 30 * part) * k), g = (uint)((190 + 18 * part) * k), blue = (uint)(255 * k);
                    p[(long)y * w + x] = (uint)alpha << 24 | r << 16 | g << 8 | blue;
                }
            });
            var at = new POINT { X = left, Y = top };
            var size = new SIZE { Width = w, Height = h };
            var from = new POINT();
            var blend = new BLENDFUNCTION { SourceConstantAlpha = 0, AlphaFormat = 1 };
            return UpdateLayeredWindow(hwnd, 0, ref at, ref size, dc, ref from, 0, ref blend, ULW_ALPHA);
        }
        finally { SelectObject(dc, before); DeleteObject(bitmap); DeleteDC(dc); }
    }

    public void Dispose()
    {
        for (var i = 0; i < 4; i++) { if (edges[i] != 0) DestroyWindow(edges[i]); edges[i] = 0; }
        (seen, on, failed, drawn) = (false, false, true, null);
    }
}
