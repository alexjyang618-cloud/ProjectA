namespace Cue.Core;

public enum Ruling { Allow, Ask, Refuse }
/// <summary>
/// What is the plain question or reason for the owner; Detail is the exact thing (command, message, address). There are three ways to make one
/// and no other: whoever writes a new question has to say of which <see cref="Cue.Core.Kinds"/> it is, or it does not compile.
/// </summary>
public sealed record Verdict
{
    private Verdict(Ruling ruling, Kinds kinds, string what, string? detail) => (Ruling, Kinds, What, Detail) = (ruling, kinds, what, detail);

    public Ruling Ruling { get; }
    /// <summary>What the step would do, all of it. Only for Ask.</summary>
    public Kinds Kinds { get; }
    public string What { get; init; }
    public string? Detail { get; init; }

    public static Verdict Allow { get; } = new(Ruling.Allow, Kinds.None, "", null);
    public static Verdict Refuse(string why, string? detail = null) => new(Ruling.Refuse, Kinds.None, why, detail);
    public static Verdict Ask(Kinds kinds, string what, string? detail = null) => new(Ruling.Ask, kinds, what, detail);
}

/// <summary>Rules in code, never a model's opinion. Checked for every step right before it runs.</summary>
public interface ISafety
{
    /// <param name="request">The owner's own words for this request. Screen text never counts as the owner's words.</param>
    Verdict Check(Step step, ScreenState seen, Picture? picture, string request, Settings settings);

    /// <summary>A new request: nothing that was typed, shown or approved before counts any more.</summary>
    void Begin() { }
    /// <summary>The request goes on with an older one. Only these words of it are from now: an old "share it" is no yes to sharing now.</summary>
    void GoesOn(Func<string> now) { }
    /// <summary>Claude is about to get this window. Not null: it must not, and this says why.</summary>
    string? Showing(ScreenState seen) => null;
    /// <summary>Claude gets this too: files, command output, the clipboard, facts. Such text must not leave in an address.</summary>
    void Gave(string text, bool facts = false) { }
    /// <summary>
    /// Claude is told this of an earlier request. It is as private as what was <see cref="Gave"/>, but Claude may have written it, so an
    /// address in it is not one that a page shows.
    /// </summary>
    /// <param name="line">The owner's old words, or the one line that says what came of them. In an address they are asked about and not refused:
    /// "now to Rome" builds one from the request before it.</param>
    /// <param name="owners">The owner's own words, and not what Cue answered: an answer may repeat the page it was about.</param>
    void Told(string text, bool line = false, bool owners = false) => Gave(text);
    /// <summary>The request goes on with one in which the owner asked for several items, such as "now do the rest". No yes comes along with it.</summary>
    void Several() { }
    /// <summary>What a Pick on this screen really chose, as the entry itself is written. Questions show that name from now on.</summary>
    void Took(int control, string option, ScreenState seen) { }
    /// <summary>The step that was checked last did not happen: a click that missed has submitted nothing.</summary>
    void Missed(Step step, ScreenState seen) { }
    /// <summary>"Yes" to what? This step can only be judged on a screen that was read with its text.</summary>
    bool NeedsText(Step step, ScreenState seen) => false;
}

/// <summary>Turns Claude's lines into steps. Card and write blocks become one step at their end line; lines that do not parse go to 'dropped'.</summary>
public interface IStepReader
{
    IAsyncEnumerable<Step> ReadAsync(IAsyncEnumerable<string> lines, Action<string>? dropped, CancellationToken ct);
}

/// <summary>One earlier request, for follow-ups such as "no, the other one".</summary>
public sealed record Exchange(int Id, DateTime At, string Request, string Outcome, string App, string Title)
{
    /// <summary>The whole answer, while this is the newest request.</summary>
    public string Answer { get; init; } = "";
    /// <summary>What "next" and "done" go on with: the owner was being shown the way.</summary>
    public Way Way { get; init; }
}

