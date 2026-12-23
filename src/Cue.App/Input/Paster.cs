using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Cue.App.Screen;
using Cue.Core;
using static Cue.App.Input.InputNative;

namespace Cue.App.Input;

/// <summary>What became of a paste.</summary>
internal enum Pasted
{
    /// <summary>The app fetched the text.</summary>
    Taken,
    /// <summary>Someone fetched it, perhaps only a clipboard manager.</summary>
    Perhaps,
    /// <summary>Nobody asked for it. The app has no text cursor, or does not paste.</summary>
    Ignored,
    /// <summary>The clipboard was not free, so nothing was tried.</summary>
    Unavailable,
}

/// <summary>
/// Puts long text into an app through the clipboard, and gives the owner's clipboard back.
///
/// The hard part is when to give it back: too early, and a slow app pastes the owner's old clipboard into the document.
/// So Cue only promises the text and hands it over when asked (delayed rendering). The moment of asking is the moment the
/// app pastes, and if nobody asks, the paste did not happen. Clipboard history is told to leave the text alone.
/// </summary>
internal sealed class Paster
{
    private const int MostBytes = 48_000_000;
    private static readonly ConcurrentDictionary<nint, Paster> Windows = new();
    private static readonly WndProc Procedure = Handle;
    private static readonly Lazy<bool> Registered = new(() =>
    {
        var cls = new WNDCLASSEXW { cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Procedure), hInstance = GetModuleHandleW(null), lpszClassName = "CueClipboard" };
        return RegisterClassExW(ref cls) != 0;
    });

    private readonly byte[] bytes;
    private readonly int target;
    private bool taken, others;
    /// <summary>When someone fetched it who did not say who they are.</summary>
    private long? nameless;
    private readonly Stopwatch clock = Stopwatch.StartNew();

    private Paster(string text, int targetPid) { bytes = System.Text.Encoding.Unicode.GetBytes(text + "\0"); target = targetPid; }

    // ---- the whole trip --------------------------------------------------------------------------------------------

    /// <param name="text">With \n line breaks.</param>
    /// <param name="press">Presses the paste keys.</param>
    public static Pasted Paste(string text, nint into, Action press, CancellationToken ct)
    {
        if (!Registered.Value) return Pasted.Unavailable;
        // The old owner may have to hand over what it promised. A hung one would hold Cue up.
        var owner = GetClipboardOwner();
        if (owner != 0 && ScreenNative.IsHungAppWindow(owner)) return Pasted.Unavailable;
        var hwnd = CreateWindowExW(0, "CueClipboard", null, 0, 0, 0, 0, 0, -3, 0, GetModuleHandleW(null), 0);
        if (hwnd == 0) return Pasted.Unavailable;
        var paster = new Paster(text.Replace("\n", "\r\n"), ScreenNative.Pid(into));
        Windows[hwnd] = paster;
        try
        {
            if (!Open(hwnd, 400, ct)) return Pasted.Unavailable;
            List<(uint Format, byte[] Data)> kept;
            try
            {
                kept = Save();
                EmptyClipboard();
                SetClipboardData(CF_UNICODETEXT, 0);
                LeaveOutOfHistory();
            }
            finally { CloseClipboard(); }
            try
            {
                press();
                return paster.Wait(into, ct);
            }
            finally { Restore(hwnd, kept); }
        }
        finally
        {
            DestroyWindow(hwnd);
            Windows.TryRemove(hwnd, out _);
        }
    }

    /// <summary>
    /// What is selected in the app in front, by way of the clipboard, for apps that tell it no other way. Null when nothing is.
    /// The owner's clipboard comes back.
    /// </summary>
    public static string? Copy(nint from, int ms)
    {
        if (ms < 100 || !Registered.Value) return null;
        var owner = GetClipboardOwner();
        if (owner != 0 && ScreenNative.IsHungAppWindow(owner)) return null;
        var hwnd = CreateWindowExW(0, "CueClipboard", null, 0, 0, 0, 0, 0, -3, 0, GetModuleHandleW(null), 0);
        if (hwnd == 0) return null;
        try
        {
            if (!Open(hwnd, 200, CancellationToken.None)) return null;
            List<(uint Format, byte[] Data)> kept;
            try { kept = Save(); } finally { CloseClipboard(); }
            var before = GetClipboardSequenceNumber();
            if (ScreenNative.GetForegroundWindow() != from) return null;
            Sender.Chord(KeyCodes.Ctrl, 'C');
            var clock = Stopwatch.StartNew();
            while (GetClipboardSequenceNumber() == before) { if (clock.ElapsedMilliseconds > ms) return null; Pump(10); }
            // One copy changes the clipboard several times, once for each format.
            uint now;
            do { now = GetClipboardSequenceNumber(); Pump(40); } while (GetClipboardSequenceNumber() != now && clock.ElapsedMilliseconds < ms + 300);
            if (!Open(hwnd, 400, CancellationToken.None)) return null;
            try
            {
                var text = Bytes(CF_UNICODETEXT) is { } found ? System.Text.Encoding.Unicode.GetString(found).Split('\0')[0] : null;
                Fill(kept);
                return string.IsNullOrWhiteSpace(text) ? null : text;
            }
            finally { CloseClipboard(); }
        }
        finally { DestroyWindow(hwnd); }
    }

    private Pasted Wait(nint into, CancellationToken ct)
    {
        clock.Restart();
        // Browsers fetch it without a name; clipboard managers give theirs. A page may look at it a second time while it pastes, and gets the time for that.
        var web = AppWindow.Of(into, wait: false)?.WebViews().Count > 0;
        while (!taken)
        {
            Pump(10);
            ct.ThrowIfCancellationRequested();
            if (web && nameless is { } at && clock.ElapsedMilliseconds > at + 300) { Log.Info("clipboard", $"fetched without a name after {at} ms"); return Pasted.Perhaps; }
            // A clipboard manager may have fetched it first; then Windows does not ask again when the app does, and waiting is all that is left.
            if (others && clock.ElapsedMilliseconds > 900) return Pasted.Perhaps;
            if (clock.ElapsedMilliseconds > (ScreenNative.IsHungAppWindow(into) ? 4000 : 2000)) return Pasted.Ignored;
        }
        // Some apps fetch it twice, first to look and then to use it. Afterwards the app answers again once it is done.
        for (var until = clock.ElapsedMilliseconds + 90; clock.ElapsedMilliseconds < until;) Pump(10);
        ScreenNative.Answers(into, 1200);
        return Pasted.Taken;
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
                // The clipboard is open for whoever asks, so Cue must not open it here.
                if ((uint)wParam == CF_UNICODETEXT) Put(CF_UNICODETEXT, p.bytes);
                var asker = GetOpenClipboardWindow();
                var pid = asker == 0 ? 0 : ScreenNative.Pid(asker);
                if (pid != 0 && (pid == p.target || Related(pid, p.target))) p.taken = true; else p.others = true;
                if (pid == 0) p.nameless ??= p.clock.ElapsedMilliseconds;
                return 0;
            }
            if (msg == WM_RENDERALLFORMATS) return 0;
        }
        catch (Exception e) { Log.Error("clipboard", e); return 0; }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    /// <summary>Browsers and Store apps paste from another process than the one with the window.</summary>
    private static bool Related(int pid, int other)
    {
        var a = ScreenNative.ExePath(pid);
        return a is not null && (string.Equals(a, ScreenNative.ExePath(other), StringComparison.OrdinalIgnoreCase)
            || ScreenNative.Pid(ScreenNative.GetForegroundWindow()) == pid || a.EndsWith("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase));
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
        // These point into the program that copied and mean nothing once copied out.
        DataObject = RegisterClipboardFormatW("DataObject"), OlePrivate = RegisterClipboardFormatW("Ole Private Data"),
        NoHistory = RegisterClipboardFormatW("CanIncludeInClipboardHistory"), NoCloud = RegisterClipboardFormatW("CanUploadToCloudClipboard"),
        NoMonitor = RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing");

    /// <summary>
    /// Everything on the clipboard that can be copied out: text, rich text, web content, pictures, files. Handles to
    /// drawing objects cannot, but Windows offers every picture as plain bytes too. The common formats come first,
    /// because a big spreadsheet can take seconds to produce all forty of its formats.
    /// </summary>
    private static List<(uint, byte[])> Save()
    {
        var formats = new List<uint>();
        for (var f = EnumClipboardFormats(0); f != 0 && formats.Count < 120; f = EnumClipboardFormats(f)) formats.Add(f);
        var unicode = formats.Contains(CF_UNICODETEXT);
        formats.RemoveAll(f => f is CF_BITMAP or CF_METAFILEPICT or CF_PALETTE or CF_ENHMETAFILE or (>= 0x80 and <= 0x3FF) || f == DataObject || f == OlePrivate
            // Windows makes these again from the Unicode text.
            || unicode && f is CF_TEXT or CF_OEMTEXT or CF_LOCALE
            || f == CF_DIB && formats.Contains(CF_DIBV5));
        uint[] first = [CF_UNICODETEXT, Html, Rtf, CF_HDROP, Effect, Png, CF_DIBV5, CF_DIB];
        var kept = new List<(uint, byte[])>();
        var clock = Stopwatch.StartNew();
        long size = 0;
        foreach (var f in formats.OrderBy(f => Array.IndexOf(first, f) is >= 0 and var i ? i : 99))
        {
            if (clock.ElapsedMilliseconds > 400 || size > MostBytes) break;
            if (Bytes(f) is not { } copy) continue;
            kept.Add((f, copy));
            size += copy.Length;
        }
        return kept;
    }

    /// <summary>A copy of what the open clipboard holds in this format.</summary>
    private static byte[]? Bytes(uint format)
    {
        var data = GetClipboardData(format);
        if (data == 0) return null;
        var length = GlobalSize(data);
        if (length == 0 || length > MostBytes) return null;
        var from = GlobalLock(data);
        if (from == 0) return null;
        try { var copy = new byte[(int)length]; Marshal.Copy(from, copy, 0, copy.Length); return copy; }
        finally { GlobalUnlock(data); }
    }

    private static void Restore(nint hwnd, List<(uint Format, byte[] Data)> kept)
    {
        // The owner, or the app, copied something new meanwhile. That stays.
        if (GetClipboardOwner() != hwnd) return;
        if (!Open(hwnd, 800, CancellationToken.None)) { Log.Info("clipboard", "could not be restored"); return; }
        try
        {
            Fill(kept);
        }
        finally { CloseClipboard(); }
    }

    private static void Fill(List<(uint Format, byte[] Data)> kept)
    {
        EmptyClipboard();
        foreach (var (format, data) in kept) Put(format, data);
        // It is in the history already, from when the owner copied it.
        if (kept.Count > 0 && !kept.Any(k => k.Format == NoHistory)) Put(NoHistory, new byte[4]);
    }

    private static void LeaveOutOfHistory()
    {
        Put(NoMonitor, new byte[4]);
        Put(NoHistory, new byte[4]);
        Put(NoCloud, new byte[4]);
    }

    private static void Put(uint format, byte[] data)
    {
        var mem = GlobalAlloc(GMEM_MOVEABLE, (nuint)data.Length);
        if (mem == 0) return;
        var to = GlobalLock(mem);
        if (to == 0) { GlobalFree(mem); return; }
        Marshal.Copy(data, 0, to, data.Length);
        GlobalUnlock(mem);
        // From here on the memory belongs to Windows, unless it says no.
        if (SetClipboardData(format, mem) == 0) GlobalFree(mem);
    }
}
