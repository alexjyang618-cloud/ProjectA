// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Cue.App.Input;
using Cue.Core;
using Cue.Core.Sight;
using Interop.UIAutomationClient;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Screen;

/// <summary>What one read knows beyond the ScreenState: the live elements behind the numbers, for Hands.</summary>
/// <param name="Edges">The part that scrolls, when it was found.</param>
/// <param name="Rest">The controls that did not fit on the list and do not stand in the text either.</param>
/// <param name="After">The list began at this height, because the one before showed what is above.</param>
/// <param name="Vaults">Where a password manager's extension was open over the page.</param>
internal sealed record Reading(AppWindow? Front, Box Frame, IReadOnlyList<Node> Nodes, Node? Page, Node? Reload, IReadOnlyList<Box> Vaults, Edges? Edges, Choose.Rest? Rest, double? After);

/// <summary>
/// Reads the front window, or the one that a job stays in, through UI Automation and takes pictures of the screen. Safe from any thread. Every
/// read runs on a thread of its own and has a hard limit; when an app is slow, the state holds what was found until then.
/// </summary>
public sealed partial class Eyes : IEyes, IDisposable
{
    /// <summary>No read of the controls takes longer than this; most take a tenth of it. The text of a page gets as much time again: who asks for it cannot go on without.</summary>
    public const int HardMs = 900, TextMs = 1800;
    /// <summary>An app that does not answer within this time counts as hung. One that is only busy has mostly finished by then.</summary>
    private const int BusyMs = 500;
    /// <summary>
    /// A window that has only just opened may take this much longer than the time to settle. It has to stay below what the runner
    /// allows on top (three seconds), or the runner goes on with an empty screen.
    /// </summary>
    private const int OpeningMs = 2500;
    /// <summary>
    /// When the one question for a whole window takes longer than this, the level-by-level walk starts beside it. Not sooner: an app answers both from
    /// one thread, so that together they only get slower. Begun after 200 ms it took Explorer from 364 to 456 ms, and with 420 ms some reads had not all controls.
    /// </summary>
    private const int AskMs = 550;
    /// <summary>And when the answer brings the text as well.</summary>
    private const int WordsMs = 700;

    private readonly Watch watch = new();
    private readonly Helper helper = new("Cue eyes extent");
    private readonly Lazy<Uia> uia = new(() => new Uia(), LazyThreadSafetyMode.ExecutionAndPublication);
    private readonly ConditionalWeakTable<IReadOnlyList<Control>, Reading> readings = [];
    /// <summary>Windows where the one question took too long lately.</summary>
    private readonly Pace pace = new();
    /// <summary>Windows that were looked at before.</summary>
    private readonly ConcurrentDictionary<nint, bool> known = new();
    private volatile Reading? newest;
    private sealed record Before(Glance Glance, long At);
    private volatile Before? before;

    /// <summary>The owner's settings as they are now. The app sets this again when they change: pictures and reduced motion matter here.</summary>
    public Settings Settings { get; set; }

    public Eyes() : this(new Settings()) { }

