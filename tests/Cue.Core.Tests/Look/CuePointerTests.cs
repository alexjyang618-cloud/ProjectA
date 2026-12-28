using Cue.Core.Look;

namespace Cue.Core.Tests.Look;

/// <summary>Cue's own pointer: where it stands, how it flies, and when it is gone.</summary>
public class CuePointerTests
{
    private static readonly Box Screen = new(0, 0, 1920, 1080), LeftOfIt = new(-2560, -200, 2560, 1440);
    private static readonly (double X, double Y) Orb = (960, 44);
    public static TheoryData<double> Scales => [1.0, 1.25, 1.5, 1.75, 2.25];

    private static bool In(Box a, Box b) => a.X >= b.X && a.Y >= b.Y && a.Right <= b.Right && a.Bottom <= b.Bottom;
    private static double Far(double x, double y, double toX, double toY) => Math.Sqrt((x - toX) * (x - toX) + (y - toY) * (y - toY));
    /// <summary>How far its heading is from the way to a place, in degrees.</summary>
    private static double Astray(PointerSpot s, double x, double y) => Math.Abs(Math.IEEERemainder(s.Heading - Math.Atan2(y - s.Y, x - s.X) * 180 / Math.PI, 360));

    private static PointerMotion Fresh(bool calm = false, double scale = 1)
    {
        var m = new PointerMotion((x, _) => x < 0 ? (LeftOfIt, 1.5) : (Screen, scale)) { Calm = calm };
        m.Begin();
        return m;
    }

    private static double Run(PointerMotion m, double most = 5)
    {
        double time = 0;
        while (m.Moving && time < most) { m.Step(1 / 60.0); time += 1 / 60.0; }
        Assert.True(time < most, "it never comes to rest");
        return time;
    }

    // ---- where it stands ----

    [Theory, MemberData(nameof(Scales))]
    public void Its_tip_is_on_the_point_of_the_click_and_it_lies_there_as_every_cursor_does(double scale)
    {
        foreach (var (screen, x, y) in new[] { (Screen, 700, 400), (LeftOfIt, -1301, -33) })
        {
            var spot = PointerSpot.On(x, y, screen, scale);
            Assert.Equal((x, y), (spot.X, spot.Y));
            // All of it but its light is below, and most of it to the right.
            var body = spot.Body(scale);
            Assert.True(body.Y >= y - 4 * scale && body.MidX > x && body.MidY > y + 8 * scale, $"{body}");
        }
    }

    [Theory, MemberData(nameof(Scales))]
    public void At_every_edge_and_corner_it_stays_on_the_screen(double scale)
    {
        foreach (var screen in new[] { Screen, LeftOfIt })
            foreach (var x in new[] { screen.X, screen.MidX, screen.Right - 1 })
                foreach (var y in new[] { screen.Y, screen.MidY, screen.Bottom - 1 })
                {
                    var spot = PointerSpot.On(x, y, screen, scale);
                    Assert.Equal((Math.Round(x), Math.Round(y)), (spot.X, spot.Y));
                    // The middle of the arrow, half of its length behind the tip, can be seen, whichever way it had to turn for that.
                    var way = spot.Heading * Math.PI / 180;
                    double midX = x - Math.Cos(way) * 12 * scale, midY = y - Math.Sin(way) * 12 * scale;
                    Assert.True(midX > screen.X && midX < screen.Right && midY > screen.Y && midY < screen.Bottom, $"{x} {y}: {spot}");
                }
    }

