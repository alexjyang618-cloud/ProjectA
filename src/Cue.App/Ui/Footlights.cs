using System.Windows;
using System.Windows.Media;

namespace Cue.App.Ui;

internal enum Lamps
{
    /// <summary>All dark.</summary>
    Off,
    /// <summary>The voice: loud in the middle first, then running outwards.</summary>
    Voice,
    /// <summary>One soft spot that wanders along the row.</summary>
    Search,
    /// <summary>A chase that runs along the row: something is being done.</summary>
    Chase,
    /// <summary>Lit from the left up to Share.</summary>
    Fill,
    /// <summary>All lit; as Share falls from 1 to 0 they go out from the ends inwards.</summary>
    Steady,
    /// <summary>Steady, and breathing: Cue waits for the owner.</summary>
    Waiting,
    /// <summary>A few in the middle, red.</summary>
    Trouble,
}

/// <summary>
/// The row of lamps along the lower edge: Cue's one sign for listening, thinking, acting, time left and trouble. Each lamp
/// moves towards the brightness its mode asks for, fast up and slow down like a filament, so one state melts into the next.
/// </summary>
internal sealed class Footlights : FrameworkElement
{
    public const double Pitch = 14;
    private const int Shades = 48;
    private const double Hop = 0.026;   // seconds for the voice to run one lamp further out

    private readonly int count;
    private readonly double[] lit, red, heard;
    private readonly int[] drawn;       // the shades that are on the screen
    private double time, hop, breath;
    private Color gel = Palette.Night.Accent.Color;
    private SolidColorBrush[] dots = [], redDots = [];
    private Brush[] beams = [], redBeams = [];
    private bool plain;

    public Lamps Mode { get; set; }
    /// <summary>How loud, 0 to 1.</summary>
    public double Level { get; set; }
    public double Share { get; set; } = 1;
    /// <summary>Width that is in use, around the middle; lamps further out stay hidden.</summary>
    public double Span { get; set { if (value == field) return; field = value; InvalidateVisual(); } } = double.PositiveInfinity;
    /// <summary>How high the light reaches at full brightness.</summary>
    private const double Reach = 66;
    /// <summary>How bright a steady row is; a title card turns it up.</summary>
    public double Power { get; init; } = 1;
    /// <summary>Nothing travels or breathes (reduced motion). Level, progress and time still show.</summary>
    public bool Calm { get; set; }

    /// <param name="lamps">How many lamps; made odd, so one stands in the middle.</param>
    public Footlights(int lamps)
    {
        count = Math.Max(3, lamps | 1);
        lit = new double[count]; red = new double[count]; heard = new double[count / 2 + 1]; drawn = new int[count];
        Width = (count - 1) * Pitch + 8;
        Height = 98;
        IsHitTestVisible = false;
        Mix();
    }

    /// <summary>The colour of the light: a scene may bring its own. Very dark colours are lifted so the light still shows.</summary>
    public Color Gel
    {
        get => gel;
        set { if (value == gel) return; gel = value; Mix(); InvalidateVisual(); }
    }

    /// <summary>Makes the brushes for every shade once. A frame then only picks from them.</summary>
    private void Mix()
    {
        plain = Theme.Now.HighContrast;
        var lamp = plain ? Theme.Now.Accent.Color : gel;
        var trouble = Theme.Now.Trouble.Color;
        dots = Dots(lamp); redDots = Dots(trouble);
        beams = plain ? [] : Beams(lamp); redBeams = plain ? [] : Beams(trouble);
    }

    private SolidColorBrush[] Dots(Color c)
    {
        var dark = plain ? SystemColors.GrayTextColor : Color.FromRgb(0x3B, 0x43, 0x53);
        var hot = plain ? c : Blend(c, Colors.White, 0.55);
        return [.. Enumerable.Range(0, Shades + 1).Select(k =>
        {
            var b = (double)k / Shades;
            return Palette.Solid(b < 0.55 ? Blend(dark, c, b / 0.55) : Blend(c, hot, (b - 0.55) / 0.45));
        })];
    }

    private static Brush[] Beams(Color c) => [.. Enumerable.Range(0, Shades + 1).Select(k =>
    {
        var a = Math.Pow((double)k / Shades, 1.2) * 0.62;
        var brush = new RadialGradientBrush { Center = new(0.5, 1), GradientOrigin = new(0.5, 1), RadiusX = 0.5, RadiusY = 1 };
        // Bright right at the lamp and thin by the height of the text, so words above keep their contrast.
        foreach (var (at, part) in new[] { (0.0, 1.0), (0.09, 0.62), (0.2, 0.32), (0.35, 0.13), (0.6, 0.055), (0.85, 0.018), (1.0, 0.0) })
            brush.GradientStops.Add(new(Color.FromArgb((byte)Math.Round(255 * a * part), c.R, c.G, c.B), at));
        brush.Freeze();
        return (Brush)brush;
    })];