    public Eyes(Settings settings)
    {
        Settings = settings;
        // The first read of all is slow: UI Automation loads, every open program is met for the first time, and .NET compiles
        // the code on the way. So it happens now, for nobody, and not at the first request.
        _ = Task.Run(async () =>
        {
            try { await ReadAsync(true, 5000, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception e) { Log.Error("eyes start", e); }
            // Behind that, so that it holds nobody up. Without pictures it is never needed.
            if (Settings.Pictures) await Worker.Run("Cue eyes recogniser", () => { Recogniser.Warm(); return true; }).ConfigureAwait(false);
        });
    }

    public void Dispose()
    {
        watch.Dispose();
        helper.Dispose();
        pointing.Dispose();
        Wake.Quiet();
    }

    // ---- reading ---------------------------------------------------------------------------------------------------

    public Task<ScreenState> LookAsync(bool withText, CancellationToken ct) => ReadAsync(withText, withText ? TextMs : HardMs, ct);

    /// <summary>What a read found so far. The worker fills it; when time is up, the state is made from what is there.</summary>
    private sealed class Draft
    {
        public readonly Stopwatch Clock = Stopwatch.StartNew();
        public volatile bool Stop;
        public volatile AppWindow? Front;
        public volatile IReadOnlyList<OpenWindow> Windows = [];
        public volatile bool Blocked, Partial = true;
        public volatile string? Selection, Text;
        public volatile PageText.Reach? Reach;
        public volatile Edges? Edges;
        public volatile Sides? Sides;
        public volatile Recognised.Kept Drawn = Recognised.Kept.Nothing;
        public volatile Node? Focus;
        public volatile Under? Under;
        public volatile IReadOnlyList<Box> Vaults = [];
        public readonly List<Node> Nodes = [];
        /// <summary>What is written in the window, when the read is for text and it came with the controls.</summary>
        public IReadOnlyList<(string Text, Box Box, object Element)>? Written;
        /// <summary>The small parts of a web page that show, when it was read in parts.</summary>
        public volatile IReadOnlyList<object>? Parts;
        public Box Frame;
        public double Scale = 1;
        public string Way = "none";
        /// <summary>The window that the owner has in front, also when a job stays in another one.</summary>
        public bool Theirs;
        /// <summary>A browser, or built like one.</summary>
        public volatile bool Web;
        public List<Node> Copy() { lock (Nodes) return [.. Nodes]; }
        public void Replace(List<Node> nodes) { lock (Nodes) { Nodes.Clear(); Nodes.AddRange(nodes); } }
    }

    private async Task<ScreenState> ReadAsync(bool withText, int limitMs, CancellationToken ct, bool theirs = false)
    {
        try { return (await OnceAsync(withText, limitMs, ct, theirs).ConfigureAwait(false)).State; }
        finally { if (!theirs) Looked(); }
    }

    /// <summary>
    /// Reads after something was opened or pressed. The first Explorer window after a start is there, but for some seconds it says
    /// nothing, or answers once and stops again. Claude would see an empty window and spend a turn on it, so Cue looks until there is
    /// something in it. Only for a new window: one that was there before and stopped answering has a problem of its own, and nobody
    /// should wait for that.
    /// </summary>
    /// <param name="leftMs">For all of it.</param>
    private async Task<ScreenState> PatientAsync(bool withText, int limitMs, int leftMs, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var (state, busy, isNew) = await OnceAsync(withText, limitMs, ct).ConfigureAwait(false);
        Looked();
        var hwnd = (nint)state.Handle;
        if (!isNew || !busy) return state;
        var looks = 1;
        for (int left; busy && (left = leftMs - (int)clock.ElapsedMilliseconds) > 300 && (nint)state.Handle == hwnd; looks++)
        {
            if (!await Worker.Run("Cue eyes wait", () => Answers(hwnd, (uint)left)).WaitAsync(ct).ConfigureAwait(false)) break;
            left = leftMs - (int)clock.ElapsedMilliseconds;
            if (left < 300) break;
            pace.Forget(hwnd);
            (state, busy, _) = await OnceAsync(withText, Math.Min(left, 2500), ct).ConfigureAwait(false);
            if (busy) await Task.Delay(60, ct).ConfigureAwait(false);
        }
        Log.Info("eyes", $"a new window was busy: {looks} looks, {(busy ? "still not all of it" : "then it was there")} after {clock.ElapsedMilliseconds} ms");
        return state;
    }

    /// <returns>Busy: the app was too slow to say what is in its window, and next to nothing came. New: this window was not looked at before.</returns>
    private async Task<(ScreenState State, bool Busy, bool New)> OnceAsync(bool withText, int limitMs, CancellationToken ct, bool theirs = false)
    {
        ct.ThrowIfCancellationRequested();
        var draft = new Draft { Theirs = theirs };
        Interlocked.Increment(ref reads);
        var work = Worker.Run("Cue eyes", () => { Fill(draft, withText, limitMs); return true; });
        using (var timer = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            await Task.WhenAny(work, Task.Delay(limitMs, timer.Token)).ConfigureAwait(false);
            timer.Cancel();
        }
        draft.Stop = true;
        ct.ThrowIfCancellationRequested();
        if (work.IsFaulted) Log.Error("eyes", work.Exception!.InnerException!);
        var state = Finish(draft);
        TryAgain((nint)state.Handle, draft.Web);
        if (known.Count > 500) known.Clear();
        var isNew = state.Handle != 0 && known.TryAdd((nint)state.Handle, true);
        // The buttons of the frame come from Windows and not from the app.
        var busy = state is { Partial: true, Blocked: false } && (draft.Way is "none" or "walked" or "in parts" or "no root" or "hung") && state.Controls.Count(c => c.Role != "window button") < 5;
        return (state, busy, isNew);
    }

    private ScreenState Finish(Draft d)
    {
        var front = d.Front;
        if (front is null) return ScreenState.None with { Windows = d.Windows, Partial = d.Partial, ReadMs = d.Clock.Elapsed.TotalMilliseconds };
        var nodes = d.Copy();
        var secret = AppNames.IsSecret(front.Exe);
        // Behind the owner's window nothing has the keyboard. What would get it says so itself, and often what is around it does too.
        Focused(nodes, d.Focus ?? (!d.Theirs && Workplace.Elsewhere ? nodes.LastOrDefault(n => n is { Focused: true, Page: false }) : null));
        // The whole window, also what hangs over the edge of the screen: a list that is scrolled to its end shows its last rows there, and
        // without them nobody would know that they are missing. A click on them says that they are out of view.
        var edges = d.Edges;
        var later = Later((nint)front.Hwnd, edges, nodes);
        var picked = Choose.Pick(nodes, d.Frame, d.Scale, part: edges?.Box, after: later?.Next);
        var controls = picked.Controls;
        if (secret) controls = [.. controls.Select(c => c with { Value = null })];
        var page = MainPage(nodes, d.Frame);
        var url = secret || !AppNames.IsBrowser(front.Exe) ? null : Address(nodes, page, d);
        if (AppNames.IsSecretPage(front.Exe, front.Title, url)) { secret = true; controls = [.. controls.Select(c => c with { Value = null })]; }
        var words = secret || string.IsNullOrEmpty(d.Text) ? null : d.Text;
        IReadOnlyList<Control> drawn = secret ? [] : [.. d.Drawn.Lines.Select((l, i) => new Control(controls.Count + 1 + i, Control.Words, l.Text, l.Box))];
        if (drawn.Count > 0 && words?.StartsWith(PageText.OnlyDrawn, StringComparison.Ordinal) == true) words = PageText.Recognised + words[PageText.OnlyDrawn.Length..];
        var rest = edges is not null && picked.Rest is { } lost && (words is null || lost.Labels.Any(l => !words.Contains(l, StringComparison.Ordinal))) ? picked.Rest : null;
        var state = new ScreenState
        {
            App = front.App, Exe = front.Exe, Title = Choose.Clean(front.Title, 200), Url = url, Handle = front.Hwnd, Bounds = d.Frame,
            Controls = controls, Drawn = drawn, Windows = d.Windows, Text = words, Selection = secret ? null : d.Selection,
            // What did not fit on the list was not shown either.
            MoreBelow = rest is not null ? true : edges?.Below, MoreAbove = later is not null ? true : edges?.Above,
            MoreRight = d.Sides?.Right, MoreLeft = d.Sides?.Left,
            // The rest of a screen stands a hair further down than its beginning, so that the two are told apart and put together.
            ScrolledTo = edges?.At + (later is { } l2 ? 0.01 * Math.Clamp((l2.Next - edges!.Box.Y) / Math.Max(1, edges.Box.H), 0.01, 1) : 0),
            TextWhole = words is not null && rest is null && Extent.Covers(d.Reach, edges),
            Pointer = secret ? null : Rest(d, controls, drawn),
            OwnText = words is null ? 0 : d.Reach?.End ?? 0,
            Blocked = d.Blocked, Partial = d.Partial || picked.Cut || drawn.Count > 0 && d.Drawn.Cut, ReadMs = d.Clock.Elapsed.TotalMilliseconds,
        };
        var reload = nodes.FirstOrDefault(n => n.Type == Kind.Button && n.Web && n.Box.Y < d.Frame.Y + 130 * d.Scale
            && (n.Name.StartsWith("Reload", StringComparison.OrdinalIgnoreCase) || n.Name.StartsWith("Refresh", StringComparison.OrdinalIgnoreCase) || n.Name.StartsWith("Stop", StringComparison.OrdinalIgnoreCase)));
        var reading = new Reading(front, d.Frame, picked.Nodes, page, reload, d.Vaults, edges, rest, later?.Next);
        readings.AddOrUpdate(controls, reading);
        newest = reading;
        // The pieces of text were elements too, about one for every 30 characters.
        Sweep(nodes.Count + (d.Text?.Length ?? 0) / 30);
        Log.Info("eyes", $"read {front.Exe}: {controls.Count} of {nodes.Count}, {d.Way}, {state.ReadMs:0} ms{(state.Blocked ? ", blocked" : "")}{(d.Partial ? ", partial" : "")}{(edges is { Below: true } ? ", goes on below" : "")}{(state.MoreRight == true ? ", goes on to the right" : "")}{(state.Text is { } t ? $", {t.Length} characters" : "")}");
        return state;
    }

    /// <summary>The next list of this window begins at this height, for as long as it stands where it stood.</summary>
    /// <param name="First">The control it begins with. On another page, or when the list was filled anew, it is not there, and the list begins at the top again.</param>
    private sealed record Shown(nint Hwnd, double At, double Next, Node First, long Until);
    private volatile Shown? shown;

    /// <summary>For Hands: "scroll down page" on a screen that holds more than one list. False: this rest was shown already.</summary>
    internal bool ShowRest(nint hwnd, Reading r)
    {
        if (r is not { Edges.At: { } at, Rest.Next: var next } || shown is { } s && s.Hwnd == hwnd && s.At == at && next <= s.Next) return false;
        if (Extent.First(r.Nodes, r.Edges.Box, next) is not { } first) return false;
        shown = new(hwnd, at, next, first, Environment.TickCount64 + 120_000);
        return true;
    }

    /// <summary>The list begins at the top of the screen again. False: it did anyway.</summary>
    internal bool ShowAll() => Interlocked.Exchange(ref shown, null) is not null;

    private Shown? Later(nint hwnd, Edges? edges, List<Node> nodes)
    {
        // Not known where it is scrolled to, this once.
        if (shown is not { } s || s.Hwnd == hwnd && edges?.At is null) return null;
        if (s.Hwnd == hwnd && s.At == edges!.At && Environment.TickCount64 < s.Until && Extent.StillThere(nodes, s.First)) return s;
        shown = null;
        return null;
    }

    private int met;

    /// <summary>
    /// Every element keeps some kilobytes that belong to UI Automation, not to .NET. The garbage collector sees only small
    /// objects and is in no hurry, so after some thousand elements it gets a word. It works beside the other threads.
    /// </summary>
    private void Sweep(int count)
    {
        if (Interlocked.Add(ref met, count) < 4000) return;
        Volatile.Write(ref met, 0);
        GC.Collect(2, GCCollectionMode.Forced, blocking: false);
    }

    private void Fill(Draft d, bool withText, int limitMs)
    {
        bool Stop() => d.Stop;
        bool Late(int ms) => d.Stop || d.Clock.ElapsedMilliseconds > ms;

        if (Away())
        {
            // Another desktop has the screen. What lies under it cannot be used until the owner has answered.
            d.Front = AppWindow.Shield;
            d.Windows = AppWindow.List(null);
            d.Blocked = true;
            d.Partial = false;
            return;
        }
        var front = d.Theirs ? AppWindow.Front(watch.Last) : Front();
        if (front is null) { d.Windows = AppWindow.List(null); d.Partial = false; return; }
        var behind = !d.Theirs && Workplace.Elsewhere;
        if (behind) Uncover(front);
        // Only now: a browser puts away the window of a page that nobody sees.
        var views = front.WebViews();
        d.Frame = front.IsDesktop ? VirtualDesktop : Bounds(front.Hwnd);
        d.Scale = ScaleOf(front.Hwnd);
        d.Front = front;
        d.Windows = AppWindow.List(front);
        if (Blocked(front.AppPid) || Blocked(front.Pid)) { d.Blocked = true; d.Partial = false; return; }
        // A hung app answers nothing. The title and the window list are all there is then. The wait ends the moment it answers.
        if (!Answers(front.Hwnd, BusyMs)) { d.Way = "hung"; return; }

        var ui = uia.Value;
        var root = ui.Root(front.Hwnd);
        // A window that has only just opened can be too busy for the first question. An empty screen would cost Claude a whole turn.
        if (root is null && !Stop()) { Thread.Sleep(50); root = ui.Root(front.Hwnd); }
        var popups = front.Popups().Select(ui.Root).OfType<IUIAutomationElement>().ToList();
        if (root is null) { d.Way = "no root"; return; }

        // The keyboard and the selection first: "this" in the owner's words is most often there. While Cue's own box has the keyboard, there is nothing
        // to ask, and what has it in the owner's own window is not for a job in another one.
        if (!behind && !AppWindow.Own(GetForegroundWindow()))
        {
            d.Focus = ui.Focus();
            if (!AppNames.IsSecret(front.Exe)) d.Selection = PageText.Selection(d.Focus);
        }
        if (Stop()) return;

        var pointer = AskPointer(d, ui, front);
        var view = views.OrderByDescending(v => Choose.Area(Choose.Meet(Bounds(v), d.Frame))).FirstOrDefault();
        var web = view != 0 && Choose.Area(Choose.Meet(Bounds(view), d.Frame)) > 0.5 * Choose.Area(d.Frame);
        d.Web = web;
        // Never all of the time: the text comes after.
        var most = withText ? limitMs - 700 : limitMs;
        var whole = Controls(d, ui, front, root, web ? view : 0, popups, most, withText);
        whole &= WakePage(d, ui, front, views, () => Controls(d, ui, front, root, web ? view : 0, popups, most, withText), most);
        d.Partial = !whole;
        // It opened with the keyboard in it.
        if (d.Vaults.Count > 0) { d.Focus = null; d.Selection = null; }
        if (Stop()) return;

        var nodes = d.Copy();
        var page = MainPage(nodes, d.Frame);
        var drawing = whole ? Recognise(d, ui, front, root, nodes, page) : null;
        var drawingFor = Stopwatch.StartNew();
        // Beside the rest, so that it mostly costs nothing. An app that was too slow to show all of its window is not asked for more.
        var extent = whole ? new TaskCompletionSource<Edges?>(TaskCreationOptions.RunContinuationsAsynchronously) : null;
        // First what goes on below, as ever. Only then to the side: it never keeps the first answer waiting, and may come to nothing.
        var across = extent is null ? null : helper.Run(() =>
        {
            try { extent.TrySetResult(Extent.Read(ui, nodes, page, d.Frame, d.Scale, Stop)); } catch (Exception e) { extent.TrySetException(e); throw; }
            return Extent.Across(ui, nodes, page, d.Frame, d.Scale, Stop);
        });
        // The page can hold a selection while the keyboard is on one of its buttons, and a document keeps its selection while Cue has the keyboard.
        if (d.Selection is null && d.Focus is not { Editable: true } && !AppNames.IsSecret(front.Exe))
            d.Selection = PageText.Selection(page ?? nodes.Where(n => n is { Texts: true, Page: false, Type: Kind.Document or Kind.Edit }).MaxBy(n => Choose.Area(n.Box)));
        // A page drawn as a picture: what is selected in it can still be had the way the owner would copy it.
        var drawn = withText && page is not null && AppNames.IsDrawn(page.Value) && !Stop();
        if (drawn && d.Selection is null && GetForegroundWindow() == front.Hwnd)
            d.Selection = Paster.Copy(front, (int)Math.Min(600, limitMs - 400 - d.Clock.ElapsedMilliseconds)) is { } copied && Choose.Tidy(copied, PageText.SelectionMost) is { Length: > 0 } tidy ? tidy : null;
        if (withText && !AppNames.IsSecret(front.Exe) && !Stop())
        {
            var words = PageText.Read(ui, root, popups, nodes, page, d.Focus, d.Frame, Stop, out var reach, d.Written, d.Parts);
            // A drawn page has hardly any words, so they never are all of it.
            d.Reach = drawn ? null : reach;
            d.Text = (drawn && d.Selection is null ? PageText.OnlyDrawn : "") + words;
        }
        ui.NameTheChosen(nodes, () => Late(Math.Min(limitMs - 150, 620)));
        // The nodes are shared with the state made at the time limit, and a name that comes too late does no harm.
        ui.NameTheNameless(nodes, () => Late(Math.Min(limitMs - 150, 620)));
        var waited = Stopwatch.StartNew();
        if (extent is not null && Task.WhenAny(extent.Task).Wait(Extent.WaitMs) && extent.Task.IsCompletedSuccessfully) d.Edges = extent.Task.Result;
        if (across is not null && Task.WhenAny(across).Wait(Math.Max(0, Extent.WaitMs - (int)waited.ElapsedMilliseconds)) && across.IsCompletedSuccessfully) d.Sides = across.Result;
        if (pointer is not null) Task.WhenAny(pointer).Wait(Math.Max(0, PointerMs - (int)drawingFor.ElapsedMilliseconds));
        if (drawing is null) return;
        var room = Math.Min(DrawnMs - drawingFor.ElapsedMilliseconds, limitMs - 100 - d.Clock.ElapsedMilliseconds);
        if (Task.WhenAny(drawing).Wait((int)Math.Max(0, room)) && drawing.IsCompletedSuccessfully) d.Drawn = drawing.Result;
        else Log.Info("recognise", "not in time");
    }

    /// <summary>Fills in the controls. False when it could not see all of the window.</summary>
    /// <param name="view">The part of a browser with the page in it. 0: this is no browser.</param>
    private bool Controls(Draft d, Uia ui, AppWindow front, IUIAutomationElement root, nint view, List<IUIAutomationElement> popups, int limitMs, bool withText)
    {
        var web = view != 0;
        var over = new List<Node>();
        foreach (var popup in popups.ToList())
        {
            var found = ui.Ask(popup, true, false) ?? [];
            if (found.FirstOrDefault(n => n.Page && AppNames.IsSecretAddress(n.Value)) is not { } vault) { over.AddRange(found); continue; }
            popups.Remove(popup);
            d.Vaults = [.. d.Vaults, vault.Box];
        }
        List<Node> Ordered(List<Node> nodes) { var all = over.Concat(nodes).ToList(); for (int i = 0; i < all.Count; i++) all[i].Order = i; return all; }
        d.Replace(Ordered([]));

        Task<List<Node>?>? ask = null;
        List<(string, Box, object)>? words = withText && !web && !AppNames.IsSecret(front.Exe) ? [] : null;
        d.Written = null;
        d.Parts = null;
        var tooLong = web && ui.Screens(view) >= Uia.LongPage;
        if (!tooLong && pace.Asks(front.Hwnd, Environment.TickCount64))
        {
            ask = Worker.Run("Cue eyes ask", () => ui.Ask(root, false, web, front.Hwnd, words));
            var back = Task.WhenAny(ask).Wait(Patience(words is not null));
            if (back && ask is { IsCompletedSuccessfully: true, Result: { } quick })
            {
                d.Way = "asked";
                d.Written = words;
                d.Replace(Ordered(quick));
                return true;
            }
            // One that failed at once, as while a page changes, says nothing about how fast the window is.
            if (!back) pace.Slow(front.Hwnd, Environment.TickCount64);
        }
        // Too big or too slow for one answer: go through it bit by bit, and take the answer after all if it comes first.
        d.Way = web ? "in parts" : "walked";
        bool Answered() => ask is { IsCompletedSuccessfully: true, Result: not null };
        var walked = new List<Node>();
        var clock = Stopwatch.StartNew();
        var parts = new List<object>();
        bool Enough() => d.Stop || Answered() || d.Clock.ElapsedMilliseconds > limitMs - 120 || Share();
        var whole = web ? ui.AskInParts(root, Bounds(view), d.Frame, walked, parts, Enough) : ui.Walk(root, d.Frame, walked, Enough);
        if (Answered() && ask!.Result!.Count >= walked.Count / 2) { d.Way = "asked late"; d.Written = words; d.Replace(Ordered(ask.Result)); return true; }
        d.Replace(Ordered(walked));
        if (web && whole) d.Parts = parts;
        return whole;

        // Every now and then, so the time limit finds something in the draft.
        bool Share()
        {
            if (clock.ElapsedMilliseconds > 60) { clock.Restart(); d.Replace(Ordered([.. walked])); }
            return false;
        }
    }

    /// <summary>So long the read waits for the one answer before it begins to walk.</summary>
    private static int Patience(bool withWords) => withWords ? WordsMs : AskMs;

    private int trying, reads;
    /// <summary>So long after a read nothing else is asked, because one read is often followed by another, and the app would answer the two in turn.</summary>
    private const int RestMs = 300;

    /// <summary>After a read of a window that was slow: whether it still is. Nobody waits for this.</summary>
    private void TryAgain(nint hwnd, bool web)
    {
        if (hwnd == 0 || !pace.Due(hwnd, Environment.TickCount64) || Interlocked.CompareExchange(ref trying, 1, 0) != 0) return;
        _ = Worker.Run("Cue eyes again", () =>
        {
            try
            {
                var read = Volatile.Read(ref reads);
                Thread.Sleep(RestMs);
                if (Volatile.Read(ref reads) != read) { pace.Postpone(hwnd, Environment.TickCount64); return false; }
                var clock = Stopwatch.StartNew();
                var found = uia.Value.Root(hwnd) is { } root ? uia.Value.Ask(root, false, web, hwnd) : null;
                // Not only just in time, or the next one is late again.
                var quick = found is not null && clock.ElapsedMilliseconds < 0.8 * Patience(false);
                if (quick) pace.Quick(hwnd, Environment.TickCount64); else pace.Slow(hwnd, Environment.TickCount64);
                Log.Info("eyes", $"asked a slow window again: {(quick ? "quick" : "still slow")}, {clock.ElapsedMilliseconds} ms");
                Sweep(found?.Count ?? 0);
            }
            finally { Volatile.Write(ref trying, 0); }
            return true;
        });
    }

    /// <summary>A browser part that shows no page yet: asks for the page and waits a little. False when it did not come.</summary>
    private bool WakePage(Draft d, Uia ui, AppWindow front, List<nint> views, Func<bool> readAgain, int limitMs)
    {
        // Firefox draws everything in one window and starts its accessibility part at the first question.
        if (views.Count == 0 && ClassName(front.Hwnd) == "MozillaWindowClass") views = [front.Hwnd];
        if (views.Count == 0) return true;
        var nodes = d.Copy();
        if (nodes.Any(n => n is { Page: true, HasKids: true })) { Wake.Worked(front.Pid); return true; }
        // It came empty and has filled since: only the reading has to be repeated.
        var awake = ui.HasPage(nodes);
        // A page that says its address is awake, and just empty or still on its way. One that does not is asleep: browsers stop
        // describing their pages after half a minute without a question, and need as long as the first time to start again.
        var empty = Wake.HasWorked(front.Pid) && nodes.Any(n => n.Page && n.Value.Length > 0);
        // And some apps never show a page.
        var most = empty || Wake.InVain(front.Pid) ? Math.Min(limitMs - 200, d.Clock.ElapsedMilliseconds + 250) : limitMs - 200;
        while (!d.Stop && d.Clock.ElapsedMilliseconds < most)
        {
            if (!awake)
            {
                Wake.Ask(front.Pid, views);
                Thread.Sleep(60);
                awake = views.Any(ui.PageReady);
                if (!awake) continue;
                // The page fills in over a few frames.
                Thread.Sleep(40);
            }
            pace.Forget(front.Hwnd);
            var whole = readAgain();
            if (ui.HasPage(d.Copy())) { Wake.Worked(front.Pid); return whole; }
            awake = false;
        }
        return false;
    }

    // ---- small readings --------------------------------------------------------------------------------------------

    /// <summary>Exactly one control has the keyboard: the one Windows names. Groups around it say they have it too.</summary>
    private static void Focused(List<Node> nodes, Node? focus)
    {
        if (focus is null) return;
        var match = nodes.LastOrDefault(n => n.Type == focus.Type && n.Box == focus.Box && n.Name == focus.Name)
            ?? nodes.LastOrDefault(n => n.Type == focus.Type && n.Focused);
        foreach (var n in nodes) n.Focused = false;
        if (match is not null) { match.Focused = true; return; }
        if (focus.Page && !focus.Editable) return;
        focus.Focused = true;
        focus.Order = nodes.Count;
        nodes.Add(focus);
    }

    private static Node? MainPage(IEnumerable<Node> nodes, Box frame)
    {
        var page = nodes.Where(n => n is { Page: true, HasKids: true, Popup: false }).MaxBy(n => Choose.Overlap(n.Box, frame));
        return page is not null && Choose.Overlap(page.Box, frame) > 0.2 * Choose.Area(frame) ? page : null;
    }

    /// <summary>The page itself knows its full address. The address bar is the second best: it leaves out "https" and may hold what the owner is typing.</summary>
    private static string? Address(List<Node> nodes, Node? page, Draft d)
    {
        if (page is not null && page.Value.Contains("://", StringComparison.Ordinal)) return Choose.Cut(page.Value, 500);
        var bar = nodes.FirstOrDefault(n => n is { Type: Kind.Edit, Focused: false, Password: false } && n.Box.Y < d.Frame.Y + 130 * d.Scale && n.Box.W > 200 * d.Scale
            && n.Value.Length > 3 && !n.Value.Any(char.IsWhiteSpace) && n.Value.AsSpan().IndexOfAny('.', ':') > 0);
        if (bar is null) return null;
        return Choose.Cut(bar.Value.Contains("://", StringComparison.Ordinal) || bar.Value.StartsWith("about:", StringComparison.Ordinal) ? bar.Value : "https://" + bar.Value, 500);
    }

    // ---- settling --------------------------------------------------------------------------------------------------

    /// <summary>
    /// Hands call this right before they act, so settling can tell "nothing happened yet" from "it is done".
    /// </summary>
    /// <returns>True when nothing has changed on the screen since the last time.</returns>
    internal bool BeforeActing()
    {
        try
        {
            using var gone = new Camera.WithoutUs();
            if (Look(gone.Stayed) is not { } g) return false;
            before = new Before(g, Environment.TickCount64);
            var was = Interlocked.Exchange(ref acted, g);
            return was is not null && was.SamePlace(g) && was.Changed(g).Count <= Motion.Tiny;
        }
        catch (Exception e) { Log.Error("glance", e); return false; }
    }

    private Glance? acted;

    private Glance? Look(IReadOnlyList<Box> ours)
    {
        if (Front() is not { } front) return null;
        var popups = front.Popups();
        var hash = new HashCode();
        foreach (var p in popups) { hash.Add(p); hash.Add(Bounds(p)); }
        var frame = Choose.Meet(Bounds(front.Hwnd), VirtualDesktop);
        return new Glance(front.Hwnd, front.Title, popups.Count == 0 ? 0 : hash.ToHashCode(), Camera.Print(frame, ours, front.Hwnd, popups));
    }

    public async Task<ScreenState> SettleAsync(bool withText, TimeSpan atMost, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var limit = (int)Math.Clamp(atMost.TotalMilliseconds, 0, 20_000);
        var clock = Stopwatch.StartNew();
        try { await Worker.Run("Cue settle", () => { Settle(limit, ct); return true; }).WaitAsync(TimeSpan.FromMilliseconds(limit + 200), ct).ConfigureAwait(false); }
        catch (TimeoutException) { }
        catch (Exception e) when (e is not OperationCanceledException) { Log.Error("settle", e); }
        ct.ThrowIfCancellationRequested();
        Log.Info("eyes", $"settled in {clock.ElapsedMilliseconds} ms");
        // A browser that never showed its page before may take what is left of the time.
        var spent = (int)clock.ElapsedMilliseconds;
        return await PatientAsync(withText, Math.Clamp(limit - spent, withText ? TextMs : HardMs, 2500), limit + OpeningMs - spent, ct).ConfigureAwait(false);
    }

    private void Settle(int limit, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var start = before is { } b && Environment.TickCount64 - b.At < 4000 ? b.Glance : null;
        before = null;
        var known = start is not null;
        nint asked = 0;
        List<nint> views = [];
        using var gone = new Camera.WithoutUs();

        bool Loading(nint hwnd)
        {
            if (hwnd != asked) { asked = hwnd; views = AppWindow.Of(hwnd, wait: false)?.WebViews() ?? []; }
            if (views.Count == 0) return false;
            // The reload button turns into a stop button before the new page has anything to show.
            if (newest is { Reload: { } reload } r && r.Front?.Hwnd == hwnd && Again(reload) is { } live
                && (live.Name.StartsWith("Stop", StringComparison.OrdinalIgnoreCase) || live.Help.StartsWith("Stop", StringComparison.OrdinalIgnoreCase))) return true;
            return Wake.Busy(views[0]);
        }
        Node? Again(Node n) => uia.IsValueCreated ? uia.Value.Again(n) : null;
        void Pause(int ms) { if (ct.WaitHandle.WaitOne(ms)) ct.ThrowIfCancellationRequested(); }

        // First: something happens. Most apps react within a frame or two; a page that asks its server takes longer.
        while (clock.ElapsedMilliseconds < limit)
        {
            ct.ThrowIfCancellationRequested();
            var now = Look(gone.Stayed);
            if (now is null) { Pause(50); continue; }
            start ??= now;
            if (!start.SamePlace(now)) break;
            var web = Loading(now.Hwnd);
            // On a page a button first shows that it was pressed, and what it brings comes later. That alone is not the answer.
            if (start.Changed(now).Count > (views.Count > 0 ? Motion.Pressed : Motion.Tiny)) break;
            if (web || clock.ElapsedMilliseconds > (views.Count > 0 ? 420 : 260) - (known ? 0 : 60)) break;
            Pause(35);
        }
        // Then: it stops.
        var motion = new Motion(130);
        while (clock.ElapsedMilliseconds < limit)
        {
            ct.ThrowIfCancellationRequested();
            var now = Look(gone.Stayed);
            if (now is not null && motion.Still(now, clock.ElapsedMilliseconds) && !Loading(now.Hwnd)) return;
            Pause(40);
        }
    }

    // ---- pictures --------------------------------------------------------------------------------------------------

    public async Task<Picture?> SeeAsync(bool whole, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Settings.Pictures) return null;
        var clock = Stopwatch.StartNew();
        try
        {
            var picture = await Worker.Run("Cue camera", () => See(whole)).WaitAsync(TimeSpan.FromMilliseconds(2500), ct).ConfigureAwait(false);
            Log.Info("eyes", picture is null ? "no picture" : $"picture {picture.Width}x{picture.Height}, {picture.Jpeg.Length / 1024} KB, {clock.ElapsedMilliseconds} ms");
            return picture;
        }
        catch (TimeoutException) { Log.Info("eyes", "the picture took too long"); return null; }
        catch (Exception e) when (e is not OperationCanceledException) { Log.Error("camera", e); return null; }
    }

