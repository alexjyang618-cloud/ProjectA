using Cue.App.Screen;
using Cue.Core;
using Cue.Core.Look;

namespace Cue.App.Input;

/// <summary>
/// Cue's own pointer goes where the hands act, and they press when it is there. It is another window that lets every click through and draws in its
/// own time, so whatever becomes of it changes nothing about the click.
/// </summary>
public sealed partial class Hands
{
    public IPointer? Pointer { get; init; }
    /// <summary>Where it was sent last.</summary>
    private (int X, int Y)? there;

    /// <summary>The owner wants to see things move.</summary>
    private bool Lively => !eyes.Settings.ReducedMotion && !(InputNative.SystemParametersInfoBool(InputNative.SPI_GETCLIENTAREAANIMATION, 0, out var on, 0) && on == 0);

    /// <summary>It flies there, and the press waits for it: 0.08 to 0.24 s. Nobody waits for a pointer that is switched off.</summary>
    private void Arrive(int x, int y, CancellationToken ct)
    {
        var from = there;
        there = (x, y);
        if (Pointer is not { } pointer || !eyes.Settings.CuePointer) return;
        pointer.FlyTo(x, y);
        if (from == (x, y) || !Lively) return;
        var far = from is var (fx, fy) ? Math.Sqrt(Math.Pow(x - fx, 2) + Math.Pow(y - fy, 2)) : double.MaxValue;
        Pause((int)(1000 * Flight.Pressing(far)), ct);
    }

    /// <summary>A control is about to be used without the mouse. The owner sees it all the same.</summary>
    private void ShowPress(Node node, AppWindow front)
    {
        if (Pointer is not { } pointer || Visible(node, front) is not { W: >= 3, H: >= 3 } box) return;
        there = ((int)Math.Floor(box.MidX), (int)Math.Floor(box.MidY));
        pointer.FlyTo(there.Value.X, there.Value.Y);
        pointer.Click();
    }

    /// <summary>The next keys go into this field.</summary>
    private void ShowWork(Node? field, AppWindow front)
    {
        if (field is not null && Pointer is { } pointer && Visible(field, front) is { W: >= 3, H: >= 3 } box) pointer.Rest(box);
    }
}
