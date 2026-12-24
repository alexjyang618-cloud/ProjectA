using Cue.Core.Voice;

namespace Cue.Core.Session;

/// <summary>
/// The open microphone after an answer (<see cref="Settings.OpenMic"/>): for about six seconds a follow-up needs no key. It is the
/// same hands-free take as after a question of Cue's, only strict, quiet and without a message.
/// </summary>
/// <remarks>
/// When: after a spoken request that was answered, or that Claude worked on, and is done. Again after each follow-up, because that is a
/// spoken request too. A window in which nobody spoke has no answer after it, so it is the last one.
/// When not: after a typed request; after one that the owner stopped or said no to, that failed or that paused; after a plain command
/// such as "volume 30", which is over when it is done and often said while music plays; when Cue asked an owner who tapped, because that
/// has a rule of its own (<see cref="OnSpeaking"/>); when the answer is not on the stage any more, because nothing would show that Cue listens.
/// Whoever answers in a window goes on without a key, as after a tap: HandsFree is true for that request.
/// </remarks>
public sealed partial class Conductor
{
    private static readonly TimeSpan OpenFor = TimeSpan.FromMilliseconds(OpenMic.OpenMs);
    /// <summary>From the end of Cue's voice to the open microphone: the last word is still on its way through the loudspeaker and the room.</summary>
    internal static readonly TimeSpan RoomIsQuiet = TimeSpan.FromMilliseconds(400);
    /// <summary>The same for an answer that is not spoken: the stage has to draw it and play its sound, a third of a second long.</summary>
    internal static readonly TimeSpan ChimeIsOver = TimeSpan.FromMilliseconds(900);
    /// <summary>When less than this is left of an answer, it does not come back after the window only to leave.</summary>
    private static readonly TimeSpan WorthShowing = TimeSpan.FromMilliseconds(800);

    private bool MayFollow(Active a, RunEnd end) =>
        settings().OpenMic && ears is IOpenEars && end.Kind == EndKind.Done && a.Spoken && (a.Run.Claude || a.Run.Said.Length > 0) && !reply;

    /// <summary>Cue is silent now. Opens the microphone in a moment, if an answer waits for that and nothing comes in between.</summary>
    private void OpenSoon(TimeSpan after)
    {
        if (follow is not { } shown) return;
        margin?.Dispose();
        margin = time.CreateTimer(_ => box.Post(() => { if (follow == shown && !saying) { follow = null; OpenUp(shown); } }), null, after, Timeout.InfiniteTimeSpan);
    }

    private void OpenUp(Show shown)
    {
        if (closed || typing || listen is not null || active is not null || !visible || !ears.Ready || !settings().OpenMic || ears is not IOpenEars open) return;
        // The screen is only read when somebody talks.
        var l = listen = new Listen(true, new Glance(eyes, time)) { ByCue = true, Open = true };
        parked = shown;
        mic.Run(() => { var on = open.Open(); box.Post(() => Opened(l, shown, on)); }, _ => box.Post(() => Deaf(l)));
        // The ears count the seconds in sound. This is for a microphone that sends none.
        l.Cap = time.CreateTimer(_ => box.Post(() => { if (!l.Voiced) Shut(l); }), null, OpenFor + TimeSpan.FromSeconds(3), Timeout.InfiniteTimeSpan);
    }

    /// <summary>The answer stays where it is. Only now that the microphone is really on does the stage say so.</summary>
    private void Opened(Listen l, Show shown, bool on)
    {
        if (listen != l || l.Voiced) return;
        if (!on || !visible) { Shut(l); return; }
        l.Shown = true;
        Render(shown with { Open = true, Stay = OpenFor });
        // A key that turns out to be part of a shortcut brings the answer back.
        resting = shown;
    }

    private void OnVoiced() => box.Post(() =>
    {
        if (listen is not { Open: true, Voiced: false, Finishing: false } l) return;
        l.Voiced = l.Shown = true;
        Cap(l, NoWordsYet);
        ShowListening(l);
        l.Glance.Start(again: true);
        _ = Task.Run(() => Warm(l, FirstTier()));
    });

    /// <summary>Closes the open microphone without a word. The answer stays for the time it still has, or goes with it.</summary>
    private void Shut(Listen l)
    {
        if (listen != l) return;
        DropListening();
        var shown = parked;
        parked = null;
        if (!l.Shown) return;
        var left = TimeSpan.FromSeconds((until - time.GetTimestamp()) / (double)time.TimestampFrequency);
        if (shown is not null && left > WorthShowing) Rest(shown, left, answer: true); else Hide();
    }

    /// <summary>"Okay" and "thanks" ask for nothing, and in an open window they may be said to anybody. Unless Cue has just asked something.</summary>
    private bool IsNothing(string words) => !words.Any(char.IsLetterOrDigit) || !Recent.JustAsked && (HeardText.SaysNothing(words) || Router.IsNod(words));
}
