namespace Cue.Core.Session;

/// <summary>
/// The owner and Cue at one PC at the same time. Windows has one window in front and one keyboard, so somebody has to say whose doing it was
/// that another window came up, and when Cue may have the front for a moment. No Windows calls: times are in milliseconds, of one clock.
/// </summary>
public static class SideBySide
{
    /// <summary>A window that comes to the front so soon after the owner's click or shortcut is the one they went to.</summary>
    public const int TheirsMs = 2000;
    /// <summary>What comes up so soon after a step of Cue's is from that step. An app that was opened takes its time.</summary>
    public const int OursMs = 3000, OpensMs = 15_000;
    /// <summary>The owner has to be still for so long before Cue takes the front, and Cue waits no longer than this for it.</summary>
    public const int PauseMs = 450, PatienceMs = 4500;
    /// <summary>The owner's keys wait no longer than this while Cue has the front. No step has it for as long: this is for one that never comes back.</summary>
    public const int LoanMs = 30_000;

    /// <summary>Whether the job goes along to a window that has come to the front. If not, the owner went there, or it came by itself: neither is any of Cue's business.</summary>
    /// <param name="theirs">When the owner last clicked in another window or pressed what may lead to one.</param>
    /// <param name="ours">When Cue last did something. The time now, while it still does.</param>
    /// <param name="opens">That was a step that brings up a window: open, focus, a page.</param>
    /// <param name="belongs">It is a dialog of the window that Cue works in.</param>
    public static bool Follows(long now, long theirs, long ours, bool opens, bool belongs) =>
        belongs || now - ours <= (opens ? OpensMs : OursMs) && !(theirs >= ours && now - theirs <= TheirsMs);

    /// <summary>The owner's hands rest, so the front may change for a moment.</summary>
    /// <param name="still">Milliseconds since their last key or click.</param>
    /// <param name="held">A mouse button or a key like Shift is down: something is being dragged or selected.</param>
    /// <param name="menu">A menu is open, or a window is being moved. Both would end.</param>
    public static bool MayBorrow(long still, bool held, bool menu) => still >= PauseMs && !held && !menu;
}