    public static Color Blend(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

    /// <summary>One frame. True while the picture changes.</summary>
    public bool Step(double dt)
    {
        time += dt;
        for (hop += dt; hop >= Hop; hop -= Hop)
        {
            Array.Copy(heard, 0, heard, 1, heard.Length - 1);
            heard[0] = Loud(Level);
        }
        breath = Calm ? 0 : Math.Sin(time * 1.9);
        var changed = false;
        for (var i = 0; i < count; i++)
        {
            var (warm, trouble) = Want(i);
            changed |= Towards(ref lit[i], warm, dt) | Towards(ref red[i], trouble, dt);
        }
        // A lamp that goes out over seconds needs a new picture only when it is a shade darker.
        for (var i = 0; changed && i < count; i++) if (drawn[i] != Look(i)) { InvalidateVisual(); break; }
        // Voice waits for the next sound, so it always wants frames; the loops too, unless nothing may move.
        return changed || Mode is Lamps.Voice || (!Calm && Mode is Lamps.Search or Lamps.Chase or Lamps.Waiting);
    }

    /// <summary>Puts every lamp where its mode wants it now, without the slow rise and fall. For pictures and reduced motion.</summary>
    public void Settle(double at)
    {
        time = at;
        breath = Calm ? 0 : Math.Sin(time * 1.9);
        for (var i = 0; i < count; i++) (lit[i], red[i]) = Want(i);
        InvalidateVisual();
    }

    /// <summary>For pictures: what the voice did in the last moments, newest first.</summary>
    public void Hear(IReadOnlyList<double> levels)
    {
        for (var i = 0; i < heard.Length; i++) heard[i] = i < levels.Count ? Loud(levels[i]) : 0;
    }

    private static double Loud(double level) => Math.Pow(Ease.Clamp(level), 0.6);

    private static bool Towards(ref double now, double want, double dt)
    {
        var gap = want - now;
        if (Math.Abs(gap) < 0.004) { now = want; return gap != 0; }
        now += gap * (1 - Math.Exp(-dt / (gap > 0 ? 0.045 : 0.16)));
        return true;
    }

    private (double Warm, double Red) Want(int i)
    {
        var mid = count / 2;
        var half = Math.Min(mid, Math.Floor(Span / 2 / Pitch));
        var out01 = Math.Abs(i - mid) / Math.Max(1, half);      // 0 in the middle, 1 at the ends
        if (out01 > 1.0001) return (0, 0);
        var along = (i - (mid - half)) / Math.Max(1, half * 2);   // 0 at the left end, 1 at the right
        switch (Mode)
        {
            case Lamps.Voice:
                // Lit in the middle before a word is said: the open microphone must be seen.
                var rest = 0.18 + 0.3 * (1 - out01) * (1 - out01) + 0.06 * breath * (1 - out01);
                var h = Calm ? Loud(Level) : heard[Math.Min(heard.Length - 1, Math.Abs(i - mid))];
                return (Math.Min(1, rest + h * (1 - 0.45 * out01)), 0);
            case Lamps.Search:
                if (Calm) return (0.18 + 0.42 * Math.Exp(-out01 * out01 * 6), 0);
                var spot = Math.Sin(time * 2.1) * 0.82 * half;
                var far = (i - mid - spot) / 2.6;
                return (0.10 + 0.85 * Math.Exp(-far * far), 0);
            case Lamps.Chase:
                if (Calm) return (0.5, 0);
                var wave = Math.Sin(2 * Math.PI * (along * 2.6 - time * 0.85)) * 0.5 + 0.5;
                return (0.16 + 0.6 * wave * wave, 0);
            case Lamps.Fill:
                var edge = Share * half * 2 - (i - (mid - half));   // lamps still inside the filled part
                var head = Calm ? 0 : 0.22 * Math.Exp(-edge * edge / 3) * (0.5 + 0.5 * Math.Sin(time * 5));
                return (0.12 + 0.62 * Ease.Between(-1, 1, edge) + (edge > -1 ? head : 0), 0);
            case Lamps.Steady or Lamps.Waiting:
                var on = Ease.Between(0, 0.05, Share - out01 * 0.95);
                var speaking = Calm ? 0 : heard[Math.Min(heard.Length - 1, Math.Abs(i - mid))] * 0.4 * (1 - 0.5 * out01);
                return (Math.Min(1, 0.06 + on * (Power * (0.44 + 0.12 * (1 - out01)) + speaking + (Mode is Lamps.Waiting ? 0.07 * breath : 0))), 0);
            case Lamps.Trouble:
                return (0.05, Math.Abs(i - mid) <= 3 ? 0.72 - 0.1 * Math.Abs(i - mid) : 0);
            default:
                return (0, 0);
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        Pictures++;
        if (plain != Theme.Now.HighContrast) Mix();
        var y = ActualHeight - 5;
        var left = (ActualWidth - (count - 1) * Pitch) / 2;
        var reach = Span / 2;
        for (var i = 0; i < count; i++)
        {
            var x = left + i * Pitch;
            drawn[i] = Look(i);
            if (Math.Abs(x - ActualWidth / 2) > reach) continue;
            int warm = Shade(lit[i]), hot = Shade(red[i]);
            if (!plain) { Beam(dc, beams, warm, x, y); Beam(dc, redBeams, hot, x, y); }
            var r = red[i] > 0.05;
            var k = r ? hot : warm;
            var b = (double)k / Shades;
            var size = plain ? 1.6 + 1.4 * b : 1.5 + 1.2 * b;
            dc.DrawEllipse((r ? redDots : dots)[k], null, new(x, y), size, size);
        }
    }

    private static void Beam(DrawingContext dc, Brush[] shades, int k, double x, double y)
    {
        if (k < 1) return;
        var b = (double)k / Shades;
        double w = 20 + 31 * b, h = 14 + (Reach - 14) * b;
        dc.DrawRectangle(shades[k], null, new(x - w / 2, y - h, w, h));
    }

    /// <summary>For the checks: how often the row was drawn.</summary>
    internal int Pictures { get; private set; }

    private int Look(int i) => Shade(lit[i]) * (Shades + 1) + Shade(red[i]);

    private static int Shade(double b) => (int)Math.Round(Ease.Clamp(b) * Shades);
}