    [Theory, MemberData(nameof(Scales))]
    public void At_a_control_it_stands_outside_of_the_ring_and_off_the_words(double scale)
    {
        foreach (var screen in new[] { Screen, LeftOfIt })
            foreach (var x in new[] { 0, 0.3, 0.7, 1 })
                foreach (var y in new[] { 0, 0.5, 1 })
                {
                    var control = new Box(screen.X + x * (screen.W - 60), screen.Y + y * (screen.H - 24), 60, 24);
                    var ring = RingSpot.Of(control, screen, scale, 160, 36);
                    double left = Math.Min(ring.Ring.X, ring.Words.X), top = Math.Min(ring.Ring.Y, ring.Words.Y);
                    var all = new Box(left, top, Math.Max(ring.Ring.Right, ring.Words.Right) - left, Math.Max(ring.Ring.Bottom, ring.Words.Bottom) - top);
                    var spot = PointerSpot.At(control, PointerSpot.Words(control, all, scale), screen, scale, screen.MidX);
                    var body = spot.Body(scale);
                    Assert.True(In(body, screen), $"{control}: {spot}");
                    Assert.False(body.Hits(ring.Words), $"{control}: {spot} on {ring.Words}");
                    Assert.False(body.Hits(control), $"{control}: {spot} covers {body}, words {ring.Words}");
                    Assert.True(Astray(spot, control.MidX, control.MidY) < 60, $"{control}: {spot}");
                }
    }

    [Fact]
    public void It_takes_the_corner_that_is_nearer_to_where_it_comes_from()
    {
        var control = new Box(500, 300, 100, 30);
        Assert.Equal(new PointerSpot(609, 291, 135), PointerSpot.At(control, default, Screen, 1, 960));
        Assert.Equal(new PointerSpot(491, 291, 45), PointerSpot.At(control, default, Screen, 1, 100));
        // Kept when the control moves, whatever is nearer then.
        Assert.Equal(new PointerSpot(1109, 291, 135), PointerSpot.At(control with { X = 1000 }, default, Screen, 1, 609, PointerSpot.At(control, default, Screen, 1, 960)));
        // But not off the screen.
        Assert.Equal(45, PointerSpot.At(control with { X = 1815 }, default, Screen, 1, 609, PointerSpot.At(control, default, Screen, 1, 960)).Heading);
    }

    [Fact]
    public void Beside_a_tab_at_the_top_with_words_below()
    {
        var spot = PointerSpot.At(new(600, 4, 100, 26), new(550, 40, 200, 60), Screen, 1, 960);
        Assert.Equal((709, 17, 180), (spot.X, spot.Y, spot.Heading));
    }

    [Fact]
    public void In_what_is_as_large_as_the_screen_it_points_into_the_middle()
    {
        var spot = PointerSpot.At(new(-8, -8, 1936, 1096), default, Screen, 1, 960);
        Assert.Equal((960, 540), (spot.X, spot.Y));
    }

    [Fact]
    public void The_words_are_what_the_ring_does_not_cover()
    {
        var control = new Box(500, 300, 100, 30);
        Assert.Equal(new Box(450, 346, 200, 36), PointerSpot.Words(control, new(450, 291, 200, 91), 1));
        Assert.Equal(new Box(450, 247, 200, 37), PointerSpot.Words(control, new(450, 247, 200, 92), 1));
        Assert.Equal(616, PointerSpot.Words(control, new(491, 291, 300, 48), 1).X);
        Assert.Equal(new Box(300, 291, 184, 48), PointerSpot.Words(control, new(300, 291, 309, 48), 1));
        Assert.True(PointerSpot.Words(control, new(491, 291, 118, 48), 1).Empty);
        Assert.True(PointerSpot.Words(control, default, 1).Empty);
    }

    [Theory, MemberData(nameof(Scales))]
    public void Its_window_is_whole_pixels_around_the_tip_and_large_enough_for_all_of_it(double scale)
    {
        var spot = PointerSpot.On(-1301, -33, LeftOfIt, scale);
        var window = PointerSpot.Window(spot.X, spot.Y, scale);
        foreach (var v in new[] { window.X, window.Y, window.W, window.H }) Assert.Equal(Math.Round(v), v);
        Assert.Equal((spot.X, spot.Y), (window.MidX, window.MidY));
        // The ripple at the click grows to 17 units and a line of 4.
        Assert.True(In(new(-1301 - 19 * scale, -33 - 19 * scale, 38 * scale, 38 * scale), window));
        for (var way = 0; way < 360; way += 15) Assert.True(In((spot with { Heading = way }).Body(scale), window));
    }

