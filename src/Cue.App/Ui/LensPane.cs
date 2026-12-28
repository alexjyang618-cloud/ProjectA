using System.Numerics;
using System.Windows;
using Cue.Core.Look;
using Windows.UI.Composition;

namespace Cue.App.Ui;

/// <summary>
/// A pane of glass as Windows' compositor blends it: a shadow, the blurred screen, an even tint, and a thin line inside its edge; all of
/// it moves as one. While it drops or leaves it also carries a finished picture of its words, because what WPF draws comes some frames later.
/// Only for the thread of <see cref="Lens"/>. Sizes are in pixels.
/// </summary>
internal sealed class LensPane
{
    private readonly Compositor compositor;
    private readonly LensNative.Easel easel;
    private readonly ContainerVisual all, body;
    private readonly SpriteVisual shade, behind, tint, words;
    private readonly ShapeVisual lines;
    private readonly CompositionPathGeometry edge, rim, hair;
    private readonly CompositionSpriteShape rimLine, hairLine;
    private readonly CompositionNineGridBrush stretch;
    private LensNative.Canvas? shadow, text;
    private Palette? dressed;
    private double scale;
    private (double Wide, double High, double Corner) shape;
    private Vector2 place;
    private int lasts;                      // so many frames the picture of the words stays yet

    public Drop Drop { get; } = StageView.TextDrop();
    /// <summary>It is there to be seen, wherever it hangs.</summary>
    public bool On { get; private set; }

    public LensPane(Compositor compositor, LensNative.Easel easel, ContainerVisual into)
    {
        (this.compositor, this.easel) = (compositor, easel);
        (all, body, lines) = (compositor.CreateContainerVisual(), compositor.CreateContainerVisual(), compositor.CreateShapeVisual());
        (shade, behind, tint, words) = (compositor.CreateSpriteVisual(), compositor.CreateSpriteVisual(), compositor.CreateSpriteVisual(), compositor.CreateSpriteVisual());
        (edge, rim, hair) = (compositor.CreatePathGeometry(), compositor.CreatePathGeometry(), compositor.CreatePathGeometry());
        body.Clip = compositor.CreateGeometricClip(edge);
        behind.RelativeSizeAdjustment = tint.RelativeSizeAdjustment = Vector2.One;
        body.Children.InsertAtTop(behind);
        body.Children.InsertAtTop(tint);
        (rimLine, hairLine) = (compositor.CreateSpriteShape(rim), compositor.CreateSpriteShape(hair));
        lines.Shapes.Add(hairLine);
        lines.Shapes.Add(rimLine);
        stretch = compositor.CreateNineGridBrush();
        shade.Brush = stretch;
        foreach (var one in new Visual[] { shade, body, lines, words }) all.Children.InsertAtTop(one);
        all.IsVisible = false;
        into.Children.InsertAtTop(all);
    }

    /// <summary>The colours of its glass.</summary>
    /// <param name="screen">The screen behind the window, blurred.</param>
    public void Dress(Palette now, CompositionBrush screen)
    {
        if (now == dressed) return;
        dressed = now;
        behind.Brush = screen;
        static Windows.UI.Color To(System.Windows.Media.Color c) => Windows.UI.Color.FromArgb(c.A, c.R, c.G, c.B);
        tint.Brush = compositor.CreateColorBrush(To(now.Glass));
        rimLine.StrokeBrush = compositor.CreateColorBrush(To(now.GlassRim.Color));
        hairLine.StrokeBrush = compositor.CreateColorBrush(To(now.GlassEdge.Color));
        shape = default;
        Shade();
    }

