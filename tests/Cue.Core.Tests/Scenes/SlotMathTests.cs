using Cue.Core.Scenes;

namespace Cue.Core.Tests.Scenes;

public class SlotMathTests
{
    private static void NoneClash(IReadOnlyList<Box> boxes)
    {
        for (int i = 0; i < boxes.Count; i++)
        {
            Assert.InRange(boxes[i].X, 0, 1); Assert.InRange(boxes[i].Y, 0, 1);
            Assert.InRange(boxes[i].Right, 0, 1.0001); Assert.InRange(boxes[i].Bottom, 0, 1.0001);
            for (int j = i + 1; j < boxes.Count; j++) Assert.False(SlotMath.Clash(boxes[i], boxes[j]), $"{boxes[i]} and {boxes[j]}");
        }
    }

    [Fact]
    public void EverySlotIsOnTheScreen()
    {
        foreach (var slot in Enum.GetValues<Slot>())
        {
            var b = SlotMath.Of(slot);
            Assert.False(b.Empty);
            NoneClash([b]);
        }
    }

    [Theory, InlineData(1), InlineData(2), InlineData(3), InlineData(4), InlineData(5), InlineData(6)]
    public void LayoutsFillTheScreenWithoutOverlap(int count)
    {
        var boxes = SlotMath.Layout(count);
        Assert.Equal(count, boxes.Count);
        NoneClash(boxes);
        Assert.Equal(1, boxes.Sum(b => b.W * b.H), 6);
        // The first window is the main one: never smaller than another.
        Assert.All(boxes, b => Assert.True(boxes[0].W * boxes[0].H >= b.W * b.H - 1e-9));
    }

    [Fact]
    public void ManyWindowsStillGetPlaces() => Assert.Equal(11, SlotMath.Layout(11).Count);

    [Theory]
    [InlineData(1, 2, 1)]
    [InlineData(4, 2, 1)]
    [InlineData(5, 1, 1)]
    [InlineData(5, 2, 2)]
    [InlineData(6, 3, 2)]
    [InlineData(9, 3, 3)]
    public void SpreadUsesMoreScreensOnlyWhenItGetsCrowded(int count, int monitors, int used)
    {
        var spread = SlotMath.Spread(count, monitors);
        Assert.Equal(count, spread.Count);
        Assert.Equal(used, spread.Select(s => s.Monitor).Distinct().Count());
        foreach (var screen in spread.GroupBy(s => s.Monitor)) NoneClash([.. screen.Select(s => s.Place)]);
    }

    [Fact]
    public void SlotsThatFitAreKept()
    {
        Slot?[] wanted = [Slot.LeftWide, Slot.RightThird];
        Assert.Equal([SlotMath.Of(Slot.LeftWide), SlotMath.Of(Slot.RightThird)], SlotMath.Arrange(wanted));
    }

    [Fact]
    public void ASecondLeftGoesToTheRight()
    {
        Slot?[] wanted = [Slot.Left, Slot.Left];
        Assert.Equal([SlotMath.Of(Slot.Left), SlotMath.Of(Slot.Right)], SlotMath.Arrange(wanted));
    }

    [Fact]
    public void ThreeLeftsBecomeOneBigAndTwoStacked()
    {
        Slot?[] wanted = [Slot.Left, Slot.Left, Slot.Left];
        Assert.Equal(new[] { Slot.Left, Slot.TopRight, Slot.BottomRight }.Select(SlotMath.Of), SlotMath.Arrange(wanted));
    }

    [Fact]
    public void FullAndRightShareTheScreen()
    {
        Slot?[] wanted = [Slot.Full, Slot.Right];
        Assert.Equal([SlotMath.Of(Slot.Left), SlotMath.Of(Slot.Right)], SlotMath.Arrange(wanted));
        // The one that wants the right gets it, also when it comes first.
        wanted = [Slot.Right, Slot.Full];
        Assert.Equal([SlotMath.Of(Slot.Right), SlotMath.Of(Slot.Left)], SlotMath.Arrange(wanted));
    }

