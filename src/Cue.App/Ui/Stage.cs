using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Cue.Core;
using Cue.Core.Look;

namespace Cue.App.Ui;

/// <summary>
/// The overlay: the orb and the text under it. Shows what the conductor renders, asks the owner, and takes typed requests. Every
/// public member may be called from any thread and returns at once. The windows are made here, at start, and only shown later.
/// </summary>
public sealed partial class Stage : IStage, IRingStage, IAsker, IAsksAlone, IDisposable
{
    /// <summary>Leaves Cue's own windows out of screenshots and recordings, so Claude never reads its own words. Tests and demo recordings switch it off.</summary>
    public static bool HideFromCapture { get; set; } = true;

    /// <summary>The owner typed a request and pressed Enter. On the UI thread, after the app that had the focus has it back.</summary>
    public event Action<string>? Submitted;
    /// <summary>The stage went dark by itself: an answer's time was up, or nothing new came for minutes. On the UI thread.</summary>
    public event Action? Left;
    /// <summary>The owner put an answer away with its button: whoever still reads it aloud is done too. On the UI thread.</summary>
    public event Action? Closed;
    /// <summary>The owner opened the box for a request of their own, or put it away without sending. On the UI thread.</summary>
    public event Action<bool>? Typing;
    /// <summary>
    /// What the type key asked for is done: the box has the keyboard, or it was put away, or it could not come. The keys that the
    /// owner pressed meanwhile can go where they belong now. On the UI thread.
    /// </summary>
    public event Action? Settled;
    /// <summary>
    /// A window came to the front by itself while the owner types, and the box takes the keyboard back: until <see cref="Settled"/>
    /// the owner's keys should wait. On the UI thread.
    /// </summary>
    public event Action? Lost;
    /// <summary>Whether the owner has just clicked or pressed a shortcut that leads elsewhere: then a window that comes to the front is their doing.</summary>
    public Func<bool> OwnerActed { get; set; } = () => false;
    /// <summary>The stop button was pressed by something that is not the mouse, such as a screen reader. On the UI thread.</summary>
    public event Action? Stopped;
    /// <summary>Where the stop button is on the screen: left, top, right, bottom in pixels, all 0 when there is none. On the UI thread.</summary>
    public event Action<int, int, int, int>? StopAt;

    private static readonly TimeSpan AskLimit = TimeSpan.FromSeconds(45), TypeLimit = TimeSpan.FromSeconds(120), Forgotten = TimeSpan.FromMinutes(3);

    private readonly Dispatcher ui;
    private readonly Func<Settings> settings;
    private readonly SemaphoreSlim oneQuestion = new(1, 1);
    private readonly Hands hands;
    private readonly Queue<(string Title, string Text)> toasts = new();
    private StageWindow window = null!;
    private Frost frost = null!;
    private Glow glow = null!;
    private TitleShow title = null!;
    private DispatcherTimer clock = null!;

    private Show? newest;                   // written by any thread, taken by the UI thread
    private Show latest = new();            // what the conductor last asked for
    private Show shown = new();             // what is on the stage
    private Question? question;
    private AnswerKeys? keys;
    private TypeAct? typing;
    private Func<string, TypeAct>? box;     // makes the same box again, for other colours
    private nint before;                    // the app that had the focus before the typed box took it
    private bool hadFocus, gone;
    private int tookBack;                   // times this box took the keyboard back from a window that came by itself

    private double level;
    private long levelAt;
    private long changedAt;                 // when the stage last got something new
    private double left, total;             // seconds the thing on the stage still has; total is 0 when it stays
    private double early;                   // the conductor takes it away this long before that
    private double noteLeft;
    private (string Title, string Text) note;
    private bool near, nearNote, pointed;   // the pointer is on an answer or a question; on a message; on the text, whatever it is
    private UiNative.RECT stopAt;
    private readonly Queue<(long At, Rect Place)> stops = new();
    private bool rehearsing;
    private bool kept;                      // it should have gone, but the pointer is on it
    private long dismissedAt;
    private UiNative.POINT pointer;
    private long movedAt;                   // when the owner moved it last
    private Pointed onText, onMessage;
    private int listens;                    // since Cue started: the first few times it says how the key works

    private int waited = 9;                 // frames since the window came up, until they come evenly
    private long cameUp;
    private (int Frames, double All, double Longest) drop;
    private bool frames;
    private TimeSpan lastFrame;
    private long lastTick;
    private Lens? lens;                     // in which Windows can blend the glass, whether it is used now or not
    private bool known;                     // whether there is one

    public Stage(Dispatcher ui, Func<Settings> settings)
    {
        this.ui = ui;
        this.settings = settings;
        hands = new(this);
        if (ui.CheckAccess()) Build(); else ui.Invoke(Build);
    }

