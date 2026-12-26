using Cue.Core;
using Cue.Core.Sight;

namespace Cue.App.Screen;

/// <summary>
/// What the owner's pointer rests on: one question to the app beside each read, and only while the pointer means something
/// (<see cref="PointerWatch"/>). What it becomes for Claude is decided in <see cref="PointerSpot"/>.
/// </summary>
public sealed partial class Eyes
{
    /// <summary>The read waits no longer than this for the answer once all else but the text is there.</summary>
    private const int PointerMs = 120;
    private readonly Helper pointing = new("Cue eyes pointer");

    private Task<bool>? AskPointer(Draft d, Uia ui, AppWindow front)
    {
        if (AppNames.IsSecret(front.Exe) || PointerWatch.On(front) is not { } at) return null;
        return pointing.Run(() =>
        {
            var hit = ui.At(at.X, at.Y);
            // A browser answers with what it knew last, asks its page, and knows better a moment later.
            if (hit is null or { Web: true }) { Thread.Sleep(45); hit = ui.At(at.X, at.Y) ?? hit; }
            // No answer: something may cover what the list has there. Cue's own windows have no say.
            if (hit is null || Uia.Pid(hit) == Environment.ProcessId) return false;
            var kind = hit.Password ? "" : hit.Type switch { Kind.Text => "text", Kind.Image => "picture", _ => "" };
            d.Under = new Under(at.X, at.Y, hit.Box, kind, kind.Length > 0 ? Choose.Clean(hit.Name, 200) : "");
            return true;
        });
    }

    private static Pointed? Rest(Draft d, IReadOnlyList<Control> controls, IReadOnlyList<Control> drawn) =>
        d.Under is { } at && !d.Vaults.Any(v => at.X >= v.X && at.X < v.Right && at.Y >= v.Y && at.Y < v.Bottom) ? PointerSpot.On(at, d.Frame, controls, drawn) : null;
}
