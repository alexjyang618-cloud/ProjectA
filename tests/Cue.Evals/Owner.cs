using System.Collections.Concurrent;
using Cue.Core;

namespace Cue.Evals;

/// <summary>
/// The pretend owner's own hands, for requests in which Cue only shows where to click. A moment after a ring comes up they click there, or do
/// what the scenario says instead. What they do is not in the log of the PC, which holds only what Cue did.
/// </summary>
internal sealed class Owner(World world) : IKeys, IRing
{
    /// <summary>What was shown, in order: the name of the control.</summary>
    public ConcurrentQueue<string> Rings { get; } = new();
    public ConcurrentQueue<string> Captions { get; } = new();
    /// <summary>What they click at the n-th ring (from 0). Null: what it shows. Empty: they press Esc.</summary>
    public Func<int, Mark, string?> Clicks { get; set; } = (_, _) => null;

    /// <summary>At the n-th ring they do nothing at all, until it has gone by itself after a minute.</summary>
    public Func<int, bool> Waits { get; set; } = _ => false;

    public Box? Now { get; private set; }
    public event Action<bool>? Sight;
    public event Action<Touch>? Touched;
    public event Action? Escape;
    public bool Acting { get; set; }
    public bool Guiding { get; set; }

    public void Show(Mark mark)
    {
        Now = mark.Place;
        var n = Rings.Count;
        Rings.Enqueue(mark.Control?.Label ?? "a place");
        Captions.Enqueue(mark.Caption);
        Sight?.Invoke(true);
        if (!Waits(n)) _ = Do(n, mark);
    }

    private async Task Do(int n, Mark mark)
    {
        for (var i = 0; ; i++)
        {
            await Task.Delay(30);
            if (!Guiding) return;
            var other = Clicks(n + i, mark);
            if (other is { Length: 0 }) { Escape?.Invoke(); return; }
            var place = other is null ? mark.Place : new Box(900, 900, 10, 10);
            if (!world.Pc.Click(other ?? mark.Control?.Label ?? "", other is null ? mark.Control : null)) return;
            Touched?.Invoke(new Touch(TouchKind.Click, place.MidX, place.MidY));
            if (other is null) return;
            // The ring may stay after a click that changed nothing, and then they do what it says.
            await Task.Delay(900);
            if (Now is null) return;
        }
    }

    public void Hide() => Now = null;

    public event Action? TalkDown { add { } remove { } }
    public event Action? TalkUp { add { } remove { } }
    public event Action? TalkTapped { add { } remove { } }
    public event Action? TalkAborted { add { } remove { } }
    public event Action? TypeBox { add { } remove { } }
    public event Action? TookOver { add { } remove { } }
}
