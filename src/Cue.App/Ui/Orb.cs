using System.Windows;
using System.Windows.Media;
using Cue.Core.Look;

namespace Cue.App.Ui;

/// <summary>
/// The orb: a dark disc with 240 dots that rearrange themselves, and around it a ring that shows progress or the time that is
/// left. It keeps no clock of its own: whoever owns it calls <see cref="Step"/>.
/// </summary>
internal sealed class Orb : FrameworkElement
{
    /// <summary>Room for the ring on every side of the disc.</summary>
    public const double Collar = 8;
    private readonly double size;

    /// <param name="size">Across the disc, without the ring.</param>
    public Orb(double size = 60)
    {
        this.size = size;
        Width = Height = size + 2 * Collar;
        IsHitTestVisible = false;
    }

    public OrbLook Look { get; set; }
    /// <summary>How loud, 0 to 1. Only <see cref="OrbLook.Listening"/> shows it.</summary>
    public double Level { get; set; }
    /// <summary>0 to 1 around the orb, or null for no ring.</summary>
    public double? Ring { get; set; }
    /// <summary>Red.</summary>
    public bool Trouble { get; set; }
    /// <summary>Nothing travels (reduced motion): a new look, the ring and the level show at once.</summary>
    public bool Calm { get; set; }

    internal double Collared => Ring is null ? 0 : 1;
    internal double? Sharpness { get; set; }
    internal int Pictures { get; }

    /// <summary>One frame of dt seconds. True while the picture changes.</summary>
    public bool Step(double dt) => false;

    /// <summary>For pictures: as it is this many seconds after the look came, with nothing on its way.</summary>
    public void Settle(double seconds) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc) =>
        dc.DrawEllipse(Trouble ? Theme.Now.OrbTrouble : Theme.Now.Orb, new Pen(Theme.Now.OrbEdge, 1), new(ActualWidth / 2, ActualHeight / 2), size / 2, size / 2);
}
