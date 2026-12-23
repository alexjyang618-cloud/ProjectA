using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Cue.Core;

namespace Cue.App.Ui;

/// <summary>
/// The overlay: shows what the conductor renders, asks the owner, and takes typed requests. Every public member may be
/// called from any thread and returns at once. The windows are made here, at start, and only shown later.
/// </summary>
public sealed class Stage : IStage, IAsker, IDisposable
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

    private static readonly TimeSpan AskLimit = TimeSpan.FromSeconds(45), TypeLimit = TimeSpan.FromSeconds(120), Forgotten = TimeSpan.FromMinutes(3);
    private const int Remembered = 20;

    private readonly Dispatcher ui;
    private readonly Func<Settings> settings;
    private readonly SemaphoreSlim oneQuestion = new(1, 1);
    private readonly Hands hands;
    private readonly Queue<(string Title, string Text)> toasts = new();
    private readonly List<string> typedBefore = [];
    private StageWindow window = null!;
    private TitleShow title = null!;
    private DispatcherTimer clock = null!;

    private Show? newest;                   // written by any thread, taken by the UI thread
    private Show latest = new();            // what the conductor last asked for
    private Show shown = new();             // what is on the stage
    private Question? question;
    private AnswerKeys? keys;
    private TypeAct? typing;
    private string draft = "";
    private nint before;                    // the app that had the focus before the typed box took it
    private bool hadFocus, gone;

    private double level;
    private long levelAt;
    private long changedAt;                 // when the stage last got something new
    private double left, total;             // seconds the thing on the stage still has; total is 0 when it stays
    private double noteLeft;
    private bool near, nearNote;
    private bool kept;                      // it should have gone, but the pointer is on it
    private long dismissedAt;
    private UiNative.POINT pointer;
    private long movedAt, enteredAt, notedAt;   // when the pointer moved last, and since when the act and the toast are there
    private int listens;                    // since Cue started: the first few times it says how the key works

    private bool frames;
    private TimeSpan lastFrame;
    private long lastTick;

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
        clock = new(DispatcherPriority.Input, ui) { Interval = TimeSpan.FromMilliseconds(30) };
        clock.Tick += (_, _) => Try("clock", Tick);
        window.View.Moved += Wake;
        window.Activated += (_, _) => hadFocus = typing is not null;
        window.Deactivated += (_, _) => Try("deactivated", () =>
        {
            // A click somewhere else puts the typed box away, as a search box does. The words are kept for the next time.
            if (typing is not null && question is null && hadFocus) CloseBox(false);
        });
        window.Closing += (_, e) => e.Cancel = !gone;
        Theme.Changed += OnTheme;
        // The first real use must not pay for loading fonts, styles and code, so everything is shown once, unseen.
        _ = Theme.WarmAsync().ContinueWith(_ => ui.BeginInvoke(DispatcherPriority.Background, () => Try("rehearsal", Rehearse)), TaskScheduler.Default);
    }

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
        if (window.IsVisible) window.Appear(window.Where ?? Area.OfFront());     // the stage stays above the dark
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

    /// <summary>Opens the typed box with the cursor in it. When it is open already, closes it.</summary>
    public void ToggleTypeBox() => Post("type box", () => { if (typing is not null && question is null) CloseBox(true); else OpenBox(); });

    /// <summary>Opens the typed box with the cursor in it.</summary>
    public void OpenTypeBox() => Post("type box", OpenBox);

    /// <summary>Esc: what stays only because the pointer is on it goes too.</summary>
    public void Dismiss() => Post("dismiss", () => { dismissedAt = Stopwatch.GetTimestamp(); if (kept) Clear(); });

    /// <summary>For the checks: no frames are drawn and no timer runs.</summary>
    internal bool Asleep => !frames && !clock.IsEnabled;
    /// <summary>For the checks.</summary>
    internal StageView View => window.View;
    internal nint Handle => window.Handle;
    internal bool Asking => question is not null;
    /// <summary>For the checks: each <see cref="Show"/>, <see cref="TitleCard"/> and toast as it comes, on whatever thread it comes.</summary>
    internal event Action<object>? Wanted;

    /// <summary>True while anything but a toast is on the stage.</summary>
    public bool Visible { get; private set; }

    public async Task<bool> ConfirmAsync(string what, string? detail, CancellationToken ct) =>
        await AskOnStage(new() { Mode = Mode.Asking, Line = what, Detail = detail ?? "", YesNo = true }, AskLimit, ct).ConfigureAwait(false) == Yes;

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
            title.Dispose();
            window.Close();
        }
        try { if (ui.CheckAccess()) Close(); else if (!ui.HasShutdownStarted) ui.Invoke(Close, DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(2)); }
        catch (Exception e) when (e is TaskCanceledException or TimeoutException) { }
    }

    // ---- what is on the stage ----

    private bool Calm => settings().ReducedMotion || !SystemParameters.ClientAreaAnimation;

    private void Take(Show show)
    {
        latest = show;
        if (question is { } q)
        {
            // The question stays until it is answered. Hidden means the request was stopped: that is a no.
            if (show.Mode is Mode.Hidden) q.End(null); else Hear(q, show);
            return;
        }
        if (typing is not null)
        {
            // The owner is typing the next request; only the talk key (or a question, above) takes the stage from them.
            if (show.Mode is not Mode.Listening) return;
            CloseBox(true);
        }
        // Whoever reads an answer or reaches for its buttons keeps it. It leaves when the pointer does, or with Esc.
        if (show.Mode is Mode.Hidden && near && total > 0 && Stopwatch.GetElapsedTime(dismissedAt).TotalSeconds > 0.5) { kept = true; return; }
        Put(show);
    }

    private void Put(Show show)
    {
        var was = shown.Mode;
        shown = show;
        changedAt = Stopwatch.GetTimestamp();
        kept = false;
        if (show.Mode is Mode.Hidden) { Clear(); return; }
        if (show.Mode is Mode.Listening && was is not Mode.Listening) listens++;
        var view = window.View;
        view.Calm = Calm;
        var same = view.Up && view.Act?.Takes(show) == true;
        // A new answer gets its whole time. The same one again (only the trail changed) does not start over.
        if (!same || total <= 0) (left, total) = Time(show) is > 0 and var t ? (t, t) : (0, 0);
        view.Share = show.Progress ?? 1;
        if (same) { view.Act!.Update(show); view.Light(StageActs.Light(show)); }
        else { enteredAt = changedAt; view.Enter(StageActs.For(show, view, hands, listens <= 3 ? FirstTimes : ""), StageActs.Light(show)); }
        Reveal(was is Mode.Hidden && !view.NoteUp);
        if (was != show.Mode && settings().Sounds)
        {
            if (show.Mode is Mode.Listening) Sounds.Play("listen");
            // A spoken answer is its own sign that Cue is done.
            else if (show.Mode is Mode.Answer && settings().Speak != "always") Sounds.Play("done");
        }
    }

    private const string FirstTimes = "Let go when you are done. After a tap, just stop talking.";

    /// <summary>Makes sure the window is there. The monitor is chosen when the stage lights up and kept until it goes dark.</summary>
    private void Reveal(bool fresh)
    {
        window.Appear(!fresh && window.IsVisible && window.Where is { } here ? here : Area.OfFront());
        window.View.Opacity = 1;
        Visible = window.View.Up;
        if (!clock.IsEnabled) { lastTick = Stopwatch.GetTimestamp(); UiNative.GetCursorPos(out pointer); clock.Start(); }
        Wake();
    }

    /// <summary>It had its time: it must not come back when the typed box is put away.</summary>
    private void Forget() { latest = new(); Clear(); }

    private void Clear()
    {
        Visible = kept = false;
        shown = new();
        (left, total) = (0, 0);
        window.View.Leave();
        Wake();
    }

    /// <summary>Seconds a state stays by itself: long enough to read it at an easy pace. 0: until something else comes.</summary>
    internal static double Time(Show show)
    {
        static int Words(string s) => s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return show.Mode switch
        {
            _ when show.More => 0,
            Mode.Answer when show.Card.Trim().Length > 0 => Math.Clamp(7 + Words(show.Line) * 0.25 + Words(show.Card) * 0.3, 12, 75),
            Mode.Answer => Math.Clamp(2.8 + Words(show.Line) * 0.33, 4, 20),
            Mode.Error => Math.Clamp(5 + Words(show.Line) * 0.4, 8, 20),
            _ => 0,
        };
    }

    /// <summary>About 30 times a second while anything is shown: time limits, where the pointer is, and the lamps while nothing else moves.</summary>
    private void Tick()
    {
        var now = Stopwatch.GetTimestamp();
        var dt = Math.Min(1, Stopwatch.GetElapsedTime(lastTick, now).TotalSeconds);
        lastTick = now;
        var view = window.View;

        var (onPanel, onNote) = window.Pointer();
        if (UiNative.GetCursorPos(out var p) && Math.Abs(p.X - pointer.X) + Math.Abs(p.Y - pointer.Y) > 2) { pointer = p; movedAt = now; }
        // A pointer that only happens to rest where an answer comes up is not reading it: the answer must leave in time, and a
        // click there is still meant for the app below. The same for one that nobody has touched for a minute.
        bool Meant(long since) => movedAt > since && Stopwatch.GetElapsedTime(movedAt, now).TotalSeconds < 60;
        onPanel &= view.Act is { Live: true } && Meant(enteredAt);
        if (onPanel != near) { near = onPanel; view.Act?.Near(near); }
        // While Cue acts, its own clicks may land where a toast is: they belong to the app below.
        nearNote = onNote && shown.Mode is not Mode.Acting && Meant(notedAt);
        if (typing is null) window.Through = !(near || nearNote);

        if (question is { } q)
        {
            if (!q.Spoken) q.Left -= dt;         // whoever is saying the answer has time
            view.Share = q.Left / q.Limit;
            if (q.Left <= 0) q.End(null);
        }
        else if (typing is null && total > 0)
        {
            var speaking = Stopwatch.GetElapsedTime(Volatile.Read(ref levelAt), now).TotalSeconds < 0.6 && Volatile.Read(ref level) > 0.01;
            if (near) total = left = Math.Max(left, Math.Min(total, 4));      // reading it: the lamps come back and wait
            else if (speaking) left = Math.Max(left, Math.Min(total, 3));
            else left -= dt;
            view.Share = Math.Clamp(left / total, 0, 1);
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
        TakeLevel();
        if (!frames) view.Glow(dt);
    }

    /// <summary>A level that stopped coming is silence, not a lamp that stays lit.</summary>
    private void TakeLevel() => window.View.Level = Stopwatch.GetElapsedTime(Volatile.Read(ref levelAt)).TotalSeconds < 0.25 ? Volatile.Read(ref level) : 0;

    private void NextToast()
    {
        if (!toasts.TryDequeue(out var t)) { noteLeft = 0; window.View.Unsay(); Wake(); return; }
        noteLeft = toasts.Count > 0 ? 3.5 : Math.Clamp(4 + (t.Title.Length + t.Text.Length) / 14.0, 6, 15);
        window.View.Calm = Calm;
        window.View.Say(t.Title, t.Text, () => Try("toast", NextToast));
        notedAt = Stopwatch.GetTimestamp();
        if (settings().Sounds) Sounds.Play("ask");
        Reveal(false);
    }

    // ---- questions ----

    private const string Yes = "yes";

    private sealed class Question(Show show, double limit)
    {
        private readonly TaskCompletionSource<string?> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Show Show { get; } = show;
        public double Limit { get; } = limit;
        public double Left { get; set; } = limit;
        /// <summary>The owner is answering by voice right now.</summary>
        public bool Spoken { get; set; }
        public Task<string?> Answer => done.Task;
        public void End(string? answer) => done.TrySetResult(answer);
    }

    /// <summary>One question at a time; a second one waits for the first. Null when dismissed, stopped or out of time.</summary>
    private async Task<string?> AskOnStage(Show show, TimeSpan limit, CancellationToken ct)
    {
        try { await oneQuestion.WaitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return null; }
        var q = new Question(show, limit.TotalSeconds);
        try
        {
            using var stop = ct.Register(() => q.End(null));
            Post("ask", () => Open(q));
            // The stage keeps the time. This second limit only matters when the UI thread itself is stuck.
            var late = Task.Delay(limit + TimeSpan.FromSeconds(limit > AskLimit ? 600 : 5), CancellationToken.None);
            if (await Task.WhenAny(q.Answer, late).ConfigureAwait(false) != q.Answer) q.End(null);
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
        if (typing is not null) CloseBox(true);
        question = q;
        kept = false;
        enteredAt = Stopwatch.GetTimestamp();
        var view = window.View;
        view.Calm = Calm;
        view.Share = 1;
        (left, total) = (0, 0);
        var fresh = !view.Up;
        // The request's own words help to see what the question is about.
        var show = q.Show with { Heard = latest.Heard.Length > 0 ? latest.Heard : shown.Heard };
        shown = show;
        if (show.YesNo)
        {
            // The conductor may have shown the same question already: then it only comes alive.
            if (view.Up && view.Act?.Takes(show) == true) view.Light(Lamps.Waiting);
            else view.Enter(StageActs.For(show, view, hands), Lamps.Waiting);
            Reveal(fresh);
            keys?.Dispose();
            keys = new(yes => q.End(yes ? Yes : null));
        }
        else
        {
            StartTyping(new(show.Line, "", [], q.End, () => q.End(null)));
            typing!.Box.TextChanged += (_, _) => q.Left = q.Limit;       // whoever is typing has time
        }
        if (settings().Sounds) Sounds.Play("ask");
    }

    /// <summary>The talk key works while a question is up: the lamps follow the voice, and the words show where the hint was.</summary>
    private void Hear(Question q, Show show)
    {
        q.Spoken = show.Mode is Mode.Listening;
        window.View.Act?.Hear(show.Mode is Mode.Listening or Mode.Thinking ? show.Heard : null);
        window.View.Light(show.Mode switch { Mode.Listening => Lamps.Voice, Mode.Thinking => Lamps.Search, _ => Lamps.Waiting });
        Wake();
    }

    private void Finish(Question q)
    {
        if (question != q) return;
        question = null;
        // Esc and Enter come back up a moment after they went down; the hook keeps that half too.
        if (keys is { } old) { keys = null; _ = Task.Delay(400).ContinueWith(_ => Post("ask", old.Dispose), TaskScheduler.Default); }
        if (typing is not null) StopTyping(true);
        // Back to what the request was doing. When the last thing asked for was the question itself, it is thinking again.
        if (latest.Mode is Mode.Asking) latest = latest with { Mode = Mode.Thinking, Line = "", Detail = "" };
        Put(latest);
    }

    // ---- typing ----

    private void OpenBox()
    {
        if (question is not null) return;
        if (typing is not null) { window.TakeFocus(); typing.Box.Focus(); return; }
        var view = window.View;
        view.Calm = Calm;
        StartTyping(new("", draft, typedBefore, text => Try("submit", () => Send(text)), () => Try("close box", () => CloseBox(true))));
        Typing?.Invoke(true);
    }

    private void StartTyping(TypeAct act)
    {
        before = Below();
        hadFocus = false;
        typing = act;
        kept = false;
        (left, total) = (0, 0);
        window.View.Share = 1;
        window.View.Enter(act, Lamps.Waiting);
        window.Typing = true;
        Reveal(false);
        window.TakeFocus();
        act.Box.Focus();
        System.Windows.Input.Keyboard.Focus(act.Box);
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
        hadFocus = false;
        var mine = UiNative.GetForegroundWindow() == window.Handle;
        if (giveBack && mine && before != 0) UiNative.SetForegroundWindow(before);
        window.Typing = false;
        window.Through = true;
    }

    private void CloseBox(bool giveBack)
    {
        if (typing is null) return;
        draft = typing.Box.Text;
        StopTyping(giveBack);
        // A request may have gone on behind the box.
        Put(latest.Mode is Mode.Listening or Mode.Asking ? new() : latest);
        Typing?.Invoke(false);
    }

    private async void Send(string text)
    {
        try
        {
            typedBefore.Remove(text);
            typedBefore.Insert(0, text);
            if (typedBefore.Count > Remembered) typedBefore.RemoveAt(Remembered);
            draft = "";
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
        var view = window.View;
        TakeLevel();
        var busy = title.Step(dt);
        if (window.IsVisible)
        {
            busy |= view.Step(dt);
            if (view.Dark) { window.Through = true; window.Hide(); }
        }
        if (!busy) Sleep();
    });

    // ---- the rest ----

    /// <summary>
    /// Lays every kind of act out once, and plays one through the real window at no opacity, so the first real one finds
    /// everything loaded: code, fonts, styles, brushes, the window's own surface.
    /// </summary>
    private void Rehearse()
    {
        if (gone || window.IsVisible || window.View.Up) return;
        var view = window.View;
        foreach (var show in new Show[]
        {
            new() { Mode = Mode.Listening, Heard = "warm" }, new() { Mode = Mode.Acting, Line = "warm", Trail = ["warm", "up"] },
            new() { Mode = Mode.Answer, Line = "warm", Card = "# warm\n- **up** `now`\n\n|a|b|\n|-|-|\n|1|2|" }, new() { Mode = Mode.Asking, YesNo = true, Line = "warm", Detail = "warm" },
        })
        {
            var act = StageActs.For(show, view, null);
            act.Resources.MergedDictionaries.Add(view.Resources);
            act.Measure(new(500, 600));
            act.Arrange(new(0, 0, 500, 600));
        }
        view.Opacity = 0;
        view.Enter(StageActs.For(new() { Mode = Mode.Listening }, view, null, FirstTimes), Lamps.Voice);
        window.Appear(Area.OfFront());
        _ = window.Pointer();
        Wake();
        // Two frames later it is over. A real Render in between simply takes the stage (Reveal gives it its opacity).
        var over = new DispatcherTimer(DispatcherPriority.Input, ui) { Interval = TimeSpan.FromMilliseconds(80) };
        over.Tick += (_, _) => Try("rehearsal", () =>
        {
            over.Stop();
            if (gone || view.Opacity > 0) return;
            view.Calm = true;
            view.Leave();
            view.Step(0.01);
            window.Hide();
            view.Opacity = 1;
        });
        over.Start();
    }

    private void OnTheme() => Try("theme", () =>
    {
        window.View.Redress();
        if (typing is null && question is null && shown.Mode is not Mode.Hidden) window.View.Enter(StageActs.For(shown, window.View, hands), StageActs.Light(shown));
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
