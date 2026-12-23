using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cue.Core.Look;

namespace Cue.App.Ui;

/// <summary>
/// The orb: a dark disc with 240 dots that rearrange themselves, and around it a ring that shows progress or the time that is
/// left. It keeps no clock of its own: whoever owns it calls <see cref="Step"/>. It has no automation peer, so a screen reader
/// does not meet it; the words beside it say the same.
/// </summary>
internal sealed class Orb : FrameworkElement
{
    /// <summary>Room for the ring on every side of the disc.</summary>
    public const double Collar = 8;
    private const double RingOff = 4.5, RingLine = 2.5, RingFade = 0.22;
    private static readonly SolidColorBrush Track = Palette.Solid(Color.FromArgb(0x29, 0x11, 0x22, 0x44)), TrackOnDark = Palette.Solid(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));

    private readonly double size;
    private readonly OrbField dots = new();
    // The dots are painted into this, in the pixels of the monitor. WPF shows what is in it without drawing the orb again.
    private WriteableBitmap? sheet;
    private byte[] pixels = [];
    private double sheetScale;
    private Color dotColour;
    private Glide share = new(0, 0.1);
    private double? ring;
    private double shown, drawnShare, drawnShown;
    private bool trouble, changed;

    /// <param name="size">Across the disc, without the ring.</param>
    public Orb(double size = 60)
    {
        this.size = size;
        Width = Height = size + 2 * Collar;
        IsHitTestVisible = false;
        // One pixel of the sheet is one pixel of the monitor. Anything smoother would only blur it.
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    public OrbLook Look { get => dots.Look; set { dots.Set(value); ShowCalmly(); } }
    /// <summary>How loud, 0 to 1. Only <see cref="OrbLook.Listening"/> shows it.</summary>
    public double Level { get => dots.Level; set { dots.Level = value; ShowCalmly(); } }

    /// <summary>0 to 1 around the orb, or null for no ring.</summary>
    public double? Ring
    {
        get => ring;
        set
        {
            var to = value is { } v ? double.IsFinite(v) ? Ease.Clamp(v) : 0 : (double?)null;
            if (to == ring) return;
            ring = to;
            if (to is { } part) { if (shown == 0) share.Jump(part); else share.Target = part; }     // a new ring does not start with the old share
            if (Calm) LandRing();
        }
    }

    /// <summary>Red.</summary>
    public bool Trouble { get => trouble; set { if (trouble == value) return; trouble = changed = true; trouble = value; InvalidateVisual(); } }

    /// <summary>Nothing travels (reduced motion): a new look, the ring and the level show at once.</summary>
    public bool Calm
    {
        get => dots.Calm;
        set { if (dots.Calm == value) return; dots.Calm = value; if (value) LandRing(); ShowCalmly(); }
    }

    /// <summary>How far the ring has come, 0 to 1. What lies under the ring goes with it.</summary>
    internal double Collared => Ease.Between(0, 1, shown);

    /// <summary>For pictures: pixels per unit, where WPF does not know them.</summary>
    internal double? Sharpness { get; set { if (field == value) return; field = value; InvalidateVisual(); } }

    /// <summary>For the checks: how often the dots were painted.</summary>
    internal int Pictures { get; private set; }

    /// <summary>One frame of dt seconds. True while the picture changes.</summary>
    public bool Step(double dt)
    {
        var moves = dots.Step(dt * 1000);
        if (moves) PaintDots();
        moves |= changed;
        changed = false;
        if (!(dt > 0)) return moves;
        dt = Math.Min(dt, 0.1);

        double to = ring is null ? 0 : 1, was = shown;
        shown = to > shown ? Math.Min(to, shown + dt / RingFade) : Math.Max(to, shown - dt / RingFade);
        var turns = share.Step(dt, 0.0005) || shown != was;
        // Drawing the ring means drawing the orb, so not for less than a tenth of a pixel. The ends are exact.
        var off = Math.Abs(share.Value - drawnShare) * Math.Tau * (size / 2 + RingOff) * Math.Max(1, sheetScale);
        if (shown != drawnShown || shown > 0 && (off > 0.1 || off > 0 && share.Value is 0 or 1)) InvalidateVisual();
        return moves || turns;
    }

    /// <summary>For pictures: as it is this many seconds after the look came, with nothing on its way.</summary>
    public void Settle(double seconds)
    {
        dots.Settle(seconds * 1000);
        PaintDots();
        LandRing();
    }

    /// <summary>Calm has no frames to wait for: what is new shows now.</summary>
    private void ShowCalmly()
    {
        if (!Calm || !dots.Step(0)) return;
        changed = true;
        PaintDots();
    }

    private void LandRing()
    {
        shown = ring is null ? 0 : 1;
        share.Jump(share.Target);
        changed = true;
        InvalidateVisual();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var now = Theme.Now;
        var scale = Sharpness ?? VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (!(scale > 0) || !double.IsFinite(scale)) scale = 1;
        var wide = (int)Math.Ceiling(size * scale - 0.001);
        if (sheet is null || sheet.PixelWidth != wide || sheetScale != scale || dotColour != now.OrbDots.Color)
        {
            if (sheet?.PixelWidth != wide || sheetScale != scale)
            {
                sheet = new(wide, wide, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null);
                pixels = new byte[wide * wide * 4];
            }
            (sheetScale, dotColour) = (scale, now.OrbDots.Color);
            PaintDots();
        }

        Point middle = new(ActualWidth / 2, ActualHeight / 2);
        var half = wide / scale / 2;
        // Wherever the orb stands, and while it drops: the sheet lies on whole pixels, and the disc moves over with it.
        dc.PushGuidelineSet(new([middle.X - half], [middle.Y - half]));
        // The light line is the rim of a larger disc below, so nothing shines through between the two.
        dc.DrawEllipse(now.OrbEdge, null, middle, size / 2 + 1, size / 2 + 1);
        dc.DrawEllipse(trouble ? now.OrbTrouble : now.Orb, null, middle, size / 2, size / 2);
        dc.DrawImage(sheet, new(middle.X - half, middle.Y - half, 2 * half, 2 * half));
        if (shown > 0) DrawRing(dc, now, middle, size / 2 + RingOff);
        dc.Pop();
        (drawnShare, drawnShown) = (share.Value, shown);
    }

    private void DrawRing(DrawingContext dc, Palette now, Point middle, double r)
    {
        dc.PushOpacity(Collared);
        dc.DrawEllipse(null, new(now.HighContrast ? now.OrbEdge : now.Dark ? TrackOnDark : Track, RingLine), middle, r, r);
        var pen = new Pen(now.Dark ? now.Ink : trouble ? now.OrbTrouble : now.Orb, RingLine) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (share.Value > 0.9995) dc.DrawEllipse(null, pen, middle, r, r);
        else if (share.Value > 0.0005)
        {
            var (sin, cos) = Math.SinCos(share.Value * Math.Tau);
            var arc = new StreamGeometry();
            using (var g = arc.Open())
            {
                g.BeginFigure(new(middle.X, middle.Y - r), false, false);
                g.ArcTo(new(middle.X + sin * r, middle.Y - cos * r), new(r, r), 0, share.Value > 0.5, SweepDirection.Clockwise, true, false);
            }
            arc.Freeze();
            dc.DrawGeometry(null, pen, arc);
        }
        dc.Pop();
    }

    private void PaintDots()
    {
        if (sheet is null) return;
        var (wide, c) = (sheet.PixelWidth, dotColour);
        OrbPaint.Dots(dots.Dots, pixels, wide, wide, wide * 4, sheetScale * size / 60, (uint)(c.A << 24 | c.R << 16 | c.G << 8 | c.B));
        sheet.WritePixels(new(0, 0, wide, wide), pixels, wide * 4, 0);
        Pictures++;
    }
}