    /// <summary>Where it hangs when it is at rest, and its size. Empty: it is gone.</summary>
    public void Put(Rect at, double corner, double opacity, double scale)
    {
        On = !at.IsEmpty && at is { Width: > 2, Height: > 2 } && opacity > 0 && dressed is not null;
        all.IsVisible = On;
        if (!On) return;
        all.Opacity = (float)opacity;
        if (this.scale != scale) { this.scale = scale; shape = default; Shade(); }
        place = new((float)(at.X * scale), (float)(at.Y * scale));
        Hang();
        double wide = at.Width * scale, high = at.Height * scale;
        if (shape == (wide, high, corner)) return;
        shape = (wide, high, corner);

        // The lines lie half a pixel inside the edge and half a one outside, and need some room around them.
        const float room = 4;
        var size = new Vector2((float)wide, (float)high);
        (all.Size, body.Size, lines.Size, lines.Offset) = (size, size, size + new Vector2(2 * room), new(-room, -room, 0));
        double r = corner * scale, line = Math.Max(1, Math.Round(scale));
        edge.Path = Line(0, 0, wide, high, r);
        rim.Path = Line(room + line / 2, room + line / 2, wide - line, high - line, r - line / 2);
        hair.Path = Line(room - line / 2, room - line / 2, wide + line, high + line, r + line / 2);
        rimLine.StrokeThickness = hairLine.StrokeThickness = (float)line;
        var around = (float)(GlassShade.Room * scale);
        (shade.Offset, shade.Size) = (new(-around, -around, 0), size + new Vector2(2 * around));
    }

    private static CompositionPath Line(double x, double y, double wide, double high, double corner)
    {
        Span<(double X, double Y)> points = stackalloc (double, double)[GlassLine.Points];
        var (sx, sy) = GlassLine.Of(x, y, wide, high, corner, points);
        Span<Vector2> line = stackalloc Vector2[GlassLine.Points];
        for (var i = 0; i < line.Length; i++) line[i] = new((float)points[i].X, (float)points[i].Y);
        return LensNative.Path(new((float)sx, (float)sy), line);
    }

    private void Shade()
    {
        if (dressed is not { } now || !(scale > 0)) return;
        int wide = GlassShade.Wide(scale), border = GlassShade.Border(scale);
        var pixels = new byte[wide * wide * 4];
        GlassShade.Paint(pixels, scale, now.Dark, now.GlassShade);
        shadow?.Dispose();
        shadow = easel.Make(wide, wide);
        shadow.Put(pixels);
        var picture = compositor.CreateSurfaceBrush(shadow.Surface);
        picture.Stretch = CompositionStretch.Fill;
        stretch.Source = picture;
        stretch.SetInsets(border);
    }

    /// <summary>It carries this picture of its words from now on, laid over its upper left corner.</summary>
    public void Carry(byte[] pixels, int wide, int high)
    {
        text?.Dispose();
        text = easel.Make(wide, high);
        text.Put(pixels);
        var picture = compositor.CreateSurfaceBrush(text.Surface);
        picture.Stretch = CompositionStretch.None;
        (words.Brush, words.Size, words.IsVisible) = (picture, new(wide, high), true);
        lasts = 0;
    }

    /// <summary>WPF shows the words again. Its picture takes some frames to come, and until then this one stays.</summary>
    public void Release() { if (text is not null && lasts == 0) lasts = 5; }

    /// <summary>One frame. True while it moves or has something to finish.</summary>
    public bool Step(double dt)
    {
        var moves = Drop.Step(dt);
        Hang();
        if (lasts <= 0) return moves;
        if (--lasts == 0) Forget();
        return true;
    }

    public void Forget()
    {
        lasts = 0;
        words.IsVisible = false;
        words.Brush = null;
        text?.Dispose();
        text = null;
    }

    private void Hang()
    {
        // On its way by parts of a pixel, at rest on whole ones.
        var now = Drop.Moving ? Drop.Value * scale : Math.Round(Drop.Value * scale);
        var to = new Vector3(place.X, place.Y + (float)now, 0);
        if (to != hung) all.Offset = hung = to;
    }

    private Vector3 hung = new(float.NaN);
}
