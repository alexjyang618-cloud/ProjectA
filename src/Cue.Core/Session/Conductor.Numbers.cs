using Cue.Core.Look;

namespace Cue.Core.Session;

/// <summary>
/// The numbers on the screen (<see cref="INumbers"/>). They are up between two requests, never during one, so no question and no click of Cue's has
/// them in its way. A number that is said begins a request of its own, which is nothing but that press (Runner.Numbers.cs); when it is over they
/// come back on the screen as it is then.
/// </summary>
/// <remarks>
/// They go with "hide numbers" and "stop", with Esc, with any other words, with the dictation key, half a minute after the last number, when the owner
/// clicks or types, and when another program comes to the front. A click of the owner's own is no reason to number again: it says that the mouse is in
/// their hand now, and numbers would lie over what they do with it. Only the wheel is a way of looking for something, so there they come back.
/// While the owner talks nothing is numbered anew under their eyes: the number that they say is the one that they read.
/// </remarks>
public sealed partial class Conductor
{
    internal const string NumbersLine = "Say a number", NumbersComing = "The numbers are not up yet. Say it again in a moment.";
    internal static readonly TimeSpan NumbersFor = TimeSpan.FromSeconds(30), NumbersAgainAfter = TimeSpan.FromSeconds(1);
    /// <summary>The wheel has stopped for so long.</summary>
    internal static readonly TimeSpan NumbersStill = TimeSpan.FromMilliseconds(150);
    /// <summary>What comes to the front so soon after a press was opened by it, also when it is another program.</summary>
    internal static readonly TimeSpan NumbersFollow = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan NumbersSettle = TimeSpan.FromSeconds(1.5), NumbersRead = TimeSpan.FromSeconds(3), NumbersWait = TimeSpan.FromSeconds(3);

    private static readonly Show NumbersShow = new() { Mode = Mode.Acting, Doing = Doing.Showing, Yours = true, Line = NumbersLine };

    private INumbers? numbers;
    /// <summary>Puts a number on everything that can be pressed. Without it "show numbers" says that it cannot.</summary>
    public INumbers? Numbers
    {
        get => numbers;
        set
        {
            if (numbers is { } old) old.Lost -= OnNumbersLost;
            numbers = value;
            if (value is not null) value.Lost += OnNumbersLost;
        }
    }

    /// <summary>The numbers are up, or on their way back. Only inside the mailbox.</summary>
    private Numbered? numbered;
    /// <summary>What was rendered last.</summary>
    private Show? onStage;

    private sealed class Numbered(ScreenState on)
    {
        /// <summary>The read they were made from.</summary>
        public ScreenState On = on;
        public IReadOnlyList<NumberMark> Marks = [];
        /// <summary>Nobody can see them just now: they are on their way, or the window under them is moving.</summary>
        public bool Unseen = true;
        /// <summary>The owner clicked or typed while they were talking.</summary>
        public bool Touched;
        /// <summary>When a number was pressed. Null: they were asked for in words.</summary>
        public long? Pressed;
        /// <summary>Counts what makes a read worthless that is under way.</summary>
        public int Turn;
        public bool Reading;
        public ITimer Idle = null!, Again = null!;
        public readonly CancellationTokenSource Stop = new();
    }

    // ---- they come and go ----

    bool IRunHost.Numbers(Run run, ScreenState on)
    {
        if (numbers is null) return false;
        // Before the end of the request is posted, which then finds them here.
        box.Post(() => { if (!closed && active?.Run == run) PutUp(Begun(on), on); });
        return true;
    }

    /// <summary>A number was pressed, and that is over. Also after a no, or when nothing was found: the owner is not done yet.</summary>
    private void NumbersAgain(Run run, RunEnd end)
    {
        if (closed || numbers is null || end.Kind is not (EndKind.Done or EndKind.Declined or EndKind.Failed)) return;
        // The dictation key takes them away, and they do not come back over what is written now.
        if (listen is { Dictates: true } || writes > 0) return;
        var n = Begun(run.Screen);
        n.Pressed = time.GetTimestamp();
        ReadNumbers(n);
    }

