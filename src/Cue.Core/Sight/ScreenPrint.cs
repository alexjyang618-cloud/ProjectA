namespace Cue.Core.Sight;

/// <summary>
/// What a window looked like, as one number for each of 640 parts of it: two prints differ exactly where something changed. So Cue tells
/// whether a window still moves, without keeping a picture of it.
/// </summary>
public static class ScreenPrint
{
    public const int Columns = 32, Rows = 20;

    /// <param name="pixels">Row by row.</param>
    public static uint[] Of(ReadOnlySpan<uint> pixels, int w, int h)
    {
        var cells = new uint[Columns * Rows];
        // Not from 0: a part that is all black would stay 0, and that means covered.
        Array.Fill(cells, 17u);
        for (var y = 0; y < h; y++)
        {
            var line = pixels.Slice(y * w, w);
            var row = y * Rows / h * Columns;
            for (var c = 0; c < Columns; c++)
            {
                var hash = cells[row + c];
                foreach (var p in line[(c * w / Columns)..((c + 1) * w / Columns)]) hash = hash * 31 + p;
                cells[row + c] = hash;
            }
        }
        for (var i = 0; i < cells.Length; i++) if (cells[i] == Covered) cells[i] = 1;
        return cells;
    }

    /// <summary>The number of a part that something else lies over.</summary>
    public const uint Covered = 0;

    /// <summary>The parts that look different. One that was covered in either print says nothing about the window.</summary>
    public static List<int> Changed(uint[] a, uint[] b)
    {
        var changed = new List<int>();
        for (var i = 0; i < a.Length && i < b.Length; i++) if (a[i] != b[i] && a[i] != Covered && b[i] != Covered) changed.Add(i);
        return changed;
    }

    /// <summary>What lies over the window counts as nothing, whatever it does there.</summary>
    /// <param name="area">What the print is of, in pixels of the screen.</param>
    /// <param name="over">The places that something else covers. One that covers most of the area is not used: then nothing would be left to see.</param>
    public static void Blank(uint[] cells, Box area, IEnumerable<Box> over)
    {
        if (area.Empty) return;
        double cw = area.W / Columns, ch = area.H / Rows;
        foreach (var o in over)
        {
            double w = Math.Min(o.Right, area.Right) - Math.Max(o.X, area.X), h = Math.Min(o.Bottom, area.Bottom) - Math.Max(o.Y, area.Y);
            if (!(w > 0 && h > 0) || w * h >= 0.5 * area.W * area.H) continue;
            for (var i = 0; i < cells.Length; i++)
                if (o.Hits(new(area.X + i % Columns * cw, area.Y + i / Columns * ch, cw, ch))) cells[i] = Covered;
        }
    }
}
