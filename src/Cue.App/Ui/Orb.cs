using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cue.Core.Look;

namespace Cue.App.Ui;

/// <summary>
/// The orb inside a WPF window: a <see cref="Bead"/> on a sheet of pixels. The settings, the welcome window and every picture show this
/// one; the overlay too where Windows cannot blend its glass (<see cref="Lens"/>). It keeps no clock of its own: whoever owns it calls
/// <see cref="Step"/>. It has no automation peer, so a screen reader does not meet it; the words beside it say the same.
/// </summary>
internal sealed class Orb : FrameworkElement
{
    /// <summary>Room for the ring on every side of the bead.</summary>
    public const double Collar = OrbBody.Ringed - OrbBody.Pane;

    private readonly double size;
    private readonly Bead bead = new();
    // The orb is painted into this, in the pixels of the monitor. WPF shows what is in it without drawing the element again.
    private WriteableBitmap? sheet;
    private double sheetScale, drawnRing;
    private ImageSource? behind;
    private Rect seen;

    /// <param name="size">Across the bead, without the ring.</param>
    public Orb(double size = 60)
    {
        this.size = size;
        Width = Height = size + 2 * Collar;
        IsHitTestVisible = false;
        // One pixel of the sheet is one pixel of the monitor. Anything smoother would only blur it.
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    public OrbLook Look { get => bead.Look; set { bead.Look = value; ShowCalmly(); } }
    /// <summary>How loud, 0 to 1. Only <see cref="OrbLook.Listening"/> shows it.</summary>
    public double Level { get => bead.Level; set { bead.Level = value; ShowCalmly(); } }
    /// <summary>0 to 1 around the orb, or null for no ring.</summary>
    public double? Ring { get => bead.Ring; set { bead.Ring = value; ShowCalmly(); } }
    /// <summary>Red.</summary>
    public bool Trouble { get => bead.Trouble; set { bead.Trouble = value; ShowCalmly(); } }
    /// <summary>Nothing travels (reduced motion): a new look, the ring and the level show at once.</summary>
    public bool Calm { get => bead.Calm; set { bead.Calm = value; ShowCalmly(); } }
    /// <summary>How far the ring has come, 0 to 1. What lies under the ring goes with it.</summary>
    internal double Collared => bead.Collared;

    /// <summary>For pictures: pixels per unit, where WPF does not know them.</summary>
    internal double? Sharpness { get; set { if (field == value) return; field = value; InvalidateVisual(); } }
    /// <summary>For the checks: how often it was painted.</summary>
    internal int Pictures => bead.Pictures;

    /// <summary>What is behind it, blurred, and where that lies in this element's units. Null: it is not see-through.</summary>
    public void Show(ImageSource? picture, Rect place)
    {
        if (picture == behind && place == seen) return;
        (behind, seen) = (picture, place);
        InvalidateVisual();
    }

    /// <summary>One frame of dt seconds. True while the picture changes.</summary>
    public bool Step(double dt)
    {
        var moves = bead.Step(dt);
        if (moves) Paint();
        return moves;
    }

    /// <summary>For pictures: as it is this many seconds after the look came, with nothing on its way.</summary>
    public void Settle(double seconds)
    {
        bead.Settle(seconds);
        Paint();
        InvalidateVisual();
    }

    /// <summary>Calm has no frames to wait for: what is new shows now.</summary>
    private void ShowCalmly() { if (Calm) Paint(); }

    private bool Clear => behind is not null && seen.Width > 0 && !Theme.Now.HighContrast;

    private void Paint()
    {
        if (sheet is null || !(sheetScale > 0)) return;
        var now = Theme.Now;
        var (usual, bad) = Clear ? (now.Bead.Clear, now.BeadTrouble.Clear) : (now.Bead, now.BeadTrouble);
        if (!bead.Stale(sheetScale * size / 60, usual, bad)) return;
        var pixels = bead.Paint(sheetScale * size / 60, usual, bad);
        if (sheet.PixelWidth != bead.Wide) { InvalidateVisual(); return; }
        sheet.WritePixels(new(0, 0, bead.Wide, bead.Wide), pixels, bead.Wide * 4, 0);
        // The blurred picture under the ring's glass comes and goes with it, and only OnRender draws that.
        if (Clear && drawnRing != Collared) InvalidateVisual();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var scale = Sharpness ?? VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (!(scale > 0) || !double.IsFinite(scale)) scale = 1;
        var wide = 2 * (int)Math.Ceiling(OrbBody.Half * (scale * size / 60));
        if (sheet is null || sheet.PixelWidth != wide || sheetScale != scale) (sheet, sheetScale) = (new(wide, wide, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null), scale);
        Paint();

        double half = wide / scale / 2, unit = size / 60;
        Point middle = new(ActualWidth / 2, ActualHeight / 2);
        // Wherever the orb stands, and while it drops: the sheet lies on whole pixels.
        dc.PushGuidelineSet(new([middle.X - half], [middle.Y - half]));
        if (Clear)
        {
            var ground = new ImageBrush(behind) { ViewportUnits = BrushMappingMode.Absolute, Viewport = seen, Stretch = Stretch.Fill, TileMode = TileMode.FlipXY };
            RenderOptions.SetBitmapScalingMode(ground, BitmapScalingMode.Linear);
            ground.Freeze();
            if (Collared > 0) { dc.PushOpacity(Collared); dc.DrawEllipse(ground, null, middle, OrbBody.Ringed * unit, OrbBody.Ringed * unit); dc.Pop(); }
            dc.DrawEllipse(ground, null, middle, OrbBody.Pane * unit, OrbBody.Pane * unit);
        }
        drawnRing = Collared;
        dc.DrawImage(sheet, new(middle.X - half, middle.Y - half, 2 * half, 2 * half));
        dc.Pop();
    }
}