    [Fact]
    public void Its_shape_is_an_arrow_of_its_size_with_the_tip_at_nought()
    {
        var points = PointerSpot.Shape.SelectMany(c => Enumerable.Range(0, 21).Select(i => i / 20.0).Select(t =>
        {
            double a = (1 - t) * (1 - t), b = 2 * t * (1 - t), e = t * t;
            return (X: a * c.From.X + b * c.Bend.X + e * c.To.X, Y: a * c.From.Y + b * c.Bend.Y + e * c.To.Y);
        })).ToList();
        Assert.Equal(4, PointerSpot.Shape.Count);
        Assert.Equal(0, points.Max(p => p.X), 6);
        Assert.Equal(0, points.MaxBy(p => p.X).Y, 6);
        Assert.InRange(points.Max(p => p.X) - points.Min(p => p.X), 21, 24);
        Assert.InRange(points.Max(p => p.Y) - points.Min(p => p.Y), 16, 20);
        // The back is cut in, between its two wings.
        Assert.InRange(PointerSpot.Shape[2].Bend.X, -18, -15);
        Assert.Equal(points.Max(p => p.Y), -points.Min(p => p.Y), 6);
    }

    // ---- how it flies ----

    [Fact]
    public void A_flight_takes_its_time_by_the_way_and_ends_exactly_there()
    {
        Assert.Equal(0.35, Flight.Showing(0)); Assert.Equal(0.6, Flight.Showing(5000)); Assert.InRange(Flight.Showing(700), 0.45, 0.5);
        var f = Flight.Arc(960, 44, 200, 900, 1, Screen);
        Assert.Equal((960, 44), f.At(0));
        Assert.Equal((200, 900), f.At(f.Ends));
        Assert.Equal((200, 900), f.At(99));
        var (x, y) = f.At(f.Time);
        Assert.InRange(Far(x, y, 200, 900), 0.5, 3);            // the small settling at its end
        Assert.True(f.Ends - f.Time < 0.2);
    }

    [Theory]
    [InlineData(960, 44, 200, 900)]
    [InlineData(960, 44, 1800, 1000)]
    [InlineData(960, 44, 960, 1000)]
    [InlineData(200, 1060, 1700, 1060)]
    [InlineData(200, 20, 1700, 20)]
    [InlineData(100, 900, 110, 100)]
    [InlineData(1900, 60, 1899, 1000)]
    public void Its_arc_is_gentle_and_stays_on_the_screen(double fromX, double fromY, double toX, double toY)
    {
        var f = Flight.Arc(fromX, fromY, toX, toY, 1, Screen);
        double far = Far(fromX, fromY, toX, toY), most = 0;
        for (double t = 0; t <= f.Ends; t += 0.005)
        {
            var (x, y) = f.At(t);
            Assert.True(x >= -3 && y >= -3 && x <= 1923 && y <= 1083, $"{x} {y}");
            most = Math.Max(most, Math.Abs((toX - fromX) * (y - fromY) - (toY - fromY) * (x - fromX)) / far);
        }
        Assert.InRange(most, far * 0.03, 71);
    }

    [Fact]
    public void It_never_jumps_and_begins_and_ends_slowly()
    {
        var f = Flight.Arc(960, 44, 200, 900, 1, Screen);
        double fastest = 0, last = 0;
        for (double t = 0; t < f.Ends; t += 0.001)
        {
            var (x, y) = f.Speed(t);
            var speed = Math.Sqrt(x * x + y * y);
            Assert.True(Math.Abs(speed - last) < 60, $"at {t:0.000}");
            (last, fastest) = (speed, Math.Max(fastest, speed));
        }
        Assert.InRange(fastest, 1500, 5000);
        Assert.True(last < 10);
    }

