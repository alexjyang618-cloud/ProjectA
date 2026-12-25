namespace Cue.Core.Sight;

/// <summary>
/// Does the owner mean something with where the mouse pointer is? Most of the time it lies where the last work left it. It counts when the
/// owner moved it in the last seconds, before or while talking, and neither typed since nor got another window or page under it: then
/// it lies where a click left it. Safe from any thread.
/// </summary>
public sealed class PointerRest
{
    /// <summary>Long enough to point, look and say a sentence.</summary>
    public const int FreshMs = 20_000;
    /// <summary>A hand on the mouse, or a finger on a touchpad, is never quite still.</summary>
    public const int Still = 6;
    private const long Never = long.MinValue / 2;

    private readonly Lock gate = new();
    private (double X, double Y)? rested;
    private long movedAt = Never, typedAt = Never;
    private int over;

    /// <param name="window">Tells the window in front and its page from others. Null: Cue's own is in front, and nobody knows.</param>
    /// <param name="cues">Cue put it there.</param>
    public void Saw(double x, double y, long now, int? window, bool cues = false)
    {
        lock (gate)
        {
            // At first sight nobody knows how long it has been there.
            if (rested is not { } was) { rested = (x, y); return; }
            if (cues) { (rested, movedAt) = ((x, y), Never); return; }
            if (Math.Abs(x - was.X) <= Still && Math.Abs(y - was.Y) <= Still) return;
            (rested, movedAt) = ((x, y), now);
            if (window is { } w) over = w;
        }
    }

    /// <summary>From the key hook, so it waits for nobody.</summary>
    public void Typed(long now) => Interlocked.Exchange(ref typedAt, now);

    public bool Means(long now, int window)
    {
        lock (gate) return now - movedAt <= FreshMs && Interlocked.Read(ref typedAt) <= movedAt && over == window;
    }

    /// <summary>Keys that write, or move what is on the page. The talk key, Ctrl and the like do neither.</summary>
    public static bool Writes(uint key) => key is >= 0x20 and <= 0x28 or >= 0x30 and <= 0x5A or >= 0x60 and <= 0x6F or >= 0xBA and <= 0xE2 or 0x08 or 0x09 or 0x0D or 0x2E;

    /// <summary>One number for a window and its page. Only the letters of the title: "(3) Inbox" and a clock in it change by themselves.</summary>
    public static int Window(long handle, string title)
    {
        var h = new HashCode();
        h.Add(handle);
        foreach (var c in title) if (char.IsLetter(c)) h.Add(char.ToLowerInvariant(c));
        return h.ToHashCode();
    }
}

/// <summary>What the app says lies under the pointer.</summary>
/// <param name="Kind">"text" or "picture", else empty.</param>
public sealed record Under(double X, double Y, Box Box, string Kind = "", string Name = "");

/// <summary>From what the app says to what Claude is told: the numbered control, the recognised line, a text, a picture, or only the place.</summary>
public static class PointerSpot
{
    private const double Pad = 4;

    /// <summary>Null when it lies outside of the window.</summary>
    public static Pointed? On(Under at, Box window, IReadOnlyList<Control> controls, IReadOnlyList<Control> drawn)
    {
        if (!Has(window, at, 0)) return null;
        var place = new Pointed(at.X, at.Y);
        // The smallest: the button and not its row. What the app names has to lie in it, or it is under a dialog or a header that covers it.
        if (controls.Where(c => Has(c.Box, at, 0) && Inside(at.Box, c.Box)).MinBy(c => c.Box.W * c.Box.H) is { } control) return place with { N = control.N };
        if (drawn.Where(c => Has(c.Box, at, Pad)).MinBy(c => c.Box.W * c.Box.H) is { } line) return place with { N = line.N };
        if (at.Kind == "text" && at.Name.Length > 0) return place with { Kind = at.Kind, Name = at.Name };
        // A nameless picture behind all of a page is its background.
        if (at.Kind == "picture" && (at.Name.Length > 0 || at.Box.W * at.Box.H < 0.6 * window.W * window.H)) return place with { Kind = at.Kind, Name = at.Name };
        return place;
    }

    private static bool Has(Box b, Under at, double pad) => !b.Empty && at.X >= b.X - pad && at.X < b.Right + pad && at.Y >= b.Y - pad && at.Y < b.Bottom + pad;

    private static bool Inside(Box inner, Box outer)
    {
        if (inner.Empty) return false;
        double w = Math.Min(inner.Right, outer.Right) - Math.Max(inner.X, outer.X), h = Math.Min(inner.Bottom, outer.Bottom) - Math.Max(inner.Y, outer.Y);
        return w > 0 && h > 0 && w * h >= 0.6 * inner.W * inner.H;
    }
}
