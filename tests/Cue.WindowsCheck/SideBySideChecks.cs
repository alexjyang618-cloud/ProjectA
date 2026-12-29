using System.Diagnostics;
using System.Runtime.InteropServices;
using Cue.App.Input;
using Cue.App.Screen;
using Cue.App.Voice;
using Cue.Core;

namespace Cue.WindowsCheck;

/// <summary>
/// The owner works in one window and Cue in another, at the same time, on a real desktop: whose pointer moves, who has the front, where the keys end
/// up. Both windows are the check's own. The pointer and the front are looked at all the time, thousands of times a second, not only at the end.
/// </summary>
public static class SideBySideChecks
{
    private static Eyes Eyes => ScreenInputChecks.Eyes;
    private static Hands Hands => ScreenInputChecks.Hands;

    /// <summary>
    /// The fence around all the others, and nothing is sent here: every window that is open now belongs to somebody else, so an input to it would be
    /// refused, whoever sends it, and the desktop and the taskbar are no exception.
    /// </summary>
    public static Task<(bool Ok, string Note)> TheFenceLetsNothingOut(string outDir) => Task.Run(() =>
    {
        if (!Fence.On) return (true, "NOT CHECKED: on a server the fence is down");
        int all = 0, mine = 0;
        ScreenNative.EnumWindows((h, _) => { if (ScreenNative.IsWindowVisible(h) && ScreenNative.Pid(h) != Environment.ProcessId) { all++; if (Fence.Mine(h)) mine++; } return true; }, 0);
        var guarded = Sender.Guard is not null;
        return (all > 0 && mine == 0 && guarded && !Fence.Mine(0) && Fence.Started(Environment.ProcessId) && !Fence.Started(4), $"{all} windows of others, {mine} of them taken for the check's; Cue's hands {(guarded ? "ask" : "DO NOT ASK")}");
    });