    [Fact]
    public void OddCombinationsNeverOverlap()
    {
        var slots = Enum.GetValues<Slot>();
        foreach (var a in slots) foreach (var b in slots) foreach (var c in slots)
        {
            Slot?[] wanted = [a, b, c];
            NoneClash(SlotMath.Arrange(wanted));
        }
    }

    [Fact]
    public void FourToSixClashingSlotsNeverOverlapAndAreFast()
    {
        var slots = Enum.GetValues<Slot>();
        var random = new Random(7);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int n = 0; n < 300; n++)
        {
            var wanted = Enumerable.Range(0, 4 + n % 3).Select(_ => (Slot?)slots[random.Next(slots.Length)]).ToArray();
            NoneClash(SlotMath.Arrange(wanted));
        }
        Assert.True(clock.ElapsedMilliseconds < 3000, $"{clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void ItemsKeepTheirOwnPlaceAndOthersFindRoom()
    {
        SceneItem[] items = [Make.Word(place: Make.LeftHalf), new() { Kind = PutKind.App, What = "Slack" }, new() { Kind = PutKind.App, What = "Mail", Minimized = true }];
        var placed = SlotMath.Arrange(items);
        Assert.Equal(Make.LeftHalf, placed[0].Place);
        Assert.Equal(Make.RightHalf, placed[1].Place);
        Assert.Null(placed[2].Place);
    }

    [Fact]
    public void ItemsWithoutAnyHintUseEveryScreen()
    {
        var items = Enumerable.Range(0, 6).Select(n => new SceneItem { Kind = PutKind.App, What = "App " + n }).ToList();
        Assert.Equal(2, SlotMath.Arrange(items, 2).Select(i => i.Monitor).Distinct().Count());
        Assert.Single(SlotMath.Arrange(items, 1).Select(i => i.Monitor).Distinct());
    }

    [Theory]
    [InlineData(0, 0, 1920, 1152)]
    [InlineData(-1920, 200, 1920, 1040)]
    [InlineData(1920, -300, 2560, 1400)]
    public void FractionsAndPixelsGoThereAndBack(double x, double y, double w, double h)
    {
        var work = new Box(x, y, w, h);
        foreach (var slot in Enum.GetValues<Slot>())
        {
            var px = SlotMath.ToPixels(SlotMath.Of(slot), work);
            Assert.True(px.X >= work.X && px.Right <= work.Right && px.Y >= work.Y && px.Bottom <= work.Bottom);
            var again = SlotMath.ToPixels(SlotMath.ToFraction(px, work), work);
            Assert.InRange(again.X - px.X, -1, 1); Assert.InRange(again.W - px.W, -1, 1); Assert.InRange(again.Bottom - px.Bottom, -1, 1);
        }
    }

    [Fact]
    public void NeighboursTouchWithoutAGap()
    {
        var work = new Box(0, 0, 1919, 1151);
        var left = SlotMath.ToPixels(SlotMath.Of(Slot.LeftWide), work);
        var right = SlotMath.ToPixels(SlotMath.Of(Slot.RightThird), work);
        Assert.Equal(left.Right, right.X);
        Assert.Equal(work.Right, right.Right);
    }

    [Fact]
    public void AWindowThatIsTooBigStaysOnTheScreen()
    {
        var work = new Box(0, 0, 1280, 720);
        Assert.Equal(new Box(480, 0, 800, 720), SlotMath.Inside(new Box(853, 0, 800, 900), work));
        Assert.Equal(new Box(0, 0, 320, 240), SlotMath.ToPixels(new Box(0, 0, 0.03, 0.03), work));
    }

    [Fact]
    public void AMissingMonitorFallsBackToTheMainOne()
    {
        Assert.Equal((1, true), SlotMath.Monitor(1, 2));
        Assert.Equal((0, false), SlotMath.Monitor(1, 1));
        Assert.Equal((0, false), SlotMath.Monitor(-1, 1));
    }
}
