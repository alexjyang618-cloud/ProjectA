using Cue.Core.Look;

namespace Cue.Core.Session;

/// <summary>The owner said a number that stood on the screen: which control it was, what to do with it, and the read that it was put up from.</summary>
internal sealed record NumberPress(NumberMark Mark, ClickKind Kind, ScreenState On);

/// <summary>
/// "Show numbers", and the press of one of them. A press is a click like any other from here on, with the same rules, questions, trail and log. What
/// is different is only who chose the control: nobody had to guess it.
/// </summary>
internal sealed partial class Runner
{
    internal const string NumbersMoved = "The screen has changed. Here are the new numbers.", NothingToNumber = "I see nothing here that can be pressed.";
    private const string AdminNumbers = "This app runs as administrator, so I cannot put numbers on it.", SecretNumbers = "This one keeps passwords, so I keep my hands off it.", NoNumbers = "I cannot show numbers here.";

    private sealed partial class Job
    {
        private async Task<RunEnd> NumbersAsync()
        {
            // Nothing was done, and Claude has no use for hearing of it.
            run.Record();
            now = run.Screen = await glance.TakeAsync(Token).ConfigureAwait(false);
            if (Count() == 0 && !now.Blocked) now = run.Screen = await ReadAsync(() => t.Eyes.LookAsync(false, Token), TimeSpan.FromSeconds(4)).ConfigureAwait(false);
            if (now.Blocked) return RunEnd.Fail(AdminNumbers);
            // What is pressed there would go into the history with its name, and from there to Claude.
            if (Language.Surface.Vault(now)) return RunEnd.Fail(SecretNumbers);
            if (Count() == 0) return RunEnd.Fail(NothingToNumber);
            Halt();
            return host.Numbers(run, now) ? new(EndKind.Quiet, "") : RunEnd.Fail(NoNumbers);

            int Count() => NumberChoice.Of(now, _ => 1).Count;
        }

        /// <summary>
        /// The control that the number stood on, looked for in the newest read. When it is not there as it was, nothing is pressed: a list has no
        /// memory of its last numbers, and the next best would be a guess. The hands look once more, right before they press.
        /// </summary>
        private async Task<RunEnd> PressAsync(NumberPress press)
        {
            planned = now = run.Screen = await glance.TakeAsync(Token).ConfigureAwait(false);
            if (Found() is null) planned = now = run.Screen = await ReadAsync(() => t.Eyes.LookAsync(false, Token), TimeSpan.FromSeconds(4)).ConfigureAwait(false);
            if (Found() is not { } control || Language.Surface.Vault(now)) return Moved();
            // The owner named the thing itself, as with "volume 40".
            instantly = true;
            Stay(now.Handle);
            var flow = await StepAsync(new Step.Click(control.N, control.Label, press.Kind)).ConfigureAwait(false);
            if (flow == Flow.End) return end!;
            if (stale) return Moved();
            return missed ? RunEnd.Fail(lastMiss) : Finished();

            Control? Found() => NumberChoice.Find(press.Mark.Control, press.On, now);
        }

        private RunEnd Moved()
        {
            Log.Info("numbers", "nothing pressed: it is not there any more");
            host.Speak(run, NumbersMoved);
            return new(EndKind.Done, NumbersMoved);
        }
    }
}
