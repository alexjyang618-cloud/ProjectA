namespace Cue.App.Screen;

/// <summary>What a window looked like at one moment, cheap to take and to compare.</summary>
internal sealed record Glance(nint Hwnd, string Title, int Popups, uint[]? Cells)
{
    /// <summary>The parts that look different. All of them when the windows cannot be compared.</summary>
    public List<int> Changed(Glance other)
    {
        if (Cells is null || other.Cells is null || Cells.Length != other.Cells.Length) return [];
        var changed = new List<int>();
        for (int i = 0; i < Cells.Length; i++) if (Cells[i] != other.Cells[i]) changed.Add(i);
        return changed;
    }

    public bool SamePlace(Glance other) => Hwnd == other.Hwnd && Title == other.Title && Popups == other.Popups;
}

/// <summary>
/// Decides from one glance after another whether a window has finished changing. A blinking cursor and a small spinner do
/// not count. A video or an animation that keeps to its own corner stops counting after a moment.
/// </summary>
internal sealed class Motion(int stillMs)
{
    /// <summary>A blinking cursor touches two parts at most, a small spinner up to four.</summary>
    public const int Tiny = 4;

    /// <summary>A button that lights up when it is pressed, of the 640 parts a window has.</summary>
    public const int Pressed = 12;

    private Glance? last;
    private long changedAt = long.MinValue;
    private readonly HashSet<int> moving = [];
    private long movingSince;

    /// <summary>Adds a glance. True when nothing of note has changed for long enough.</summary>
    public bool Still(Glance now, long ms)
    {
        if (last is null) { last = now; changedAt = ms; return false; }
        var changed = last.Changed(now);
        var same = last.SamePlace(now);
        last = now;
        if (!same) { changedAt = ms; moving.Clear(); return false; }
        if (changed.Count > Tiny && !Contained(changed, ms)) changedAt = ms;
        return ms - changedAt >= stillMs;
    }

    /// <summary>The same small part of the window has been moving for a while: a video, an advert, a progress bar.</summary>
    private bool Contained(List<int> changed, long ms)
    {
        var before = moving.Count;
        moving.UnionWith(changed);
        if (before == 0 || moving.Count > before + Tiny) movingSince = ms;
        return ms - movingSince >= 450 && moving.Count <= Camera.Columns * Camera.Rows * 0.45;
    }
}