    private void Build()
    {
        window = new();
        title = new();
        frost = new(ui);
        glow = new(ui);
        clock = new(DispatcherPriority.Input, ui) { Interval = TimeSpan.FromMilliseconds(30) };
        clock.Tick += (_, _) => Try("clock", Tick);
        window.View.Moved += Wake;
        window.Moved += () => Try("monitors", () => { glow.Forget(); Around(); });
        window.Coming += () => Try("glass", () => { if (Glassy && window.Lens is null && !window.Unseen) frost.Once(window.OnScreen(window.View.Frosted), window.Where?.Scale ?? 1); });
        frost.Changed += Frosted;
        glow.Began += () => { if (window.IsVisible) window.Follow(); Wake(); };          // the light belongs behind the glass, too
        window.Activated += (_, _) => hadFocus = typing is not null;
        window.Deactivated += (_, _) => Try("deactivated", () =>
        {
            // A click somewhere else puts the typed box away, as a search box does. The words are kept for the next time.
            if (typing is null || question is not null && !over || !hadFocus) return;
            hadFocus = false;
            if (tookBack == 0 && !OwnerActed())
            {
                // Nobody clicked and no shortcut led there: a window came to the front by itself, or Windows moved the keyboard while the
                // box took it. It must not get what the owner is typing. Once: a window that insists has a reason.
                tookBack++;
                Lost?.Invoke();
                ui.BeginInvoke(DispatcherPriority.Input, () => Try("take back", TakeBack));
                return;
            }
            // Who it was, Windows knows a moment later.
            _ = Task.Delay(60).ContinueWith(_ => Log.Info("stage", $"the typed box lost the keyboard to {UiNative.Who(UiNative.GetForegroundWindow())}"), TaskScheduler.Default);
            CloseBox(false, "another window came to the front");
        });
        window.Closing += (_, e) => e.Cancel = !gone;
        Theme.Changed += OnTheme;
        // Making the first one takes a moment, and until it is there Cue draws its glass itself.
        _ = Task.Run(Lens.Open).ContinueWith(t => ui.BeginInvoke(() => Try("glass", () => Adopt(t.IsCompletedSuccessfully ? t.Result : null))), TaskScheduler.Default);
        // The first real use must not pay for loading fonts, styles and code, so everything is shown once, unseen.
        _ = Theme.WarmAsync().ContinueWith(_ => ui.BeginInvoke(DispatcherPriority.Background, () => Try("rehearsal", Rehearse)), TaskScheduler.Default);
    }

    /// <summary>Windows could make its glass, or not (null). Whether it is used is asked anew each time something comes up.</summary>
    private void Adopt(Lens? made)
    {
        if (gone) { made?.Dispose(); return; }
        (lens, known) = (made, true);
        Choose();
        if (made is null) return;
        made.Voice = Loud;
        made.Lost += () => ui.BeginInvoke(() => Try("glass", () =>
        {
            Log.Info("stage", "Windows does not blend the glass any more; Cue draws it");
            (lens, window.Lens) = (null, null);
            if (window.IsVisible) { Watch(); Wake(); }
        }));
        made.Dress(Theme.Now, Glassy);
        made.Warm(Area.OfFront().Scale);
    }

    /// <summary>Who blends the glass from now on: Windows, or WPF. Not in the middle of something that is up.</summary>
    private void Choose()
    {
        if (!known || window.IsVisible) return;
        var now = Lens.Trusted(lens);
        if (now == window.Lens) return;
        window.View.See = Glassy;
        window.Lens = now;
    }

    /// <summary>For the checks: Windows blends the glass, and does the orb. Null: WPF does.</summary>
    internal Lens? Lens => window.Lens;

    // ---- the public side ----

    public void Render(Show show)
    {
        Wanted?.Invoke(show);
        if (Interlocked.Exchange(ref newest, show) is null) Post("render", () => { if (Interlocked.Exchange(ref newest, null) is { } s) Take(s); });
    }

    public void Level(double level)
    {
        Volatile.Write(ref this.level, level);
        Volatile.Write(ref levelAt, Stopwatch.GetTimestamp());
    }

    public void Title(TitleCard card) => Post("title", () =>
    {
        Wanted?.Invoke(card);
        title.Open(card, Area.OfFront(), Calm);
        // The orb and its text stay above the veil, and the glow right behind them.
        if (window.IsVisible) window.Appear(window.Where ?? Area.OfFront());
        glow.Raise();
        if (window.IsVisible) window.Follow();
        Wake();
    });

    public void Toast(string title, string text) => Post("toast", () =>
    {
        Wanted?.Invoke((title, text));
        if (toasts.Count >= 5) toasts.Dequeue();
        toasts.Enqueue((title, text));
        if (noteLeft <= 0) NextToast();
        else noteLeft = Math.Min(noteLeft, 3.5);        // others wait: this one moves on sooner
    });

    /// <summary>What rings stays until it is answered. Other messages come over it for their time.</summary>
    public void Ringing(RingCard? card) => Post("ringing", () =>
    {
        if (card is not null) Wanted?.Invoke((card.Title, card.Text));
        var same = ringing?.Title == card?.Title && ringing?.Text == card?.Text;
        ringing = card;
        if (noteLeft <= 0 && !(same && window.View.NoteUp)) NextToast();
    });

    public void Chime() { if (settings().Sounds) Sounds.Play("ask"); }

    /// <summary>A button on what rings was pressed. True: ring again in a few minutes.</summary>
    public event Action<bool>? RingAnswered;
    private RingCard? ringing;

    /// <summary>What rang long ago and stands there alone, perhaps all night. It needs no new picture of what is behind it, and hardly a look at the pointer.</summary>
    private bool Standing => ringing is { Quiet: true } && noteLeft <= 0 && !nearNote && shown.Mode is Mode.Hidden && question is null && typing is null && !window.View.Moving && !window.View.Up;
    private static readonly TimeSpan Quick = TimeSpan.FromMilliseconds(30), Slow = TimeSpan.FromMilliseconds(250);

    private void ShowRinging(RingCard card)
    {
        window.View.Calm = Calm;
        window.View.Say(card.Title, card.Text, () => RingAnswered?.Invoke(false), [("Stop", true, () => RingAnswered?.Invoke(false)), ("Snooze 5 minutes", false, () => RingAnswered?.Invoke(true))]);
    }

    /// <summary>Opens the typed box with the cursor in it. When it is open already, closes it.</summary>
    public void ToggleTypeBox() => Post("type box", () =>
    {
        try { if (typing is not null && (question is null || over)) CloseBox(true, "the type key again"); else OpenBox(); }
        finally { Settled?.Invoke(); }
    });

    /// <summary>Opens the typed box with the cursor in it.</summary>
    public void OpenTypeBox() => Post("type box", () => { try { OpenBox(); } finally { Settled?.Invoke(); } });