/// <summary>Who does the clicking. Asked: the owner asked where or how, and Claude decides whether to show it. Theirs: the clicks are the owner's, and Cue presses nothing.</summary>
public enum Way { None, Asked, Theirs }

/// <summary>How a request ended. Paused: it stopped by itself where it can go on, such as after an hour of work.</summary>
public enum Ending { Done, Failed, Declined, Stopped, Paused }

/// <summary>
/// What is kept of a finished job for the follow-up to it, in memory only: "also set them all to active". Only Request and Answers
/// are the owner's words; everything else may hold text from a screen.
/// </summary>
/// <param name="Id">That of its <see cref="Exchange"/>.</param>
/// <param name="Why">How it ended when it was not done, for Claude.</param>
public sealed record Work(int Id, DateTime At, string Request, Ending Ending = Ending.Done, string Why = "")
{
    /// <summary>Cue's questions and what the owner answered.</summary>
    public IReadOnlyList<(string Question, string Answer)> Answers { get; init; } = [];
    /// <summary>The windows it worked in. The last one is the newest.</summary>
    public IReadOnlyList<(string App, string Title, string Url, long Handle)> Places { get; init; } = [];
    /// <summary>What was typed, by field. A long list keeps its beginning and its end, so Count can be more than there are values. Card numbers and keys stand as "(filled in)". No name: at the cursor.</summary>
    public IReadOnlyList<(string Into, IReadOnlyList<string> Values, int Count)> Put { get; init; } = [];
    public IReadOnlyList<(string What, int Count)> Clicked { get; init; } = [];
    /// <summary>One line for each finished item of a list, in order: "12. Ann Lee, ann@x.org, Germany -> Save".</summary>
    public IReadOnlyList<string> Lines { get; init; } = [];
    /// <summary>All of that as the runner knows it, for a job that goes on.</summary>
    internal Session.Rounds? Rounds { get; init; }
    /// <summary>The owner had said yes to all of it (<see cref="Kinds.Rest"/>), so "keep going" needs no second yes.</summary>
    internal bool GoAhead { get; init; }
    /// <summary>Whatever else was done: opened, found, run.</summary>
    public IReadOnlyList<string> Other { get; init; } = [];
    public IReadOnlyList<string> Missed { get; init; } = [];
    public IReadOnlyList<string> Notes { get; init; } = [];
    /// <summary>The whole answer.</summary>
    public string Said { get; init; } = "";
    /// <summary>The newest result: files, command output, what a search found.</summary>
    public (string What, string Text)? Data { get; init; }
    /// <summary>Step by step, for a job that goes on.</summary>
    public IReadOnlyList<string> Facts { get; init; } = [];
    public Tier Tier { get; init; }
    public Way Way { get; init; }
    /// <summary>The jobs that this one went on from, by their Id: "also set them all to active" is nothing without its list.</summary>
    public IReadOnlyList<int> After { get; init; } = [];

    /// <summary>Enough was done that somebody may come back to it after a few other things.</summary>
    public bool Big => Lines.Count > 1 || Put.Sum(p => p.Count) + Clicked.Sum(c => c.Count) >= 4;
    public bool Unfinished => Ending is Ending.Failed or Ending.Stopped or Ending.Paused;
}

