using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Cue.App.Ui;

/// <summary>
/// A piece of glass with something on it: it finds the size that its act wants, and one act melts into the next. Where it
/// hangs is up to <see cref="StageView"/>.
/// </summary>
internal sealed class GlassBox : Canvas
{
    private const double Pace = 0.085, In = 0.24, Out = 0.08, Rise = 9;

    private readonly Glass glass = new();
    private readonly Canvas boards = new();
    private readonly RectangleGeometry edge = new();
    private readonly List<Layer> leaving = [];
    private Layer? front;
    private Glide width = new(94, Pace), height = new(36, Pace), round = new(18, Pace);

    /// <summary>An act and how far it has come.</summary>
    private sealed class Layer(Act act)
    {
        public Act Act { get; } = act;
        public double Seen { get; set; }
        public Size Size { get; set; }
        public TranslateTransform Shift { get; } = new();
    }

    public GlassBox()
    {
        Background = null;                      // nothing drawn means the pointer goes through
        boards.Clip = edge;
        Children.Add(glass);
        Children.Add(boards);
    }

    public Act? Act => front?.Act;
    /// <summary>Where the glass is, in the view's units.</summary>
    public Rect Panel => glass.Panel;
    /// <summary>How high it will be.</summary>
    public double Tall => height.Target;
    /// <summary>The act changed its size by itself.</summary>
    public event Action? Resized;

    /// <summary>Puts an act on the glass. The old one fades while the glass finds its new size.</summary>
    /// <param name="fresh">The glass was out of sight: nothing has to change before the owner's eyes.</param>
    public void Enter(Act act, bool fresh)
    {
        if (front is { } old) { if (fresh) boards.Children.Remove(old.Act); else leaving.Add(old); }
        front = new(act);
        act.RenderTransform = front.Shift;
        act.Resized += () => { if (front?.Act == act) Resized?.Invoke(); };
        boards.Children.Add(act);
        (front.Seen, act.Opacity) = fresh ? (1, 1) : (0, 0);
        if (fresh) Sweep();
    }

    /// <summary>Finds the size the act wants, in this much room.</summary>
    public void Fit(double roomWide, double roomTall, bool now)
    {
        if (front is not { } f) return;
        var (act, pad) = (f.Act, f.Act.Pad);
        act.MaxHeight = Math.Max(60, roomTall - pad.Top - pad.Bottom);
        Stale(act);
        f.Size = act.Want(Math.Min(act.Most, roomWide) - pad.Left - pad.Right);
        (width.Target, height.Target, round.Target) = (f.Size.Width + pad.Left + pad.Right, Math.Ceiling(f.Size.Height) + pad.Top + pad.Bottom, act.Corner);
        if (now) Settle();
    }

    /// <summary>
    /// Asked for its size, an element gives the last one unless it knows that something changed, and it hears of a change deep inside
    /// only with the next frame. This tells it now.
    /// </summary>
    private static bool Stale(DependencyObject e)
    {
        var stale = e is UIElement { IsMeasureValid: false };
        for (var i = VisualTreeHelper.GetChildrenCount(e) - 1; i >= 0; i--) stale |= Stale(VisualTreeHelper.GetChild(e, i));
        if (stale && e is UIElement u) u.InvalidateMeasure();
        return stale;
    }

    /// <summary>At its last size at once, with only the newest act.</summary>
    public void Settle()
    {
        width.Jump(width.Target); height.Jump(height.Target); round.Jump(round.Target);
        Sweep();
        if (front is { } f) (f.Seen, f.Act.Opacity) = (1, 1);
    }

    public void Clear()
    {
        Sweep();
        if (front is { } f) boards.Children.Remove(f.Act);
        front = null;
    }

    private void Sweep()
    {
        foreach (var old in leaving) boards.Children.Remove(old.Act);
        leaving.Clear();
    }

    /// <summary>One frame. True while anything still moves.</summary>
    public bool Step(double dt, bool calm)
    {
        if (calm && front is not null) Settle();
        var busy = width.Step(dt) | height.Step(dt) | round.Step(dt);
        if (front is { Seen: < 1 } f)
        {
            // The old act goes first, then the new one comes: two texts on top of each other cannot be read.
            if (leaving.Count == 0 || leaving[^1].Seen <= 0.45) { f.Seen = Math.Min(1, f.Seen + dt / In); f.Act.Opacity = Ease.Out(f.Seen); }
            busy = true;
        }
        if (front is { } playing) busy |= playing.Act.Step(dt, calm);
        for (var i = leaving.Count - 1; i >= 0; i--)
        {
            var old = leaving[i];
            old.Seen = Math.Max(0, Math.Min(1, old.Seen) - dt / Out);
            old.Act.Opacity = old.Seen;
            busy = true;
            if (old.Seen > 0) continue;
            boards.Children.Remove(old.Act);
            leaving.RemoveAt(i);
        }
        return busy;
    }

    /// <summary>Hangs it up: its middle, its upper edge, and how to round to whole pixels.</summary>
    public void Place(double middle, double top, Func<double, double> snap)
    {
        double w = snap(width.Value), h = snap(height.Value), left = snap(middle - w / 2);
        var panel = new Rect(left, snap(top), w, h);
        var corner = Math.Min(round.Value, h / 2);
        glass.Put(panel, corner);
        (edge.Rect, edge.RadiusX, edge.RadiusY) = (panel, corner, corner);
        foreach (var layer in front is { } f ? leaving.Append(f) : leaving)
        {
            var (act, pad) = (layer.Act, layer.Act.Pad);
            // The pill's text stays at its left end and its button at the right one. A card is laid out once, at its last width.
            var inner = act.Follows ? Math.Max(0, w - pad.Left - pad.Right) : layer.Size.Width;
            if (act.Width != inner) act.Width = inner;
            layer.Shift.X = act.Follows ? left + pad.Left : snap(middle - (layer.Size.Width + pad.Left + pad.Right) / 2) + pad.Left;
            layer.Shift.Y = panel.Top + pad.Top + (layer == front && !act.Follows ? Rise * (1 - Ease.Out(layer.Seen)) : 0);
        }
    }

    public void Show(ImageSource? picture, Rect place) => glass.Show(picture, place);
    public void Redraw() => glass.Redraw();
}
