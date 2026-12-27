using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Cue.App.Screen;
using Cue.Core;
using Cue.Core.Pc;
using static Cue.App.Input.InputNative;

namespace Cue.App.Input;

/// <summary>
/// Puts long text into an app through the clipboard, and gives the owner's clipboard back.
///
/// The hard part is when to give it back: too early, and a slow app pastes the owner's old clipboard into the document.
/// So Cue only promises the text and hands it over when asked (delayed rendering). The moment of asking is the moment the
/// app pastes. An app that has not asked may only be busy and still do it, so each trip has a thread of its own that looks after the
/// clipboard for as long as it takes, while Hands go on. <see cref="PasteWatch"/> decides; here is only what Windows is told.
/// Clipboard history and clipboard managers are told to leave the text alone.
/// </summary>
internal sealed class Paster : IDisposable
{
    private const int MostBytes = 160_000_000, MostTogether = 256_000_000, ProbeEvery = 40;
    /// <summary>Whoever holds this has the clipboard. Two trips at once would take each other's text for the owner's.</summary>
    private static readonly SemaphoreSlim One = new(1, 1);
    private static int waiting;
    private static volatile bool ending;
    private static readonly ConcurrentDictionary<nint, Paster> Windows = new();
    private static readonly WndProc Procedure = Handle;
    private static readonly Lazy<bool> Registered = new(() =>
    {
        var cls = new WNDCLASSEXW { cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Procedure), hInstance = GetModuleHandleW(null), lpszClassName = "CueClipboard" };
        // Cue ends while it still looks after the owner's clipboard: then it comes back now.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { ending = true; One.Wait(700); };
        return RegisterClassExW(ref cls) != 0;
    });

    /// <summary>Something the owner had copied is lost. One sentence that says so, once each time.</summary>
    public static event Action<string>? Lost;

    private readonly string text;
    private readonly byte[] bytes;
    private readonly AppWindow into;
    private readonly PasteWatch watch;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly TaskCompletionSource<Pasted> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<Withdrawn> withdrawn = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool withdraw, released;
    /// <summary>The clipboard gives the text to whoever asks. Only the trip's own thread touches this.</summary>
    private bool offers = true;
    private Task trip = Task.CompletedTask;

    private Paster(string text, AppWindow into)
    {
        this.text = text;
        bytes = System.Text.Encoding.Unicode.GetBytes(text.Replace("\n", "\r\n") + "\0");
        this.into = into;
        var web = into.WebViews().Count > 0;
        watch = new PasteWatch(web, PasteWatch.Speaks(into.Exe, ScreenNative.ClassName(into.Hwnd), web, AppNames.IsBrowser(into.Exe)));
    }

    // ---- for Hands -------------------------------------------------------------------------------------------------

    /// <summary>Pastes, and returns when it is known what became of it. Dispose it when nothing more is asked of it.</summary>
    /// <param name="text">With \n line breaks.</param>
    /// <param name="press">Looks once more whether the right window is in front, and presses the paste keys. What it throws comes out here.</param>
    public static Paster Paste(string text, AppWindow into, Action press, CancellationToken ct)
    {
        var p = new Paster(text, into);
        if (!Registered.Value || !Enter(2500, ct)) { p.result.TrySetResult(Pasted.Unavailable); p.withdrawn.TrySetResult(Withdrawn.Safe); return p; }
        p.trip = Worker.Run("Cue clipboard", () =>
        {
            try { p.Trip(press, ct); }
            catch (OperationCanceledException) { }
            catch (Exception e) { Log.Error("clipboard", e); }
            // Without a trip nothing was pressed. After one these say nothing new.
            finally { p.result.TrySetResult(Pasted.Unavailable); p.withdrawn.TrySetResult(Withdrawn.Safe); One.Release(); }
            return true;
        });
        try { p.result.Task.WaitAsync(ct).GetAwaiter().GetResult(); }
        catch { p.withdraw = true; p.released = true; throw; }
        return p;
    }

    public Pasted Result => result.Task.Result;

    /// <summary>Whether the text can be typed after all: from now on a paste that comes late brings nothing.</summary>
    public Withdrawn Withdraw()
    {
        withdraw = true;
        return withdrawn.Task.Wait(2000) ? withdrawn.Task.Result : Withdrawn.Unsure;
    }

    /// <summary>Lets the owner's clipboard come back. Mostly that is done within milliseconds, and the next step finds it in its place; else it follows by itself.</summary>
    public void Dispose()
    {
        released = true;
        if (!withdraw) trip.Wait(500);
    }

    /// <summary>The clipboard for something else than a trip, or null when one is still under way after this time.</summary>
    public static async Task<IDisposable?> FreeAsync(int ms, CancellationToken ct)
    {
        Interlocked.Increment(ref waiting);
        try { return await One.WaitAsync(ms, ct).ConfigureAwait(false) ? new Turn() : null; }
        finally { Interlocked.Decrement(ref waiting); }
    }

    /// <summary>Right before Cue presses copy or paste keys that were asked for: no trip of its own is under way any more, or this time is over.</summary>
    public static void Rest(int ms, CancellationToken ct) { if (Enter(ms, ct)) One.Release(); }

    private sealed class Turn : IDisposable
    {
        private int done;
        public void Dispose() { if (Interlocked.Exchange(ref done, 1) == 0) One.Release(); }
    }

    private static bool Enter(int ms, CancellationToken ct)
    {
        Interlocked.Increment(ref waiting);
        try { return One.Wait(ms, ct); } finally { Interlocked.Decrement(ref waiting); }
    }

    // ---- the whole trip, on a thread of its own --------------------------------------------------------------------

    private void Trip(Action press, CancellationToken ct)
    {
        if (!Ready()) return;
        var hwnd = CreateWindowExW(0, "CueClipboard", null, 0, 0, 0, 0, 0, -3, 0, GetModuleHandleW(null), 0);
        if (hwnd == 0) return;
        Windows[hwnd] = this;
        try
        {
            if (!Open(hwnd, 400, ct)) return;
            List<(uint Format, byte[] Data)> kept;
            ClipUse way;
            try
            {
                kept = Save(out var whole);
                way = ClipboardKeep.For(whole, text.Length, text.Contains('\n'));
                if (whole is Kept.Partly or Kept.Nothing) Log.Info("clipboard", $"it can be kept {whole}, so {way}");
                // Not touched yet, so nothing is lost.
                if (way == ClipUse.Type || ct.IsCancellationRequested || !EmptyClipboard()) return;
                Promise();
            }
            finally { CloseClipboard(); }
            var focus = Focus(into.Hwnd);
            try { ct.ThrowIfCancellationRequested(); press(); }
            catch (Exception e)
            {
                result.TrySetException(e);
                PutBack(hwnd, kept, way);
                return;
            }
            clock.Restart();
            for (long probe = 0; !ending;)
            {
                Pump(10);
                if (GetClipboardOwner() != hwnd) watch.Replaced();
                if (!ScreenNative.IsWindow(into.Hwnd)) watch.Closed();
                if (clock.ElapsedMilliseconds >= probe)
                {
                    // While Cue waits for the answer the app may fetch the text. An answer proves nothing about what came after the question.
                    var asked = clock.ElapsedMilliseconds;
                    var answers = ScreenNative.Answers(into.Hwnd, 100) && (focus == 0 || focus == into.Hwnd || !ScreenNative.IsWindow(focus) || ScreenNative.Answers(focus, 100));
                    watch.Probed(answers, answers ? asked : clock.ElapsedMilliseconds);
                    probe = clock.ElapsedMilliseconds + ProbeEvery;
                }
                if (!result.Task.IsCompleted && watch.Result(clock.ElapsedMilliseconds, ScreenNative.IsHungAppWindow(into.Hwnd)) is { } became)
                {
                    // A text that was taken is out of the way before anyone hears of it, as is the owner's clipboard back.
                    if (became == Pasted.Taken && watch.Keep(clock.ElapsedMilliseconds) == Custody.PutBack) break;
                    result.TrySetResult(became);
                }
                if (withdraw && !withdrawn.Task.IsCompleted) withdrawn.TrySetResult(watch.Withdraw(clock.ElapsedMilliseconds) ?? Empty(hwnd));
                if (!released || !result.Task.IsCompleted && !withdraw) continue;
                var keep = watch.Keep(clock.ElapsedMilliseconds);
                if (keep == Custody.Leave) return;
                if (keep == Custody.PutBack) break;
            }
            PutBack(hwnd, kept, way);
            result.TrySetResult(watch.Result(clock.ElapsedMilliseconds, false) ?? Pasted.Ignored);
        }
        finally
        {
            DestroyWindow(hwnd);
            Windows.TryRemove(hwnd, out _);
        }
    }

    /// <summary>The part of the window that has the keyboard. It can belong to another thread than the window, or to another program.</summary>
    private static nint Focus(nint window)
    {
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        return GetGUIThreadInfo(ScreenNative.GetWindowThreadProcessId(window, out _), ref info) ? info.hwndFocus : 0;
    }

    /// <summary>The old owner may have to hand over what it promised. A busy one would hold Cue up.</summary>
    private static bool Ready() => GetClipboardOwner() is var owner && (owner == 0 || ScreenNative.Answers(owner, 500));

    /// <summary>Cue has the clipboard open and says that there is text. Whoever wants it asks for it.</summary>
    private static void Promise()
    {
        SetClipboardData(CF_UNICODETEXT, 0);
        LeaveOutOfHistory();
    }

    /// <summary>From here on whoever asks gets nothing. That goes only by promising anew: the text may have been handed over already.</summary>
    private Withdrawn Empty(nint hwnd)
    {
        if (!Open(hwnd, 800, CancellationToken.None)) return Withdrawn.Unsure;
        try
        {
            // While Cue waited for the clipboard someone may have come for the text, or copied something.
            if (GetClipboardOwner() != hwnd) watch.Replaced();
            if (watch.Withdraw(clock.ElapsedMilliseconds) is { } now) return now;
            if (!EmptyClipboard()) return Withdrawn.Unsure;
            offers = false;
            Promise();
            watch.Emptied(clock.ElapsedMilliseconds);
            return Withdrawn.Safe;
        }
        finally { CloseClipboard(); }
    }

    // ---- what is selected ------------------------------------------------------------------------------------------

    /// <summary>Another trip took over from a copy that had not come yet. The next one has to expect it.</summary>
    private static bool owed;

    /// <summary>
    /// What is selected in the app in front, by way of the clipboard, for apps that tell it no other way. Null when nothing is.
    /// The owner's clipboard comes back, also when the app copies only after nobody waits any more.
    /// </summary>
    public static string? Copy(AppWindow from, int ms)
    {
        if (ms < 100 || !Registered.Value || !Enter(60, CancellationToken.None)) return null;
        var found = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Worker.Run("Cue clipboard", () =>
        {
            try { CopyTrip(from, ms, found); }
            catch (Exception e) { Log.Error("clipboard", e); }
            finally { found.TrySetResult(null); One.Release(); }
            return true;
        });
        return found.Task.Wait(ms + 700) ? found.Task.Result : null;
    }

    private static void CopyTrip(AppWindow from, int ms, TaskCompletionSource<string?> found)
    {
        if (!Ready()) return;
        var hwnd = CreateWindowExW(0, "CueClipboard", null, 0, 0, 0, 0, 0, -3, 0, GetModuleHandleW(null), 0);
        if (hwnd == 0) return;
        try
        {
            if (!Open(hwnd, 200, CancellationToken.None)) return;
            List<(uint Format, byte[] Data)> kept;
            Kept whole;
            uint before;
            try { kept = Save(out whole); before = GetClipboardSequenceNumber(); } finally { CloseClipboard(); }
            if (!ClipboardKeep.MayCopy(whole)) { Log.Info("clipboard", "it could not be given back, so nothing was copied"); return; }
            if (ScreenNative.GetForegroundWindow() != from.Hwnd) return;
            Sender.Chord(KeyCodes.Ctrl, 'C');
            var mine = Sender.Sent;
            var (clock, watch, last, changed, two) = (Stopwatch.StartNew(), new CopyWatch(ms), before, (long?)null, owed);
            owed = false;
            while (!ending)
            {
                Pump(10);
                var now = clock.ElapsedMilliseconds;
                if (GetClipboardSequenceNumber() is var number && number != last) { last = number; changed = now; }
                // The first moments still show Cue's own keys.
                bool Down(int vk) => now > 80 && (GetAsyncKeyState(vk) & 0x8000) != 0;
                // Cue itself may go on: what comes after its next key or click can be a copy that was asked for.
                var next = watch.Next(now, changed, changed is null ? Asker.Nameless : Who(GetClipboardOwner(), from), Sender.Sent != mine || Down('C') || Down('X') || Down(KeyCodes.Insert), Down(1) || Down(2) || Down(KeyCodes.Enter));
                if (next == CopyNext.None) found.TrySetResult(null);
                if (next == CopyNext.Wait && found.Task.IsCompleted && Volatile.Read(ref waiting) > 0) { owed = true; return; }
                if (next is CopyNext.Stop or CopyNext.Leave) return;
                if (next != CopyNext.Take) continue;
                if (!Open(hwnd, 100, CancellationToken.None)) { if (now > 30_000) { Lost?.Invoke(ClipboardKeep.AllLost); return; } continue; }
                try
                {
                    // Changed again while Cue waited for it: then this is another copy, to be looked at first.
                    if (GetClipboardSequenceNumber() != last) continue;
                    var text = found.Task.IsCompleted ? null : Bytes(CF_UNICODETEXT) is { } copy ? System.Text.Encoding.Unicode.GetString(copy).Split('\0')[0] : null;
                    var back = Fill(kept);
                    found.TrySetResult(string.IsNullOrWhiteSpace(text) ? null : text);
                    if (!back) Lost?.Invoke(ClipboardKeep.AllLost);
                }
                finally { CloseClipboard(); }
                // The copy of the last trip and that of this one: the second lands on the owner's clipboard as well.
                if (!two) return;
                (two, last, changed, watch) = (false, GetClipboardSequenceNumber(), null, new CopyWatch(0));
                clock.Restart();
            }
        }
        finally { DestroyWindow(hwnd); }
    }

    private static void Pump(uint ms)
    {
        MsgWaitForMultipleObjectsEx(0, 0, ms, QS_ALLINPUT, MWMO_INPUTAVAILABLE);
        while (PeekMessageW(out var msg, 0, 0, 0, 1)) DispatchMessageW(ref msg);
    }

    // ---- handing over ----------------------------------------------------------------------------------------------

    private static nint Handle(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        try
        {
            if (msg == WM_RENDERFORMAT && Windows.TryGetValue(hwnd, out var p))
            {
                // The clipboard is open for whoever asks, so Cue must not open it here. Withdrawn: the one who asks gets nothing.
                if ((uint)wParam != CF_UNICODETEXT) return 0;
                if (p.offers) Put(CF_UNICODETEXT, p.bytes);
                p.watch.Fetched(Who(GetOpenClipboardWindow(), p.into), p.clock.ElapsedMilliseconds);
                return 0;
            }
            if (msg == WM_RENDERALLFORMATS) return 0;
        }
        catch (Exception e) { Log.Error("clipboard", e); return 0; }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    /// <summary>Whose window this is, seen from the app Cue works in. Browsers and Store apps use the clipboard from another process than the one with the window.</summary>
    private static Asker Who(nint window, AppWindow app)
    {
        var pid = window == 0 ? 0 : ScreenNative.Pid(window);
        if (pid == 0) return Asker.Nameless;
        if (pid == app.Pid || pid == app.AppPid) return Asker.Target;
        if (pid == Environment.ProcessId || ScreenNative.ExePath(pid) is not { } path) return Asker.Other;
        return string.Equals(path, ScreenNative.ExePath(app.AppPid), StringComparison.OrdinalIgnoreCase) || string.Equals(path, ScreenNative.ExePath(app.Pid), StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase) && app.WebViews().Any(v => string.Equals(ScreenNative.ExePath(ScreenNative.Pid(v)), path, StringComparison.OrdinalIgnoreCase))
            ? Asker.Target : Asker.Other;
    }

    // ---- keeping the owner's clipboard -----------------------------------------------------------------------------

    private static bool Open(nint hwnd, int ms, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        while (!OpenClipboard(hwnd))
        {
            if (clock.ElapsedMilliseconds > ms) return false;
            ct.ThrowIfCancellationRequested();
            // Not a plain sleep: the one who has it open may be waiting for this very window to hand something over.
            Pump(15);
        }
        return true;
    }

    private static readonly uint Html = RegisterClipboardFormatW("HTML Format"), Rtf = RegisterClipboardFormatW("Rich Text Format"), Png = RegisterClipboardFormatW("PNG"),
        Effect = RegisterClipboardFormatW("Preferred DropEffect"),
        // These point into the program that copied and mean nothing once copied out. Files that exist only there cannot be kept either.
        DataObject = RegisterClipboardFormatW("DataObject"), OlePrivate = RegisterClipboardFormatW("Ole Private Data"),
        LooseFiles = RegisterClipboardFormatW("FileGroupDescriptorW"), LooseFilesOld = RegisterClipboardFormatW("FileGroupDescriptor"), LooseContents = RegisterClipboardFormatW("FileContents"),
        NoHistory = RegisterClipboardFormatW("CanIncludeInClipboardHistory"), NoCloud = RegisterClipboardFormatW("CanUploadToCloudClipboard"),
        NoMonitor = RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing"), NoViewer = RegisterClipboardFormatW("Clipboard Viewer Ignore");

    private static bool Loose(uint f) => f == LooseFiles || f == LooseFilesOld || f == LooseContents;
    private static bool Marker(uint f) => f == NoHistory || f == NoCloud || f == NoMonitor || f == NoViewer;

    private static ClipPart Part(uint f) => f is CF_UNICODETEXT or CF_TEXT or CF_OEMTEXT ? ClipPart.Text : f == Html || f == Rtf ? ClipPart.Rich : f == Png || f is CF_DIB or CF_DIBV5 ? ClipPart.Picture
        : f == CF_ENHMETAFILE ? ClipPart.Drawing : f == CF_HDROP || Loose(f) ? ClipPart.Files : f == Effect || f == CF_LOCALE || Marker(f) ? ClipPart.Note : ClipPart.Own;

    /// <summary>
    /// Everything on the clipboard that can be copied out: text, rich text, web content, pictures, drawings, files. Handles to
    /// bitmaps cannot, but Windows offers every picture as plain bytes too. The common formats come first,
    /// because a big spreadsheet can take seconds to produce all forty of its formats.
    /// </summary>
    private static List<(uint, byte[])> Save(out Kept whole)
    {
        var formats = new List<uint>();
        for (var f = EnumClipboardFormats(0); f != 0 && formats.Count < 120; f = EnumClipboardFormats(f)) formats.Add(f);
        var unicode = formats.Contains(CF_UNICODETEXT);
        var filled = formats.Count > 0;
        // Windows makes a bitmap, its colours and the older kind of drawing again from what is kept.
        formats.RemoveAll(f => f is CF_BITMAP or CF_METAFILEPICT or CF_PALETTE or (>= 0x80 and <= 0x3FF) || f == DataObject || f == OlePrivate
            // Windows makes these again from the Unicode text.
            || unicode && f is CF_TEXT or CF_OEMTEXT or CF_LOCALE
            || f == CF_DIB && formats.Contains(CF_DIBV5));
        // The marks come first: without its own a password would turn up in the clipboard history.
        uint[] first = [NoMonitor, NoViewer, NoHistory, NoCloud, CF_UNICODETEXT, Html, Rtf, CF_HDROP, Effect, Png, CF_DIBV5, CF_DIB, CF_ENHMETAFILE];
        var (kept, seen) = (new List<(uint, byte[])>(), new List<ClipFormat>());
        var clock = Stopwatch.StartNew();
        long size = 0;
        foreach (var f in formats.OrderBy(f => Array.IndexOf(first, f) is >= 0 and var i ? i : 99))
        {
            var skipped = clock.ElapsedMilliseconds > (first.Contains(f) ? 1500 : 700) || size > MostTogether;
            var copy = skipped || Loose(f) ? null : Bytes(f, out skipped);
            // A mark counts by being there, whatever it holds.
            if (copy is null && Marker(f)) copy = new byte[4];
            seen.Add(new ClipFormat(Part(f), copy is not null, skipped));
            if (copy is null) continue;
            kept.Add((f, copy));
            size += copy.Length;
        }
        // Only things that cannot be copied out were there.
        whole = filled && formats.Count == 0 ? Kept.Nothing : ClipboardKeep.Judge(seen);
        return kept;
    }

    private static byte[]? Bytes(uint format) => Bytes(format, out _);

    /// <summary>A copy of what the open clipboard holds in this format.</summary>
    private static byte[]? Bytes(uint format, out bool big)
    {
        big = false;
        var data = GetClipboardData(format);
        if (data == 0) return null;
        if (format == CF_ENHMETAFILE)
        {
            var bits = GetEnhMetaFileBits(data, 0, null);
            if (bits == 0 || (big = bits > MostBytes)) return null;
            var drawing = new byte[bits];
            return GetEnhMetaFileBits(data, bits, drawing) == bits ? drawing : null;
        }
        var length = GlobalSize(data);
        if (length == 0 || (big = length > MostBytes)) return null;
        var from = GlobalLock(data);
        if (from == 0) return null;
        try { var copy = new byte[(int)length]; Marshal.Copy(from, copy, 0, copy.Length); return copy; }
        finally { GlobalUnlock(data); }
    }

    /// <summary>Gives the owner's clipboard back. Another program may have it open; destroying the window then would leave it empty, so Cue keeps trying.</summary>
    private void PutBack(nint hwnd, List<(uint Format, byte[] Data)> kept, ClipUse way)
    {
        var tries = Stopwatch.StartNew();
        // Nobody waits longer than this for the clipboard to be free.
        while (!Open(hwnd, 700, CancellationToken.None))
        {
            result.TrySetResult(watch.Result(clock.ElapsedMilliseconds, false) ?? Pasted.Ignored);
            if (GetClipboardOwner() != hwnd) return;
            if (!ending && tries.ElapsedMilliseconds < 30_000) continue;
            Log.Info("clipboard", "could not be restored");
            if (kept.Count > 0) Lost?.Invoke(ClipboardKeep.AllLost);
            return;
        }
        bool whole;
        try
        {
            // The owner, or the app, copied something new meanwhile. That stays.
            if (GetClipboardOwner() != hwnd) return;
            whole = Fill(kept);
        }
        finally { CloseClipboard(); }
        if (!whole || way == ClipUse.PasteAndTell) Lost?.Invoke(whole && kept.Count > 0 ? ClipboardKeep.PartLost : ClipboardKeep.AllLost);
    }

    /// <summary>False when Windows did not take all of it back.</summary>
    private static bool Fill(List<(uint Format, byte[] Data)> kept)
    {
        if (!EmptyClipboard()) return false;
        var all = true;
        foreach (var (format, data) in kept) if (format != NoHistory && format != NoCloud) all &= Put(format, data);
        // It is in the history already, from when the owner copied it.
        if (kept.Count > 0) { Put(NoHistory, new byte[4]); Put(NoCloud, new byte[4]); }
        return all;
    }

    /// <summary>The first is for clipboard history and for most clipboard managers, the second for older ones, the others are how Windows words it today.</summary>
    private static void LeaveOutOfHistory()
    {
        Put(NoMonitor, new byte[4]);
        Put(NoViewer, new byte[4]);
        Put(NoHistory, new byte[4]);
        Put(NoCloud, new byte[4]);
    }

    private static bool Put(uint format, byte[] data)
    {
        if (format == CF_ENHMETAFILE)
        {
            var drawing = SetEnhMetaFileBits((uint)data.Length, data);
            if (drawing == 0) return false;
            if (SetClipboardData(format, drawing) != 0) return true;
            DeleteEnhMetaFile(drawing);
            return false;
        }
        var mem = GlobalAlloc(GMEM_MOVEABLE, (nuint)data.Length);
        if (mem == 0) return false;
        var to = GlobalLock(mem);
        if (to == 0) { GlobalFree(mem); return false; }
        Marshal.Copy(data, 0, to, data.Length);
        GlobalUnlock(mem);
        // From here on the memory belongs to Windows, unless it says no.
        if (SetClipboardData(format, mem) != 0) return true;
        GlobalFree(mem);
        return false;
    }
}
