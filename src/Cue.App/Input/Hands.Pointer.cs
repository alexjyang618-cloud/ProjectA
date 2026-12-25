using Cue.App.Screen;
using Cue.Core;

namespace Cue.App.Input;

/// <summary>
/// Cue's own pointer goes where the hands act. It is only told, and what it is told changes nothing about a click: it is another window
/// that lets every click through, and it draws in its own time.
/// </summary>
public sealed partial class Hands
{
    public IPointer? Pointer { get; init; }

    /// <summary>A control is about to be used without the mouse. The owner sees it all the same.</summary>
    private void ShowPress(Node node, AppWindow front)
    {
        if (Pointer is not { } pointer || Visible(node, front) is not { W: >= 3, H: >= 3 } box) return;
        pointer.FlyTo((int)Math.Floor(box.MidX), (int)Math.Floor(box.MidY));
        pointer.Click();
    }

    /// <summary>The next keys go into this field.</summary>
    private void ShowWork(Node? field, AppWindow front)
    {
        if (field is not null && Pointer is { } pointer && Visible(field, front) is { W: >= 3, H: >= 3 } box) pointer.Rest(box);
    }
}
