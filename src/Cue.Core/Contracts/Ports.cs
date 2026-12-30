namespace Cue.Core;

/// <summary>What a step did. Fact is one short past-tense line for the history Claude sees ("clicked Save"). Data goes into the next turn as untrusted text.</summary>
/// <param name="Moved">The window may look different now, beyond what the step is known to change: a page or a question came up.</param>
/// <param name="Took">What a Pick really chose, as the entry itself is written.</param>
public sealed record StepResult(bool Ok, string Fact, string? Data = null, bool Moved = false, string? Took = null)
{
    /// <summary>The text that a Type or Write took the place of, when it is known and can be written back.</summary>
    public Replaced? Was { get; init; }
    /// <summary>What a dictation left at the cursor, when the hands could find it there again. Null: nobody can see what stands there.</summary>
    public Written? Wrote { get; init; }
    public static StepResult Did(string fact, string? data = null) => new(true, fact, data);
    public static StepResult Miss(string why) => new(false, why);
}

/// <summary>What stood in a field before Cue wrote over it. Only in memory, never in the log and never told to Claude.</summary>
/// <param name="Place">The hands know with this which field it was, and nobody else looks into it.</param>
/// <param name="Part">A part of a longer text was replaced, not all that the field holds.</param>
public sealed record Replaced(string Old, string Wrote, object? Place = null, bool Part = false)
{
    // A result ends up in messages and in logs of tests.
    public override string ToString() => "Replaced";
}

/// <summary>A dictated piece as it stands in its field, so that it can be taken back. Only in memory, never in the log and never told to Claude.</summary>
/// <param name="Place">The hands know with this where it was, and nobody else looks into it.</param>
public sealed record Written(string Text, object? Place = null) { public override string ToString() => "Written"; }

/// <summary>Reads the screen. Calls are safe from any thread and never throw for a missing or hung window: they return what they have.</summary>
public interface IEyes
{
    Task<ScreenState> LookAsync(bool withText, CancellationToken ct);
    /// <summary>Waits until the front window stops changing after an action (or the time is up), then reads it.</summary>
    Task<ScreenState> SettleAsync(bool withText, TimeSpan atMost, CancellationToken ct);
    Task<Picture?> SeeAsync(bool whole, CancellationToken ct);
    /// <summary>
    /// A job works in this window. From now on every look and picture is of it, and of what Cue brings up from there, whatever the owner goes to
    /// meanwhile. 0: the job is over, and a look is of what is in front.
    /// </summary>
    void Stay(long window) { }
    /// <summary>What the owner has in front, also while a job stays in another window: for what they are saying now.</summary>
    Task<ScreenState> GlanceAsync(CancellationToken ct) => LookAsync(false, ct);
    /// <summary>Cue is about to do something. A window that comes up now is from that, and not one that the owner went to.</summary>
    /// <param name="opens">It brings up a window: an app, a page, another window of the list.</param>
    void Acts(bool opens) { }
    /// <summary>That is done. When the owner was working in another window, they have the front again after this.</summary>
    Task ActedAsync() => Task.CompletedTask;
}

/// <summary>
/// Acts on the window that a job stays in, without the owner's pointer and, where that is possible, without the front. Without a job it acts on the
/// window in front. Refuses to act when that is not the window behind 'seen'.
/// </summary>
public interface IHands
{
    /// <summary>
    /// Click, Type, Pick, Check, Key, Scroll, Drag, Point, Write. A Pick that misses because the name is not there, or fits several, has the
    /// names that are there in Data.
    /// </summary>
    Task<StepResult> DoAsync(Step step, ScreenState seen, Picture? picture, CancellationToken ct);
}

/// <summary>What the owner is shown: where, and the words beside it.</summary>
/// <param name="Place">In screen pixels, as it was when the screen was read.</param>
/// <param name="Control">The control there, which may move. Null: a place in a picture.</param>
public sealed record Mark(string Caption, Box Place, ScreenState Seen, Control? Control = null);

/// <summary>
/// The ring that shows the owner where to click. Every click goes through it, it never gets the keyboard, and Cue does not see it itself.
/// Calls come from any thread and return at once.
/// </summary>
public interface IRing
{
    /// <summary>Follows its control until it is hidden or shows something else.</summary>
    void Show(Mark mark);
    void Hide();
    /// <summary>Where the control is now, or null while it cannot be seen: scrolled away, covered, or gone.</summary>
    Box? Now { get; }
    /// <summary>It came into sight (true) or went out of it. Also said once after <see cref="Show"/>. From any thread.</summary>
    event Action<bool>? Sight;
}

