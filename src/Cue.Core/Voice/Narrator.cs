namespace Cue.Core.Voice;

/// <summary>What the owner says to a text that is being read.</summary>
public enum ReadOrder { Pause, GoOn, Stop, Next, NextSentence, Back, Again, FromTop, Faster, Slower }

/// <summary>Held: it waits while the owner or Cue talks and goes on by itself. Paused: until the owner says so.</summary>
public enum ReadPhase { Held, Reading, Paused, Over }

/// <summary>
/// Where a text that is read aloud stands. It only knows places and states; the conductor asks it, and the voice reads. Whenever it goes on,
/// it goes on at the beginning of the sentence in which it was interrupted.
/// </summary>
public sealed class Narrator(ReadingText text, TimeProvider time)
{
    /// <summary>When a request took longer than this, nobody expects a voice to go on by itself.</summary>
    public static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(3);
    private const double Step = 1.2, Slowest = 0.55, Fastest = 1.9;

    private long since = time.GetTimestamp();

    public ReadingText Text { get; } = text;
    public ReadPhase Phase { get; private set; }
    /// <summary>The piece that is heard, or comes next.</summary>
    public int At { get; private set; }
    /// <summary>Times the speed of the settings.</summary>
    public double Speed { get; private set; } = 1;
    /// <summary>Changes with every start and stop, so that what the voice still tells of an older one counts for nothing.</summary>
    public int Turn { get; private set; }
    /// <summary>Paused, and nothing on the screen says so any more: then only words about reading are meant for it.</summary>
    public bool Folded { get; set; }

    public double Share => Text.Share(At);
    /// <summary>It waited so long that it should only go on when the owner asks for it.</summary>
    public bool Late => Phase == ReadPhase.Held && time.GetElapsedTime(since) > LongestWait;

    /// <summary>The voice starts at <see cref="At"/>.</summary>
    public int Begin() { (Phase, Folded) = (ReadPhase.Reading, false); return ++Turn; }

    /// <summary>Somebody else talks now.</summary>
    public void Hold() { if (Phase == ReadPhase.Reading) To(ReadPhase.Held); }

    public void Pause() { if (Phase != ReadPhase.Over) To(ReadPhase.Paused); }

    private void To(ReadPhase phase) { Phase = phase; Folded = false; Turn++; since = time.GetTimestamp(); }

    /// <summary>The voice begins a piece. False: that was said by an older turn.</summary>
    public bool Began(int turn, int piece)
    {
        if (turn != Turn || Phase != ReadPhase.Reading || piece < At || piece >= Text.Pieces.Count) return false;
        At = piece;
        return true;
    }

    /// <summary>The voice has ended. False: that was said by an older turn.</summary>
    public bool Ended(int turn, ReadEnd how)
    {
        if (turn != Turn || Phase != ReadPhase.Reading) return false;
        To(how switch { ReadEnd.Cut => ReadPhase.Held, ReadEnd.Lost => ReadPhase.Paused, _ => ReadPhase.Over });
        return true;
    }

    /// <summary>Whether this is said to the reading. While it is out of sight, "go back" is about the page and "pause" about the music.</summary>
    public bool Takes(ReadOrder order) => Phase != ReadPhase.Over && (!Folded || order is ReadOrder.GoOn);

    /// <summary>Everything but "pause" and "stop" leaves it ready to go on.</summary>
    public void Do(ReadOrder order)
    {
        if (Phase == ReadPhase.Over) return;
        switch (order)
        {
            case ReadOrder.Pause: Pause(); return;
            case ReadOrder.Stop: To(ReadPhase.Over); return;
            case ReadOrder.Next when Text.Next(At) is { } next: At = next; break;
            case ReadOrder.NextSentence when At + 1 < Text.Pieces.Count: At++; break;
            case ReadOrder.Next or ReadOrder.NextSentence: To(ReadPhase.Over); return;
            // Whoever says so in the first sentences of a paragraph means the one before it.
            case ReadOrder.Back: var start = Text.Start(At); At = At - start <= 1 && start > 0 ? Text.Start(start - 1) : start; break;
            // It would begin this sentence again in any case.
            case ReadOrder.Again: At = Math.Max(0, At - 1); break;
            case ReadOrder.FromTop: At = 0; break;
            case ReadOrder.Faster: Speed = Math.Min(Fastest, Speed * Step); break;
            case ReadOrder.Slower: Speed = Math.Max(Slowest, Speed / Step); break;
        }
        To(ReadPhase.Held);
    }
}

/// <summary>How a voice came to the end. Cut: another line took its place. Lost: the speakers went away in the middle. Failed: not a sound came out.</summary>
public enum ReadEnd { Done, Cut, Lost, Failed }

/// <summary>A voice that reads a long text. Making a little ahead of what is heard is its business; where the text stands is not.</summary>
public interface IReadsAloud
{
    /// <summary>Starts at a piece and returns at once. Ends whatever was being said, and is ended by the next line and by a stop.</summary>
    /// <param name="speed">Times the speed of the settings.</param>
    /// <param name="began">A piece can be heard from now on. From any thread.</param>
    /// <param name="ended">Said once, from any thread.</param>
    void Read(IReadOnlyList<ReadPiece> pieces, int from, double speed, Action<int> began, Action<ReadEnd> ended);
}