    /// <summary>Esc: what stays only because the pointer is on it goes too.</summary>
    public void Dismiss() => Post("dismiss", () => { dismissedAt = Stopwatch.GetTimestamp(); if (kept) Clear(); });

    /// <summary>For the checks: no frames are drawn and no timer runs.</summary>
    internal bool Asleep => !frames && !clock.IsEnabled;
    internal string Restless => $"frames {frames}, clock {clock.IsEnabled}, window {window.IsVisible}, glow {glow.Up}: {glow.State}";
    /// <summary>For the checks: where the stop button is on the screen now.</summary>
    internal UiNative.RECT StopNow => stopAt;
    /// <summary>For the checks: whether the glass follows the screen, and what it sees.</summary>
    internal (bool Follows, System.Windows.Media.Imaging.BitmapSource? Picture) Behind => (window.Lens is not null || window.Unseen, frost.Picture);
    /// <summary>For the checks.</summary>
    internal StageView View => window.View;
    internal nint Handle => window.Handle;
    /// <summary>The lowest of its windows: the one with the glass, or itself. On the UI thread.</summary>
    internal nint Floor => window.Lens?.Handle ?? window.Handle;
    /// <summary>The monitor that the orb hangs on, or hung on last. On the UI thread.</summary>
    internal Area? Where => window.Where;
    internal bool Asking => question is not null;
    /// <summary>For the checks: each <see cref="Show"/>, <see cref="TitleCard"/> and toast as it comes, on whatever thread it comes.</summary>
    internal event Action<object>? Wanted;

    /// <summary>True while anything but a toast is on the stage.</summary>
    public bool Visible { get; private set; }

    public async Task<bool> ConfirmAsync(string what, string? detail, CancellationToken ct) =>
        await AskOnStage(new() { Mode = Mode.Asking, Line = what, Detail = detail ?? "", YesNo = true }, AskLimit, ct).ConfigureAwait(false) == Yes;

    /// <summary>It came up by itself, at a set time. So only a click or a spoken word is a yes, and no answer is told from a no.</summary>
    public async Task<bool?> ConfirmAloneAsync(string what, string? detail, TimeSpan limit, CancellationToken ct) =>
        await AskOnStage(new() { Mode = Mode.Asking, Line = what, Detail = detail ?? "", YesNo = true, Alone = true }, limit, ct, Nobody).ConfigureAwait(false) switch { Yes => true, Nobody => null, _ => false };

    public Task<string?> AskAsync(string question, CancellationToken ct) => AskOnStage(new() { Mode = Mode.Asking, Line = question }, TypeLimit, ct);

    public void Dispose()
    {
        void Close()
        {
            if (gone) return;
            gone = true;
            question?.End(null);
            keys?.Dispose();
            clock.Stop();
            Sleep();
            Theme.Changed -= OnTheme;
            frost.Dispose();
            glow.Dispose();
            title.Dispose();
            lens?.Dispose();
            window.Close();
        }
        try { if (ui.CheckAccess()) Close(); else if (!ui.HasShutdownStarted) ui.Invoke(Close, DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(2)); }
        catch (Exception e) when (e is TaskCanceledException or TimeoutException) { }
    }

    // ---- what is on the stage ----

    private bool Calm => settings().ReducedMotion || !(Moves ?? SystemParameters.ClientAreaAnimation);
    /// <summary>For the checks: as on a PC with animations on. The servers they run on have them off.</summary>
    internal static bool? Moves { get; set; }

    private void Take(Show show)
    {
        latest = show;
        if (question is { } q)
        {
            // The question stays until it is answered. Hidden means the request was stopped: that is a no.
            if (show.Mode is Mode.Hidden) q.End(null); else if (over) TakeOver(q, show); else Hear(q, show);
            return;
        }
        if (typing is not null)
        {
            // The owner is typing the next request; only the talk key (or a question, above) takes the stage from them.
            if (show.Mode is not Mode.Listening) return;
            CloseBox(true, "the talk key");
        }
        // Whoever reads an answer or reaches for its buttons keeps it. It leaves when the pointer does, or with Esc.
        if (show.Mode is Mode.Hidden && near && total > 0 && Stopwatch.GetElapsedTime(dismissedAt).TotalSeconds > 0.5) { kept = true; return; }
        Put(show);
    }

    private void Put(Show show)
    {
        var (was, before) = (shown.Mode, shown);
        shown = show;
        changedAt = Stopwatch.GetTimestamp();
        kept = false;
        if (show.Mode is Mode.Hidden) { Clear(); return; }
        Ready();
        if (show.Mode is Mode.Listening && was is not Mode.Listening && !show.Open) listens++;
        var view = window.View;
        view.Calm = Calm;
        var hint = listens <= 3 && !show.Open ? FirstTimes : "";
        var same = view.Up && view.Act?.Takes(show) == true;
        // A new answer gets its whole time. The same one again (only the trail changed) does not start over.
        var read = same && was == show.Mode && before.Line == show.Line && before.Card == show.Card;
        // An error that comes again is news: the owner has just tried again.
        if (!read || before.More != show.More || before.Open != show.Open || total <= 0 || show.Mode is Mode.Error)
        {
            (left, total) = Time(show) is > 0 and var t ? (t, t) : (0, 0);
            early = show.Stay > TimeSpan.Zero ? Math.Max(0, total - show.Stay.TotalSeconds) : 0;
        }
        // A pointer that happens to be there has not asked for anything on what is new.
        if (!same || Working(before) != Working(show) || show.Mode is Mode.Answer && !read) { Unpoint(); onText.Rest(); }
        if (same)
        {
            if (view.Act is PillAct pill) pill.Hint = hint;
            view.Act!.Update(show);
            view.Shine(StageActs.Look(show), show.Mode is Mode.Error);
            view.Renew();
        }
        else view.Enter(StageActs.For(show, view, hands, hint), StageActs.Look(show), show.Mode is Mode.Error);
        if (view.Act is { Live: false }) window.Through = true;
        Ring();
        if (aside = Covers()) { view.Leave(); Visible = false; Around(); Wake(); return; }
        Reveal(was is Mode.Hidden && !view.NoteUp);
        if (was != show.Mode && settings().Sounds)
        {
            // Nobody pressed a key, so nothing has to be confirmed. And the owner is talking already.
            if (show.Mode is Mode.Listening) { if (!show.Open) Sounds.Play("listen"); }
            // A spoken answer is its own sign that Cue is done.
            // And an answer that comes back after an "okay" into the open microphone is not a new one.
            else if (show.Mode is Mode.Answer && !before.Open && settings().Speak != "always") Sounds.Play("done");
        }
    }

