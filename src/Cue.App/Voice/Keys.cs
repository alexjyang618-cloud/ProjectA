// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Cue.App.Input;
using Cue.App.Screen;
using Cue.Core;
using Cue.Core.Session;
using Cue.Core.Voice;
using Microsoft.Win32;
using static Cue.App.Voice.Win32;
using System.Runtime.CompilerServices;

namespace Cue.App.Voice;

/// <summary>
/// The owner's keys, anywhere in Windows: a low-level hook on its own high-priority thread with its own message loop, so a
/// busy Cue never delays typing. What a key means is decided by <see cref="KeyWatch"/>; events go to the UI thread.
/// The mouse hook is only there while a talk key is held or Cue acts, so it costs nothing the rest of the time.
/// From the type key until the typing box has the keyboard, the owner's keys wait here (see <see cref="KeyWait"/>). They also wait while Cue has
/// borrowed the front from the window they are typing in, and while it has the pointer for a drag their mouse does nothing (<see cref="Owner"/>).
/// Windows drops a hook that once answered too slowly, without a word: a timer notices and puts it back.
/// </summary>
public sealed class Keys : IKeys, IDisposable
{
    private const uint WM_RELOAD = WM_APP + 1, WM_SETTLE = WM_APP + 2, WM_RECORD = WM_APP + 3, WM_LOCKED = WM_APP + 4, WM_RENEW = WM_APP + 5, WM_PASS = WM_APP + 6, WM_REPAID = WM_APP + 7;
    private const int HoldTimer = 100, IdleTimer = 1000;

    private readonly Dispatcher ui;
    private readonly Func<Settings> settings;
    private readonly Func<bool>? off;
    private readonly Thread thread;
    private readonly ManualResetEventSlim started = new();
    private volatile uint threadId;
    private volatile bool acting, guiding, disposed;

    // Only the hook thread touches these.
    private readonly KeyWatch watch;
    private readonly KeyWait wait = new();
    private readonly List<KeySignal> signals = [];
    private nint keyboard, mouse;
    private Touch touch;        // the last thing the owner pressed, for whoever waits for it
    // Kept in fields: the garbage collector must not free a callback that Windows still calls.
    private readonly HookProc keyProc, mouseProc;
    private nuint timer;
    private int timerMs;
    private uint lastSeen = (uint)Environment.TickCount;
    private long lastInstall;
    private POINT cursor;
    private readonly Dictionary<int, KeySpec> hotkeys = [];
    private long lastKeyAt;
    private long actedAt = long.MinValue / 2;       // the owner's last click, or shortcut that may lead to another window
    private int holdAsked, loanAsked;
    private bool lent;          // the keys wait because Cue has the front, and not for the typing box
    private nint lentBy;        // the window they were typed for, and the only one they may go to
    private volatile bool boxed;
    private const int ActedMs = 2000;

    private readonly Lock recordGate = new();
    private TaskCompletionSource<string?>? recording;

    public event Action? TalkDown;
    public event Action? TalkUp;
    public event Action? TalkTapped;
    public event Action? TalkAborted;
    public event Action? TypeBox;
    public event Action? Escape;
    public event Action? TookOver;
    public event Action<Touch>? Touched;
    public event Action? DictateDown;
    public event Action? DictateUp;
    public event Action? DictateTapped;
    public event Action? DictateAborted;
    /// <summary>The keys stopped working or work again: see <see cref="Problem"/>. On the UI thread.</summary>
    public event Action? HealthChanged;

    /// <summary>Null while the keys work, else a sentence for the owner.</summary>
    public string? Problem { get; private set; }

    private sealed record Sign(int Left, int Top, int Right, int Bottom)
    {
        public bool Has(POINT p) => p.X >= Left && p.X < Right && p.Y >= Top && p.Y < Bottom;
    }

    private volatile Sign? stop;
    private int owed;           // the press on the sign was kept from the app below, so this release is too: a message, or 0
    private bool refused;       // Windows gave no mouse hook: said once
    private Sign? spent;        // where that was, and when: the second half of a double click must not go through either
    private long spentAt = long.MinValue / 2;
    private const int DoubleClickMs = 500;