    /// <summary>Behind the owner's window, first beside it and then under it: every kind of step that needs neither the keyboard nor the front.</summary>
    [Limit(180)]
    public static Task<(bool Ok, string Note)> CueWorksBehindTheOwnersWindow(string outDir) => Two(outDir, Page, "Press me", async (page, theirs, t) =>
    {
        foreach (var under in new[] { false, true })
        {
            if (under)
            {
                // All of the page is covered, so the browser stops caring for it.
                _ = SetWindowPos(theirs, 0, 0, 0, 660, 640, 0x10);
                await Task.Delay(2500);
            }
            t.Say(under ? "UNDER IT" : "BESIDE IT");
            using var watch = new Eye(theirs);
            await t.Do("press.", s => new Step.Click(At(s, "Press me"), "Press me"));
            await t.Do($"city={(under ? "Rome" : "Oslo")}.", s => new Step.Type(At(s, "City"), under ? "Rome" : "Oslo"));
            await t.Do($"news={(under ? "false" : "true")}.", s => new Step.Check(At(s, "News"), "News", !under));
            await t.Do($"size={(under ? "Large" : "Small")}.", s => new Step.Pick(At(s, "Size"), under ? "Large" : "Small", "Size"));
            if (!under)
            {
                await t.Do("twice.", s => new Step.Click(At(s, "Twice"), "Twice", ClickKind.Double));
                await t.Do("ctrl.", s => new Step.Click(At(s, "With a key"), "With a key", Held: HeldKey.Ctrl));
                // The owner writes a capital letter over there. That is no Shift+click here, and no reason to come to the front.
                Fence.Keys();
                Win32.Key(0xA0, false, 0);
                var up = Task.Delay(700).ContinueWith(_ => Win32.Key(0xA0, true, 0), TaskScheduler.Default);
                try { await t.Do("no key.", s => new Step.Click(At(s, "With a key"), "With a key")); } finally { await up; }
                await t.Do("menu.", s => new Step.Click(At(s, "Right"), "Right", ClickKind.Right));
                await t.Do("sent=Lima.", s => new Step.Type(At(s, "Search"), "Lima\n"));
            }
            // What the page shows now is what is read, and the picture is of the page and not of what lies over it.
            var state = await Eyes.LookAsync(true, default);
            var city = state.Controls.FirstOrDefault(c => c.Label == "City")?.Value;
            t.Is(state.Handle == page && city == (under ? "Rome" : "Oslo") && state.Text?.Contains("the owner writes", StringComparison.Ordinal) != true, $"read back: City is \"{city}\" in {state.App}");
            var picture = await Eyes.SeeAsync(true, default);
            var (pink, green) = picture is null ? (0, 0) : Colours(picture);
            if (picture is not null) await File.WriteAllBytesAsync(Path.Combine(outDir, $"behind-{(under ? "under" : "beside")}.jpg"), picture.Jpeg);
            t.Is(pink > 100 && green == 0, $"the picture shows {(pink > 100 ? "the page" : "NO PAGE")}{(green > 0 ? " AND THE OWNER'S WINDOW" : "")}");
            await t.Do("scrolled.", _ => new Step.Scroll(5));
            await t.Do("scrolled.", _ => new Step.Scroll(-5, ToEnd: true));
            t.Is(watch.PointerAway == 0 && watch.FrontAway == 0, $"the pointer was away for {watch.PointerAway:0.0} ms and the front for {watch.FrontAway:0} ms");
        }
    });

    /// <summary>
    /// A step that needs the keyboard, while the owner types: Cue waits for a pause, takes the front, writes, and gives it back. What the owner types
    /// meanwhile comes to their own window, in order, and not a letter of it to Cue's, nor the other way round.
    /// </summary>
    [Limit(120)]
    public static Task<(bool Ok, string Note)> NobodysKeysLandInTheWrongWindow(string outDir) => Two(outDir, Page, "Press me", async (page, theirs, t) =>
    {
        using var keys = await Hooked.StartAsync();
        await t.Do("cursor.", s => new Step.Click(At(s, "Letter"), "Letter"));
        using var watch = new Eye(theirs);
        const string first = "the owner writes ", more = "and goes on while cue has the front and after that";
        await Rig.TypeAsync(first);
        var state = await Eyes.LookAsync(false, default);
        // They pause for a moment, which is what Cue waits for, and go on as soon as it has the front.
        var write = Hands.DoAsync(new Step.Write("Dear Ana, from Cue."), state, null, default);
        var borrowed = await Rig.UntilAsync(() => ScreenNative.GetForegroundWindow() == page, 6);
        foreach (var c in more) { await Rig.TypeAsync(c.ToString()); await Task.Delay(25); }
        var result = await write;
        await Task.Delay(700);
        var (mine, its) = (ScreenInputChecks.TitleOf(theirs), ScreenInputChecks.TitleOf(page));
        t.Is(borrowed && result.Ok, $"{(borrowed ? "Cue had the front" : "CUE NEVER HAD THE FRONT")}: {result.Fact}");
        t.Is(mine == OwnersTitle + ": " + first + more, $"the owner's window has: {mine}");
        t.Is(its.Contains("letter=Dear Ana, from Cue..", StringComparison.Ordinal), $"Cue's has: {its}");
        t.Is(ScreenNative.GetForegroundWindow() == theirs, "the owner is where they were");
        t.Is(watch.PointerAway == 0, $"the pointer was away for {watch.PointerAway:0.0} ms, the front for {watch.FrontAway:0} ms");
        t.Is(keys.Took == 0, $"it counted {keys.Took} times as taking over");
    });

    /// <summary>
    /// The whole point of it. The owner never lets go of the mouse: they move it all the time, click, turn the wheel and type words with short pauses in
    /// their own window, while Cue does a job of clicks, choices, typing, writing, scrolling and a drag in another one. Every place the pointer was at is
    /// compared with where the owner had put it, and both windows count what they got.
    /// </summary>
    [Limit(180)]
    public static Task<(bool Ok, string Note)> AWholeJobWhileTheOwnerNeverStops(string outDir) => Two(outDir, Page, "Press me", async (page, theirs, t) =>
    {
        using var keys = await Hooked.StartAsync();
        var bounds = ScreenNative.Bounds(theirs);
        (double Ms, int Trips, double Longest, double Drag) away;
        async Task Job(string want, Func<ScreenState, Step> plan)
        {
            // As Claude would: what was not done because the owner was busy is tried once more.
            for (var n = 0; !await t.Try(want, plan) && n < 7; n++) await Task.Delay(700);
            t.Is(ScreenInputChecks.TitleOf(page).Contains(want, StringComparison.Ordinal), want);
        }
        async Task<double> All(string city, bool news, string size, string find, string letter, Func<double>? mark = null)
        {
            await Job("press.", s => new Step.Click(At(s, "Press me"), "Press me"));
            await Job($"city={city}.", s => new Step.Type(At(s, "City"), city));
            await Job($"news={(news ? "true" : "false")}.", s => new Step.Check(At(s, "News"), "News", news));
            await Job($"size={size}.", s => new Step.Pick(At(s, "Size"), size, "Size"));
            await Job("twice.", s => new Step.Click(At(s, "Twice"), "Twice", ClickKind.Double));
            await Job("ctrl.", s => new Step.Click(At(s, "With a key"), "With a key", Held: HeldKey.Ctrl));
            await Job($"sent={find}.", s => new Step.Type(At(s, "Search"), find + "\n"));
            await Job($"{letter}.", s => new Step.Type(At(s, "Letter"), letter));
            mark?.Invoke();
            await Job("dropped.", s => new Step.Drag(At(s, "Pull me"), At(s, "Drop it here")));
            var drag = mark?.Invoke() ?? 0;
            await Job("scrolled.", _ => new Step.Scroll(5));
            // Back to the top, where the buttons are, without a turn of the wheel.
            await t.Do("scrolled.", _ => new Step.Scroll(-5, ToEnd: true));
            return drag;
        }
        // The same job with nobody there says what the page should get.
        t.Say("ALONE");
        await All("Bonn", true, "Large", "Quito", "Dear Bob, ");
        await t.Do("counted ", s => new Step.Click(At(s, "Count"), "Count"));
        var alone = PageCount(page);
        t.Say("WITH THE OWNER");
        await using (var owner = new Busy(theirs, bounds))
        {
            using var places = new Places(owner);
            await Task.Delay(500);
            var drag = await All("Oslo", false, "Small", "Lima", "and Ana, from Cue", places.Mark);
            away = places.Sum() with { Drag = drag };
            await owner.StopAsync();
            await Task.Delay(1200);
            var said = ScreenInputChecks.TitleOf(theirs);
            t.Is(said == $"{OwnersTitle}: {owner.Clicks} clicks, wheel, {owner.Text}", $"the owner clicked {owner.Clicks} times, {owner.Blind} more while Cue had the pointer, and typed {owner.Text.Length} letters, and their window has: {said}");
        }
        await t.Do("counted ", s => new Step.Click(At(s, "Count"), "Count"));
        var its = PageCount(page);
        t.Is(alone.Clicks > 0 && its == (2 * alone.Clicks, 2 * alone.Turns, 0), $"the page got {its.Clicks - alone.Clicks} clicks and {its.Turns - alone.Turns} turns of the wheel, and with nobody there {alone.Clicks} and {alone.Turns}; {its.Letters} letters of the owner's");
        t.Is(keys.Took == 0, $"counted {keys.Took} times as taking over");
        t.Say($"the pointer was anywhere the owner had not put it {away.Trips} times, {away.Ms:0} ms in all, {away.Longest:0} ms the longest; {away.Drag:0} ms of it for the drag");
        t.Is(away.Ms - away.Drag < 60, "but for the drag it was never seen away");
    });

    /// <summary>With a job in it a window settles as fast as without one, also when some little window of the owner's lies over its corner.</summary>
    [Limit(60)]
    public static Task<(bool Ok, string Note)> AJobSettlesAsFast(string outDir) => ScreenInputChecks.WithNotepad(outDir, "", async (hwnd, _) =>
    {
        async Task<double> Middle()
        {
            var all = new List<double>();
            for (var n = 0; n < 7; n++)
            {
                var state = await Eyes.LookAsync(false, default);
                // Long enough to be seen as a change: a few letters are no more than a cursor that blinks, and then settling waits for something to happen.
                await Hands.DoAsync(new Step.Type(null, $"row {n} of a list that goes on for some time\n"), state, null, default);
                var clock = Stopwatch.StartNew();
                await Eyes.SettleAsync(false, TimeSpan.FromSeconds(1.5), default);
                all.Add(clock.Elapsed.TotalMilliseconds);
            }
            return all.Order().ElementAt(3);
        }
        var free = await Middle();
        Workplace.Stay(hwnd);
        double job;
        try { job = await Middle(); } finally { Workplace.Stay(0); }
        var over = AppWindow.Over(hwnd, ScreenNative.Bounds(hwnd));
        return (job < free + 120, $"a row is typed and has settled and been read after {free:0} ms, and with a job after {job:0} ms; {over.Count} windows lie over it");
    });

    /// <summary>A click or a key in another window stops nothing, in Cue's window it does, and Escape does everywhere.</summary>
    [Limit(90)]
    public static Task<(bool Ok, string Note)> OnlyInCuesWindowTheOwnerTakesOver(string outDir) => Two(outDir, Page, "Press me", async (page, theirs, t) =>
    {
        using var keys = await Hooked.StartAsync();
        var home = Sender.Pointer;
        async Task Click(nint hwnd) { var b = ScreenNative.Bounds(hwnd); Rig.Click((int)b.MidX, (int)b.Bottom - 60); await Task.Delay(300); }
        await Click(theirs);
        await Rig.TypeAsync("mine");
        await Task.Delay(300);
        t.Is(keys.Took == 0 && keys.Escaped == 0, $"a click and four letters in another window: {keys.Took} times taken over");
        await Rig.PressAsync(20, 0x1B);
        await Task.Delay(200);
        t.Is(keys is { Took: 0, Escaped: 1 }, $"Escape there: {keys.Escaped} time it stops");
        await Click(page);
        t.Is(keys.Took >= 1, $"a click in Cue's window: {keys.Took} time taken over");
        var before = keys.Took;
        await Rig.TypeAsync("x");
        await Task.Delay(200);
        t.Is(keys.Took > before, "and so does a letter there");
        _ = SetCursorPos(home.X, home.Y);
    });

    /// <summary>
    /// Programs that take no click as a message. In front, the pointer goes there and back in one packet, and the click is a real one. Behind the owner's
    /// window a button is used without it, and a field that was typed into loses the keyboard before anything is saved.
    /// </summary>
    [Limit(120)]
    public static Task<(bool Ok, string Note)> AProgramThatTakesNoMessages(string outDir) => ScreenInputChecks.WithScript(outDir, "Cue wpf window", Wpf, async wpf =>
    {
        var t = new Told(wpf);
        double[] away;
        using (var watch = new Eye(wpf))
        {
            await t.Do("press 1.", s => new Step.Click(At(s, "Press"), "Press"));
            await t.Do("twice.", s => new Step.Click(At(s, "Twice"), "Twice", ClickKind.Double));
            await t.Do("scrolled.", _ => new Step.Scroll(3));
            // A click each and none for scrolling. 60 ms would be some pictures of the screen.
            away = watch.Trips;
            t.Is(watch.Back && away.Length <= 2 && away.All(a => a < 60), $"in front: the pointer was away {away.Length} times, {string.Join(", ", away.Select(a => $"{a:0.0}"))} ms, and is {(watch.Back ? "" : "NOT ")}back");
            var list = ScreenNative.Bounds(wpf);
            var place = ((int)list.MidX, (int)(list.Y + 0.6 * list.H));
            await t.Do("press 2.", s => new Step.Click(At(s, "Press"), "Press"));
            Sender.Wheel(place.Item1, place.Item2, 3);
            t.Is(await Rig.UntilAsync(() => ScreenInputChecks.TitleOf(wpf).Contains("scrolled.", StringComparison.Ordinal), 2) && watch.Back, $"a real turn of the wheel took {watch.Trips[^1]:0.0} ms");
        }
        return await ScreenInputChecks.WithScript(outDir, OwnersTitle, Owners, async theirs =>
        {
            Workplace.Stay(wpf);
            try
            {
                using (var watch = new Eye(theirs))
                {
                    await t.Do("press 3.", s => new Step.Click(At(s, "Press"), "Press"));
                    t.Is(watch.PointerAway == 0 && watch.FrontAway == 0, $"behind: the button needed the pointer for {watch.PointerAway:0.0} ms and the front for {watch.FrontAway:0} ms");
                }
                using (var watch = new Eye(theirs))
                {
                    await t.Do(null, s => new Step.Type(At(s, "Name"), "Zoe"));
                    // The program takes the name over when the keyboard leaves the field.
                    await t.Do("saved=Zoe.", s => new Step.Click(At(s, "Save"), "Save"));
                    t.Is(ScreenNative.GetForegroundWindow() == theirs && watch.Back, $"typing and saving: the front was away for {watch.FrontAway:0} ms, the pointer for {watch.PointerAway:0.0} ms, both are back");
                }
            }
            finally { Workplace.Stay(0); }
            return (t.Ok, t.Notes);
        });
    });

    // ---- the pieces ------------------------------------------------------------------------------------------------

    /// <summary>
    /// What the page counted: every click, every notch of the wheel, and the letter keys of a keyboard, which Cue never presses alone. Notches and not events:
    /// a browser makes one event of two notches when it is busy, and not every time.
    /// </summary>
    private static (int Clicks, int Turns, int Letters) PageCount(nint page)
    {
        var all = ScreenInputChecks.TitleOf(page).Split("counted ")[^1].Split('.')[0].Split(' ').Select(w => int.TryParse(w, out var n) ? n : -1).ToList();
        return all.Count == 3 ? (all[0], all[1], all[2]) : (-1, -1, -1);
    }

    /// <summary>The owner's hands: untagged input, as from a mouse and a keyboard. Only ever in their own window.</summary>
    private sealed class Busy : IAsyncDisposable
    {
        private readonly nint hwnd;
        private readonly CancellationTokenSource stop = new();
        private readonly Task mouse, hands;
        private readonly System.Text.StringBuilder typed = new();
        public readonly System.Collections.Concurrent.ConcurrentQueue<(long At, int X, int Y)> Path = new();
        /// <summary>Those that their window has to get, and those made while Cue had the pointer: they are for nobody.</summary>
        public int Clicks { get; private set; }
        public int Blind { get; private set; }
        private static bool Lent => Owner.Pointer.Lent;
        private (int X, int Y) at;

        private static nint Under(int x, int y) => ScreenNative.WindowFromPoint(new() { X = x, Y = y });

        /// <summary>Right before a press or a turn: the place this hand is at shows its own window, and the pointer, which Cue may have just now, is over a window of the check.</summary>
        private void Aimed()
        {
            (int X, int Y) place;
            lock (Path) place = at;
            Fence.At(place.X, place.Y);
            if (ScreenNative.GetAncestor(Under(place.X, place.Y), ScreenNative.GA_ROOT) != hwnd) throw new FenceException("another window of the check lies over the owner's");
            Fence.Pointer();
        }
        public string Text => typed.ToString();

        public Busy(nint hwnd, Box window)
        {
            this.hwnd = hwnd;
            var clock = Stopwatch.StartNew();
            mouse = Worker.Run("Cue check owner", () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    // Round and round in the lower half of their window, about as fast as a hand.
                    var a = clock.Elapsed.TotalSeconds * 2.4;
                    int x = (int)(window.MidX + 0.3 * window.W * Math.Sin(a)), y = (int)(window.Y + 0.72 * window.H + 0.16 * window.H * Math.Sin(2 * a));
                    // Their window has to be what lies there, or there is nothing for this hand to do any more.
                    if (Fence.Broken is not null || ScreenNative.GetAncestor(ScreenNative.WindowFromPoint(new() { X = x, Y = y }), ScreenNative.GA_ROOT) is var under && under != hwnd) { Fence.Ask(Under(x, y), "the pretended owner"); Thread.Sleep(7); continue; }
                    Path.Enqueue((Stopwatch.GetTimestamp(), x, y));
                    lock (Path) at = (x, y);
                    Send(Mouse(x, y, 0x8001 | 0x4000));
                    Thread.Sleep(7);
                }
                return true;
            });
            hands = Task.Run(async () =>
            {
                string[] words = ["today ", "we ", "sail ", "over ", "to ", "the ", "island ", "again "];
                for (var n = 0; !stop.IsCancellationRequested; n++)
                {
                    foreach (var c in words[n % words.Length]) { await Rig.TypeAsync(c.ToString()); typed.Append(c); }
                    if (n % 2 == 0) { Aimed(); var lent = Lent; Send(Mouse(0, 0, 2), Mouse(0, 0, 4)); if (lent) Blind++; else Clicks++; }
                    await Task.Delay(120);
                    Aimed();
                    Send(Mouse(0, 0, 0x800, -120));
                    // They think for a moment.
                    await Task.Delay(n % 3 == 2 ? 1500 : 250);
                }
            });
        }