/// <summary>Everything one turn tells Claude. The first turn of a request has Request; later turns have what changed since.</summary>
public sealed record TurnInput
{
    public required string Request { get; init; }
    public bool First { get; init; } = true;
    /// <summary>The owner wants to be shown, so Claude is told of the step for it.</summary>
    public Way Way { get; init; }
    public required ScreenState Screen { get; init; }
    /// <summary>What "this" in the request may be: where the owner's pointer was. Its number belongs to Screen. Null for every request without such a word.</summary>
    public Pointed? Pointer { get; init; }
    /// <summary>The controls and windows are those of the turn before, so they need not be told again.</summary>
    public bool SameScreen { get; init; }
    /// <summary>
    /// The screen is a sheet that was copied. This takes the place of the line that says how it goes on: what is missing in the copy, or
    /// nothing when it has all that was seen. Null: nothing was copied there.
    /// </summary>
    public string? Copy { get; init; }
    /// <summary>Steps already done for this request, in plain words, with notes.</summary>
    public IReadOnlyList<string> Done { get; init; } = [];
    /// <summary>Pages that were read earlier in a long job, most often the list it copies: only for a conversation that starts in the middle. Untrusted.</summary>
    public IReadOnlyList<(string What, string Data)> Pages { get; init; } = [];
    /// <summary>What was entered so far, one line for each item: only for a conversation that starts in the middle of a job. Untrusted.</summary>
    public IReadOnlyList<string> Entered { get; init; } = [];
    /// <summary>Cue's questions and the owner's answers, all of them, for a conversation that has not heard them. Trusted.</summary>
    public IReadOnlyList<(string Question, string Answer)> Answers { get; init; } = [];
    /// <summary>Results the last steps asked for: files found, command output, clipboard, forecast, the owner's answer. Untrusted except the owner's answer.</summary>
    public IReadOnlyList<(string What, string Data, bool Trusted)> Results { get; init; } = [];
    public IReadOnlyList<Exchange> Recent { get; init; } = [];
    /// <summary>Jobs this request may go on from, oldest first. Empty for a request that stands on its own.</summary>
    public IReadOnlyList<Work> Works { get; init; } = [];
    /// <summary>
    /// Earlier jobs that this request does not go on with, by their Id: it is a new order, for the list on the screen now. Of those that
    /// are among <see cref="Works"/> Claude is told what they entered, and of the others only that they are done.
    /// </summary>
    public IReadOnlyList<int> Repeats { get; init; } = [];
    public IReadOnlyList<string> Facts { get; init; } = [];
    public IReadOnlyList<string> SceneNames { get; init; } = [];
    public string? CurrentScene { get; init; }
    public Picture? Picture { get; init; }
    public DateTime Now { get; init; }
    /// <summary>The owner's time zone, as the difference from UTC.</summary>
    public TimeSpan? FromUtc { get; init; }
}

public interface IPrompt
{
    /// <summary>The rules: identical text on every call for the same settings, so Claude's prompt cache holds. App names go in here.</summary>
    string System(Settings settings, IReadOnlyList<string> apps);
    string Turn(TurnInput input);
}

/// <summary>Picks the model for a request and knows how much was used today.</summary>
public interface ITierPolicy
{
    /// <param name="way">The owner is being shown the way, also when the words are only "next".</param>
    Tier Start(string request, ScreenState screen, bool way = false);
    /// <summary>The next stronger tier, or null when there is none or today's limit forbids it.</summary>
    Tier? Escalate(Tier from);
    /// <summary>A long request goes on in a new conversation: the tier it may have now. Lower than before when the plan is nearly used.</summary>
    Tier GoOn(Tier from) => from;
}

/// <summary>
/// Ears that can stay open for a few seconds after an answer, without a key. They are strict: only a voice that begins now and is about as
/// loud as the owner was in the last request counts.
/// </summary>
public interface IOpenEars
{
    /// <summary>
    /// Starts such a take. False: not possible now, for example because the owner's loudness is not known. It ends like a hands-free one, with
    /// <see cref="IEars.Finished"/>, and with "" after some seconds in which the owner said nothing.
    /// </summary>
    bool Open();
    /// <summary>The owner has begun to talk. Partial and Level only come after this.</summary>
    event Action? Voiced;
}

