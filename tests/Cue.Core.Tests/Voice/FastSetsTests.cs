using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class FastSetsTests
{
    /// <summary>Cores of each level with one or two logical processors each. The ids begin at 256, as those of Windows do.</summary>
    private static List<CpuSet> Chip(params (int Cores, int Each, int Level)[] kinds)
    {
        var made = new List<CpuSet>();
        foreach (var (cores, each, level) in kinds)
            for (var i = 0; i < cores * each; i++) made.Add(new((uint)(256 + made.Count), level));
        return made;
    }

    [Fact]
    public void On_a_chip_with_two_kinds_of_cores_the_recogniser_gets_the_fast_ones()
    {
        var chip = Chip((8, 1, 0), (6, 2, 1), (2, 1, 0));       // the laptop this was measured on
        Assert.Equal(Enumerable.Range(264, 12).Select(i => (uint)i), FastSets.For(chip, 8));
        Assert.Equal(12, FastSets.For(chip, 4).Length);
        Assert.Equal(8, FastSets.For(Chip((4, 2, 1), (8, 1, 0)), 4).Length);
    }

    [Fact]
    public void Where_the_fast_ones_are_too_few_or_all_are_alike_Windows_decides()
    {
        Assert.Empty(FastSets.For(Chip((2, 2, 1), (8, 1, 0)), 4));
        Assert.Empty(FastSets.For(Chip((4, 2, 1), (8, 1, 0)), 8));
        Assert.Empty(FastSets.For(Chip((8, 2, 0)), 4));
        Assert.Empty(FastSets.For([], 4));
    }
}