        public async Task StopAsync() { await stop.CancelAsync(); await Task.WhenAll(mouse, hands); }
        public async ValueTask DisposeAsync() { await StopAsync(); stop.Dispose(); }

        private static Win32.INPUT Mouse(int x, int y, uint flags, int data = 0)
        {
            var all = ScreenNative.VirtualDesktop;
            return new() { U = new Win32.INPUTUNION { Mouse = new Win32.MOUSEINPUT { Dx = (int)Math.Round((x - all.X + 0.25) * 65536 / all.W), Dy = (int)Math.Round((y - all.Y + 0.25) * 65536 / all.H), MouseData = unchecked((uint)data), Flags = flags } } };
        }

        private static void Send(params Win32.INPUT[] all) => Win32.SendInput((uint)all.Length, all, Marshal.SizeOf<Win32.INPUT>());
    }

    /// <summary>Where the pointer was, some thousand times a second, against where the owner had put it.</summary>
    private sealed class Places : IDisposable
    {
        private readonly Busy owner;
        private readonly Thread thread;
        private readonly List<(long At, int X, int Y)> seen = [];
        private volatile bool stop;
        private double told;

        public Places(Busy owner)
        {
            this.owner = owner;
            thread = new Thread(() =>
            {
                ScreenNative.UsePhysicalPixels();
                while (!stop)
                {
                    var (x, y) = Sender.Pointer;
                    lock (seen) seen.Add((Stopwatch.GetTimestamp(), x, y));
                    Thread.SpinWait(3000);
                }
            }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }

        /// <summary>Milliseconds since the last mark that it was away.</summary>
        public double Mark() { var now = Sum().Ms; var since = now - told; told = now; return since; }

        public (double Ms, int Trips, double Longest, double Drag) Sum()
        {
            var path = owner.Path.ToArray();
            List<(long At, int X, int Y)> all;
            lock (seen) all = [.. seen];
            var (ms, trips, longest, at, since) = (0.0, 0, 0.0, 0, 0L);
            foreach (var (time, x, y) in all)
            {
                while (at + 1 < path.Length && path[at + 1].At <= time) at++;
                // Windows shows a move a moment after it was sent, and the next one is sent from another thread: the last ten places are all theirs.
                var theirs = false;
                for (var i = Math.Max(0, at - 9); i <= Math.Min(path.Length - 1, at + 2) && !theirs; i++) theirs = Math.Abs(path[i].X - x) <= 3 && Math.Abs(path[i].Y - y) <= 3;
                if (!theirs && since == 0) { since = time; trips++; }
                if (!theirs || since == 0) continue;
                var took = Stopwatch.GetElapsedTime(since, time).TotalMilliseconds;
                (ms, longest, since) = (ms + took, Math.Max(longest, took), 0);
            }
            return (ms, trips, longest, 0);
        }

        public void Dispose() { stop = true; thread.Join(); }
    }

    private const string OwnersTitle = "Cue owner window";

    /// <summary>A page of the check that a job stays in, and beside it the window that the owner works in, which is in front.</summary>
    private static Task<(bool Ok, string Note)> Two(string outDir, string html, string ready, Func<nint, nint, Told, Task> check) => ScreenInputChecks.WithEdge(outDir, (page, _) =>
        ScreenInputChecks.WithScript(outDir, OwnersTitle, Owners, async theirs =>
        {
            Workplace.Stay(page);
            var t = new Told(page);
            try { await check(page, theirs, t); }
            finally { Workplace.Stay(0); }
            return (t.Ok, t.Notes);
        }), html, ready, options: ["--window-size=620,600", "--window-position=10,10"]);

    private static int At(ScreenState s, string label) => (s.Controls.FirstOrDefault(c => c.Label == label) ?? s.Controls.FirstOrDefault(c => c.Label.StartsWith(label, StringComparison.Ordinal)))?.N ?? 999;

    /// <summary>What was found, step by step.</summary>
    private sealed class Told(nint hwnd)
    {
        private readonly List<string> notes = [];
        public bool Ok { get; private set; } = true;
        public string Notes => string.Join("; ", notes);
        public void Say(string what) => notes.Add(what);
        public void Is(bool ok, string what) { Ok &= ok; notes.Add(ok ? what : "WRONG: " + what); }

        /// <summary>One try, and what came of it is noted only when it was not done.</summary>
        public async Task<bool> Try(string want, Func<ScreenState, Step> plan)
        {
            var state = await Eyes.LookAsync(false, default);
            var result = await Hands.DoAsync(plan(state), state, null, default);
            var good = result.Ok && await Rig.UntilAsync(() => ScreenInputChecks.TitleOf(hwnd).Contains(want, StringComparison.Ordinal), 3);
            if (!good) notes.Add($"(once more: {result.Fact}, {state.App}, title \"{ScreenInputChecks.TitleOf(hwnd)}\")");
            await Eyes.SettleAsync(false, TimeSpan.FromSeconds(1), default);
            return good;
        }

        /// <param name="want">What the window says in its title then.</param>
        public async Task Do(string? want, Func<ScreenState, Step> plan)
        {
            var state = await Eyes.LookAsync(false, default);
            var clock = Stopwatch.StartNew();
            var result = await Hands.DoAsync(plan(state), state, null, default);
            var ms = clock.ElapsedMilliseconds;
            var good = result.Ok && (want is null || await Rig.UntilAsync(() => ScreenInputChecks.TitleOf(hwnd).Contains(want, StringComparison.Ordinal), 4));
            Is(good, $"{result.Fact} in {ms} ms{(good ? "" : $", title \"{ScreenInputChecks.TitleOf(hwnd)}\", saw {state.Controls.Count} controls of {state.App}")}");
            await Eyes.SettleAsync(false, TimeSpan.FromSeconds(1), default);
        }
    }

    /// <summary>Looks at the pointer and at the front all the time, on a thread of its own.</summary>
    private sealed class Eye : IDisposable
    {
        private readonly Thread thread;
        private readonly List<double> trips = [];
        private volatile bool stop;
        private double front;
        private volatile bool back = true;

        /// <summary>Milliseconds of each time that the pointer was not where the owner had it.</summary>
        public double[] Trips { get { lock (trips) return [.. trips]; } }
        public double PointerAway => Trips.Sum();
        public double FrontAway => Volatile.Read(ref front);
        public bool Back => back;

        public Eye(nint home)
        {
            var at = Sender.Pointer;
            thread = new Thread(() =>
            {
                ScreenNative.UsePhysicalPixels();
                long left = 0, last = Stopwatch.GetTimestamp();
                while (!stop)
                {
                    var now = Sender.Pointer;
                    var time = Stopwatch.GetTimestamp();
                    var away = Math.Abs(now.X - at.X) > 2 || Math.Abs(now.Y - at.Y) > 2;
                    if (away && left == 0) left = time;
                    else if (!away && left != 0) { lock (trips) trips.Add(Stopwatch.GetElapsedTime(left, time).TotalMilliseconds); left = 0; }
                    back = !away;
                    if (ScreenNative.GetForegroundWindow() is var f && f != 0 && f != home) Volatile.Write(ref front, front + Stopwatch.GetElapsedTime(last, time).TotalMilliseconds);
                    last = time;
                    Thread.SpinWait(200);
                }
                if (left != 0) lock (trips) trips.Add(Stopwatch.GetElapsedTime(left).TotalMilliseconds);
            }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }

        public void Dispose() { stop = true; thread.Join(); }
    }

    /// <summary>The real key and mouse hook, as while Cue acts.</summary>
    private sealed class Hooked : IDisposable
    {
        private readonly System.Windows.Threading.Dispatcher ui;
        private readonly Keys keys;
        private int took, escaped;
        public int Took => Volatile.Read(ref took);
        public int Escaped => Volatile.Read(ref escaped);

        private Hooked(System.Windows.Threading.Dispatcher ui)
        {
            this.ui = ui;
            // Paused, so that no key of the check begins to talk to anybody. Everything else works as ever.
            keys = new Keys(ui, () => new Settings(), () => true) { Acting = true };
            keys.TookOver += () => Interlocked.Increment(ref took);
            keys.Escape += () => Interlocked.Increment(ref escaped);
        }

        public static async Task<Hooked> StartAsync()
        {
            var ready = new TaskCompletionSource<System.Windows.Threading.Dispatcher>();
            var thread = new Thread(() => { ready.SetResult(System.Windows.Threading.Dispatcher.CurrentDispatcher); System.Windows.Threading.Dispatcher.Run(); }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            var hooked = new Hooked(await ready.Task);
            await Task.Delay(300);
            return hooked;
        }

        public void Dispose() { keys.Dispose(); ui.InvokeShutdown(); }
    }

    /// <summary>Pixels of the page's pink box, and of the green that only the owner's window has.</summary>
    private static (int Pink, int Green) Colours(Picture picture)
    {
        using var bitmap = new System.Drawing.Bitmap(new MemoryStream(picture.Jpeg));
        int pink = 0, green = 0;
        for (var y = 0; y < bitmap.Height; y += 2)
            for (var x = 0; x < bitmap.Width; x += 2)
                switch (bitmap.GetPixel(x, y)) { case { R: > 220, G: < 60, B: > 220 }: pink++; break; case { R: < 60, G: > 180, B: < 60 }: green++; break; }
        return (pink, green);
    }

    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);

    private const string Owners = """
        Add-Type -AssemblyName System.Windows.Forms, System.Drawing
        $f = New-Object System.Windows.Forms.Form; $f.Text = 'Cue owner window'; $f.StartPosition = 'Manual'; $f.Left = 640; $f.Top = 10; $f.Width = 370; $f.Height = 420; $f.BackColor = [System.Drawing.Color]::Lime
        $t = New-Object System.Windows.Forms.TextBox; $t.Multiline = $true; $t.Left = 20; $t.Top = 20; $t.Width = 300; $t.Height = 160
        $script:clicks = 0; $script:wheel = ''
        $says = { $f.Text = "Cue owner window: $(if ($script:clicks) { "$($script:clicks) clicks, $($script:wheel)" })$($t.Text)" }
        $t.Add_TextChanged($says); $f.Add_MouseClick({ $script:clicks++; & $says }); $f.Add_MouseWheel({ $script:wheel = 'wheel, '; & $says })
        $f.Controls.Add($t); $f.Add_Shown({ [void]$t.Focus() }); [System.Windows.Forms.Application]::Run($f)
        """;

    private const string Wpf = """
        Add-Type -AssemblyName PresentationFramework
        $w = [Windows.Markup.XamlReader]::Parse('<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Title="Cue wpf window" WindowStartupLocation="Manual" Left="10" Top="10" Width="600" Height="560"><StackPanel Margin="20">
          <Button Name="press" Margin="6" Padding="8">Press</Button><Button Name="twice" Margin="6" Padding="8">Twice</Button>
          <TextBox Name="name" AutomationProperties.Name="Name" Margin="6"/><Button Name="save" Margin="6" Padding="8">Save</Button>
          <ListBox Name="list" Height="160" Margin="6"/></StackPanel></Window>')
        $press = $w.FindName('press'); $twice = $w.FindName('twice'); $name = $w.FindName('name'); $save = $w.FindName('save'); $list = $w.FindName('list')
        1..200 | ForEach-Object { [void]$list.Items.Add("Item $_") }
        $script:n = 0; $script:kept = ''
        $press.Add_Click({ $script:n++; $w.Title = "Cue wpf window: press $($script:n)." })
        $twice.Add_MouseDoubleClick({ $w.Title = "Cue wpf window: twice." })
        $name.Add_LostFocus({ $script:kept = $name.Text })
        $save.Add_Click({ $w.Title = "Cue wpf window: saved=$($script:kept)." })
        $list.AddHandler([System.Windows.Controls.ScrollViewer]::ScrollChangedEvent, [System.Windows.Controls.ScrollChangedEventHandler]{ if ($_.VerticalChange -ne 0) { $w.Title = "Cue wpf window: scrolled." } })
        [void]$w.ShowDialog()
        """;

    private const string Page = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>Cue test page</title><style>body{font:16px "Segoe UI",sans-serif;margin:12px} button{padding:6px;margin:3px} #pink{width:120px;height:40px;background:#f0f} #tall{height:2400px}</style></head><body>
        <button onclick="log('press.')">Press me</button><button ondblclick="log('twice.')">Twice</button><button onclick="log(event.ctrlKey?'ctrl.':event.shiftKey?'shift.':'no key.')">With a key</button><button oncontextmenu="event.preventDefault();log('menu.')">Right</button><button onclick="log('counted '+clicks+' '+turns+' '+letters+'.')">Count</button>
        <p><label>City <input value="Bern" onchange="log('city='+this.value+'.')"></label> <label><input type="checkbox" onchange="log('news='+this.checked+'.')">News</label></p>
        <p><label>Size <select onchange="log('size='+this.value+'.')"><option>Medium<option>Small<option>Large</select></label></p>
        <form onsubmit="event.preventDefault();log('sent='+q.value+'.')"><label>Search <input id="q"></label></form>
        <p><label>Letter <textarea id="letter" rows="2" cols="40" onfocus="log('cursor.')" oninput="log('letter='+this.value+'.')"></textarea></label></p>
        <button draggable="true" ondragstart="event.dataTransfer.setData('text/plain','x')">Pull me</button><button ondragover="event.preventDefault()" ondrop="event.preventDefault();log('dropped.')">Drop it here</button>
        <div id="pink"></div><div id="tall"></div>
        <script>const log=s=>document.title='Cue test page: '+s;let was=0,clicks=0,turns=0,letters=0;addEventListener('click',()=>clicks++,true);addEventListener('wheel',e=>turns+=Math.round(Math.abs(e.wheelDeltaY)/120),true);
        addEventListener('keydown',e=>{if(e.code.startsWith('Key')&&!e.ctrlKey)letters++},true);
        onscroll=()=>{if(Math.abs(scrollY-was)>40){was=scrollY;log('scrolled.')}};</script></body></html>
        """;
}
