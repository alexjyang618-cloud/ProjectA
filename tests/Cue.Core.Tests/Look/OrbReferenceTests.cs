using System.Runtime.CompilerServices;
using System.Text.Json;
using Cue.Core.Look;

namespace Cue.Core.Tests.Look;

/// <summary>The dots do what they do in the approved drawing. orb-reference.mjs runs the drawing and writes down what it shows.</summary>
public class OrbReferenceTests
{
    private const double Near = 1e-8;
    private static readonly JsonDocument Reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(Here(), "orb-reference.json")));
    private static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    public static TheoryData<string> Runs => [.. Reference.RootElement.EnumerateArray().Select(r => r.GetProperty("name").GetString()!)];

    [Theory]
    [MemberData(nameof(Runs))]
    public void Moves_as_drawn(string name)
    {
        var run = Reference.RootElement.EnumerateArray().First(r => r.GetProperty("name").GetString() == name);
        var orb = new OrbField(Look(run.GetProperty("start")));
        var (done, moments) = (0, 0);
        foreach (var act in run.GetProperty("did").EnumerateArray())
        {
            done++;
            if (act.TryGetProperty("set", out var look)) orb.Set(Look(look));
            else if (act.TryGetProperty("level", out var level)) orb.Level = level.GetDouble();
            else if (act.TryGetProperty("step", out var ms)) for (var i = act.GetProperty("times").GetInt32(); i > 0; i--) orb.Step(ms.GetDouble());
            else { Same(orb.Dots, act, $"{name}, line {done}, {orb.Look}"); moments++; }
        }
        Assert.True(moments > 1);
    }

    private static OrbLook Look(JsonElement name) => Enum.Parse<OrbLook>(name.GetString()!);

    private static void Same(ReadOnlySpan<OrbDot> dots, JsonElement want, string where)
    {
        var each = want.GetProperty("dots").EnumerateArray().Select(v => v.GetDouble()).ToArray();
        var from = want.GetProperty("from").GetInt32();
        Assert.Equal(OrbField.Count / 10 * 4, each.Length);
        for (var n = 0; n < each.Length / 4; n++)
        {
            var d = dots[from + n * 10];
            var off = Math.Max(Math.Max(Math.Abs(d.X - each[n * 4]), Math.Abs(d.Y - each[n * 4 + 1])), Math.Max(Math.Abs(d.R - each[n * 4 + 2]), Math.Abs(d.A - each[n * 4 + 3])));
            Assert.True(off < Near, $"{where}: dot {from + n * 10} is {off} away");
        }
        // The others only as sums with a weight for each dot. Two dots in each other's place would show.
        double[] sums = [0, 0, 0, 0];
        for (var i = 0; i < dots.Length; i++)
        {
            var d = dots[i];
            sums[0] += d.X * (i + 1); sums[1] += d.Y * (i + 1); sums[2] += d.R * (i + 1); sums[3] += d.A * (i + 1);
        }
        foreach (var (sum, expected) in sums.Zip(want.GetProperty("sums").EnumerateArray().Select(v => v.GetDouble())))
            Assert.True(Math.Abs(sum - expected) < 1e-5, $"{where}: the sum is {sum} and should be {expected}");
    }
}
