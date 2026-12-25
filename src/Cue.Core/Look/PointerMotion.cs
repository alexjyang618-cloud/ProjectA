namespace Cue.Core.Look;

/// <summary>How Cue's pointer looks in one frame. Places in screen pixels.</summary>
/// <param name="Share">0 gone, 1 there: how solid it is.</param>
/// <param name="Size">1 is its real size.</param>
/// <param name="Ripple">0 to 1: how far the ripple at the click is. Null: none.</param>
public readonly record struct PointerPose(double X, double Y, double Heading, double Share, double Size, double Scale, double ClickX, double ClickY, double? Ripple);

/// <summary>
/// What Cue's own pointer does: where it flies, when it rests, when it goes. It knows nothing of windows and keeps no clock:
/// whoever owns it calls <see cref="Step"/> while that says that something moves.
/// </summary>
/// <param name="monitor">The whole monitor at a place, or the nearest, in pixels, and its scale.</param>
public sealed class PointerMotion(Func<double, double, (Box Screen, double Scale)> monitor)
{
    /// <summary>Seconds to appear, to go, for the ripple, and how long it still stands after the last click of a request.</summary>
    private const double Appears = 0.12, Goes = 0.16, Ripples = 0.32, Stays = 0.4;
    /// <summary>It leans into its way, by so many degrees at the most.</summary>
    private const double Lean = 28;
    /// <summary>With the press it goes towards the click and back, in units and seconds.</summary>
    private const double Dip = 3, Dips = 0.16;

    private enum Going { No, Soon, Now, Home }

    private double x, y, heading, turnFrom, turnTo, share, clock, lingered;
    private double clickX = double.NaN, clickY = double.NaN;
    private double? ripple;
    private Flight? flight;
    private bool open, here, clicked, shows, pointing;
    private Going going;
    private PointerSpot target;
    private Box control, shown;

    /// <summary>Reduced motion: it is there or not, and nothing travels.</summary>
    public bool Calm { get; set; }
    /// <summary>Nothing of it can be seen.</summary>
    public bool Dark => !here && share <= 0;
    /// <summary>Frames are needed.</summary>
    public bool Moving => flight is not null || ripple is not null || clicked || share < 1 && here || going != Going.No;
    /// <summary>Where it stands or flies to.</summary>
    public PointerSpot Target => target;

    public PointerPose Pose
    {
        get
        {
            var scale = monitor(x, y).Scale;
            double dip = ripple is { } r && r * Ripples < Dips ? Dip * scale * Math.Sin(Math.PI * r * Ripples / Dips) : 0;
            var (sin, cos) = Math.SinCos(heading * Math.PI / 180);
            return new(x + cos * dip, y + sin * dip, heading, share, 0.5 + 0.5 * share, scale, clickX, clickY, ripple);
        }
    }

    // ---- what it is told ----

    /// <summary>A request begins. What comes after the end of one, from a step that had not heard of it yet, does nothing.</summary>
    public void Begin() => open = true;

    /// <summary>Cue is about to press here.</summary>
    public void FlyTo(double toX, double toY, (double X, double Y) orb)
    {
        if (!open) return;
        var (screen, scale) = monitor(toX, toY);
        Press(toX, toY);
        Start(PointerSpot.Beside(toX, toY, screen, scale), orb, (far, to) => Flight.Straight(x, y, to.X, to.Y, Flight.Pressing(far / scale), Push.X, Push.Y));
        (shows, pointing) = (false, false);
    }

    /// <summary>The real pointer drags something there now.</summary>
    public void Follow(double toX, double toY, double seconds, (double X, double Y) orb)
    {
        if (!open) return;
        var (screen, scale) = monitor(toX, toY);
        Press(toX, toY);
        Start(PointerSpot.Beside(toX, toY, screen, scale), orb, (_, to) => Flight.Dragged(x, y, to.X, to.Y, Math.Clamp(seconds, 0.02, 2)));
        (shows, pointing) = (false, false);
    }

    /// <summary>Cue works in this field or on this control without a click. It stays where it is when that is in there.</summary>
    public void Rest(Box place, (double X, double Y) orb)
    {
        if (!open || place.Empty || here && !shows && clickX >= place.X && clickX <= place.Right && clickY >= place.Y && clickY <= place.Bottom) return;
        var (toX, toY) = PointerSpot.In(place, monitor(place.MidX, place.MidY).Scale);
        FlyTo(toX, toY, orb);
    }

    /// <summary>The press. The ripple waits until it has arrived.</summary>
    public void Click() { if (open && here && !Calm && !shows) clicked = true; }

