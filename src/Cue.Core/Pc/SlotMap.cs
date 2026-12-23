namespace Cue.Core.Pc;

/// <summary>Where a slot is on a monitor. Neighbouring slots share their edge exactly, so nothing overlaps and no pixel is left over.</summary>
public static class SlotMap
{
    /// <param name="workArea">The monitor without the taskbar, in physical pixels.</param>
    /// <param name="gap">Pixels kept free around the windows and between two neighbours.</param>
    public static Box Place(Slot slot, Box workArea, double gap = 0)
    {
        var (x0, y0, x1, y1) = Part(slot);
        // Half the gap goes to the monitor's edge and half to each window: neighbours end up one full gap apart.
        var half = Math.Clamp(gap, 0, Math.Max(0, Math.Min(workArea.W, workArea.H) / 8)) / 2;
        double x = workArea.X + half, y = workArea.Y + half, w = workArea.W - 2 * half, h = workArea.H - 2 * half;
        double left = Whole(x + w * x0 + half), top = Whole(y + h * y0 + half);
        double right = Whole(x + w * x1 - half), bottom = Whole(y + h * y1 - half);
        return new Box(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    /// <summary>Left, top, right and bottom as fractions of the work area.</summary>
    private static (double, double, double, double) Part(Slot slot) => slot switch
    {
        Slot.Left => (0, 0, 0.5, 1),
        Slot.Right => (0.5, 0, 1, 1),
        Slot.Top => (0, 0, 1, 0.5),
        Slot.Bottom => (0, 0.5, 1, 1),
        Slot.TopLeft => (0, 0, 0.5, 0.5),
        Slot.TopRight => (0.5, 0, 1, 0.5),
        Slot.BottomLeft => (0, 0.5, 0.5, 1),
        Slot.BottomRight => (0.5, 0.5, 1, 1),
        Slot.LeftThird => (0, 0, 1 / 3.0, 1),
        Slot.MiddleThird => (1 / 3.0, 0, 2 / 3.0, 1),
        Slot.RightThird => (2 / 3.0, 0, 1, 1),
        Slot.LeftWide => (0, 0, 2 / 3.0, 1),
        Slot.RightWide => (1 / 3.0, 0, 1, 1),
        Slot.Center => (0.18, 0.08, 0.82, 0.92),
        _ => (0, 0, 1, 1),
    };

    /// <summary>Rounds halves the same way on both sides of zero, so a left-hand monitor tiles like the main one.</summary>
    private static double Whole(double v) => Math.Floor(v + 0.5);
}
