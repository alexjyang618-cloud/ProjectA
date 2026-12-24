using Cue.Core.Language;

namespace Cue.Core.Sight;

/// <summary>Something the app itself told about its window: a place, and how many letters stand for it.</summary>
/// <param name="Reading">Text to read, and not the name of a button or a field.</param>
/// <param name="Editor">A place to write in that knows its own text, also when there is none yet.</param>
public readonly record struct Told(Box Box, int Letters, bool Reading, bool Editor = false);

/// <summary>
/// When a window is worth a picture for text recognition: it is large, a large part of it is a hole that the app says nothing about, and
/// there is little to read elsewhere. An article with a video has enough text of its own; a page of Google Docs has a hundred buttons and
/// not a word of the document.
/// </summary>
public static class Thin
{
    /// <summary>Smaller windows are questions and small tools, at 100 %.</summary>
    private const double LeastWidth = 480, LeastHeight = 320;
    /// <summary>The largest rectangle without anything in it, as a share of the window. An ordinary page has white space too, but not in one piece.</summary>
    public const double Hole = 0.3;
    /// <summary>Letters that a window of 1600 x 1000 has to read when it describes itself. Half a screen of an article has three times that.</summary>
    public const int Enough = 500;
    private const int Columns = 24, Rows = 16;

    /// <summary>The first and free test, with nothing but the controls. False for most windows, and then the app is not asked for its text.</summary>
    public static bool Maybe(Box window, double scale, IReadOnlyList<Told> controls) => Large(window, scale) && EmptyShare(window, scale, controls) >= Hole;

    /// <summary>With the pieces of text as well.</summary>
    public static bool Is(Box window, double scale, IReadOnlyList<Told> told)
    {
        if (!Large(window, scale) || EmptyShare(window, scale, told) < Hole) return false;
        var size = Math.Clamp(window.W * window.H / (1_600_000 * scale * scale), 0.4, 2);
        return told.Where(t => t.Reading && t.Box.Hits(window)).Sum(t => (long)t.Letters) < Enough * size;
    }

    /// <summary>Never of a password manager, also not of those that only Core knows.</summary>
    public static bool Allowed(string exe, string title, string? url) => !Surface.Vault(new ScreenState { App = "", Exe = exe, Title = title, Url = url });

    private static bool Large(Box window, double scale) => window.W >= LeastWidth * scale && window.H >= LeastHeight * scale;

    /// <summary>A box over a large part of the window with a name of two words says nothing about what is in it.</summary>
    internal static bool Speaks(Told t, Box window) => !t.Box.Empty && (t.Editor || t.Letters >= 40 || t.Letters > 0 && t.Box.W * t.Box.H <= 0.12 * window.W * window.H);

    /// <summary>The largest rectangle that nothing told touches, as a share of the window. Counted in cells, so a hair between two rows is no hole.</summary>
    internal static double EmptyShare(Box window, double scale, IReadOnlyList<Told> told)
    {
        if (window.Empty) return 0;
        double w = window.W / Columns, h = window.H / Rows;
        var full = new bool[Columns, Rows];
        foreach (var t in told)
        {
            if (!Speaks(t, window) || !t.Box.Hits(window)) continue;
            int Cell(double at, double size, int most) => Math.Clamp((int)Math.Floor(at / size), 0, most - 1);
            for (var x = Cell(t.Box.X - window.X, w, Columns); x <= Cell(t.Box.Right - 1 - window.X, w, Columns); x++)
                for (var y = Cell(t.Box.Y - window.Y, h, Rows); y <= Cell(t.Box.Bottom - 1 - window.Y, h, Rows); y++) full[x, y] = true;
        }
        // For each row as the lowest one: how far every column is empty upwards, and the best rectangle over neighbours.
        var most = 0;
        var up = new int[Columns];
        for (var y = 0; y < Rows; y++)
        {
            for (var x = 0; x < Columns; x++) up[x] = full[x, y] ? 0 : up[x] + 1;
            for (var x = 0; x < Columns; x++)
                for (int to = x, low = Rows; to < Columns && (low = Math.Min(low, up[to])) > 0; to++) most = Math.Max(most, low * (to - x + 1));
        }
        return (double)most / (Columns * Rows);
    }
}