    /// <summary>
    /// Where the overlay shows its stop button, in screen pixels; an empty place: nowhere. The overlay lets every click through while
    /// Cue works, so that Cue's own ones land on the app below. The owner's click on this place counts as Esc, and the app below never gets it.
    /// </summary>
    public void StopAt(int left, int top, int right, int bottom)
    {
        var sign = right > left && bottom > top ? new Sign(left, top, right, bottom) : null;
        if (sign == stop) return;
        var turned = sign is null != stop is null;
        stop = sign;
        if (turned) Send(WM_SETTLE);
    }

    public bool Acting
    {
        get => acting;
        set
        {
            if (acting == value) return;
            acting = value;
            Send(WM_SETTLE);
        }
    }

    public bool Guiding
    {
        get => guiding;
        set
        {
            if (guiding == value) return;
            guiding = value;
            Send(WM_SETTLE);
        }
    }

    /// <param name="off">True while the talk and type keys must do nothing. Call <see cref="Reload"/> when it changes.</param>
    public Keys(Dispatcher ui, Func<Settings> settings, Func<bool>? off = null)
    {
        (this.ui, this.settings, this.off) = (ui, settings, off);
        (keyProc, mouseProc) = (OnKey, OnMouse);
        watch = new KeyWatch(vk => (GetAsyncKeyState((int)vk) & 0x8000) != 0);
        Owner.HoldKeys = home => { Volatile.Write(ref lentBy, home); Volatile.Write(ref loanAsked, 1); Send(WM_SETTLE); };
        Owner.PassKeys = () => Send(WM_REPAID);
        thread = new Thread(Loop) { IsBackground = true, Name = "Cue keys", Priority = ThreadPriority.Highest };
        thread.Start();
        started.Wait(2000);
        try
        {
            SystemEvents.SessionSwitch += OnSession;
            SystemEvents.PowerModeChanged += OnPower;
        }
        catch (Exception e) when (e is InvalidOperationException or ExternalException) { Log.Error("keys", e); }
    }

    /// <summary>The settings changed: uses the new keys at once.</summary>
    public void Reload() => Send(WM_RELOAD);

    /// <summary>
    /// The typing box has the keyboard now, or it was put away, or it will not come. What the owner typed since the type key was
    /// kept from the app below and goes on now, to whatever is in front.
    /// </summary>
    public void PassOn() => Send(WM_PASS);

    /// <summary>
    /// The typing box lost the keyboard to a window that came to the front by itself, and takes it back. Until <see cref="PassOn"/>
    /// the owner's keys wait, from the very next one.
    /// </summary>
    public void Hold() { Volatile.Write(ref holdAsked, 1); Send(WM_SETTLE); }

    /// <summary>The typing box is open. Then the mouse is watched too, so that a click on another window is known as the owner's.</summary>
    public bool Boxed
    {
        get => boxed;
        set { if (boxed == value) return; boxed = value; Send(WM_SETTLE); }
    }

    /// <summary>
    /// The owner has just clicked, or pressed a shortcut that may lead to another window (Alt+Tab, the Windows key, Ctrl+Shift+Esc).
    /// A window that comes to the front then is their doing. From any thread.
    /// </summary>
    public bool OwnerActed => Environment.TickCount64 - Volatile.Read(ref actedAt) < ActedMs;

    /// <summary>
    /// Waits for the owner to press the key they want and gives its name for the settings ("rightctrl", "ctrl+win",
    /// "ctrl+alt+space"). Null when they press Escape or 'ct' is cancelled. Nothing they press meanwhile has any effect.
    /// </summary>
    public Task<string?> RecordAsync(CancellationToken ct)
    {
        TaskCompletionSource<string?> mine = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (recordGate)
        {
            recording?.TrySetResult(null);
            recording = mine;
        }
        Send(WM_RECORD, 1);
        ct.Register(() => { if (mine.TrySetResult(null)) Send(WM_RECORD, 0); });
        return mine.Task;
    }

    /// <summary>"Right Ctrl" for "rightctrl", for the settings window.</summary>
    public static string NameOf(string key) => KeySpec.Parse(key)?.Label ?? key;

    private void Send(uint message, nuint value = 0)
    {
        if (threadId is var id && id != 0) PostThreadMessageW(id, message, value, 0);
    }