    private Picture? See(bool whole)
    {
        if (Away()) return null;
        var front = Front();
        // The owner is in another window by now, and that is none of the job's business: neither all of the screen nor the desktop behind it.
        var behind = Workplace.Elsewhere;
        if (Workplace.On && (front is null || front.IsDesktop && behind)) return null;
        var hidden = SecretWindows();
        if (front is null || front.IsDesktop) return Camera.Take(MonitorOf(front?.Hwnd ?? 0), 0, hidden, true);
        if (whole && !behind) return Camera.Take(MonitorOf(front.Hwnd), 0, hidden, true);
        if (behind) Uncover(front);
        // The address from the last read holds as long as the title is the same.
        var url = newest is { } r && r.Front?.Hwnd == front.Hwnd && r.Front.Title == front.Title ? r.Page?.Value : null;
        if (AppNames.IsSecret(front.Exe) || AppNames.IsSecretPage(front.Exe, front.Title, url)) return null;
        var area = Bounds(front.Hwnd);
        var popups = front.Popups();
        // The window draws itself then, and what lies over it is not in the picture.
        if (Camera.Alone(front.Hwnd, area)) hidden.Clear();
        if (newest is { } known && known.Front?.Hwnd == front.Hwnd) hidden.AddRange(known.Vaults);
        // A menu can hang out over the edge of its window.
        foreach (var p in popups)
        {
            var b = Bounds(p);
            var x = Math.Min(area.X, b.X);
            var y = Math.Min(area.Y, b.Y);
            area = new Box(x, y, Math.Max(area.Right, b.Right) - x, Math.Max(area.Bottom, b.Bottom) - y);
        }
        return Camera.Take(area, front.Hwnd, hidden, false, popups);
    }

