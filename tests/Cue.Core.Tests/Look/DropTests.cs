using Cue.Core.Look;

namespace Cue.Core.Tests.Look;

public class DropTests
{
    private static Drop Orb() => new(-112, 0.66, 0.255, 0.34);

    private static List<double> Run(Drop d, double seconds, double frame = 1 / 60.0)
    {
        var seen = new List<double>();
        for (var t = 0.0; t < seconds; t += frame) { d.Step(frame); seen.Add(d.Value); }
        return seen;
    }

    [Fact]
    public void Comes_a_little_too_far_and_then_stands_still_in_its_place()
    {
        var d = Orb();
        d.Come();
        var way = Run(d, 1);
        Assert.InRange(way.Max(), 5, 9);
        Assert.InRange(way.IndexOf(way.Max()) / 60.0, 0.2, 0.3);
        Assert.InRange(way.Skip(way.IndexOf(way.Max())).Min(), -1.5, 0);       // back, and hardly past it
        Assert.Equal(0, d.Value);
        Assert.False(d.Step(0.016));
    }

    [Fact]
    public void Goes_with_a_small_dip_first()
    {
        var d = Orb();
        d.Jump(true);
        d.Go(0.06);
        var way = Run(d, 0.6);
        Assert.InRange(way.Max(), 1, 7);
        Assert.True(way.IndexOf(way.Max()) < 14);
        Assert.Equal(-112, d.Value);
        Assert.True(d.Away);
    }

    [Theory, InlineData(0.004), InlineData(0.0166), InlineData(0.033), InlineData(0.05)]
    public void The_way_does_not_depend_on_the_frames(double frame)
    {
        Drop a = Orb(), b = Orb();
        a.Come(0.075); b.Come(0.075);
        Run(a, 0.2, 0.001);
        Run(b, 0.2, frame);
        // The same moment, not the same number of steps.
        for (var t = Math.Ceiling(0.2 / frame - 1e-9) * frame; t > 0.2 + 1e-9; t = 0.2) Run(a, t - 0.2, 0.001);
        Assert.InRange(Math.Abs(a.Value - b.Value), 0, 1.2);
    }

    [Fact]
    public void Turns_round_on_the_way_without_a_jump()
    {
        var random = new Random(4);
        var d = Orb();
        var last = d.Value;
        for (var i = 0; i < 20000; i++)
        {
            if (random.Next(12) == 0) { if (d.Here) d.Go(random.NextDouble() * 0.1); else d.Come(random.NextDouble() * 0.1); }
            d.Step(1 / 60.0);
            Assert.True(Math.Abs(d.Value - last) < 40, $"jumped from {last} to {d.Value}");
            Assert.InRange(d.Value, -140, 60);
            last = d.Value;
        }
        d.Come();
        Run(d, 2);
        Assert.Equal(0, d.Value);
    }

    [Fact]
    public void Waits_only_when_it_is_out_of_sight()
    {
        var d = Orb();
        d.Come(0.075);
        d.Step(0.05);
        Assert.Equal(-112, d.Value);
        Run(d, 0.15);
        d.Go();
        Run(d, 0.15);
        var at = d.Value;
        d.Come(10);
        Run(d, 1.5);
        Assert.NotEqual(at, d.Value);
        Assert.Equal(0, d.Value);
    }

    [Theory, InlineData(0), InlineData(-1), InlineData(double.NaN)]
    public void A_strange_frame_changes_nothing(double dt)
    {
        var d = Orb();
        d.Come();
        d.Step(0.1);
        var at = d.Value;
        d.Step(dt);
        Assert.Equal(at, d.Value);
    }

    [Fact]
    public void Coming_and_going_twice_is_once()
    {
        var d = Orb();
        d.Come(); d.Step(0.1); d.Come(); d.Step(0.1);
        var e = Orb();
        e.Come(); e.Step(0.1); e.Step(0.1);
        Assert.Equal(e.Value, d.Value, 9);
        d.Jump(false); d.Go(); Assert.True(d.Away);
    }

    [Fact]
    public void The_curve_is_the_one_of_css()
    {
        Assert.Equal(0, Drop.Curve(0, 0.5, -0.22, 0.78, 0.5), 6);
        Assert.Equal(1, Drop.Curve(1, 0.5, -0.22, 0.78, 0.5), 6);
        Assert.Equal(0.8024, Drop.Curve(0.5, 0.25, 0.1, 0.25, 1), 3);     // "ease" at one half
    }
}
