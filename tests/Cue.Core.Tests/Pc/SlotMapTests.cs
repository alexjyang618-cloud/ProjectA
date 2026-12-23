using Cue.Core.Pc;

namespace Cue.Core.Tests.Pc;

public class SlotMapTests
{
    /// <summary>A 1920x1200 laptop screen with a taskbar, and an odd-sized one to its left with a taskbar on top.</summary>
    public static TheoryData<double, double, double, double, double> Screens => new()
    {
        { 0, 0, 1920, 1152, 0 }, { 0, 0, 1920, 1152, 8 }, { -2561, 47, 2561, 1393, 0 }, { -2561, 47, 2561, 1393, 7 }, { 1920, -300, 1080, 1872, 12 }, { 0, 0, 1366, 720, 1 },
    };

    [Theory, MemberData(nameof(Screens))]
    public void Every_slot_is_inside_and_whole(double x, double y, double w, double h, double gap)
    {
        var area = new Box(x, y, w, h);
        foreach (var slot in Enum.GetValues<Slot>())
        {
            var b = SlotMap.Place(slot, area, gap);
            Assert.False(b.Empty);
            Assert.True(b.X >= area.X && b.Y >= area.Y && b.Right <= area.Right && b.Bottom <= area.Bottom, $"{slot} {b}");
            Assert.All(new[] { b.X, b.Y, b.W, b.H }, v => Assert.Equal(Math.Round(v), v));
        }
    }

    [Theory, MemberData(nameof(Screens))]
    public void Neighbours_tile_without_overlap_or_holes(double x, double y, double w, double h, double gap)
    {
        var area = new Box(x, y, w, h);
        Box At(Slot s) => SlotMap.Place(s, area, gap);
        foreach (var row in new Slot[][]
        {
            [Slot.Left, Slot.Right], [Slot.TopLeft, Slot.TopRight], [Slot.BottomLeft, Slot.BottomRight],
            [Slot.LeftThird, Slot.MiddleThird, Slot.RightThird], [Slot.LeftWide, Slot.RightThird], [Slot.LeftThird, Slot.RightWide],
        })
        {
            Assert.InRange(At(row[0]).X - area.X, gap - 1, gap + 1);
            Assert.InRange(area.Right - At(row[^1]).Right, gap - 1, gap + 1);
            for (int i = 1; i < row.Length; i++) Assert.InRange(At(row[i]).X - At(row[i - 1]).Right, gap == 0 ? 0 : gap - 1, gap == 0 ? 0 : gap + 1);
        }
        foreach (var (top, bottom) in new[] { (Slot.Top, Slot.Bottom), (Slot.TopLeft, Slot.BottomLeft), (Slot.TopRight, Slot.BottomRight) })
            Assert.InRange(At(bottom).Y - At(top).Bottom, gap == 0 ? 0 : gap - 1, gap == 0 ? 0 : gap + 1);
    }

    [Fact]
    public void Places_are_what_their_names_say()
    {
        var area = new Box(0, 0, 1920, 1152);
        Assert.Equal(area, SlotMap.Place(Slot.Full, area));
        Assert.Equal(new Box(0, 0, 960, 1152), SlotMap.Place(Slot.Left, area));
        Assert.Equal(new Box(960, 576, 960, 576), SlotMap.Place(Slot.BottomRight, area));
        Assert.Equal(new Box(1280, 0, 640, 1152), SlotMap.Place(Slot.RightThird, area));
        var center = SlotMap.Place(Slot.Center, area);
        Assert.InRange(center.MidX, 959, 961);
        Assert.InRange(center.MidY, 575, 577);
    }

    [Fact]
    public void Odd_input_does_no_harm()
    {
        Assert.Equal(0, SlotMap.Place(Slot.Left, new Box(0, 0, 0, 0)).W);
        Assert.False(SlotMap.Place(Slot.Left, new Box(0, 0, 800, 600), 5000).Empty);
        Assert.Equal(new Box(0, 0, 400, 600), SlotMap.Place(Slot.Left, new Box(0, 0, 800, 600), -20));
    }
}