/// <summary>Ears that are told what the talk key does while a take runs, and that say at once when nothing more can come.</summary>
public interface IKeyEars
{
    /// <summary>
    /// The owner holds the key down in a hands-free take: no silence ends it from now on, only <see cref="IEars.StopAsync"/>. False: that
    /// was a tap or a shortcut, and the take is hands-free as before. Nothing happens when the take is over already.
    /// </summary>
    void Held(bool down);
    /// <summary>After <see cref="IEars.StopAsync"/>: the key is down again, so the last take waits for no more sound and gives its words.</summary>
    void Hurry();
    /// <summary>The microphone of a take with the key held does not work, and <see cref="IEars.Problem"/> says why. A hands-free one says so with Finished.</summary>
    event Action? Broke;
}

/// <summary>Ears that say in every pause of the owner's what the request would be if it ended here.</summary>
public interface IEarlyEars
{
    /// <summary>
    /// The owner is silent, and these are exactly the words that <see cref="IEars.StopAsync"/> or <see cref="IEars.Finished"/> gives if nothing
    /// more is said. The take goes on, so they are no request yet. Never empty. Partial has shown the same moment before.
    /// </summary>
    event Action<string>? Settled;
}

/// <summary>Ears that can wait for the wake word, "Hey Cue", with the microphone open and the words staying on this PC.</summary>
public interface IWakeEars
{
    /// <summary>
    /// From now on the phrase begins a hands-free take, or from now on it does not. Whether the ears really listen is their business: a call, a
    /// locked screen or a missing model keeps them from it. A take that runs is not touched.
    /// </summary>
    void Arm(bool on);
    /// <summary>
    /// The phrase was said, and such a take has begun: with the sound right after it, and as if <see cref="IEars.Start"/> had been called. The ears are
    /// not armed any more. Partial and Level only come after this.
    /// </summary>
    event Action? Woke;
}

/// <summary>The microphone and speech recognition, on this PC.</summary>
public interface IEars
{
    bool Ready { get; }
    /// <summary>Why not ready, as a sentence for the owner, or null.</summary>
    string? Problem { get; }
    /// <summary>Starts listening at once. Hands-free ends by itself after silence and raises Finished; otherwise StopAsync ends it.</summary>
    void Start(bool handsFree);
    /// <summary>Ends listening and gives the final words ("" when nothing was said).</summary>
    Task<string> StopAsync();
    void Cancel();
    /// <summary>The words so far. May change as more is heard.</summary>
    event Action<string>? Partial;
    event Action<double>? Level;
    event Action<string>? Finished;
}

public enum TouchKind { Click, Key, Wheel }
/// <summary>Something the owner did in another app. Of a key only that there was one. The place is that of a click, in screen pixels.</summary>
public readonly record struct Touch(TouchKind Kind, double X = 0, double Y = 0);

/// <summary>Global keys. All events come on the UI thread.</summary>
public interface IKeys
{
    /// <summary>The talk key went down.</summary>
    event Action? TalkDown;
    /// <summary>The talk key was held (longer than a tap) and let go.</summary>
    event Action? TalkUp;
    /// <summary>The talk key was tapped: hands-free.</summary>
    event Action? TalkTapped;
    /// <summary>Another key joined the held talk key: it was a shortcut, not talk.</summary>
    event Action? TalkAborted;
    event Action? TypeBox;
    event Action? Escape;
    /// <summary>The owner pressed a key or clicked in the very window that Cue is working in. In any other window they can do what they like.</summary>
    event Action? TookOver;
    /// <summary>True while Cue itself sends input, so its own keys never count as the owner's.</summary>
    bool Acting { get; set; }
    /// <summary>
    /// True while Cue shows the owner where to click and waits for it. Then what they do comes as <see cref="Touched"/> and never as
    /// <see cref="TookOver"/>. Escape works as ever.
    /// </summary>
    bool Guiding { get => false; set { } }
    event Action<Touch>? Touched { add { } remove { } }
    /// <summary>The same four for a dictation key: what is said is written at the cursor.</summary>
    event Action? DictateDown { add { } remove { } }
    event Action? DictateUp { add { } remove { } }
    event Action? DictateTapped { add { } remove { } }
    event Action? DictateAborted { add { } remove { } }
}
