using System.Diagnostics;
using Cue.App.Screen;
using Cue.Core;
using Cue.Core.Session;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Input;

/// <summary>
/// The owner works in one window and Cue in another. Most steps need neither the front nor the pointer. For the few that do, Cue borrows them: it
/// waits until the owner's hands rest, keeps back what they type meanwhile, does that one step, and gives everything back, whatever happens.
/// </summary>
public sealed partial class Hands
{
    /// <summary>A job works in this window, and the owner is in another one.</summary>
    private static bool Behind(AppWindow front) => Workplace.On && !StillThere(front) && AppWindow.Real(GetForegroundWindow());

    private Eyes Sight => eyes;

    /// <summary>The front for one step. It does nothing when the window is there already, or when only Cue or the taskbar is in front.</summary>
    /// <exception cref="MissedException">The owner did not rest for long enough, or Windows refused.</exception>
    private Loan Borrow(AppWindow front, CancellationToken ct) => new(this, front, ct);

    private sealed class Loan : IDisposable
    {
        private readonly Hands hands;
        private readonly AppWindow front;
        private readonly nint home;
        private readonly bool taken;

        /// <summary>The window was behind another one, so it may stand elsewhere in the pile now, and what was covered is not any more.</summary>
        public bool Taken => taken;

        public Loan(Hands hands, AppWindow front, CancellationToken ct)
        {
            (this.hands, this.front) = (hands, front);
            if (!Behind(front)) return;
            var before = GetForegroundWindow();
            for (var clock = Stopwatch.StartNew(); !Owner.Rests(); Pause(40, ct))
                if (clock.ElapsedMilliseconds > SideBySide.PatienceMs)
                    throw new MissedException($"the owner is busy in another window and did not pause, and this step needs {front.App} in front. Nothing was done. Wait 3, then try it once more");
            home = GetForegroundWindow();
            // Between two windows Windows reports none for a few milliseconds. The owner's is then the one that comes next, or else the one from before.
            for (var n = 0; home == 0 && n < 4; n++) { Pause(10, ct); home = GetForegroundWindow(); }
            if (home == 0) home = before;
            // Whatever is given back at the end hangs on this, and not on whether their window is known.
            taken = true;
            // From here on what they type there waits, so that none of it lands in this window.
            Owner.HoldKeys?.Invoke(home);
            Workplace.Returned(0);
            try
            {
                if (!Raise.To(front.Hwnd, ct)) throw new MissedException($"Windows did not let me bring {front.App} to the front for this step, so nothing was done");
                hands.Sight.Uia.MayFocus = true;
                Pause(40, ct);
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            if (!taken) return;
            try
            {
                // Keys that are still on their way would get lost with the front, and what they open should be up by then.
                if (GetForegroundWindow() != home) { Thread.Sleep(60); Answers(front.Hwnd, 250); }
                var now = GetForegroundWindow();
                // They have clicked somewhere themselves by now: that is where they are. Else back to where they were.
                Workplace.Returned(home);
                if (now != home && (now == 0 || AppWindow.Own(now) || Its(now, front)) && IsWindow(home) && !Raise.To(home, CancellationToken.None))
                    Log.Info("hands", "the front did not go back to the owner's window");
                if (home != 0 && GetForegroundWindow() == home) Sender.LastWord();
                hands.Sight.Uia.MayFocus = false;
            }
            finally { Owner.PassKeys?.Invoke(); }
        }
    }

    /// <summary>
    /// The owner's pointer, for a drag or to rest it on a control: Windows has only one, and these two cannot be done without it. While it is away
    /// their mouse does nothing, and a press of theirs ends the loan (<see cref="LentPointer"/>). Then it stands where it was.
    /// </summary>
    private sealed class PointerLoan : IDisposable
    {
        private readonly CancellationTokenSource stop;
        private int back;

        /// <summary>The step was called off, or the owner wants their pointer: whatever is done with it ends now.</summary>
        public CancellationToken Ends { get; }

        public PointerLoan(CancellationToken ct)
        {
            // Not out of the middle of something: they may be selecting text.
            for (var clock = Stopwatch.StartNew(); Down(); Pause(30, ct))
                if (clock.ElapsedMilliseconds > SideBySide.PatienceMs) throw new MissedException("the owner is holding a mouse button down, and this step needs the pointer. Nothing was done. Wait 3, then try it once more");
            stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            Ends = stop.Token;
            Owner.Pointer.Wants += Wanted;
            var (x, y) = Sender.Pointer;
            Owner.Pointer.Lend(x, y);
        }

        /// <summary>From inside the mouse hook, which has to answer at once.</summary>
        private void Wanted() => ThreadPool.UnsafeQueueUserWorkItem(static s => { try { s.Cancel(); } catch (ObjectDisposedException) { } }, stop, false);

        private static bool Down() => new[] { 0x01, 0x02, 0x04 }.Any(vk => (InputNative.GetAsyncKeyState(vk) & 0x8000) != 0);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref back, 1) != 0) return;
            Owner.Pointer.Wants -= Wanted;
            var (x, y) = Owner.Pointer.Back(Monitors());
            Sender.Return(x, y);
            stop.Dispose();
        }
    }
}