    private void OnSession(object sender, SessionSwitchEventArgs e)
    {
        // Keys that go up on the lock screen are never seen here.
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect) Send(WM_LOCKED);
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect) Send(WM_RENEW);
    }

    private void OnPower(object sender, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) Send(WM_RENEW); }

    // ---- the hook thread ------------------------------------------------------------------------------------------

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Loop()
    {
        try
        {
            // Makes sure this thread has a message queue before anyone posts to it.
            PeekMessageW(out _, 0, 0, 0, 0);
            threadId = GetCurrentThreadId();
            Configure();
            Rehearse();
            Install();
            SetPace();
            started.Set();
            while (GetMessageW(out var msg, 0, 0, 0) > 0)
            {
                if (msg.Hwnd != 0) { DispatchMessageW(ref msg); continue; }
                switch (msg.Message)
                {
                    case WM_TIMER: Tick(); break;
                    case WM_RELOAD: Configure(); SendOn(wait.GiveUp(), false); break;
                    case WM_LOCKED: watch.Reset(signals); owed = 0; SendOn(wait.GiveUp(), false); break;
                    case WM_RENEW: watch.Reset(signals); owed = 0; SendOn(wait.GiveUp(), false); Install(); break;
                    case WM_PASS: SendOn(wait.Pass(), true); break;
                    // Not those that wait for the typing box.
                    case WM_REPAID: Volatile.Write(ref loanAsked, 0); if (lent) SendOn(wait.Pass(), true); break;
                    case WM_RECORD: watch.Record(msg.WParam != 0); break;
                    case WM_HOTKEY: OnHotkey((int)msg.WParam); break;
                    default: break;      // WM_SETTLE: only what is below
                }
                Settle();
            }
        }
        catch (Exception e)
        {
            Log.Error("keys", e);
            Problem = "The talk key stopped working. Quit Cue and open it again.";
            Tell(HealthChanged);
        }
        finally
        {
            started.Set();
            // Nothing of the owner's is lost with a Cue that closes.
            SendOn(wait.GiveUp(), false);
            if (timer != 0) KillTimer(0, timer);
            foreach (var id in hotkeys.Keys) UnregisterHotKey(0, id);
            if (keyboard != 0) UnhookWindowsHookEx(keyboard);
            if (mouse != 0) UnhookWindowsHookEx(mouse);
        }
    }

    private void Configure()
    {
        var s = settings();
        var asleep = off?.Invoke() == true;
        watch.Configure(s.TalkKeys, s.TypeKey, signals, asleep, s.DictateKeys);
        // While an administrator's window is in front, Windows keeps keys from the hook but still answers registered
        // hotkeys. So combinations work there too: as a tap, because nobody tells when they are let go. When the hook does
        // see the key it keeps it, and the hotkey stays silent.
        foreach (var id in hotkeys.Keys) UnregisterHotKey(0, id);
        hotkeys.Clear();
        if (asleep) return;
        // To a registered hotkey AltGr is Ctrl+Alt: "ł" and a quick space behind it would lose the space.
        const Mods ctrlAlt = Mods.Ctrl | Mods.Alt;
        var altGr = HasAltGr();
        foreach (var key in s.TalkKeys.Append(s.TypeKey).Select(KeySpec.Parse).OfType<KeySpec>().Where(k => k.Swallow && !k.Copilot).Distinct())
        {
            if (altGr && (key.Mods & ctrlAlt) == ctrlAlt) continue;
            uint mods = MOD_NOREPEAT | (key.Mods.HasFlag(Mods.Alt) ? 1u : 0) | (key.Mods.HasFlag(Mods.Ctrl) ? 2u : 0) | (key.Mods.HasFlag(Mods.Shift) ? 4u : 0) | (key.Mods.HasFlag(Mods.Win) ? 8u : 0);
            var id = hotkeys.Count + 1;
            if (RegisterHotKey(0, id, mods, key.Main)) hotkeys[id] = key;
        }
    }

    /// <summary>.NET compiles code when it first runs. Better on a pretend key now than on the owner's first one.</summary>
    private static void Rehearse()
    {
        var pretend = new KeyWatch(_ => false);
        var ignored = new List<KeySignal>();
        pretend.Configure(["rightctrl", "ctrl+win"], "ctrl+alt+space", ignored);
        foreach (var vk in new uint[] { 0xA3, 0xA2, 0x5B, 0x41, KeySpec.Escape })
        {
            pretend.Key(vk, 0, true, 0, true, ignored);
            pretend.Tick(200, ignored);
            pretend.Key(vk, 0, false, 400, true, ignored);
        }
        pretend.Mouse(false, 500, true, ignored);
        GetAsyncKeyState(0x41);
    }

    private void OnHotkey(int id)
    {
        if (!hotkeys.TryGetValue(id, out var key)) return;
        // The hook saw it as well: that one counts.
        if (Environment.TickCount64 - lastKeyAt < 300) return;
        if (KeySpec.Parse(settings().TypeKey) is { } type && type.Id == key.Id) signals.Add(KeySignal.TypeBox);
        else { signals.Add(KeySignal.TalkDown); signals.Add(KeySignal.TalkTapped); }
    }

    private void Install()
    {
        // The new hook first, then the old one goes, so no key slips through in between.
        var old = keyboard;
        keyboard = SetWindowsHookExW(WH_KEYBOARD_LL, keyProc, GetModuleHandleW(null), 0);
        var error = keyboard == 0 ? Marshal.GetLastWin32Error() : 0;
        if (old != 0) UnhookWindowsHookEx(old);
        lastSeen = (uint)Environment.TickCount;
        lastInstall = Environment.TickCount64;
        var problem = keyboard != 0 ? null : "The talk key does not work: Windows refused to pass on key presses. Quit Cue and open it again.";
        if (error != 0) Log.Info("keys", $"no keyboard hook, error {error}");
        if (problem == Problem) return;
        Problem = problem;
        Tell(HealthChanged);
    }

    /// <summary>
    /// After everything that can change what is held: the mouse hook on or off, the timer fast or slow, events out. Never
    /// from inside a hook, which has to answer at once.
    /// </summary>
    private void Settle()
    {
        Begin(Environment.TickCount64);
        var want = acting || guiding || boxed || watch.Holding || stop is not null || owed != 0 || Owner.Pointer.Lent || Environment.TickCount64 - spentAt < DoubleClickMs;
        if (want && mouse == 0)
        {
            mouse = SetWindowsHookExW(WH_MOUSE_LL, mouseProc, GetModuleHandleW(null), 0);
            if (mouse == 0 && !refused) Log.Info("keys", $"no mouse hook, error {Marshal.GetLastWin32Error()}");
            refused = mouse == 0;
        }
        else if (!want && mouse != 0) { UnhookWindowsHookEx(mouse); mouse = 0; }
        SetPace();
        Raise();
    }

    /// <summary>From the very next key on they wait, when somebody has asked for that.</summary>
    private void Begin(long now)
    {
        if (Volatile.Read(ref holdAsked) != 0 && Interlocked.Exchange(ref holdAsked, 0) != 0) { wait.Begin(now); lent = false; }
        if (Volatile.Read(ref loanAsked) != 0 && Interlocked.Exchange(ref loanAsked, 0) != 0) { wait.Begin(now, SideBySide.LoanMs); lent = true; }
    }

    /// <summary>The keys that waited for the typing box go on, as the owner's own. Not from inside a hook, and not from the hook's thread: each of them comes through the hook again.</summary>
    /// <param name="marked">A sign comes after the last one, so that the hook knows when they have all arrived.</param>
    private void SendOn(IReadOnlyList<KeyStroke> keys, bool marked)
    {
        if (keys.Count == 0) return;
        var only = lent ? Volatile.Read(ref lentBy) : 0;
        var all = new INPUT[keys.Count + (marked ? 1 : 0)];
        for (var i = 0; i < keys.Count; i++)
        {
            var flags = (keys[i].Down ? 0 : KEYEVENTF_KEYUP) | (keys[i].Extended ? KEYEVENTF_EXTENDEDKEY : 0);
            all[i] = new() { Type = 1, U = new INPUTUNION { Key = new KEYBDINPUT { Vk = (ushort)keys[i].Vk, Scan = (ushort)keys[i].Scan, Flags = flags, ExtraInfo = KeptInput } } };
        }
        // The key that belongs to nobody, going up: no program makes anything of it, should it ever get past the hook.
        if (marked) all[^1] = new() { Type = 1, U = new INPUTUNION { Key = new KEYBDINPUT { Vk = 0xE8, Flags = KEYEVENTF_KEYUP, ExtraInfo = KeptEnd } } };
        ThreadPool.UnsafeQueueUserWorkItem(static x =>
        {
            // Looked at right before. In any other window these would be somebody's shortcuts, or words in the wrong place: then they are lost, and that is the lesser harm.
            if (x.only != 0 && GetForegroundWindow() != x.only) { Log.Info("keys", $"{x.all.Length} keys of the owner were let go: their window was not in front any more"); if (!x.marked) return; x.all = [x.all[^1]]; }
            SendInput((uint)x.all.Length, x.all, Marshal.SizeOf<INPUT>());
        }, (all, only, marked), false);
    }

    private void SetPace()
    {
        var ms = watch.Holding || wait.On ? HoldTimer : IdleTimer;
        if (ms == timerMs) return;
        if (timer != 0) KillTimer(0, timer);
        timer = SetTimer(0, 0, (uint)ms, 0);
        timerMs = ms;
    }

    private void Tick()
    {
        var now = Environment.TickCount64;
        watch.Tick(now, signals);
        SendOn(wait.Tick(now), false);
        if (watch.Holding) return;
        // Input that Windows counted but the hook never saw, while the mouse stood still: probably a key, so the hook is gone.
        var info = new LASTINPUTINFO { Size = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        GetCursorPos(out var at);
        var moved = at.X != cursor.X || at.Y != cursor.Y;
        cursor = at;
        Screen.PointerWatch.See(at.X, at.Y);
        if (moved) { lastSeen = (uint)Environment.TickCount; }
        else if (GetLastInputInfo(ref info) && unchecked((int)(info.Time - lastSeen)) > 1500 && now - lastInstall > 10_000) Install();
        // And without any sign every ten minutes: it takes no time, and a hook that is gone means a dead talk key.
        if (keyboard == 0 && now - lastInstall > 5000 || now - lastInstall > 600_000) Install();
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private unsafe nint OnKey(int code, nint wParam, nint lParam)
    {
        lastSeen = (uint)Environment.TickCount;
        if (code != 0) return CallNextHookEx(keyboard, code, wParam, lParam);
        var k = (KBDLLHOOKSTRUCT*)lParam;
        // Cue's own typing. Keys that other programs send (PowerToys, AutoHotkey, a screen keyboard) are the owner's.
        if (k->ExtraInfo == OwnInput)
        {
            if ((int)wParam is not (WM_KEYDOWN or WM_SYSKEYDOWN)) watch.Lifted(k->VkCode);
            return CallNextHookEx(keyboard, code, wParam, lParam);
        }
        // The owner's keys that waited for the typing box, on their way to it now. The watch has seen them when they were pressed.
        if (k->ExtraInfo == KeptInput) return CallNextHookEx(keyboard, code, wParam, lParam);
        if (k->ExtraInfo == KeptEnd)
        {
            // The last of them is through. What was typed meanwhile follows; with nothing more, the timer may go slow again.
            Send(wait.Arrived() ? WM_PASS : WM_SETTLE);
            return 1;
        }
        var keep = false;
        try
        {
            var now = lastKeyAt = Environment.TickCount64;
            var down = (int)wParam is WM_KEYDOWN or WM_SYSKEYDOWN;
            Begin(now);
            var front = GetForegroundWindow();
            // An app that Cue has opened came to the front over the window that the owner is typing in. They get it back in a moment, and what they type until then.
            if (down && !wait.On && Workplace.Home is not 0 and var home && front != home && Workplace.Has(front)) { wait.Begin(now, SideBySide.LoanMs); lent = true; Volatile.Write(ref lentBy, home); }
            // The window Cue works in came forward by itself, and nobody has said so yet. This key was meant for the window before.
            else if (down && !wait.On && Workplace.Slipped(front) is not 0 and var theirs)
            {
                wait.Begin(now, SideBySide.LoanMs); lent = true; Volatile.Write(ref lentBy, theirs);
                ThreadPool.UnsafeQueueUserWorkItem(static f => Workplace.Came(f), front, false);
            }
            var borrowed = wait.On && lent;
            // In any other window than Cue's they can type, and Win and Alt+Tab only lead to one.
            var away = !guiding && (borrowed || Workplace.On && !Workplace.Has(front) || Leaves(k->VkCode));
            // Typing into Cue's own box or settings is not a takeover, nor are the keys that wait for the box.
            keep = watch.Key(k->VkCode, k->ScanCode, down, now, (acting || guiding) && (!wait.On || borrowed) && Pid(front) != Environment.ProcessId, signals, away);
            if (down) Owner.Pressed(Leads(k->VkCode) || k->VkCode == 0x0D && away, chooses: Leaves(k->VkCode));
            if (down && !keep && Leads(k->VkCode)) Volatile.Write(ref actedAt, now);
            if (signals.Contains(KeySignal.TypeBox)) { wait.Begin(now); lent = false; }
            // Whoever holds a talk key now speaks instead: nothing waits for the box any longer, and Windows has to know that key as it is.
            else if (wait.On && watch.Holding) { if (!borrowed) Send(WM_PASS); }
            // They have clicked their way into a third window meanwhile: what they press down there is for that one.
            else if (!keep && !(down && borrowed && front != 0 && front != Volatile.Read(ref lentBy) && !Workplace.Has(front))) keep = wait.Key(new(k->VkCode, k->ScanCode, down, (k->Flags & LLKHF_EXTENDED) != 0));
            if (signals.Count > 0) { touch = new(TouchKind.Key); Raise(); Send(WM_SETTLE); }
            else if (down && !keep) Screen.PointerWatch.Key(k->VkCode);
        }
        catch (Exception e) { Log.Error("keys", e); }       // an exception out of a hook ends the program
        return keep ? 1 : CallNextHookEx(keyboard, code, wParam, lParam);
    }

    private static bool Held(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    /// <summary>A key of the owner's that may bring another window to the front: the Windows key, or any key while Ctrl, Alt or Win is held.</summary>
    private static bool Leads(uint vk) => vk is 0x5B or 0x5C || KeySpec.ModOf(vk) == Mods.None && (Held(0x11) || Held(0x12) || Held(0x5B) || Held(0x5C));

    /// <summary>It surely does and changes nothing in the window it is pressed in: Alt+Tab, and all that goes with Win.</summary>
    private static bool Leaves(uint vk) => vk == 0x09 && Held(0x12) || Held(0x5B) || Held(0x5C);

    /// <summary>
    /// Cue has the pointer for a moment. What the owner does with the mouse would happen where Cue is, so it is kept from Windows, and nothing of it is
    /// done later. A press asks for the pointer, and that ends the loan.
    /// </summary>
    private static unsafe bool Kept(int what, MSLLHOOKSTRUCT* m)
    {
        if (m->ExtraInfo == OwnInput) return false;
        try
        {
            return what switch
            {
                WM_MOUSEMOVE => Owner.Pointer.Sees(LentPointer.Did.Move),
                WM_MOUSEWHEEL => Owner.Pointer.Sees(LentPointer.Did.Wheel),
                WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN or WM_XBUTTONDOWN => Owner.Pointer.Sees(LentPointer.Did.Press, what),
                WM_LBUTTONUP or WM_RBUTTONUP or WM_MBUTTONUP or WM_XBUTTONUP => Owner.Pointer.Sees(LentPointer.Did.Release, what - 1),
                _ => Owner.Pointer.Lent,
            };
        }
        catch (Exception e) { Log.Error("keys", e); return false; }       // an exception out of a hook ends the program
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private unsafe nint OnMouse(int code, nint wParam, nint lParam)
    {
        if (code == 0 && Kept((int)wParam, (MSLLHOOKSTRUCT*)lParam)) return 1;
        if (code == 0 && (int)wParam is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN or WM_XBUTTONDOWN or WM_MOUSEWHEEL or WM_LBUTTONUP or WM_RBUTTONUP)
        {
            try
            {
                var m = (MSLLHOOKSTRUCT*)lParam;
                if ((int)wParam is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN or WM_XBUTTONDOWN && m->ExtraInfo != OwnInput) Volatile.Write(ref actedAt, Environment.TickCount64);
                if ((int)wParam is WM_LBUTTONUP or WM_RBUTTONUP)
                {
                    if (owed != (int)wParam || m->ExtraInfo == OwnInput) return CallNextHookEx(mouse, code, wParam, lParam);
                    owed = 0;
                    Send(WM_SETTLE);
                    return 1;
                }
                // Either button: with the buttons swapped for a left hand, it is not sure which one Windows names here.
                if ((int)wParam is WM_LBUTTONDOWN or WM_RBUTTONDOWN && m->ExtraInfo != OwnInput)
                {
                    var now = Environment.TickCount64;
                    var release = (int)wParam == WM_LBUTTONDOWN ? WM_LBUTTONUP : WM_RBUTTONUP;
                    if (owed == release) owed = 0;          // it goes down again: that release was lost, at a prompt of Windows for example
                    if (stop is { } sign && sign.Has(m->Pt))
                    {
                        (owed, spent, spentAt) = (release, sign, now);
                        signals.Add(KeySignal.Escape);
                        Raise();
                        return 1;
                    }
                    if (now - spentAt < DoubleClickMs && spent?.Has(m->Pt) == true) { owed = release; return 1; }
                }
                // A click on Cue's own windows (Yes, No, the settings) is not a takeover.
                if (m->ExtraInfo != OwnInput && GetAncestor(WindowFromPoint(m->Pt), GA_ROOT) is var under && Pid(under) != Environment.ProcessId)
                {
                    var wheel = (int)wParam == WM_MOUSEWHEEL;
                    // Two hands in one window ruin the job, so a click in Cue's takes over. In any other window the owner clicks as they like.
                    var here = !Workplace.On || Workplace.Has(under);
                    if (!wheel) Owner.Pressed(switches: !here, chooses: true);
                    watch.Mouse(wheel, Environment.TickCount64, guiding || acting && here, signals);
                    touch = new(wheel ? TouchKind.Wheel : TouchKind.Click, m->Pt.X, m->Pt.Y);
                    // The wheel takes nothing over, but whoever turns it is still there.
                    if (wheel && guiding && signals.Count == 0) signals.Add(KeySignal.TookOver);
                    if (signals.Count > 0) { Raise(); Send(WM_SETTLE); }
                }
            }
            catch (Exception e) { Log.Error("keys", e); }
        }
        return CallNextHookEx(mouse, code, wParam, lParam);
    }

    // ---- events ---------------------------------------------------------------------------------------------------

    private void Raise()
    {
        foreach (var s in signals)
        {
            switch (s)
            {
                case KeySignal.TalkDown: Tell(TalkDown); break;
                case KeySignal.TalkUp: Tell(TalkUp); break;
                case KeySignal.TalkTapped: Tell(TalkTapped); break;
                case KeySignal.TalkAborted: Tell(TalkAborted); break;
                case KeySignal.TypeBox: Tell(TypeBox); break;
                case KeySignal.DictateDown: Tell(DictateDown); break;
                case KeySignal.DictateUp: Tell(DictateUp); break;
                case KeySignal.DictateTapped: Tell(DictateTapped); break;
                case KeySignal.DictateAborted: Tell(DictateAborted); break;
                case KeySignal.Escape: Tell(Escape); break;
                case KeySignal.TookOver when guiding: var what = touch; Tell(() => Touched?.Invoke(what)); break;
                case KeySignal.TookOver: Tell(TookOver); break;
                // Input sent from inside a hook would come back into it, so it goes out from another thread.
                case KeySignal.Mask: ThreadPool.UnsafeQueueUserWorkItem(_ => MeaninglessKey(), null); break;
                case KeySignal.Recorded:
                    lock (recordGate) { recording?.TrySetResult(watch.Recorded); recording = null; }
                    break;
            }
        }
        signals.Clear();
    }

    /// <summary>One priority for all, the highest, so they arrive in order and before the window's own work.</summary>
    private void Tell(Action? what)
    {
        if (what is null || disposed) return;
        try { ui.BeginInvoke(DispatcherPriority.Send, what); }
        catch (InvalidOperationException) { }       // the program is closing
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        (Owner.HoldKeys, Owner.PassKeys) = (null, null);
        try { SystemEvents.SessionSwitch -= OnSession; SystemEvents.PowerModeChanged -= OnPower; }
        catch (InvalidOperationException) { }
        lock (recordGate) recording?.TrySetResult(null);
        Send(WM_QUIT);
        if (Thread.CurrentThread != thread) thread.Join(1000);
    }
}
