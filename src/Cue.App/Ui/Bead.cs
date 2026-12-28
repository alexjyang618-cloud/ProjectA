using Cue.Core.Look;

namespace Cue.App.Ui;

/// <summary>
/// The orb as pixels: a round pane of glass with 240 dots in it that rearrange themselves, and around it a ring that shows progress or the
/// time that is left. It knows neither WPF nor a window, so the overlay and the settings show the very same one. It keeps no clock:
/// whoever owns it calls <see cref="Step"/>. For one thread at a time.
/// </summary>
internal sealed class Bead
{
    private const double RingFade = 0.22, Blush = 0.2;

    private readonly OrbField dots = new();
    private Glide share = new(0, 0.1);
    private double? ring;
    private double shown, red;
    private bool trouble, changed = true, moved = true;

    // The glass without dots, for each of the four: with and without the ring, as ever and in trouble. Made when first needed.
    private readonly byte[]?[] bodies = new byte[4][];
    private byte[] pixels = [];
    private OrbInk usual, bad;
    private double scale;
    private (double Collared, double Blush) glass = (-1, -1);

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
            if (Calm) Land();
        }
    }

    /// <summary>Red.</summary>
    public bool Trouble { get => trouble; set { if (trouble == value) return; trouble = value; if (Calm) Land(); changed = true; } }

    /// <summary>Nothing travels (reduced motion): a new look, the ring and the level show at once.</summary>
    public bool Calm
    {
        get => dots.Calm;
        set { if (dots.Calm == value) return; dots.Calm = value; if (value) Land(); ShowCalmly(); }
    }

    /// <summary>How far the ring has come, 0 to 1. The glass under it goes with it.</summary>
    public double Collared => Ease.Between(0, 1, shown);
    /// <summary>For the checks: how often it was painted.</summary>
    public int Pictures { get; private set; }
    /// <summary>The last picture differs from the one before in more than its dots and its ring.</summary>
    public bool Whole { get; private set; }
    /// <summary>In pixels, each way.</summary>
    public int Wide { get; private set; }

    /// <summary>One frame of dt seconds. True while the picture changes.</summary>
    public bool Step(double dt)
    {
        var moves = dots.Step(dt * 1000) | changed;
        changed = false;
        if (dt > 0)
        {
            dt = Math.Min(dt, 0.1);
            double Toward(double now, bool there, double time) => there ? Math.Min(1, now + dt / time) : Math.Max(0, now - dt / time);
            var before = (shown, red);
            (shown, red) = (Toward(shown, ring is not null, RingFade), Toward(red, trouble, Blush));
            moves |= share.Step(dt, 0.0005) | before != (shown, red);
        }
        moved |= moves;
        return moves;
    }

    /// <summary>For pictures: as it is this many seconds after the look came, with nothing on its way.</summary>
    public void Settle(double seconds)
    {
        dots.Settle(seconds * 1000);
        Land();
    }

    /// <summary>Calm has no frames to wait for: what is new shows now.</summary>
    private void ShowCalmly() { if (Calm && dots.Step(0)) changed = moved = true; }

    private void Land()
    {
        (shown, red) = (ring is null ? 0 : 1, trouble ? 1 : 0);
        share.Jump(share.Target);
        changed = moved = true;
    }

    /// <summary>Whether it looks different from the last picture that was painted at this size and in these colours.</summary>
    public bool Stale(double scale, in OrbInk usual, in OrbInk bad) => moved || scale != this.scale || usual != this.usual || bad != this.bad;

    /// <summary>The picture as it is now, premultiplied BGRA, <see cref="Wide"/> pixels each way with the orb in the middle. The same memory every time.</summary>
    /// <param name="scale">Pixels per unit of a 60 unit orb.</param>
    /// <param name="usual">Its colours.</param>
    /// <param name="bad">Its colours in trouble.</param>
    public byte[] Paint(double scale, in OrbInk usual, in OrbInk bad)
    {
        if (scale != this.scale || usual != this.usual || bad != this.bad)
        {
            glass = (-1, -1);
            (this.scale, this.usual, this.bad) = (scale, usual, bad);
            // An even number, so that the middle lies between two pixels and the pane is as sharp on its left as on its right.
            Wide = 2 * (int)Math.Ceiling(OrbBody.Half * scale);
            if (pixels.Length != Wide * Wide * 4) pixels = new byte[Wide * Wide * 4];
            Array.Clear(bodies);
        }
        moved = false;
        Pictures++;
        double collared = Collared, blush = Ease.Between(0, 1, red);
        Whole = glass != (collared, blush);
        glass = (collared, blush);
        var ink = OrbInk.Between(usual, bad, blush);
        Glass(collared, blush);
        if (collared > 0) OrbBody.Ring(pixels, Wide, scale, ink, share.Value, collared);
        OrbPaint.Add(dots.Dots, pixels, Wide, Wide, Wide * 4, scale, ink.Dots);
        return pixels;
    }

    /// <summary>Puts the glass into the picture.</summary>
    private void Glass(double collared, double blush)
    {
        // Most of the time it is one of the four.
        if (collared is 0 or 1 && blush is 0 or 1) { Body((int)collared + 2 * (int)blush).CopyTo(pixels, 0); return; }
        // The ring comes and goes often, trouble hardly ever: both at once show one of them at its nearer end.
        var (ringed, bad) = (collared < 0.5 ? 0 : 1, blush < 0.5 ? 0 : 1);
        if (blush is 0 or 1) OrbBody.Blend(Body(2 * bad), Body(1 + 2 * bad), pixels, collared);
        else OrbBody.Blend(Body(ringed), Body(ringed + 2), pixels, blush);
    }

    private byte[] Body(int which)
    {
        if (bodies[which] is { } made) return made;
        made = new byte[pixels.Length];
        OrbBody.Paint(made, Wide, scale, (which & 2) != 0 ? bad : usual, (which & 1) != 0);
        return bodies[which] = made;
    }
}
