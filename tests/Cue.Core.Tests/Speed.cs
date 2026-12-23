using System.Diagnostics;

namespace Cue.Core.Tests;

/// <summary>
/// A test machine now and then stands still for a second or more. A test that must not wait for something holds that thing back
/// instead of looking at a clock. Where speed itself is the point, the best of a few tries counts: a pause hits one of them.
/// </summary>
internal static class Speed
{
    /// <summary>For what would otherwise never end.</summary>
    public static readonly TimeSpan Enough = TimeSpan.FromSeconds(30);

    public static void Under(int ms, Action what)
    {
        long best = long.MaxValue;
        for (var n = 0; n < 3 && best >= ms; n++)
        {
            var clock = Stopwatch.StartNew();
            what();
            best = Math.Min(best, clock.ElapsedMilliseconds);
        }
        Assert.True(best < ms, $"{best} ms at best, {ms} allowed");
    }
}
