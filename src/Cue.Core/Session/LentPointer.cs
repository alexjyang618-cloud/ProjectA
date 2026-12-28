namespace Cue.Core.Session;

/// <summary>
/// The owner's pointer while Cue has it, for a drag or to rest it on a control. What they do with the mouse meanwhile is kept from Windows, because it
/// would happen where Cue is. Two rules, both from an accident (docs/ARCHITECTURE.md, "Side by side"):
///
/// Nothing they did is done for them later. A click that was made without seeing where it goes is no click, and by then something else may lie there.
/// It only means that they want their pointer back, and that ends the loan.
///
/// The pointer goes back to where it was borrowed. A mouse says how far it moved, a tablet, a remote desktop or a virtual machine says where it is, and
/// a hook cannot tell the two apart. Adding up places as if they were ways leads off every screen.
///
/// No Windows calls. One thread tells it what the mouse does, another one lends and gives back.
/// </summary>
public sealed class LentPointer
{
    public enum Did { Move, Wheel, Press, Release }

    private readonly Lock gate = new();
    /// <summary>Buttons whose press was kept: their release is kept as well, also when the pointer is back by then.</summary>
    private readonly HashSet<int> owed = [];
    private (int X, int Y) home;
    private bool lent, wanted;

    /// <summary>Cue has it now.</summary>
    public bool Lent { get { lock (gate) return lent; } }
    /// <summary>They pressed a button since: whatever Cue does with it ends now.</summary>
    public bool Wanted { get { lock (gate) return wanted; } }

    /// <summary>Raised at the first press during a loan, from the thread that <see cref="Sees"/> is called on.</summary>
    public event Action? Wants;

    /// <param name="x">Where it is, in screen pixels.</param>
    public void Lend(int x, int y) { lock (gate) (home, lent, wanted) = ((x, y), true, false); }

    /// <summary>What the owner does with the mouse. True: it is kept from Windows.</summary>
    /// <param name="button">Any number that is the same for the press and the release of one button.</param>
    public bool Sees(Did what, int button = 0)
    {
        bool first;
        lock (gate)
        {
            if (what == Did.Release) return owed.Remove(button) || lent;
            if (!lent) { if (what == Did.Press) owed.Remove(button); return false; }
            if (what != Did.Press) return true;
            owed.Add(button);
            first = !wanted;
            wanted = true;
        }
        if (first) Wants?.Invoke();
        return true;
    }

    /// <summary>The loan is over. Where it goes: where it was borrowed, or the nearest place that a monitor still shows.</summary>
    /// <param name="monitors">All of them, in screen pixels. Those to the left of the main one or above it have negative places.</param>
    public (int X, int Y) Back(IReadOnlyList<Box> monitors)
    {
        lock (gate) { lent = false; return On(home.X, home.Y, monitors); }
    }

    /// <summary>The place itself when a monitor shows it, else the nearest one that does. Not merely inside the box around all monitors: that has empty corners.</summary>
    public static (int X, int Y) On(int x, int y, IReadOnlyList<Box> monitors)
    {
        var best = (X: x, Y: y);
        var least = double.MaxValue;
        foreach (var m in monitors)
        {
            if (m.W < 1 || m.H < 1) continue;
            int nearX = (int)Math.Clamp(x, m.X, m.Right - 1), nearY = (int)Math.Clamp(y, m.Y, m.Bottom - 1);
            var far = Math.Pow((double)nearX - x, 2) + Math.Pow((double)nearY - y, 2);
            if (far < least) (best, least) = ((nearX, nearY), far);
        }
        return best;
    }
}
