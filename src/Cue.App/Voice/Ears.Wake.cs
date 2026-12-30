using Cue.Core;
using Cue.Core.Voice;
using Microsoft.Win32;

namespace Cue.App.Voice;

/// <summary>
/// The wake word: while the conductor has armed the ears and the PC lets them, the microphone is open and its sound goes to a
/// <see cref="WakeDoor"/>. When that hears "Hey Cue" the same open microphone goes on as a hands-free take, so no word is lost in between.
/// </summary>
/// <remarks>
/// The door is closed in a call, while the screen is locked or the PC sleeps, while Cue is paused, without the models, and when the microphone is a Bluetooth
/// headset's. Every few seconds, and when one of these changes, <see cref="Settle"/> looks at all of it again.
/// </remarks>
public sealed partial class Ears
{
    internal const string Headset = "The microphone is a Bluetooth headset's. If it were open all day, music in the headset would sound like a phone call, so Cue does not listen for “Hey Cue” through it. Choose another microphone above, or use the talk key.";
    private const string NoSpeech = "This works as soon as speech is set up.";
    private static readonly TimeSpan LookAgain = TimeSpan.FromSeconds(5), CallLimit = TimeSpan.FromSeconds(2);

    private readonly Lock settling = new();
    private WakeDoor? door;                 // under the gate
    private volatile bool wanted, locked, asleep;
    private bool inCall;
    private int looks;                      // a look at everything is on its way
    private Timer? watch;

    public event Action? Woke;

    /// <summary>The model of the wake word. Without it nothing here ever happens.</summary>
    internal WakeWord? Phrase { get; init; }
    /// <summary>Cue is paused, or not set up yet.</summary>
    internal Func<bool> Resting { get; init; } = () => false;
    internal Func<bool> Calling { get; init; } = () => false;

    /// <summary>For the settings: why the wake word does not work yet, or not with this microphone. Empty when it does, or is off.</summary>
    internal string WakeStatus => Phrase is not { On: true } p ? "" : p.Status is { Length: > 0 } s ? s : recognizer is null && !Starting ? NoSpeech : mic.Facts.Bluetooth ? Headset : "";
    /// <summary>The microphone is open for the phrase right now.</summary>
    internal bool Waiting { get { lock (gate) return door is not null; } }

    /// <summary>Once, when all parts are there.</summary>
    internal void StartWaking()
    {
        if (Phrase is not { } p) return;
        p.Changed += Tell;
        watch = new(_ => { p.Retry(); if (p.On) Settle(); }, null, LookAgain, LookAgain);
        _ = p.Settle();
    }

    public void Arm(bool on)
    {
        wanted = on;
        if (on) Settle(); else lock (gate) CloseDoor();
    }

    /// <summary>In the background: asking whether the owner is in a call may take a while. One look at a time, and one more when something changed meanwhile.</summary>
    internal void Settle()
    {
        if (Phrase is null || disposed || Interlocked.Increment(ref looks) > 1) return;
        _ = Task.Run(() =>
        {
            do
            {
                Interlocked.Exchange(ref looks, 1);
                try { Look(); } catch (Exception e) { Log.Error("wake", e); }
            }
            while (Interlocked.CompareExchange(ref looks, 0, 1) != 1);
        });
    }

    private bool MayWait => wanted && !disposed && !locked && !asleep && Phrase is { On: true, Model: not null } && recognizer is not null && !mic.Facts.Bluetooth && !Resting();

    private void Look()
    {
        lock (settling)
        {
            var may = MayWait && !InCall();
            lock (gate)
            {
                if (!may || !MayWait) { CloseDoor(); return; }
                // A microphone that does not work looks after itself, and says when it does again.
                if (door is not null || current is not null || lingering is not null || mic.Problem is not null) return;
                Reload();
                OpenDoor(Phrase!.Model!);
            }
        }
    }

    /// <summary>Under the gate.</summary>
    private void OpenDoor(IPhraseModel model)
    {
        var made = new WakeDoor(model, Pieces, Heard, settings().OnlyMyVoice ? Own?.Ask() : null, () => MayWait && !InCall());
        door = made;
        // Not the microphone's thread, which must never wait.
        new Thread(() =>
        {
            try { while (!made.Done) { made.News.WaitOne(1000); made.Work(); } }
            catch (Exception e) { Log.Error("wake", e); lock (gate) if (door == made) CloseDoor(); }
            finally { made.Clear(); if (made.Hits > 0) Log.Info("wake", $"{made.Hits} looked at, {made.Refused} refused"); }
        }) { IsBackground = true, Name = "Cue wake word" }.Start();
        mic.Start(made.Hear, why => _ = Task.Run(() => Failed(made, why)));
    }

    private IReadOnlyList<HeardPiece> Pieces(float[] sound)
    {
        var pieces = recognizer?.Pieces(sound) ?? [];
        Interlocked.Exchange(ref usedAt, Environment.TickCount64);
        return pieces;
    }

    /// <summary>Under the gate. Leaves the microphone alone when a take has it.</summary>
    private void CloseDoor()
    {
        if (door is not { } d) return;
        door = null;
        d.Dispose();
        if (current is null && lingering is null) mic.Stop();
    }

    private void Failed(WakeDoor d, string why)
    {
        Take? take;
        lock (gate)
        {
            if (door == d) { door = null; d.Dispose(); return; }        // Settle tries again
            take = current is { Woken: true } t ? t : null;
            if (take is not null) take.Failure = why;
        }
        if (take is not null) _ = EndByItself(take, ListenEnd.Failed);
    }

    /// <summary>The phrase was said. On the microphone's thread, and nothing here takes time.</summary>
    private Action<ReadOnlySpan<float>>? Heard(WakeDoor d)
    {
        Take take;
        lock (gate)
        {
            if (door != d || current is not null || disposed) return null;
            door = null;
            late = null;
            takeProblem = null;
            // Whoever said the phrase says the request: not as loud as the last one at the PC, perhaps from the other end of the room.
            ownerLevel = d.Loudness;
            take = New(true, d.Words);
            if (take.Voice is { } voice) d.Prime(voice);
            take.Woken = true;
            current = take;
            if (others is not null) others.Listening = true;
        }
        Wake();
        Log.Info("wake", "heard");
        Woke?.Invoke();
        return take.Tape is { } tape ? sound => { tape.Hear(sound); take.Listener.Hear(sound); } : take.Listener.Hear;
    }

    /// <summary>What was asked, without the phrase: it was said twice, or to a microphone that was open anyway.</summary>
    private static string Asked(Take take, string words) => take.Woken || take.Open ? WakePhrase.Without(words) : words;

    private bool InCall()
    {
        // A sound device that does not answer must not hold anything up. Then it is as it was the last time.
        try { var asked = Task.Run(Calling); if (asked.Wait(CallLimit)) inCall = asked.Result; return inCall; }
        catch (AggregateException e) { Log.Error("wake", e.InnerException ?? e); return false; }
    }

    private void Asleep(PowerModes mode)
    {
        if (mode == PowerModes.Suspend) asleep = true; else if (mode == PowerModes.Resume) asleep = false; else return;
        Shut(asleep);
    }

    private void Locked(SessionSwitchReason reason)
    {
        if (reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect) locked = true;
        else if (reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect) locked = false;
        else return;
        Shut(locked);
    }

    private void Shut(bool now) { if (now) lock (gate) CloseDoor(); else Settle(); }

    private void Unwake()
    {
        watch?.Dispose();
        if (Phrase is not { } p) return;
        p.Changed -= Tell;
        lock (gate) CloseDoor();
        p.Dispose();
    }
}