    private UiNative.RECT ring;             // where the owner is shown something, in pixels
    private bool aside;                     // the overlay is away because it would lie over that

    /// <summary>The ring is here now, or nowhere. The overlay must not hide what the owner is to click, so it steps aside for as long. On the UI thread.</summary>
    internal void MakeRoom(UiNative.RECT place) => Try("ring", () =>
    {
        ring = place;
        // It went, and what comes next says what the overlay shows then.
        if (place.Width > 0 && shown.Doing is Doing.Showing && question is null && typing is null && Covers() != aside) Put(shown);
    });

    /// <summary>The orb and a short pill, where they hang on the monitor in front.</summary>
    private bool Covers()
    {
        // Between two rings it does not come down for half a second.
        if (shown is { Yours: true, Mode: Mode.Thinking, Doing: Doing.Nothing }) return aside;
        if (shown.Doing is not Doing.Showing || ring.Width <= 0) return false;
        var here = window.Where ?? Area.OfFront();
        double middle = (here.Work.Left + here.Work.Right) / 2.0, half = 110 * here.Scale;
        return ring.Right > middle - half && ring.Left < middle + half && ring.Top < here.Work.Top + 124 * here.Scale && ring.Bottom > here.Work.Top;
    }

    private static bool Working(Show show) => show.Mode is Mode.Thinking or Mode.Acting;
    /// <summary>Cue has the PC now, and nothing is asked of the owner.</summary>
    private bool Busy => Working(shown) && question is null && typing is null && window.View.Up;

    /// <summary>The ring around the orb: the time that a question or an answer still has, or how far a scene is.</summary>
    private void Ring()
    {
        window.View.Share = question is { } q && !over ? q.Left / q.Limit
            : typing is not null || !window.View.Up ? null
            : total > 0 && shown.Mode is Mode.Answer ? Math.Clamp((left - early) / Math.Max(0.1, total - early), 0, 1)
            : shown.Mode is Mode.Acting ? shown.Progress : null;
    }

    /// <summary>Whether the owner moved the pointer since something new came up, or it only happens to be there.</summary>
    private struct Pointed
    {
        private UiNative.POINT from;
        public bool Came { get; private set; }
        public void Rest() { UiNative.GetCursorPos(out from); Came = false; }
        public void See(UiNative.POINT p) => Came |= Math.Abs(p.X - from.X) + Math.Abs(p.Y - from.Y) > 6;
    }

    private void Unpoint()
    {
        if (pointed) window.View.Act?.Near(false);
        pointed = near = false;
    }

    /// <summary>What lies around the overlay and follows what it shows: the glow on the screen's border, and the place of the stop button.</summary>
    private void Around()
    {
        window.Cover();
        // Where the owner is shown the way, the PC is theirs.
        if (Busy && !shown.Yours && window.Where is { } screen) glow.Come(screen, Calm, window.Handle); else if (glow.Up) glow.Go(Calm);
        var at = window.OnScreen(StopSign());
        if (at.Left == stopAt.Left && at.Top == stopAt.Top && at.Right == stopAt.Right && at.Bottom == stopAt.Bottom) return;
        stopAt = at;
        StopAt?.Invoke(at.Left, at.Top, at.Right, at.Bottom);
    }

    /// <summary>
    /// Where a click means stop. The pill gets wider with a new step and under the pointer, and its button moves with its end: whoever
    /// aims at it clicks where it was a moment ago. So the places of the last moments count too.
    /// </summary>
    private Rect StopSign()
    {
        if (!Busy) { stops.Clear(); return Rect.Empty; }
        var now = Stopwatch.GetTimestamp();
        while (stops.Count > 0 && Stopwatch.GetElapsedTime(stops.Peek().At, now).TotalSeconds > 0.45) stops.Dequeue();
        // On its way down nobody has aimed at it yet: only where it is now counts, not the way it came.
        if (window.View.Moving) stops.Clear();
        var here = window.View.Stop;
        if (!here.IsEmpty) stops.Enqueue((now, here));
        var all = Rect.Empty;
        foreach (var (_, place) in stops) all.Union(place);
        if (all.IsEmpty) return all;
        all.Inflate(4, 4);
        // On its way in it is still above the edge of the screen: there may be another one.
        all.Intersect(new Rect(0, 0, window.View.ActualWidth, window.View.ActualHeight));
        return all;
    }

    // ---- the glass ----

    private static bool Glassy => Theme.Transparency && !Theme.Now.HighContrast;

    /// <summary>Has the glass look at the piece of screen that is behind it now.</summary>
    private void Watch()
    {
        window.View.See = Glassy;
        window.Lens?.Rest(Standing);
        // Windows knows what is behind it. Cue need not look, and no look can cost the orb a frame.
        if (window.Lens is not null) { if (frost.Picture is not null) { frost.Rest(); window.View.Show(null, Rect.Empty); } }
        else if (!Glassy) { frost.Rest(); window.View.Show(null, Rect.Empty); }
        // The glass keeps the picture it has.
        else if (Standing) frost.Rest();
        else if (window.Unseen && window.IsVisible) frost.Watch(window.OnScreen(window.View.Frosted), window.Where?.Scale ?? 1, !window.View.Moving, window.View.Lively);
        else Frosted();
    }

