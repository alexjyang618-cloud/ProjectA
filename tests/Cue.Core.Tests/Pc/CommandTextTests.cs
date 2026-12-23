using Cue.Core.Pc;

namespace Cue.Core.Tests.Pc;

public class CommandTextTests
{
    [Fact]
    public void Short_output_stays_whole()
    {
        var cap = new OutputCap(6000);
        foreach (var part in new[] { "one\r\n", "two\r\n" }) cap.Add(part);
        Assert.Equal("one\ntwo", cap.Text());
        Assert.Equal("", new OutputCap(100).Text());
        var exact = new OutputCap(300);
        for (int i = 0; i < 300; i++) exact.Add("x");
        Assert.Equal(new string('x', 300), exact.Text());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(17)]
    [InlineData(4096)]
    [InlineData(200_000)]
    public void Long_output_keeps_its_start_and_end(int piece)
    {
        var all = string.Join('\n', Enumerable.Range(1, 40_000).Select(i => $"line {i}"));
        var cap = new OutputCap(6000);
        for (int at = 0; at < all.Length; at += piece) cap.Add(all.AsSpan(at, Math.Min(piece, all.Length - at)));
        var text = cap.Text();
        Assert.True(text.Length <= 6000, text.Length.ToString());
        Assert.StartsWith("line 1\nline 2\n", text);
        Assert.EndsWith("line 40000", text);
        Assert.Matches(@"\.\.\. \d+ characters left out \.\.\.", text);
        Assert.InRange(cap.Text(1000).Length, 800, 1000);
    }

    [Fact]
    public void Output_loses_colours_padding_and_empty_lines()
    {
        Assert.Equal("red\n\nend", CommandText.Clean("\u001b[31mred\u001b[0m   \r\n\r\n\r\n\r\nend  \r\n"));
        Assert.Equal("a", CommandText.Clean("\uFEFFa\0"));
    }

    [Fact]
    public void Reports_errors_and_nothing()
    {
        Assert.Equal("(no output)", CommandText.Report("", "", 0));
        Assert.Equal("a\n\nErrors:\nb", CommandText.Report("a", "b", 1));
        Assert.Equal("a\nExit code 5", CommandText.Report("a", "", 5));
        Assert.Contains("stopped", CommandText.Report("", "", null));
        Assert.EndsWith("\nGet-Date # now", CommandText.Wrap("Get-Date # now"));
    }

    [Theory]
    [InlineData(50, 40, VolumeMove.Set, 40)]
    [InlineData(50, 140, VolumeMove.Set, 100)]
    [InlineData(50, null, VolumeMove.Up, 60)]
    [InlineData(95, null, VolumeMove.Up, 100)]
    [InlineData(5, null, VolumeMove.Down, 0)]
    [InlineData(50, 25, VolumeMove.Down, 25)]
    [InlineData(50, null, VolumeMove.Mute, 50)]
    public void Volume_moves(int now, int? level, VolumeMove move, int then) => Assert.Equal(then, VolumeMath.Next(now, level, move));
}
