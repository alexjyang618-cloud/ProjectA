using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Cue.Core;

namespace Cue.App.Ui;

/// <summary>
/// The numbers as a picture: small pills in Cue's blue with a white edge and white figures. All of them are one drawing, made once when they come and
/// then only faded and moved together. It knows nothing of windows and controls (<see cref="Numbers"/> does).
/// </summary>
internal sealed class NumbersView : FrameworkElement
{
    /// <summary>Of the height of a badge: the size of its figures, and how round it is.</summary>
    private const double Letter = 0.6, Round = 0.32;
    /// <summary>The fade, in seconds.</summary>
    private const double In = 0.12;

    private readonly DrawingVisual body = new();
    private readonly VisualCollection all;
    private double shown;

    private static readonly Lazy<GlyphTypeface?> Face = new(() => Of(Theme.Text) ?? Of(new("Segoe UI")));
    private static GlyphTypeface? Of(FontFamily family) => new Typeface(family, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal).TryGetGlyphTypeface(out var face) ? face : null;

    public NumbersView()
    {
        // First, because WPF asks for the children as soon as a property of the view is set.
        all = new(this) { body };
        IsHitTestVisible = false;
        body.Opacity = 0;
    }

    // WPF may ask before the constructor has come to its first line.
    protected override int VisualChildrenCount => all?.Count ?? 0;
    protected override Visual GetVisualChild(int index) => all[index];

    /// <param name="corner">The upper left corner of this view on the screen, in pixels.</param>
    /// <param name="pixel">Pixels to a unit of this view.</param>
    public void Draw(IReadOnlyList<(int N, Box Badge)> marks, (double X, double Y) corner, double pixel)
    {
        var (blue, white, dark) = Theme.Now is { HighContrast: true } hc ? (hc.Ink, hc.Paper, null) : (Palette.Light.Accent, Brushes.White, Shade);
        using var dc = body.RenderOpen();
        foreach (var (n, at) in marks)
        {
            // The badge is whole pixels, and so are its lines: they stay sharp at every scale.
            var line = Math.Max(1, Math.Round(at.H / 20, MidpointRounding.AwayFromZero));
            Rect In(double by) => new((at.X - corner.X + by) / pixel, (at.Y - corner.Y + by) / pixel, (at.W - 2 * by) / pixel, (at.H - 2 * by) / pixel);
            void Pill(Brush fill, double by) { var r = Math.Max(0, at.H * Round - by) / pixel; dc.DrawRoundedRectangle(fill, null, In(by), r, r); }
            // On a white page the white edge is not seen, so a breath of shade outside it says where the badge ends.
            if (dark is not null) Pill(dark, -line);
            Pill(white, 0);
            Pill(blue, line);
            Figures(dc, n, at, corner, white, pixel);
        }
    }

    private static readonly SolidColorBrush Shade = Palette.Solid(Color.FromArgb(0x30, 0x0B, 0x1A, 0x33));

    /// <summary>
    /// Each figure stands in the middle of a room of its own, all of one width, so 11 is as wide as 88. The height goes by the figures themselves:
    /// the box of a line of text has more room above them than below.
    /// </summary>
    private static void Figures(DrawingContext dc, int n, Box at, (double X, double Y) corner, Brush ink, double pixel)
    {
        var text = n.ToString(CultureInfo.InvariantCulture);
        if (Face.Value is not { } face) return;
        var size = at.H * Letter;
        var wide = size * Tabular(face);
        var x = at.X - corner.X + (at.W - wide * text.Length) / 2;
        // The foot of the figures on a whole pixel.
        var foot = at.Y - corner.Y + Math.Round((at.H + size * face.CapsHeight) / 2, MidpointRounding.AwayFromZero);
        foreach (var c in text)
        {
            var glyph = face.CharacterToGlyphMap[c];
            var own = (face.AdvanceWidths[glyph] - face.LeftSideBearings[glyph] - face.RightSideBearings[glyph]) * size;
            // By its ink, because a 1 has more air on one side than on the other.
            var from = x + (wide - own) / 2 - face.LeftSideBearings[glyph] * size;
            dc.DrawGlyphRun(ink, new GlyphRun(face, 0, false, size / pixel, (float)pixel, [glyph], new(from / pixel, foot / pixel), [face.AdvanceWidths[glyph] * size / pixel], null, null, null, null, null, null));
            x += wide;
        }
    }

    public void Clear() { using (body.RenderOpen()) { } }

    private static double Tabular(GlyphTypeface face) => Enumerable.Range('0', 10).Max(c => face.AdvanceWidths[face.CharacterToGlyphMap[c]]);

    /// <summary>They begin to come, or are there at once.</summary>
    public void Come(bool at) => body.Opacity = Ease.Out(shown = at ? 1 : 0);

    /// <summary>True while they are still coming.</summary>
    public bool Step(double dt)
    {
        shown = Math.Min(1, shown + dt / In);
        body.Opacity = Ease.Out(shown);
        return shown < 1;
    }
}