    private void Frosted() => Try("glass", () => { if (Glassy && window.Lens is null) window.View.Show(frost.Picture, window.OnView(frost.Where)); });

    private const string FirstTimes = "Let go when you are done. After a tap, just stop talking.";

    /// <summary>Makes sure the window is there. The monitor is chosen when the stage lights up and kept until it goes dark.</summary>
    private void Reveal(bool fresh)
    {
        if (!window.IsVisible) (waited, cameUp) = (0, Stopwatch.GetTimestamp());
        window.Appear(!fresh && window.IsVisible && window.Where is { } here ? here : Area.OfFront());
        window.View.Opacity = 1;
        Watch();
        Around();
        Visible = window.View.Up;
        if (clock.Interval != Quick) clock.Interval = Quick;
        if (!clock.IsEnabled) { lastTick = Stopwatch.GetTimestamp(); UiNative.GetCursorPos(out pointer); clock.Start(); }
        Wake();
    }

    /// <summary>It had its time: it must not come back when the typed box is put away.</summary>
    private void Forget() { latest = new(); Clear(); }

    private void Clear()
    {
        Visible = kept = false;
        shown = new();
        (left, total, early) = (0, 0, 0);
        Unpoint();
        window.View.Leave();
        Around();
        Wake();
    }

    /// <summary>Seconds a state stays by itself: long enough to read it at an easy pace. 0: until something else comes.</summary>
    internal static double Time(Show show)
    {
        static int Words(string s) => s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return show.Mode switch
        {
            _ when show.More => 0,
            // An answer stays as long as the microphone after it is open. The conductor ends that.
            Mode.Answer when show.Open => show.Stay.TotalSeconds + 4,
            Mode.Answer when show.Card.Trim().Length > 0 => Math.Clamp(7 + Words(show.Line) * 0.25 + Words(show.Card) * 0.3, 12, 75),
            Mode.Answer => Math.Clamp(2.8 + Words(show.Line) * 0.33, 4, 20),
            Mode.Error => Math.Clamp(5 + Words(show.Line) * 0.4, 8, 20),
            _ => 0,
        };
    }

    /// <summary>About 30 times a second while anything is shown: time limits, where the pointer is, and the orb while nothing else moves.</summary>
    private void Tick()
    {
        var now = Stopwatch.GetTimestamp();
        var dt = Math.Min(1, Stopwatch.GetElapsedTime(lastTick, now).TotalSeconds);
        lastTick = now;
        var view = window.View;

        var (onPanel, onNote) = window.Pointer();
        var moved = UiNative.GetCursorPos(out var p) && Math.Abs(p.X - pointer.X) + Math.Abs(p.Y - pointer.Y) > 2;
        // Where Cue put the pointer itself, to click something under the overlay, it says nothing about the owner.
        var mine = Input.Sender.Mine(p.X, p.Y);
        if (moved) { pointer = p; if (!mine) movedAt = now; }
        // A pointer that only happens to rest where an answer comes up is not reading it: the answer must leave in time, and a
        // click there is still meant for the app below. The same for one that nobody has touched for a minute.
        // Nor is one that was just used for the stop button: "Stopped." must not wait for it. A twitch of the hand changes nothing.
        if (!mine) { onText.See(p); onMessage.See(p); }
        bool Meant(Pointed at) => !mine && at.Came && Stopwatch.GetElapsedTime(movedAt, now).TotalSeconds < 60;
        var live = view.Act is { Live: true };
        onPanel &= view.Up && (live || Busy) && Meant(onText);
        // Whoever reaches for the stop button has not asked for the steps, and must not have it move away under the pointer.
        if (!pointed && p.X >= stopAt.Left && p.X < stopAt.Right && p.Y >= stopAt.Top && p.Y < stopAt.Bottom) onPanel = false;
        if (onPanel != pointed) { pointed = onPanel; view.Act?.Near(pointed); }
        near = pointed && live;
        // While Cue acts, its own clicks may land where the text or a message is: they belong to the app below. The stop button
        // works all the same, through the mouse hook.
        nearNote = onNote && shown.Mode is not Mode.Acting && Meant(onMessage);
        if (typing is null) window.Through = !(near || nearNote);

        if (question is { } q)
        {
            if (!q.Spoken && !over) q.Left -= dt;         // whoever is saying the answer has time
            if (q.Left <= 0) q.End(q.Late);
        }
        else if (typing is null && total > 0)
        {
            var speaking = Stopwatch.GetElapsedTime(Volatile.Read(ref levelAt), now).TotalSeconds < 0.6 && Volatile.Read(ref level) > 0.01;
            if (near) (total, left, early) = (Math.Max(left, Math.Min(total, 4)), Math.Max(left, Math.Min(total, 4)), 0);      // reading it: the ring is full again and waits
            else if (speaking) left = Math.Max(left, Math.Min(total, 3));
            else left -= dt;
            if (left <= 0) { Forget(); Left?.Invoke(); }
        }
        else if (typing is null && shown.Mode is not Mode.Hidden && Stopwatch.GetElapsedTime(changedAt, now) > Forgotten)
        {
            Log.Info("stage", $"nothing new for {Forgotten.TotalMinutes} minutes in {shown.Mode}, going dark");
            Forget(); Left?.Invoke();
        }

        if (noteLeft > 0 && !nearNote)
        {
            noteLeft -= dt;
            if (noteLeft <= 0) NextToast();
        }
        if (!window.IsVisible) { clock.Stop(); return; }
        Ring();
        TakeLevel();
        Around();
        Watch();
        if (!frames) view.Glow(dt);
        var pace = Standing ? Slow : Quick;
        if (clock.Interval != pace) clock.Interval = pace;
    }

