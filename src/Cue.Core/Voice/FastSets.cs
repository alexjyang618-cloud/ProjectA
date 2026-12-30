namespace Cue.Core.Voice;

/// <summary>One logical processor as Windows describes it. Level: the higher, the faster the core; all the same on most PCs.</summary>
public readonly record struct CpuSet(uint Id, int Level);

/// <summary>Which logical processors the recogniser should stay on.</summary>
public static class FastSets
{
    /// <summary>
    /// Those of the fast cores, or none for "leave it to Windows". A decode is as slow as its slowest thread, and on a chip with two kinds
    /// of cores a third of the threads ran on the slow ones (measured). Only where enough fast ones are left for everything else.
    /// </summary>
    public static uint[] For(IReadOnlyCollection<CpuSet> all, int threads)
    {
        if (all.Count == 0) return [];
        var top = all.Max(s => s.Level);
        var fast = all.Where(s => s.Level == top).ToList();
        return fast.Count == all.Count || fast.Count < threads + Free ? [] : [.. fast.Select(s => s.Id)];
    }

    /// <summary>This many of the fast ones are more than the recogniser has threads, so that what the owner looks at stays quick.</summary>
    private const int Free = 4;
}
