using Cue.Core.Voice;

namespace Cue.Core.Session;

/// <summary>
/// The wake word (<see cref="Settings.WakeWord"/>): while nothing else goes on, "Hey Cue" is like a tap on the talk key. From there it is the same
/// hands-free take, with the same questions before anything risky.
/// </summary>
/// <remarks>
/// When it does not count: while a take or a request runs, while Cue speaks or something rings, while the typing box is open, and for a moment after each of
/// these, so that Cue never wakes itself. When Cue waits for an answer it does count, because then the owner has the word: "Hey Cue, yes". The ears
/// begin to wait anew for that, so the phrase and the yes both come after the question. The phrase alone is never a yes.
/// What the PC has to say about it (a call, a locked screen, the kind of microphone) the ears know.
/// </remarks>
public sealed partial class Conductor
{
    private bool armed;
    /// <summary>All is quiet, and in a moment the ears are armed. Counted, so that an old timer does nothing.</summary>
    private ITimer? still;
    private int stills;
    /// <summary>The voice makes a sound right now, also one that no request asked for: a sample in the settings.</summary>
    private bool sounding;
    /// <summary>When a line was sent to the voice that nobody has heard yet, or 0.</summary>
    private long sentAt;

    private void WakeUp()
    {
        if (ears is not IWakeEars wakes) return;
        wakes.Woke += OnWoke;
        if (voice is ISpeaks speaks) speaks.Speaking += OnSound;
        box.After = Rearm;
    }

    private void WakeDown()
    {
        if (ears is not IWakeEars wakes) return;
        wakes.Woke -= OnWoke;
        if (voice is ISpeaks speaks) speaks.Speaking -= OnSound;
    }

    /// <summary>The settings changed.</summary>
    public void WakeWordChanged() => box.Post(() => { });

    private void OnSound(bool on) => box.Post(() => sounding = on);

    private bool MayWake => !closed && settings().WakeWord && listen is null && !typing && writes == 0 && going is null && (active is null || active.Question is not null)
        && !sounding && !Speaking() && reading is not { Phase: ReadPhase.Reading } && !Timers.Rings.Loud;

    /// <summary>A line is on its way or can be heard. One that was not heard by <see cref="NeverHeard"/> never will be.</summary>
    private bool Speaking()
    {
        if (!saying || heard) { sentAt = 0; return saying; }
        if (sentAt == 0)
        {
            sentAt = time.GetTimestamp();
            time.CreateTimer(_ => box.Post(() => { }), null, NeverHeard + TimeSpan.FromMilliseconds(50), Timeout.InfiniteTimeSpan);
        }
        return time.GetElapsedTime(sentAt) < NeverHeard;
    }

    /// <summary>After everything that happens. Off at once, on only after a moment of quiet: the last word, or the sound of the stage, is still in the room.</summary>
    private void Rearm()
    {
        if (ears is not IWakeEars wakes) return;
        if (!MayWake)
        {
            still?.Dispose(); still = null;
            if (!armed) return;
            armed = false;
            mic.Run(() => wakes.Arm(false));
            return;
        }
        if (armed || still is not null) return;
        var mine = ++stills;
        still = time.CreateTimer(_ => box.Post(() =>
        {
            if (still is null || stills != mine || !MayWake) return;
            still.Dispose(); still = null;
            armed = true;
            mic.Run(() => wakes.Arm(true));
        }), null, ChimeIsOver, Timeout.InfiniteTimeSpan);
    }

    /// <summary>The take runs already. What is left to do is what a tap does.</summary>
    private void OnWoke() => box.Post(() =>
    {
        // Something came in between, such as the talk key. Its take has the microphone; without one, nobody wants this.
        if (!armed || !MayWake) { if (listen is null) mic.Run(ears.Cancel); return; }
        armed = false;
        parked = null; reply = false;
        Hush();
        active?.Run.Gate.Pause();
        if (active is null) parked = resting;
        var l = listen = new Listen(true, new Glance(eyes, time)) { Asked = active?.Question };
        hide?.Dispose();
        ShowListening(l);
        Cap(l, NoWordsYet);
        l.Glance.Start(again: true);
        _ = Task.Run(() => Warm(l, FirstTier()));
    });
}