    /// <summary>How loud it is now. A level that stopped coming is silence, not an orb that stays loud. For any thread.</summary>
    private double Loud() => Stopwatch.GetElapsedTime(Volatile.Read(ref levelAt)).TotalSeconds < 0.25 ? Volatile.Read(ref level) : 0;
    private void TakeLevel() => window.View.Level = Loud();

    private void NextToast()
    {
        if (!toasts.TryDequeue(out var t))
        {
            noteLeft = 0;
            if (ringing is not { } rings) { window.View.Unsay(); Wake(); return; }
            Ready();
            ShowRinging(rings);
            onMessage.Rest();
            Reveal(false);
            return;
        }
        Ready();
        note = t;
        noteLeft = toasts.Count > 0 ? 3.5 : Math.Clamp(4 + (t.Title.Length + t.Text.Length) / 14.0, 6, 15);
        window.View.Calm = Calm;
        window.View.Say(t.Title, t.Text, () => Try("toast", NextToast));
        onMessage.Rest();
        if (settings().Sounds) Sounds.Play("ask");
        Reveal(false);
    }

    // ---- questions ----

    private const string Yes = "yes", Nobody = "nobody";

    /// <param name="late">The answer when nobody gives one in time.</param>
    private sealed class Question(Show show, double limit, string? late)
    {
        private readonly TaskCompletionSource<string?> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Show Show { get; } = show;
        public double Limit { get; } = limit;
        public string? Late { get; } = late;
        public double Left { get; set; } = limit;
        /// <summary>The owner is answering by voice right now.</summary>
        public bool Spoken { get; set; }
        public Task<string?> Answer => done.Task;
        public void End(string? answer) => done.TrySetResult(answer);
    }

    /// <summary>One question at a time; a second one waits for the first. Null when dismissed, stopped or out of time.</summary>
    private async Task<string?> AskOnStage(Show show, TimeSpan limit, CancellationToken ct, string? nobody = null)
    {
        try { await oneQuestion.WaitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return null; }
        var q = new Question(show, limit.TotalSeconds, nobody);
        try
        {
            using var stop = ct.Register(() => q.End(null));
            Post("ask", () => Open(q));
            // The stage keeps the time. This second limit only matters when the UI thread itself is stuck.
            var late = Task.Delay(limit + TimeSpan.FromSeconds(limit > AskLimit ? 600 : 5), CancellationToken.None);
            if (await Task.WhenAny(q.Answer, late).ConfigureAwait(false) != q.Answer) q.End(q.Late);
            return await q.Answer.ConfigureAwait(false);
        }
        finally
        {
            Post("ask", () => Finish(q));
            oneQuestion.Release();
        }
    }

    private void Open(Question q)
    {
        if (q.Answer.IsCompleted) return;
        if (typing is not null) CloseBox(true, "a question came");
        Ready();
        question = q;
        kept = false;
        onText.Rest();
        var view = window.View;
        view.Calm = Calm;
        (left, total, early) = (0, 0, 0);
        var fresh = !view.Up;
        // The request's own words help to see what the question is about.
        var show = q.Show with { Heard = latest.Heard.Length > 0 ? latest.Heard : shown.Heard };
        shown = show;
        if (show.YesNo)
        {
            // The conductor may have shown the same question already: then it only comes alive.
            if (view.Up && view.Act?.Takes(show) == true) view.Shine(OrbLook.Waiting);
            else { Unpoint(); view.Enter(StageActs.For(show, view, hands), OrbLook.Waiting); }
            Ring();
            Reveal(fresh);
            keys?.Dispose();
            keys = new(yes => q.End(yes ? Yes : null), enter: !q.Show.Alone);
        }
        else
        {
            StartTyping(text => AnswerBox(q, text), "");
        }
        if (settings().Sounds) Sounds.Play("ask");
    }

    /// <summary>The talk key works while a question is up: the orb follows the voice, and the words show where the hint was.</summary>
    private void Hear(Question q, Show show)
    {
        q.Spoken = show.Mode is Mode.Listening;
        window.View.Act?.Hear(show.Mode is Mode.Listening or Mode.Thinking ? show.Heard : null);
        window.View.Shine(show.Mode switch { Mode.Listening => OrbLook.Listening, Mode.Thinking => OrbLook.Thinking, _ => OrbLook.Waiting });
        Wake();
    }

    private void Finish(Question q)
    {
        if (question != q) return;
        question = null;
        // Esc and Enter come back up a moment after they went down; the hook keeps that half too.
        if (keys is { } old) { keys = null; _ = Task.Delay(400).ContinueWith(_ => Post("ask", old.Dispose), TaskScheduler.Default); }
        var correcting = over && typing is not null;
        over = false;
        if (typing is not null && !correcting) StopTyping(true);
        // Back to what the request was doing. When the last thing asked for was the question itself, it is thinking again.
        if (latest.Mode is Mode.Asking) latest = latest with { Mode = Mode.Thinking, Line = "", Detail = "", Doing = Doing.Nothing };
        // The box that lies over it stays: the owner is still putting the words right.
        if (correcting) return;
        Put(latest);
    }

    // ---- typing ----

    private void OpenBox()
    {
        if (question is not null) { OpenOver(); return; }
        if (typing is not null) { window.TakeFocus(out _); typing.Box.Focus(); return; }
        TypeRequest();
    }

    private void TypeRequest()
    {
        window.View.Calm = Calm;
        var (start, past) = Lines.Open();
        StartTyping(text => new("", text, past, sent => Try("submit", () => Send(sent)), () => Try("close box", () => CloseBox(true, "Esc"))), start);
        Typing?.Invoke(true);
    }