    [Fact]
    public void A_new_target_halfway_keeps_the_speed()
    {
        var first = Flight.Arc(960, 44, 200, 900, 1, Screen);
        var (at, push) = (first.At(0.25), first.Speed(0.25));
        var second = Flight.Arc(at.X, at.Y, 1500, 500, 1, Screen, push.X, push.Y);
        var now = second.Speed(0.0005);
        Assert.Equal(push.X, now.X, 60d); Assert.Equal(push.Y, now.Y, 60d);
        Assert.Equal((1500, 500), second.At(second.Ends));
    }

    [Fact]
    public void While_it_drags_it_keeps_the_curve_of_the_real_pointer()
    {
        var f = Flight.Dragged(100, 100, 500, 100, 0.32);
        Assert.Equal(100 + 400 * (1 - Math.Pow(0.5, 3)), f.At(0.16).X, 6);
        Assert.Equal((500, 100), f.At(0.32));
    }

    // ---- when it comes and goes ----

    [Fact]
    public void It_comes_from_the_orb_presses_and_rests()
    {
        var m = Fresh();
        Assert.True(m.Dark && !m.Moving);
        m.FlyTo(400, 600, Orb);
        Assert.Equal((960, 44, 0), (m.Pose.X, m.Pose.Y, m.Pose.Share));
        m.Click();
        m.Step(0.1);
        Assert.Null(m.Pose.Ripple);                             // not before it has arrived
        m.Step(0.12);
        Assert.NotNull(m.Pose.Ripple);
        Assert.Equal((400, 600), (m.Pose.ClickX, m.Pose.ClickY));
        Assert.True(Run(m) < 0.5);
        Assert.Equal((400, 600, 1, 1), (m.Pose.X, m.Pose.Y, m.Pose.Share, m.Pose.Size));
        Assert.Null(m.Pose.Ripple);
        Assert.False(m.Dark || m.Moving);                       // no frames while it rests
    }

    [Fact]
    public void It_is_there_when_the_press_comes()
    {
        var m = Fresh();
        m.FlyTo(1880, 1000, Orb);
        m.Step(Flight.Pressing(5000));
        Assert.Equal(m.Target, new PointerSpot(m.Pose.X, m.Pose.Y, m.Target.Heading));
        Assert.True(m.Pose.Share > 0.9);
        m.FlyTo(1860, 1010, Orb);
        m.Step(0.08);
        Assert.Equal(m.Target.X, m.Pose.X, 6);
        // The hands wait for it, so no way takes longer than this.
        for (var far = 0; far < 5000; far += 50) Assert.InRange(Flight.Pressing(far), 0.08, 0.24);
    }

    [Fact]
    public void It_presses_with_its_tip_on_the_point()
    {
        var m = Fresh();
        m.FlyTo(400, 600, Orb); Run(m);
        m.Click();
        double least = 1;
        while (m.Moving)
        {
            m.Step(1 / 60.0);
            Assert.Equal((400, 600), (m.Pose.X, m.Pose.Y));
            least = Math.Min(least, m.Pose.Size);
        }
        Assert.InRange(least, 0.8, 0.9);
        Assert.Equal(1, m.Pose.Size);
    }

    [Fact]
    public void In_a_field_that_was_clicked_it_stays_and_else_it_goes_to_its_end()
    {
        var m = Fresh();
        m.FlyTo(400, 600, Orb); Run(m);
        var was = m.Target;
        m.Rest(new(300, 590, 200, 24), Orb);
        Assert.Equal(was, m.Target);
        m.Rest(new(300, 700, 200, 24), Orb);
        Run(m);
        Assert.Equal((472, 712), (m.Pose.X, m.Pose.Y));
        m.Rest(default, Orb);
        Assert.False(m.Moving);
    }