    /// <summary>The owner is shown this control. Called again whenever the control moves.</summary>
    /// <param name="all">The ring and its words together.</param>
    /// <param name="thing">What the line goes around, which may be less than the control. Null: all of it.</param>
    public void Point(Box at, Box all, (double X, double Y) orb, Box? thing = null)
    {
        var what = thing ?? at;
        if (!open || at.Empty || pointing && at == control && what == shown) return;
        var (screen, scale) = monitor(at.MidX, at.MidY);
        // The line found a better shape. On its way it goes there; once it rests it holds still, unless the new line would run through it.
        if (pointing && at == control && flight is null && !Outgrown(what, shown, 3 * scale)) return;
        var moved = pointing && here;
        var from = here || share > 0 ? x : orb.X;
        (control, shown, shows, pointing, clicked, ripple) = (at, what, true, true, false, null);
        // While the ring glides after its control its words are not yet where they will be.
        var spot = PointerSpot.At(what, moved ? default : PointerSpot.Words(at, all, scale), screen, scale, from, moved ? target : null);
        Start(spot, orb, (far, to) => moved ? Flight.Straight(x, y, to.X, to.Y, 0.15, Push.X, Push.Y) : Flight.Arc(x, y, to.X, to.Y, scale, screen, Push.X, Push.Y));
    }

    private static bool Outgrown(Box now, Box was, double by) => now.X < was.X - by || now.Y < was.Y - by || now.Right > was.Right + by || now.Bottom > was.Bottom + by;

    /// <summary>The ring is gone. It rests, and flies on from here to the next one.</summary>
    public void Pointed() => pointing = false;

    /// <summary>The control went out of sight: there is nothing to point at.</summary>
    public void Lost() { pointing = false; if (shows) Leave(Going.Now); }

    /// <summary>The request is over. After a walk it goes back to the orb; after a click it stands a moment longer, so that the owner sees where it was.</summary>
    public void End((double X, double Y) orb)
    {
        open = pointing = false;
        if (!here) return;
        if (!shows) { Leave(Going.Soon); return; }
        if (Calm) { Leave(Going.Now); return; }
        var (screen, scale) = monitor(orb.X, orb.Y);
        Turn(target with { X = orb.X, Y = orb.Y });
        flight = Flight.Arc(x, y, orb.X, orb.Y, scale, screen, Push.X, Push.Y);
        clock = 0;
        (here, going) = (false, Going.Home);
    }

    /// <summary>Stopped, taken over or locked: gone at once.</summary>
    public void Hide() { open = pointing = false; Leave(Going.Now); }

    private void Leave(Going how)
    {
        if (Dark) { going = Going.No; return; }
        (here, going, lingered) = (how == Going.Soon, how, 0);
        if (how == Going.Now) (flight, ripple, clicked) = (null, null, false);
        // Without motion it still stands that moment longer after a click, or nobody would see it.
        if (Calm && how == Going.Now) (share, going) = (0, Going.No);
    }

    // ---- how it gets there ----

    private void Press(double toX, double toY)
    {
        // Another place: the ripple of the last click does not travel along.
        if (toX != clickX || toY != clickY) (ripple, clicked) = (null, false);
        (clickX, clickY) = (toX, toY);
    }

    private (double X, double Y) Push => flight?.Speed(clock) ?? (0, 0);

    private void Start(PointerSpot to, (double X, double Y) orb, Func<double, PointerSpot, Flight> way)
    {
        going = Going.No;
        if (Dark) (x, y, heading, flight) = (orb.X, orb.Y, to.Heading, null);
        here = true;
        if (Calm) { (x, y, heading, share, flight, target) = (to.X, to.Y, to.Heading, 1, null, to); return; }
        if (to == target && (flight is not null || x == to.X && y == to.Y)) return;
        var far = Math.Sqrt((to.X - x) * (to.X - x) + (to.Y - y) * (to.Y - y));
        var next = way(far, to);
        Turn(to);
        (flight, clock) = (next, 0);
    }

    private void Turn(PointerSpot to) => (target, turnFrom, turnTo) = (to, heading, heading + Shortest(to.Heading - heading));

    private static double Shortest(double degrees) => Math.IEEERemainder(degrees, 360);

    /// <summary>One frame. True while more are needed.</summary>
    public bool Step(double dt)
    {
        if (!(dt > 0)) return Moving;
        if (flight is { } f)
        {
            clock += dt;
            (x, y) = f.At(clock);
            var t = Math.Clamp(clock / f.Time, 0, 1);
            var turned = turnFrom + (turnTo - turnFrom) * t * t * (3 - 2 * t);
            var lean = Math.Sin(Math.PI * t);
            // By the sine, so that it does not flip over where its way lies right behind it.
            heading = turned + Lean * Math.Sin((f.Course - turned) * Math.PI / 180) * lean * lean;
            if (clock >= f.Ends) (flight, heading) = (null, target.Heading);
        }
        if (clicked && here && (flight is null || clock >= flight.Time)) (clicked, ripple) = (false, 0);
        else if (ripple is { } r) ripple = r + dt / Ripples is < 1 and var on ? on : null;
        if (here && share < 1) share = Math.Min(1, share + dt / Appears);
        switch (going)
        {
            case Going.Soon when flight is null && ripple is null && !clicked && share >= 1:
                lingered += dt;
                if (lingered >= Stays) (here, going) = (false, Going.Now);
                break;
            // It is gone as it arrives, not a moment later on top of the orb.
            case Going.Home when flight is null || clock < flight.Time - Goes: if (flight is null) going = Going.Now; break;
            case Going.Now or Going.Home:
                share = Calm ? 0 : Math.Max(0, share - dt / Goes);
                if (share <= 0) (flight, going, ripple) = (null, Going.No, null);
                break;
        }
        return Moving;
    }
}