    private void StartTyping(Func<string, TypeAct> make, string text, bool focus = true)
    {
        Ready();
        var began = Stopwatch.GetTimestamp();
        var fresh = !window.View.Up;
        before = Below();
        hadFocus = false;
        tookBack = 0;
        box = make;
        typing = make(text);
        kept = false;
        (left, total, early) = (0, 0, 0);
        Unpoint();
        window.View.Enter(typing, question is null || over ? OrbLook.Rest : OrbLook.Waiting);
        Ring();
        window.Typing = true;
        Reveal(fresh && !window.View.NoteUp);
        if (!focus) return;
        var got = window.TakeFocus(out var how);
        Focus();
        Log.Info("stage", $"the typed box {(got ? "has" : "DID NOT GET")} the keyboard ({how}) {Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms after it was asked for");
    }

    private void Focus()
    {
        if (typing is null) return;
        typing.Box.Focus();
        System.Windows.Input.Keyboard.Focus(typing.Box);
    }

    /// <summary>The box has the keyboard again, and what the owner typed meanwhile goes into it. Where Windows does not allow that, the box is put away as before.</summary>
    private void TakeBack()
    {
        try
        {
            if (typing is null || question is not null && !over) return;
            var front = UiNative.GetForegroundWindow();
            var who = front == window.Handle ? "nobody, in the end," : UiNative.Who(front);
            var got = window.TakeFocus(out var how);
            Focus();
            Log.Info("stage", $"{who} took the keyboard from the typed box unasked; the box {(got ? "has it back" : "DID NOT GET IT BACK")} ({how})");
            if (!got) CloseBox(false, "another window came to the front");
        }
        finally { Settled?.Invoke(); }
    }

    /// <summary>The app that gets the focus back. After a click on the icon by the clock the taskbar has it, and no request is about the taskbar.</summary>
    private static nint Below()
    {
        var front = UiNative.GetForegroundWindow();
        var shell = front == 0 || UiNative.ClassName(front) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland";
        return shell ? Screen.AppWindow.Front(0)?.Hwnd ?? 0 : front;
    }

    /// <summary>Ends typing. With giveBack the app that had the focus gets it again.</summary>
    private void StopTyping(bool giveBack)
    {
        typing = null;
        box = null;
        hadFocus = false;
        var mine = UiNative.GetForegroundWindow() == window.Handle;
        if (giveBack && mine && before != 0) UiNative.SetForegroundWindow(before);
        window.Typing = false;
        window.Through = true;
    }

    private void CloseBox(bool giveBack, string why)
    {
        if (typing is null) return;
        Log.Info("stage", "the typed box was put away: " + why);
        Lines.Close(typing.Box.Text);
        StopTyping(giveBack);
        if (over && question is { } q) { Again(q, giveBack); Typing?.Invoke(false); return; }
        // A request may have gone on behind the box.
        Put(latest.Mode is Mode.Listening or Mode.Asking ? new() : latest);
        Typing?.Invoke(false);
    }

    private async void Send(string text)
    {
        try
        {
            Lines.Done();
            var target = before;
            StopTyping(true);
            latest = new() { Mode = Mode.Thinking, Heard = text };
            Put(latest);
            // The request is about the app below, so that app must be in front again before anyone looks at the screen.
            for (var i = 0; i < 12 && target != 0 && UiNative.GetForegroundWindow() != target; i++) await Task.Delay(15);
            Submitted?.Invoke(text);
        }
        catch (Exception e) { Log.Error("submit", e); }
    }

    // ---- what the buttons do ----

    private sealed class Hands(Stage stage) : IActHands
    {
        public void Answer(bool yes) => stage.question?.End(yes ? Yes : null);
        public void Close() { stage.Forget(); stage.Closed?.Invoke(); }
        public void Stop() => stage.Stopped?.Invoke();
        public void Copy(Show show) => ClipboardText.Put(show.Card.Trim().Length > 0 ? show.Card.Trim() : show.Line, show.Card.Trim().Length > 0);
    }

    // ---- frames ----

