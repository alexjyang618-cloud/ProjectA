namespace Cue.Core;

/// <summary>One number on the screen.</summary>
/// <param name="Control">What it presses, as it was read when the number came up. Its own N is that read's and means nothing later.</param>
/// <param name="Badge">Where the number stands, in screen pixels.</param>
public sealed record NumberMark(int N, Control Control, Box Badge);

/// <summary>A monitor in screen pixels, and its scale: 1.5 for 150 %.</summary>
public readonly record struct Display(Box Whole, double Scale);

/// <summary>
/// The numbers on everything that can be pressed. They are only for the owner's eyes: every click goes through them, they never get the keyboard,
/// and Cue does not see them itself. Calls come from any thread, return at once and never throw.
/// </summary>
public interface INumbers
{
    /// <summary>The monitors as they are now.</summary>
    IReadOnlyList<Display> Displays { get; }
    /// <summary>The parts of that window that windows of other programs lie over. What is under them cannot be seen, and a click there is not for it.</summary>
    IReadOnlyList<Box> Over(ScreenState seen);
    /// <summary>These and no others. When the window behind them is moved they go with it until the next call.</summary>
    /// <param name="seen">The read they were made from.</param>
    void Show(IReadOnlyList<NumberMark> marks, ScreenState seen);
    void Hide();
    /// <summary>The window has another size, or cannot be seen any more, so the numbers have put themselves away. From any thread.</summary>
    event Action? Lost;
}
