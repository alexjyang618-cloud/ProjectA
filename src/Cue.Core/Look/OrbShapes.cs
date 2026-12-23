// The ball, the spiral arms and the way dots are handed out are adapted from Thinking Orbs 0.1.2 by Yogesh (MIT, thinking-orbs-LICENSE.txt).
namespace Cue.Core.Look;

/// <summary>Where the dots of the orb can be. Everything here is worked out once.</summary>
internal static class OrbShapes
{
    public const double Tau = Math.PI * 2, Rad = Math.PI / 180;
    /// <summary>Dots that leave the ball together to draw a shape. Always the same number, so one shape turns into the other.</summary>
    public const int Crew = 24;

    /// <summary>240 places spread evenly over a ball of radius 1.</summary>
    public static readonly (double X, double Y, double Z)[] Ball = MakeBall(OrbField.Count);

    /// <summary>The arrow of a mouse pointer: rows of dots, x right and y down from its tip.</summary>
    public static readonly (double X, double Y)[] Arrow = MakeArrow([0], [0, 1], [0, 1, 2], [0, 1, 2, 3], [0, 1, 2, 3, 4], [0, 1, 2, 3], [0, 2.3, 3.3], [2.8, 3.8]);

    /// <summary>Three lines of words, one dot a letter, in the order they are typed. Y goes up.</summary>
    public static readonly (double X, double Y)[] Lines = MakeLines("xxxx xxxx", "xxx xxxxxx", "xxxx xxx");

    /// <summary>The same 240 dots as eight spiral arms.</summary>
    public static (double X, double Y, double Z)[] Arms => ArmsTable.All;
    /// <summary>The 24 dots around each dot, nearest first.</summary>
    public static int[][] Near => NearTable.All;

    // Classes of their own: they take some milliseconds and are made when first asked for (see OrbField.Warm).
    private static class ArmsTable { public static readonly (double X, double Y, double Z)[] All = MakeArms(Ball); }
    private static class NearTable { public static readonly int[][] All = MakeNear(Ball, 24); }

    /// <summary>A number from 0 to 1 that looks like chance and is always the same for the same n.</summary>
    public static double Hash(double n) { var s = Math.Sin(n * 127.1) * 43758.5453; return s - Math.Floor(s); }

    /// <summary>
    /// Gives each of a things one of b places, the nearest pairs first. Of pairs that are equally near, the one with the lower
    /// thing, then the lower place, comes first. An infinite cost means never. -1 where nothing was left.
    /// </summary>
    public static void Pair(int a, int b, Func<int, int, double> cost, Span<int> got)
    {
        // Each thing remembers its nearest free place and looks again only when somebody else has taken it.
        Span<int> best = stackalloc int[a];
        Span<double> least = stackalloc double[a];
        Span<bool> taken = stackalloc bool[b];
        got[..a].Fill(-1);
        for (var i = 0; i < a; i++) (best[i], least[i]) = Nearest(i, b, cost, taken);
        while (true)
        {
            var next = -1;
            for (var i = 0; i < a; i++) if (got[i] < 0 && best[i] >= 0 && (next < 0 || least[i] < least[next])) next = i;
            if (next < 0) return;
            if (taken[best[next]]) { (best[next], least[next]) = Nearest(next, b, cost, taken); continue; }
            got[next] = best[next];
            taken[best[next]] = true;
        }
    }

    private static (int Place, double Cost) Nearest(int i, int b, Func<int, int, double> cost, ReadOnlySpan<bool> taken)
    {
        var (place, least) = (-1, double.PositiveInfinity);
        for (var j = 0; j < b; j++) if (!taken[j] && cost(i, j) is var c && c < least) (place, least) = (j, c);
        return (place, least);
    }

    private static (double, double, double)[] MakeBall(int n)
    {
        var golden = Math.PI * (3 - Math.Sqrt(5));
        var all = new (double, double, double)[n];
        for (var i = 0; i < n; i++)
        {
            double y = 1 - 2 * (i + 0.5) / n, r = Math.Sqrt(1 - y * y), turn = i * golden;
            all[i] = (r * Math.Cos(turn), y, r * Math.Sin(turn));
        }
        return all;
    }

    private static (double, double)[] MakeArrow(params double[][] rows) => [.. rows.SelectMany((row, y) => row.Select(x => (x * 0.148, y * 0.148)))];

    private static (double, double)[] MakeLines(params string[] lines) =>
        [.. lines.SelectMany((line, row) => line.Select((c, at) => (c, at)).Where(l => l.c == 'x').Select(l => (-0.57 + l.at * 0.127, 0.34 - row * 0.34)))];

    private static double Far((double X, double Y, double Z) a, (double X, double Y, double Z) b) =>
        (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z);

    /// <summary>Eight spiral arms of exactly as many dots as the ball has, each given to the dot of the ball that is nearest.</summary>
    private static (double, double, double)[] MakeArms((double, double, double)[] ball)
    {
        var n = ball.Length;
        List<(double, double, double)>? best = null;
        for (var about = n * 0.7; about < n * 1.5; about += 0.25)
        {
            var arms = Wind(about);
            if (arms.Count >= n && (best is null || arms.Count < best.Count)) best = arms;
            if (arms.Count == n) break;
        }
        while (best!.Count > n) best.RemoveAt((int)Math.Floor(Hash(best.Count) * best.Count));
        var place = new int[n];
        Pair(n, n, (i, j) => Far(ball[i], best[j]), place);
        return [.. place.Select(j => best[j])];
    }

    private static List<(double, double, double)> Wind(double about)
    {
        const int arms = 8;
        double gap = Math.Sqrt(4 * Math.PI / about), along = 0.6 * gap;
        var all = new List<(double, double, double)>();
        for (var m = 0; m < arms; m++)
        {
            // Not every arm reaches the poles, or they would crowd there.
            double room = m > 0 ? m & -m : arms, end = Math.Min(85 * Rad, Math.Acos(Math.Min(1, gap * arms / (Tau * room))));
            for (var lat = -end + m * 0.618 % 1 * along; lat <= end; lat += along / Math.Sqrt(1 + Math.Cos(lat) * Math.Cos(lat)))
            {
                var lon = (double)m / arms * Tau - lat;
                all.Add((Math.Cos(lat) * Math.Cos(lon), Math.Sin(lat), Math.Cos(lat) * Math.Sin(lon)));
            }
        }
        return all;
    }

    private static int[][] MakeNear((double, double, double)[] ball, int many) =>
        [.. ball.Select((p, i) => Enumerable.Range(0, ball.Length).Where(j => j != i).OrderBy(j => Far(p, ball[j])).Take(many).ToArray())];
}
