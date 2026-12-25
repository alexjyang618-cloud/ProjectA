using Cue.Core.Language;

namespace Cue.Core.Look;

/// <summary>
/// When a picture of the control that is shown is taken, and when what was found in it changes the ring. One for each ring, asked by one
/// thread at a time. A page moves, blinks and answers to the pointer; the ring should not.
/// </summary>
public sealed class Tracing
{
    /// <summary>In ms: the first line waits so long for its shape, then a picture this often, and one that takes longer than Late is the last.</summary>
    public const int Wait = 150, Every = 400, Late = 1500;
    /// <summary>A picture that never stands still, such as a video, is left alone after so many shapes.</summary>
    private const int Most = 8;
    /// <summary>In units: two lines this close look the same.</summary>
    private const double Same = 1.5;
    /// <summary>In units. What is larger is a pane and no button.</summary>
    private const double Largest = 480;
    /// <summary>In pixels: so near to a secret no picture is taken.</summary>
    private const double Near = 80, NearWords = 240;

    private long last = long.MinValue / 2;
    private Box asked, shown;
    private ulong? print;
    private Traced? now;
    private int changes;
    private bool unsure;

    private Tracing(double scale) => Scale = scale;

    /// <summary>Pixels to a unit.</summary>
    public double Scale { get; }

    /// <summary>Null: this ring stays a rounded box, and no picture is taken.</summary>
    /// <param name="scale">Pixels to a unit where the control is.</param>
    public static Tracing? Of(Mark mark, Settings settings, double scale)
    {
        if (!settings.Pictures || !(scale > 0)) return null;
        var at = mark.Place;
        if (at.W < 6 || at.H < 6 || Math.Max(at.W, at.H) > Largest * scale) return null;
        // A field is a box, and what stands in it is the owner's. A row and an entry of a list are boxes too: the picture at their start is not all of them.
        if (mark.Control is { Role: "field" or "textarea" or "search" or "password" or "row" or "listitem" or "treeitem" or "slider" or Control.Words }) return null;
        if (Surface.Vault(mark.Seen)) return null;
        bool Close(Box b, double far) => new Box(b.X - far, b.Y - far, b.W + 2 * far, b.H + 2 * far).Hits(at);
        if (mark.Seen.Controls.Any(c => (Surface.Password(c) || Surface.Sensitive(c)) && Close(c.Box, Near))) return null;
        // An app that draws its own fields only has the words beside them.
        if (mark.Seen.Drawn.Any(c => new Control(0, "field", c.Label, c.Box) is var f && (Surface.Password(f) || Surface.Sensitive(f)) && Close(c.Box, NearWords))) return null;
        return new(scale);
    }

    /// <summary>What has to be in the picture.</summary>
    public Box Around(Box control) { var m = Math.Ceiling(Tracer.Margin * Scale); return new(control.X - m, control.Y - m, control.W + 2 * m, control.H + 2 * m); }

    /// <summary>A picture is wanted now.</summary>
    /// <param name="still">The control is where it was a moment ago. While it moves, its picture and its place do not belong together.</param>
    public bool Due(long ms, Box control, bool still)
    {
        if (changes >= Most || ms - last < Every || last > 0 && !still) return false;
        (last, asked) = (ms, control);
        return true;
    }

    /// <summary>It differs from the last one. The same picture needs no second look.</summary>
    public bool New(ulong print)
    {
        if (print == this.print && Alike(asked, shown) && !unsure) return false;
        this.print = print;
        return true;
    }

    /// <summary>What the ring changes to. Null: it stays as it is.</summary>
    /// <param name="found">Null: there was no picture, or the last one again.</param>
    public Traced? Take(Traced? found)
    {
        if (found is not { } f) return null;
        if (now is { } was && Alike(asked, shown))
        {
            // Lost once is an odd moment, such as a pointer that turns into a hand or a page that is drawn anew. Lost twice is lost.
            if (f.Path is null && was.Path is not null && !unsure) { unsure = true; return null; }
            unsure = false;
            if (f.Path is null ? was.Path is null && f.Dark == was.Dark : was.Path is { } old && f.Dark == was.Dark && f.Path.Near(old, Same * Scale)) return null;
        }
        unsure = false;
        (now, shown) = (f, asked);
        changes++;
        return f;
    }

    /// <summary>The line that was found for a control of this size fits it now. When only a part of it can still be seen, it does not.</summary>
    public static bool Alike(Box a, Box b) => Math.Abs(a.W - b.W) <= 1.5 && Math.Abs(a.H - b.H) <= 1.5;
}