    [Fact]
    public void After_a_click_it_stands_a_moment_and_fades_where_it_is()
    {
        var m = Fresh();
        m.FlyTo(400, 600, Orb);
        m.Click();
        m.End(Orb);
        for (var t = 0.0; t < 0.4; t += 0.02) m.Step(0.02);
        Assert.Equal(1, m.Pose.Share);
        Assert.InRange(Run(m), 0.2, 0.8);
        Assert.True(m.Dark);
        Assert.Equal((400, 600), (m.Pose.X, m.Pose.Y));
    }

    [Fact]
    public void Stopped_it_goes_at_once_and_what_comes_late_does_not_bring_it_back()
    {
        var m = Fresh();
        m.FlyTo(400, 600, Orb);
        m.Step(0.05);
        var at = (m.Pose.X, m.Pose.Y);
        m.Hide();
        m.FlyTo(800, 600, Orb); m.Follow(800, 600, 0.3, Orb); m.Rest(new(0, 0, 50, 50), Orb); m.Click(); m.Point(new(10, 100, 50, 50), default, Orb);
        Assert.True(Run(m) <= 0.2);
        Assert.True(m.Dark);
        Assert.Equal(at, (m.Pose.X, m.Pose.Y));
        // The next request has it again, from the orb.
        m.Begin();
        m.FlyTo(800, 600, Orb);
        Assert.Equal(Orb, (m.Pose.X, m.Pose.Y));
    }

    [Fact]
    public void The_next_request_may_begin_while_it_is_still_fading()
    {
        var m = Fresh();
        m.FlyTo(400, 600, Orb); Run(m);
        m.Hide(); m.Step(0.05);
        m.Begin();
        m.FlyTo(400, 600, Orb);
        Run(m);
        Assert.Equal((400, 600, 1), (m.Pose.X, m.Pose.Y, m.Pose.Share));
    }

    [Fact]
    public void It_goes_along_with_a_drag()
    {
        var m = Fresh();
        m.FlyTo(400, 600, Orb); m.Step(0.24); m.Click(); m.Step(0.05);
        m.Follow(900, 600, 0.32, Orb);
        m.Step(0.16);
        Assert.Equal(400 + 500 * 0.875, m.Pose.X, 6);
        Assert.Null(m.Pose.Ripple);
        Run(m);
        Assert.Equal((900, 600), (m.Pose.X, m.Pose.Y));
    }

    // ---- showing ----

    [Fact]
    public void In_a_walk_it_flies_from_ring_to_ring_and_back_to_the_orb()
    {
        var m = Fresh();
        var first = new Box(400, 300, 80, 30);
        m.Point(first, default, Orb);
        Assert.InRange(Run(m), 0.4, 0.75);
        Assert.Equal((489, 291, 135), (m.Pose.X, m.Pose.Y, m.Pose.Heading));
        m.Point(first, default, Orb);                           // said again and again while the ring stands
        Assert.False(m.Moving);
        m.Pointed();
        Assert.False(m.Dark || m.Moving);
        m.Click();
        Assert.False(m.Moving);                                 // Cue presses nothing here
        m.Point(new(1400, 700, 80, 30), default, Orb);
        Assert.Equal((489, 291), (m.Pose.X, m.Pose.Y));
        Run(m);
        Assert.Equal((1391, 691), (m.Pose.X, m.Pose.Y));
        m.Pointed();
        m.End(Orb);
        Assert.True(m.Moving);
        m.Step(0.2);
        Assert.Equal(1, m.Pose.Share);
        Run(m);
        Assert.True(m.Dark);
        Assert.True(Far(m.Pose.X, m.Pose.Y, Orb.X, Orb.Y) < 4);
    }