    private void Wake()
    {
        if (frames || gone) return;
        frames = true;
        lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void Sleep()
    {
        if (!frames) return;
        frames = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e) => Try("frame", () =>
    {
        var at = ((RenderingEventArgs)e).RenderingTime;
        if (at == lastFrame) return;                        // WPF may ask twice for one frame
        var dt = lastFrame == TimeSpan.Zero ? 1 / 60.0 : (at - lastFrame).TotalSeconds;
        lastFrame = at;
        // The first picture of a window takes longer: Windows makes room for it, and everything is drawn for the first time, still out of
        // sight above the edge. The movement starts when frames come evenly, or its beginning would be missing.
        if (waited < 2 || waited < 9 && dt > 0.026 && Stopwatch.GetElapsedTime(cameUp).TotalSeconds < 0.09) { waited++; dt = 0; } else waited = 9;
        var view = window.View;
        TakeLevel();
        var (coming, step) = (view.Moving && view.Up, dt);
        var busy = title.Step(dt);
        if (window.IsVisible)
        {
            busy |= view.Step(dt);
            Watch();
            if (view.Dark) { window.Through = true; window.Hide(); frost.Rest(); view.Show(null, Rect.Empty); }
        }
        busy |= glow.Step(dt);
        if (coming && step > 0) drop = (drop.Frames + 1, drop.All + step, Math.Max(drop.Longest, step));
        if (drop.Frames > 0 && !(view.Moving && view.Up)) Note();
        if (!busy) Sleep();
    });

    /// <summary>How evenly it came down. When a drop does not look smooth on some PC, the log says so in numbers.</summary>
    private void Note()
    {
        Log.Info("stage", $"drop: {drop.Frames} frames in {drop.All * 1000:0} ms, the longest {drop.Longest * 1000:0} ms, scale {window.Where?.Scale ?? 1:0.00}, graphics {RenderCapability.Tier >> 16}");
        drop = default;
    }

    // ---- the rest ----

    /// <summary>
    /// Lays every kind of act out once, and plays one through the real window at no opacity, so the first real one finds
    /// everything loaded: code, fonts, styles, brushes, the window's own surface.
    /// </summary>
    private void Rehearse()
    {
        if (gone || window.IsVisible || window.View.Up) return;
        var view = window.View;
        glow.Prepare(Area.OfFront());
        var shows = new Show[]
        {
            new() { Mode = Mode.Acting, Line = "warm", Trail = ["warm", "up"] }, new() { Mode = Mode.Error, Line = "warm" },
            new() { Mode = Mode.Answer, Line = "warm", Card = "# warm\n- **up** `now`\n\n|a|b|\n|-|-|\n|1|2|" }, new() { Mode = Mode.Asking, YesNo = true, Line = "warm", Detail = "warm" },
        };
        // The box for typing too: whoever presses its key types at once, and a text field is slow to make the first time.
        foreach (var act in shows.Select(show => StageActs.For(show, view, null)).Append(new TypeAct("", "warm", new(["up"]), _ => { }, () => { })))
        {
            act.Resources.MergedDictionaries.Add(view.Resources);
            act.Near(true);
            act.Want(400);
            act.Measure(new(400, 600));
            act.Arrange(new(0, 0, 400, 600));
        }
        rehearsing = true;
        view.Opacity = 0;
        view.Enter(StageActs.For(new() { Mode = Mode.Listening }, view, null, FirstTimes), OrbLook.Listening);
        window.Appear(Area.OfFront(), rehearsal: true);
        _ = window.Pointer();
        Wake();
        // Two frames later it is over, or as soon as something real comes.
        var over = new DispatcherTimer(DispatcherPriority.Input, ui) { Interval = TimeSpan.FromMilliseconds(80) };
        over.Tick += (_, _) => Try("rehearsal", () => { over.Stop(); Ready(); });
        over.Start();
    }

    /// <summary>For what comes next: the rehearsal ends, if it is still on, and it is settled who blends the glass.</summary>
    private void Ready() { Rehearsed(); Choose(); }

    /// <summary>Clears the rehearsal away, if it is still on.</summary>
    private void Rehearsed()
    {
        if (!rehearsing || gone) return;
        rehearsing = false;
        var view = window.View;
        view.Calm = true;
        view.Leave();
        view.Step(0.01);
        window.Hide();
        frost.Rest();
        view.Show(null, Rect.Empty);
        view.Opacity = 1;
    }

    /// <summary>Other colours, while something may be up: each thing is made again as it was. What is being typed stays.</summary>
    private void OnTheme() => Try("theme", () =>
    {
        var view = window.View;
        view.Redress();
        glow.Forget();
        if (view.Up)
        {
            Unpoint();
            if (typing is { } old && box is { } make)
            {
                var (caret, focused) = (old.Box.CaretIndex, old.Box.IsKeyboardFocused);
                typing = make(old.Box.Text);
                view.Enter(typing, view.Look);
                typing.Box.CaretIndex = caret;
                if (focused) ui.BeginInvoke(DispatcherPriority.Loaded, Focus);
            }
            else if (shown.Mode is not Mode.Hidden) view.Enter(StageActs.For(shown, view, hands), view.Look, shown.Mode is Mode.Error);
        }
        if (view.NoteUp && noteLeft <= 0 && ringing is { } rings) ShowRinging(rings);
        else if (view.NoteUp) view.Say(note.Title, note.Text, () => Try("toast", NextToast));
        if (window.IsVisible) { Watch(); Around(); }
        Wake();
    });

    private void Post(string where, Action work)
    {
        if (gone || ui.HasShutdownStarted) return;
        ui.BeginInvoke(DispatcherPriority.Normal, () => Try(where, work));
    }

    /// <summary>A fault in the overlay is logged and never takes the app down.</summary>
    private static void Try(string where, Action work)
    {
        try { work(); }
        catch (Exception e) { Log.Error("stage " + where, e); }
    }
}

/// <summary>Puts text on the clipboard away from the UI thread: another program may hold the clipboard for a while.</summary>
internal static class ClipboardText
{
    /// <param name="rich">The text is Markdown: programs that take formatted text get headings, lists and tables.</param>
    public static void Put(string text, bool rich)
    {
        var thread = new Thread(() =>
        {
            try
            {
                var data = new DataObject();
                data.SetText(text, TextDataFormat.UnicodeText);
                if (rich) data.SetText(ForClipboard(Markdown.Html(Markdown.Read(text))), TextDataFormat.Html);
                Clipboard.SetDataObject(data, true);
            }
            catch (Exception e) { Log.Error("clipboard", e); }
        }) { IsBackground = true, Name = "Cue clipboard" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>Windows' own HTML clipboard format: a head that says at which bytes the page and the piece start and end.</summary>
    internal static string ForClipboard(string html)
    {
        const string head = "Version:0.9\r\nStartHTML:{0:D8}\r\nEndHTML:{1:D8}\r\nStartFragment:{2:D8}\r\nEndFragment:{3:D8}\r\n";
        const string open = "<html><body><!--StartFragment-->", close = "<!--EndFragment--></body></html>";
        var headBytes = string.Format(System.Globalization.CultureInfo.InvariantCulture, head, 0, 0, 0, 0).Length;
        var start = headBytes + open.Length;
        var end = start + Encoding.UTF8.GetByteCount(html);
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, head, headBytes, end + close.Length, start, end) + open + html + close;
    }
}