/// <summary>
/// Cue's own pointer: the cursor that Cue works with, its tip on the point of the click. It never moves the pointer of Windows, takes no click and is
/// left out of pictures of the screen. Calls come from any thread, return at once and never throw. In screen pixels.
/// </summary>
public interface IPointer
{
    /// <summary>A request begins. Outside of one it does not come up.</summary>
    void Begin();
    /// <summary>Cue is about to press here.</summary>
    void FlyTo(int x, int y);
    /// <summary>Cue drags something there, and that takes this long.</summary>
    void Follow(int x, int y, int ms);
    /// <summary>The press.</summary>
    void Click();
    /// <summary>Cue goes on in this field, by the keyboard.</summary>
    void Rest(Box place);
    /// <summary>The request is over.</summary>
    void End();
    /// <summary>It was stopped, or the owner took over: gone at once.</summary>
    void Hide();
}

/// <summary>Apps, windows, files, sound and the rest of Windows.</summary>
public interface IShell
{
    /// <summary>Installed app names, most used first. Empty until the first scan is done.</summary>
    IReadOnlyList<string> Apps { get; }
    /// <summary>Every step that is not for IHands, scenes or talking: Open, Focus, Close, Snap, Minimize, Web, Go, Volume, Media, Brightness, System, Find, Run, Copy, Clipboard, Weather.</summary>
    Task<StepResult> DoAsync(Step step, ScreenState seen, CancellationToken ct);
    /// <summary>The owner said "stop" or pressed Esc: a shutdown that Cue has begun to count down for does not happen. Null when there is none, else the sentence that says so.</summary>
    string? CallOff() => null;
}

/// <summary>A shell that can say which browser is the owner's.</summary>
public interface IKnowsBrowser
{
    /// <summary>The program Windows opens web pages with, in lower case ("dia.exe"), or null when it does not say. Quick, from any thread.</summary>
    string? Browser { get; }
}

/// <summary>The hands behind scenes: what is open now, and putting things in places.</summary>
public interface ISceneHost
{
    /// <summary>What is on the desktop now: apps with their files, folders, pages and places.</summary>
    Task<IReadOnlyList<SceneItem>> CaptureAsync(CancellationToken ct);
    /// <summary>Opens one item (or reuses a window that already shows it) and glides it to its place. Safe to call for several items at once.</summary>
    Task<StepResult> PlaceAsync(SceneItem item, CancellationToken ct);
    /// <summary>Clears windows that are not part of the scene (minimize, never close, unless close is set: then they are asked to close and may prompt to save).</summary>
    Task ClearAsync(IReadOnlyList<SceneItem> keep, bool close, CancellationToken ct);
    /// <summary>Sound, dark mode and so on that belong to the scene.</summary>
    Task SetMoodAsync(SceneMood mood, CancellationToken ct);
}

/// <summary>Speaks. A new line interrupts the old one. Never throws; silence is the fallback.</summary>
public interface IVoiceOut
{
    void Say(string text);
    void Stop();
}

/// <summary>A voice that tells when it is heard: true at the first sound of each line, false when it falls silent, also when it was stopped.</summary>
public interface ISpeaks
{
    event Action<bool>? Speaking;
}

/// <summary>What the owner did to a question: the answer in words, or null when it was dismissed.</summary>
public interface IAsker
{
    /// <summary>Yes or no before something risky. The words say exactly what will happen. False on timeout, Esc or no.</summary>
    Task<bool> ConfirmAsync(string what, string? detail, CancellationToken ct);
    Task<string?> AskAsync(string question, CancellationToken ct);
}

/// <summary>An asker that knows questions which come up by themselves, at a set time, while the owner may be typing in another app or away.</summary>
public interface IAsksAlone
{
    /// <summary>As ConfirmAsync, but Enter is no yes, only a click is. Null: nobody answered within the limit.</summary>
    Task<bool?> ConfirmAloneAsync(string what, string? detail, TimeSpan limit, CancellationToken ct);
}

public interface IClock
{
    /// <summary>What the clock on the wall shows here.</summary>
    DateTime Now { get; }
    /// <summary>The same moment in UTC, which no summer time and no journey moves. A clock without zones is its own.</summary>
    DateTime UtcNow => Now;
    TimeZoneInfo Zone => TimeZoneInfo.Utc;
    /// <summary>The owner's Windows writes 17:30 and not 5:30 PM.</summary>
    bool Hours24 => false;
}

/// <param name="hours24">How Windows is set to write times. Asked each time, because the owner can change it.</param>
public sealed class SystemClock(Func<bool>? hours24 = null) : IClock
{
    private long looked = Environment.TickCount64;

    public DateTime Now { get { Look(); return DateTime.Now; } }
    public DateTime UtcNow => DateTime.UtcNow;
    public TimeZoneInfo Zone { get { Look(); return TimeZoneInfo.Local; } }
    public bool Hours24 => hours24?.Invoke() ?? false;

    /// <summary>.NET keeps the zone it found first. Whoever has travelled with the laptop is in another one.</summary>
    private void Look()
    {
        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref looked) < 10_000) return;
        Interlocked.Exchange(ref looked, now);
        TimeZoneInfo.ClearCachedData();
    }
}
