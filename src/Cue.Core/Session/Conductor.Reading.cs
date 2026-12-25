using Cue.Core.Voice;

namespace Cue.Core.Session;

/// <summary>
/// Reading aloud. It is no request: the one that asked for it is over when the voice begins, so everything else works beside it. The voice
/// gives way to whoever talks, the owner or Cue, and goes on when the stage is free again (<see cref="Hide"/>) and nothing is being said.
/// Where the text stands is the <see cref="Narrator"/>'s business.
/// </summary>
/// <remarks>
/// It ends with "stop", Esc, a locked screen, the end of the text, and a new text to read. "Pause" keeps it for ten minutes; its pill leaves
/// after one, and from then on only "go on" is meant for it.
/// </remarks>
public sealed partial class Conductor
{
    internal const string ReadingLine = "Reading aloud", PausedLine = "Paused. Say “go on”";
    private static readonly TimeSpan PausedSeen = TimeSpan.FromMinutes(1), PausedKept = TimeSpan.FromMinutes(10);
    /// <summary>A line of Cue's that was not heard by then never will be: there may be no voice for it.</summary>
    private static readonly TimeSpan NeverHeard = TimeSpan.FromSeconds(8);

    private Narrator? reading;
    private ITimer? shelf, unheard;
    /// <summary>When the text was last spoken of: it began, was paused, or was told to go on.</summary>
    private DateTime readAt;

    bool IRunHost.ReadAloud(Run run, ReadingText text)
    {
        if (voice is not IReadsAloud) return false;
        // Before the end of the request is posted, which then finds it here.
        box.Post(() => { if (!closed && active?.Run == run) { reading = new Narrator(text, time); readAt = clock.Now; } });
        return true;
    }

    /// <summary>
    /// The owner put away what is on the stage with its button. An answer that came in the middle of a text goes, and the text goes on.
    /// Anything else ends, as with Esc.
    /// </summary>
    public void PutAway() => box.Post(() =>
    {
        if (reading is { Phase: ReadPhase.Held } && listen is null && active is null) { Hush(); Hide(); }
        else Cancel();
    });

    private void EndReading()
    {
        // Esc is pressed for many reasons, and a pause that nothing shows any more is not one of them.
        if (reading is { Folded: true } && !closed) return;
        DropReading();
    }

    private void DropReading() { reading = null; shelf?.Dispose(); unheard?.Dispose(); }

    /// <summary>"Skip", "slower", "go back": what is said to a text that is being read, and to nothing else.</summary>
    private bool Steer(string words)
    {
        if (reading is not { } r || ReadWords.Order(string.Join(' ', Spoken.Tokens(words))) is not { } order || !r.Takes(order)) return false;
        // "Shall I look up the other one too?" "Go on."
        if (order == ReadOrder.GoOn && Recent.JustAsked || Newer(r, order, words)) return false;
        r.Do(order);
        if (order is ReadOrder.Pause or ReadOrder.GoOn) readAt = clock.Now;
        if (r.Phase == ReadPhase.Paused) ShowPaused(r); else Hide();
        return true;
    }

    /// <summary>
    /// "Go on" and "again" fit more than a text: a job that paused, a timer that was paused, a page that was scrolled, music. What was
    /// spoken of last is meant.
    /// </summary>
    private bool Newer(Narrator r, ReadOrder order, string words)
    {
        // "Pause it", when the text stands still already.
        if (order == ReadOrder.Pause) return r.Phase == ReadPhase.Paused && router.PausesTimer(words) is { } set && set >= readAt;
        if (order is not (ReadOrder.GoOn or ReadOrder.Again)) return false;
        if (router.GoesOnFrom(words) is { } at && at >= readAt) return true;
        if (order != ReadOrder.GoOn) return false;
        if (FollowUp.GoOn(words) && Left(words) is { } left && left.At > readAt) return true;
        // Nothing shows the pause any more: "play" is for the music, and so is "resume" when the music was what the owner paused last.
        var low = Spoken.Phrase(Spoken.Clean(words));
        return r.Folded && (low == "play" || low is "resume" or "continue" or "unpause" && Recent.All.LastOrDefault() is { } last && last.At > readAt && Spoken.Clean(last.Request).StartsWith("pause", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The stage is free. True: the text has it now.</summary>
    private bool GoesOnReading()
    {
        if (closed || listen is not null || active is not null || reading is not { } r) return false;
        if (r.Late) { r.Pause(); ShowPaused(r); return true; }
        switch (r.Phase)
        {
            case ReadPhase.Over: DropReading(); return false;
            case ReadPhase.Paused: r.Folded = true; return false;
            case ReadPhase.Held when saying: Later(); break;
            case ReadPhase.Held: Read(r); break;
        }
        ShowReading(r);
        return true;
    }

    /// <summary>Cue has fallen silent. While an answer still stands there, the text waits until it leaves.</summary>
    private void ReadOn() { if (reading is { Phase: ReadPhase.Held } && hide is null) GoesOnReading(); }

    /// <summary>The stage went dark by itself, before the conductor thought that it would.</summary>
    private void Darkened() { if (reading is not null && listen is null && active is null) Hide(); }

    private void Later()
    {
        if (reading is not { } r) return;
        unheard?.Dispose();
        unheard = time.CreateTimer(_ => box.Post(() => { if (reading != r) return; if (!heard) saying = false; if (!saying) ReadOn(); }), null, NeverHeard, Timeout.InfiniteTimeSpan);
    }

    private void Read(Narrator r)
    {
        if (voice is not IReadsAloud aloud) return;
        // The microphone does not open after an answer when the voice has gone on by then.
        follow = null;
        shelf?.Dispose(); unheard?.Dispose();
        var (turn, from, speed) = (r.Begin(), r.At, r.Speed);
        mouth.Run(() => aloud.Read(r.Text.Pieces, from, speed,
            piece => box.Post(() => { if (reading == r && r.Began(turn, piece) && listen is null && active is null && hide is null) ShowReading(r); }),
            how => box.Post(() => Ended(r, turn, how))), _ => box.Post(() => Ended(r, turn, ReadEnd.Failed)));
    }

    private void Ended(Narrator r, int turn, ReadEnd how)
    {
        if (reading != r || !r.Ended(turn, how)) return;
        switch (r.Phase)
        {
            // A sample of a voice in the settings, for example. It says itself when it is over.
            case ReadPhase.Held: Later(); return;
            case ReadPhase.Paused: ShowPaused(r); return;
        }
        DropReading();
        if (how == ReadEnd.Failed) Rest(new Show { Mode = Mode.Error, Line = Runner.NoVoice });
        else if (r.Text.Rest.Length > 0) Rest(new Show { Mode = Mode.Answer, Line = r.Text.Rest }, answer: true);
        else Hide();
    }

    private static Show Aloud(Narrator r, string line) => new() { Mode = Mode.Acting, Doing = Doing.ReadingAloud, Line = line, Progress = r.Share, Yours = true };

    private void ShowReading(Narrator r) => Render(Aloud(r, ReadingLine));

    private void ShowPaused(Narrator r)
    {
        Render(Aloud(r, PausedLine));
        ITimer? mine = null;
        mine = hide = time.CreateTimer(_ => box.Post(() => { if (hide is not null && hide == mine) Hide(); }), null, PausedSeen, Timeout.InfiniteTimeSpan);
        shelf?.Dispose();
        shelf = time.CreateTimer(_ => box.Post(() => { if (reading == r && r.Phase == ReadPhase.Paused) { DropReading(); Hide(); } }), null, PausedKept, Timeout.InfiniteTimeSpan);
    }
}