    [Fact]
    public void It_goes_with_a_control_that_moves_and_leaves_with_one_that_is_lost()
    {
        var m = Fresh();
        var at = new Box(400, 300, 80, 30);
        m.Point(at, default, Orb); Run(m);
        m.Point(at with { Y = 200 }, default, Orb);
        Assert.InRange(Run(m), 0.1, 0.2);
        Assert.Equal((489, 191, 135), (m.Pose.X, m.Pose.Y, m.Pose.Heading));
        m.Lost();
        Run(m);
        Assert.True(m.Dark);
        m.Point(at, default, Orb);
        Run(m);
        Assert.Equal((489, 291, 1), (m.Pose.X, m.Pose.Y, m.Pose.Share));
    }

    // ---- at a line that goes around less than the control ----

    /// <summary>As the ring has it: a heart of 24 in a button of 40, and the line around it 3 further out. In pixels from the button's corner.</summary>
    private static Outline Heart(double scale, double size = 24, double at = 8) =>
        Outline.Rounded(new((at - Tracer.Off) * scale, (at - Tracer.Off) * scale, (size + 2 * Tracer.Off) * scale, (size + 2 * Tracer.Off) * scale), 8 * scale);

    [Theory, MemberData(nameof(Scales))]
    public void At_a_traced_shape_it_stands_by_the_shape_and_off_its_line(double scale)
    {
        foreach (var (screen, x, y) in new[] { (Screen, 700.0, 400.0), (LeftOfIt, -1300.0, -40.0) })
        {
            var button = new Box(x, y, 40 * scale, 40 * scale);
            var line = Heart(scale);
            var heart = PointerSpot.Shown(button, line, scale);
            Assert.True(Math.Abs(heart.X - (x + 8 * scale)) < 0.01 && Math.Abs(heart.Y - (y + 8 * scale)) < 0.01 && Math.Abs(heart.W - 24 * scale) < 0.01 && Math.Abs(heart.H - 24 * scale) < 0.01, $"{heart}");
            var spot = PointerSpot.At(heart, default, screen, scale, x);
            Assert.Equal(45, spot.Heading);
            // The line is 2.5 thick with a hairline of 1 on either side.
            var away = line.To(1, x, y).Away((spot.X, spot.Y));
            Assert.InRange(away, 3 * scale, 14 * scale);
            // By the box of the button it would stand almost as far off again.
            var box = PointerSpot.At(button, default, screen, scale, x);
            Assert.True(line.To(1, x, y).Away((box.X, box.Y)) > away + 8 * scale);
        }
        Assert.Equal(new Box(1, 2, 3, 4), PointerSpot.Shown(new(1, 2, 3, 4), null, scale));
    }

    [Fact]
    public void A_shape_that_is_found_while_it_flies_turns_it_there_and_one_that_comes_later_leaves_it_at_rest()
    {
        var button = new Box(400, 300, 40, 40);
        var heart = PointerSpot.Shown(button, Heart(1), 1);
        var m = Fresh();
        m.Point(button, default, Orb);
        m.Step(0.1);
        m.Point(button, default, Orb, heart);
        Run(m);
        Assert.Equal((441, 299, 135), (m.Pose.X, m.Pose.Y, m.Pose.Heading));
        // The heart fills when the owner's pointer comes near, or is lost and found: it holds still.
        foreach (var next in new Box[] { new(406, 306, 28, 28), new(410, 310, 20, 20), heart })
        {
            m.Point(button, default, Orb, next);
            Assert.False(m.Moving);
        }
        // The round ground of the button lights up, and the new line would run through it.
        m.Point(button, default, Orb, button);
        Assert.True(m.Moving);
        Run(m);
        Assert.Equal((449, 291, 135), (m.Pose.X, m.Pose.Y, m.Pose.Heading));
    }