    private Numbered Begun(ScreenState on)
    {
        EndNumbers("shown anew");
        var n = numbered = new Numbered(on);
        n.Idle = time.CreateTimer(_ => box.Post(() => Late(n)), null, NumbersFor, Timeout.InfiniteTimeSpan);
        n.Again = time.CreateTimer(_ => box.Post(() => ReadNumbers(n)), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        keys.Touched += OnNumbersTouched;
        keys.Guiding = true;
        return n;
    }

    private void EndNumbers(string why)
    {
        if (numbered is not { } n) return;
        numbered = null;
        keys.Touched -= OnNumbersTouched;
        keys.Guiding = false;
        n.Idle.Dispose(); n.Again.Dispose();
        _ = n.Stop.CancelAsync();
        numbers?.Hide();
        Log.Info("numbers", $"gone: {why}");
    }

    /// <summary>They go by themselves, and with them the line that says what they are for. What else is on the stage stays.</summary>
    private void LeaveNumbers(string why)
    {
        EndNumbers(why);
        if (ReferenceEquals(onStage, NumbersShow)) Hide();
    }

    /// <summary>The stage is free. True: it says what the numbers are for.</summary>
    private bool GoesOnNumbers()
    {
        if (closed || listen is not null || active is not null || numbered is not { } n) return false;
        if (n.Touched) { EndNumbers("the owner clicked or typed"); return false; }
        if (n.Marks.Count == 0) return false;
        Render(NumbersShow);
        return true;
    }

    private void Late(Numbered n)
    {
        if (numbered != n) return;
        // They are about to say one.
        if (listen is not null || typing) n.Idle.Change(NumbersWait, Timeout.InfiniteTimeSpan); else LeaveNumbers("nobody said one");
    }

    // ---- what is under them ----

    /// <summary>Reads the window again, beside the mailbox. When they are not to be seen it waits until the window stands still.</summary>
    private void ReadNumbers(Numbered n)
    {
        if (numbered != n || closed || n.Reading) return;
        // The owner is saying one of these, or has the typing box in front of the window.
        if (!n.Unseen && (listen is not null || typing)) { n.Again.Change(NumbersAgainAfter, Timeout.InfiniteTimeSpan); return; }
        n.Reading = true;
        var (settle, turn, stop) = (n.Unseen, n.Turn, n.Stop.Token);
        _ = Task.Run(async () =>
        {
            ScreenState? seen = null;
            try { seen = await Task.Run(() => settle ? eyes.SettleAsync(false, NumbersSettle, stop) : eyes.LookAsync(false, stop), stop).WaitAsync(settle ? NumbersSettle + NumbersRead : NumbersRead, time, stop).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception e) { Log.Error("numbers", e); }
            box.Post(() => NumbersSeen(n, turn, seen));
        });
    }

    private void NumbersSeen(Numbered n, int turn, ScreenState? seen)
    {
        n.Reading = false;
        if (numbered != n || closed) return;
        n.Again.Change(NumbersAgainAfter, Timeout.InfiniteTimeSpan);
        // The window has moved since, or did not answer.
        if (turn != n.Turn) { n.Again.Change(NumbersStill, Timeout.InfiniteTimeSpan); return; }
        if (seen is null || !n.Unseen && (listen is not null || typing)) return;
        if (seen.Handle != n.On.Handle && !Follows(n, seen)) { LeaveNumbers("another window is in front"); return; }
        if (seen.Blocked || Language.Surface.Vault(seen)) { LeaveNumbers("this window is none for numbers"); return; }
        PutUp(n, seen);
    }

    /// <summary>
    /// Whoever goes to another window does it with a click or a key, and then the numbers are gone already. So this one came by itself: it is
    /// followed when the press brought it, and when it belongs to the same program.
    /// </summary>
    private bool Follows(Numbered n, ScreenState seen) => seen.Exe.Length > 0 && seen.Exe == n.On.Exe || n.Pressed is { } at && time.GetElapsedTime(at) < NumbersFollow;

    private void PutUp(Numbered n, ScreenState seen)
    {
        if (numbers is not { } on) return;
        var same = n.Marks.Count > 0 && seen.Handle == n.On.Handle && Aim.SamePage(n.On, seen);
        var marks = NumberSpots.Marks(seen, on.Displays, same ? n.Marks : null, same ? n.On : null, on.Over(seen));
        var (was, unseen) = (n.Marks.Count, n.Unseen);
        // The same picture is not drawn again.
        var draw = unseen || seen.Handle != n.On.Handle || seen.Bounds != n.On.Bounds || !marks.Select(m => (m.N, m.Badge)).SequenceEqual(n.Marks.Select(m => (m.N, m.Badge)));
        (n.On, n.Marks, n.Unseen) = (seen, marks, marks.Count == 0);
        if (marks.Count == 0) on.Hide(); else if (draw) on.Show(marks, seen);
        if (unseen && was == 0 && marks.Count > 0) Log.Info("numbers", $"{marks.Count} up");
        n.Again.Change(NumbersAgainAfter, Timeout.InfiniteTimeSpan);
        // Nothing else is there to be read.
        if (hide is null && !typing && !saying && (!visible || onStage?.Mode == Mode.Hidden)) GoesOnNumbers();
        else if (marks.Count == 0 && ReferenceEquals(onStage, NumbersShow)) Hide();
    }

    /// <summary>They would stand beside what they belong to, so they are away until it is still again.</summary>
    private void Unsettle(Numbered n)
    {
        n.Unseen = true;
        n.Turn++;
        numbers?.Hide();
        n.Again.Change(NumbersStill, Timeout.InfiniteTimeSpan);
    }

    private void OnNumbersLost() => box.Post(() => { if (numbered is { } n) Unsettle(n); });

    private void OnNumbersTouched(Touch touch) => box.Post(() =>
    {
        if (closed || numbered is not { } n) return;
        if (touch.Kind == TouchKind.Wheel)
        {
            var under = n.On.Bounds;
            if (under.Empty || touch.X >= under.X && touch.X < under.Right && touch.Y >= under.Y && touch.Y < under.Bottom) Unsettle(n);
        }
        // While the owner talks, their words decide. Without words, this counts.
        else if (listen is not null) n.Touched = true;
        else LeaveNumbers("the owner clicked or typed");
    });

    // ---- what is said to them ----

    /// <summary>The words are one of the numbers, or about them. True: that was all.</summary>
    /// <param name="begun">The press, when it is one.</param>
    private bool ByNumber(string words, bool handsFree, Glance? glance, bool spoken, out Active? begun)
    {
        begun = null;
        if (numbered is not { } n || active is not null || going is not null) return false;
        if (NumberWords.Hides(words))
        {
            glance?.Dispose();
            EndNumbers("the owner said so");
            parked = null;
            Hush();
            Hide();
            return true;
        }
        if (NumberWords.Pressed(words) is not { } said) { EndNumbers("the owner said something else"); return false; }
        parked = null;
        var mark = n.Unseen ? null : n.Marks.FirstOrDefault(m => m.N == said.N);
        if (mark is null)
        {
            glance?.Dispose();
            n.Touched = false;
            n.Idle.Change(NumbersFor, Timeout.InfiniteTimeSpan);
            var line = n.Unseen ? NumbersComing : $"There is no {said.N} on the screen.";
            Rest(new Show { Mode = Mode.Answer, Heard = words, Line = line }, answer: true);
            if (Speaks(handsFree)) { heard = false; saying = true; mouth.Run(() => voice.Say(line)); }
            return true;
        }
        Lines.Began(words, spoken, count + 1);
        begun = Begin(words, handsFree, glance, press: new NumberPress(mark, said.Kind, n.On));
        begun.Spoken = spoken;
        return true;
    }
}
