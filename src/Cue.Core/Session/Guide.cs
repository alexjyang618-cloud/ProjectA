using System.Threading.Channels;

namespace Cue.Core.Session;

/// <summary>What came of a ring. Elsewhere: the owner did something else, or the control went away.</summary>
internal enum Shown { Done, Elsewhere, Nothing }

/// <summary>
/// The ring is up and it is the owner's turn. This decides when they have done what was shown: at a click on the control, and in a field once
/// they have stopped typing. While it lives their mouse and keyboard stop nothing.
/// </summary>
internal sealed class Guide : IDisposable
{
    /// <summary>Nobody touches anything for this long: the owner has moved on, and the ring goes without a word.</summary>
    public static readonly TimeSpan Idle = TimeSpan.FromSeconds(60);
    /// <summary>And this long at the most, whatever they do meanwhile: whoever reads on beside it has forgotten the ring.</summary>
    public static readonly TimeSpan Longest = Limits.Walk;
    /// <summary>The wheel has stopped, so what is under a ring that cannot follow is looked at again.</summary>
    internal static readonly TimeSpan Turned = TimeSpan.FromMilliseconds(500);
    /// <summary>After a click: a second one may follow, and the app needs a moment to react.</summary>
    internal static readonly TimeSpan Clicked = TimeSpan.FromMilliseconds(400);
    /// <summary>After the last key in a field, and after the click into it: they read and think before they type.</summary>
    internal static readonly TimeSpan Typed = TimeSpan.FromSeconds(2), Entered = TimeSpan.FromSeconds(6);
    /// <summary>A slider is dragged, and only the beginning of that is seen.</summary>
    internal static readonly TimeSpan Dragged = TimeSpan.FromSeconds(2);
    /// <summary>The control was there and is not any more, and nobody clicked: a finger or a pen, or the page went on by itself.</summary>
    internal static readonly TimeSpan Gone = TimeSpan.FromMilliseconds(1500);
    /// <summary>The ring stands this far off the control, and whoever clicks on its edge means it. In pixels.</summary>
    private const double Edge = 6;

    private readonly IKeys keys; private readonly IRing ring; private readonly Mark mark; private readonly Func<bool> held; private readonly Action<bool>? sight;
    private readonly Channel<Shown> came = Channel.CreateUnbounded<Shown>();
    private readonly object gate = new();
    private readonly ITimer due, idle, last;
    /// <summary>The ring has said where its control is, or that it is nowhere.</summary>
    private volatile bool looked;
    private Shown? pending;
    /// <summary>What is pending comes only from the control being out of sight, and is off when it comes back.</summary>
    private bool absent;
    private bool told, typing, over, old;

    /// <param name="held">The owner is talking or typing to Cue: that is no time in which nothing happens.</param>
    /// <param name="sight">The ring can be seen, or not any more.</param>
    public Guide(IKeys keys, IRing ring, Mark mark, TimeProvider time, Func<bool> held, Action<bool>? sight = null)
    {
        (this.keys, this.ring, this.mark, this.held, this.sight) = (keys, ring, mark, held, sight);
        due = time.CreateTimer(_ => Due(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        idle = time.CreateTimer(_ => Late(), null, Idle, Timeout.InfiniteTimeSpan);
        last = time.CreateTimer(_ => { lock (gate) old = true; Late(); }, null, Longest, Timeout.InfiniteTimeSpan);
        keys.Touched += OnTouched;
        ring.Sight += OnSight;
        keys.Guiding = true;
        ring.Show(mark);
    }

    /// <summary>The owner has done it, or it was given up.</summary>
    public bool Over { get { lock (gate) return over; } }

    private bool Field => mark.Control is { IsField: true } or { Role: "password" };

    /// <summary>The next thing that comes of it. After Elsewhere the ring still stands, and the owner may yet do what it shows.</summary>
    public Task<Shown> NextAsync(CancellationToken ct) => came.Reader.ReadAsync(ct).AsTask();

    /// <summary>The owner says that it is done.</summary>
    public void Said() => After(Shown.Done, TimeSpan.Zero);

    private void OnTouched(Touch touch)
    {
        var gone = false;
        lock (gate)
        {
            if (over) return;
            if (!old) idle.Change(Idle, Timeout.InfiniteTimeSpan);
            // Looking for it is not doing it. But words in a picture move away under their ring, which has nothing to go after.
            if (touch.Kind == TouchKind.Wheel)
            {
                if (mark.Control is null or { Role: Control.Words } && pending is null or Shown.Elsewhere && !typing && Inside(mark.Seen.Bounds, touch)) After(Shown.Elsewhere, Turned);
                return;
            }
            var on = touch.Kind == TouchKind.Click && On(touch);
            typing |= on && Field;
            // Whatever follows a click on the control belongs to it: the second half of a double click, a key in its menu.
            var what = on || typing || pending == Shown.Done || touch.Kind == TouchKind.Key && mark.Control is { IsField: true, Focused: true } ? Shown.Done : Shown.Elsewhere;
            gone = on && !Field;
            After(what, touch.Kind == TouchKind.Key ? Typed : on && Field ? Entered : on && mark.Control?.Role == "slider" ? Dragged : Clicked);
        }
        // It has said what it had to say, and what opens now is not to be covered.
        if (gone) ring.Hide();
    }

    private bool On(Touch t)
    {
        // Gone, covered or scrolled away: what is there now is something else. Only before the ring has looked is it where it was read.
        if ((ring.Now ?? (looked ? null : mark.Place)) is not { } place) return false;
        return t.X >= place.X - Edge && t.X <= place.Right + Edge && t.Y >= place.Y - Edge && t.Y <= place.Bottom + Edge;
    }

    private static bool Inside(Box window, Touch t) => window.Empty || t.X >= window.X && t.X <= window.Right && t.Y >= window.Y && t.Y <= window.Bottom;

    private void OnSight(bool on)
    {
        looked = true;
        lock (gate)
        {
            if (over) return;
            // Said once: for a control that is there but covered nobody has to look again and again.
            if (!on && pending is null && !told) { told = true; After(Shown.Elsewhere, Gone); absent = true; }
            else if (on)
            {
                if (absent) { pending = null; due.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan); }
                told = absent = false;
            }
        }
        sight?.Invoke(on);
    }

    private void After(Shown what, TimeSpan wait)
    {
        lock (gate)
        {
            if (over) return;
            (pending, absent) = (what, false);
            due.Change(wait, Timeout.InfiniteTimeSpan);
        }
    }

    private void Due()
    {
        lock (gate) { if (over || pending is not { } what) return; (pending, absent) = (null, false); came.Writer.TryWrite(what); }
    }

    private void Late()
    {
        if (held()) { lock (gate) if (!over) idle.Change(Idle, Timeout.InfiniteTimeSpan); return; }
        lock (gate) if (!over) came.Writer.TryWrite(Shown.Nothing);
    }

    public void Dispose()
    {
        lock (gate) { if (over) return; over = true; }
        keys.Touched -= OnTouched;
        ring.Sight -= OnSight;
        keys.Guiding = false;
        ring.Hide();
        due.Dispose(); idle.Dispose(); last.Dispose();
    }
}