    [Fact]
    public void The_shape_goes_along_with_its_control_and_the_next_ring_is_another_one()
    {
        var button = new Box(400, 300, 40, 40);
        var m = Fresh();
        m.Point(button, default, Orb, PointerSpot.Shown(button, Heart(1), 1)); Run(m);
        var lower = button with { Y = 500 };
        m.Point(lower, default, Orb, PointerSpot.Shown(lower, Heart(1), 1)); Run(m);
        Assert.Equal((441, 499), (m.Pose.X, m.Pose.Y));
        // The ring says that it is over before the next one says where it is. Then the words of that count, and it flies in an arc.
        m.Pointed();
        var top = new Box(1200, 30, 40, 40);
        var words = new Box(1140, 86, 160, 36);
        m.Point(top, new(1140, 21, 160, 101), Orb);
        Assert.InRange(Run(m), 0.4, 0.75);
        Assert.False(m.Target.Body(1).Hits(words));
        m.Hide();
        m.Point(top, default, Orb, new(1210, 40, 10, 10));
        Run(m);
        Assert.True(m.Dark);
    }

    [Fact]
    public void To_a_monitor_with_another_scale_and_negative_places()
    {
        var m = Fresh();
        m.Point(new(-1500, -100, 80, 30), default, Orb);
        Run(m);
        Assert.Equal((-1407, -113, 1.5), (m.Pose.X, m.Pose.Y, m.Pose.Scale));
        m.Pointed();
        m.FlyTo(-1000, 500, Orb);
        Run(m);
        Assert.Equal((-1000, 500), (m.Pose.X, m.Pose.Y));
    }

    [Fact]
    public void With_reduced_motion_it_is_there_or_not_and_nothing_travels()
    {
        var m = Fresh(calm: true);
        m.FlyTo(400, 600, Orb);
        Assert.Equal((400, 600, 1), (m.Pose.X, m.Pose.Y, m.Pose.Share));
        m.Click();
        Assert.False(m.Moving);
        m.Follow(900, 600, 0.3, Orb);
        Assert.Equal((900, 600), (m.Pose.X, m.Pose.Y));
        m.End(Orb);
        m.Step(0.2);
        Assert.Equal((900, 1), (m.Pose.X, m.Pose.Share));       // the owner still has to see where it was
        Run(m);
        Assert.True(m.Dark);
        m.Begin(); m.Point(new(400, 300, 80, 30), default, Orb);
        Assert.Equal((489, 1), (m.Pose.X, m.Pose.Share));
        m.End(Orb);
        Assert.True(m.Dark && !m.Moving);
        m.Begin(); m.FlyTo(400, 600, Orb); m.Hide();
        Assert.True(m.Dark && !m.Moving);
    }

    [Fact]
    public void It_leans_into_its_way_and_never_spins()
    {
        var m = Fresh();
        m.FlyTo(400, 600, Orb); Run(m);
        m.Point(new(1400, 200, 80, 30), default, Orb);
        double last = m.Pose.Heading, all = 0, lean = 0;
        while (m.Moving)
        {
            m.Step(1 / 120.0);
            var now = m.Pose.Heading;
            Assert.True(Math.Abs(Math.IEEERemainder(now - last, 360)) < 8);
            all += Math.Abs(Math.IEEERemainder(now - last, 360));
            lean = Math.Max(lean, Math.Abs(Math.IEEERemainder(now - m.Target.Heading, 360)));
            last = now;
        }
        Assert.InRange(all, 10, 330);
        Assert.Equal(m.Target.Heading, m.Pose.Heading);
    }

    [Fact]
    public void A_frame_that_took_no_time_changes_nothing_and_a_long_one_does_no_harm()
    {
        var m = Fresh();
        m.FlyTo(400, 600, Orb);
        Assert.True(m.Step(0)); Assert.True(m.Step(double.NaN));
        Assert.Equal(Orb, (m.Pose.X, m.Pose.Y));
        m.Step(10);
        Assert.Equal((400, 600, 1), (m.Pose.X, m.Pose.Y, m.Pose.Share));
    }
}