    /// <summary>Password managers that can be seen now. They are painted over in every picture.</summary>
    internal static List<Box> SecretWindows()
    {
        var found = new List<Box>();
        foreach (var w in AppWindow.List(null, 60))
        {
            if (w.Minimized) continue;
            var exe = AppWindow.Of((nint)w.Handle, wait: false)?.Exe ?? "";
            if (!AppNames.IsSecret(exe) && !AppNames.IsSecretPage(exe, w.Title, null)) continue;
            // Only when some of it shows: a grey box over another window would hide what the owner asks about.
            if (AppWindow.Shows((nint)w.Handle, w.Box)) found.Add(w.Box);
        }
        return found;
    }

    // ---- for Hands -------------------------------------------------------------------------------------------------

    internal Uia Uia => uia.Value;
    /// <summary>The address of the page in this window when it was last read.</summary>
    internal string? PageIn(AppWindow front) => newest is { } r && r.Front?.Hwnd == front.Hwnd ? r.Page?.Value : null;
    internal Reading? ReadingOf(ScreenState seen) => readings.TryGetValue(seen.Controls, out var r) ? r : null;

    /// <summary>The element behind a number of the state it was planned from.</summary>
    internal Node? NodeOf(ScreenState seen, Control control)
    {
        if (ReadingOf(seen) is not { } r) return null;
        var i = control.N - 1;
        return i >= 0 && i < r.Nodes.Count ? r.Nodes[i] : null;
    }
}
