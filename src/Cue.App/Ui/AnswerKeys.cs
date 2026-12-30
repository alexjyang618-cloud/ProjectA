// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Diagnostics;
using System.Runtime.InteropServices;
using Cue.Core;

namespace Cue.App.Ui;

/// <summary>
/// Enter and Esc for a question while another app keeps the focus. A keyboard hook that lives only as long as the question.
/// It is newer than Cue's talk-key hook, so it sees the two keys first and keeps them: the app below never gets a stray
/// Enter, and Esc means "no", not "stop everything".
/// </summary>
internal sealed class AnswerKeys : IDisposable
{
    private const int Enter = 0x0D, Esc = 0x1B;
    private readonly Action<bool> answer;
    private readonly bool enter;
    private readonly UiNative.HookProc proc;        // kept in a field, or it would be collected while Windows still calls it
    private readonly Stopwatch up = Stopwatch.StartNew();
    private readonly nint hook;
    private double lastTyped = double.NegativeInfinity;
    private bool enterWasDown = UiNative.Down(Enter), swallowed, done;

    /// <summary>Call on the UI thread, which must keep running its message loop.</summary>
    /// <param name="enter">False for a question that came up by itself: the owner may be typing, and their Enter is for the app below.</param>
    public AnswerKeys(Action<bool> answer, bool enter = true)
    {
        (this.answer, this.enter) = (answer, enter);
        proc = OnKey;
        hook = UiNative.SetWindowsHookExW(UiNative.WH_KEYBOARD_LL, proc, UiNative.GetModuleHandleW(null), 0);
        if (hook == 0) Log.Info("ask", $"no keyboard for the question ({Marshal.GetLastWin32Error()}), the buttons still work");
    }

    /// <summary>Whether an Enter counts as yes: the question was there long enough to be read, and the owner was not typing.</summary>
    internal static bool Means(double shownMs, double sinceTypedMs, bool heldFromBefore, bool withModifier) =>
        shownMs >= 600 && sinceTypedMs >= 1200 && !heldFromBefore && !withModifier;

    private nint OnKey(int code, nint w, nint l)
    {
        try
        {
            if (code == 0 && Handle((int)w, Marshal.PtrToStructure<UiNative.KBDLLHOOKSTRUCT>(l))) return 1;
        }
        catch (Exception e) { Log.Error("answer keys", e); }
        return UiNative.CallNextHookEx(hook, code, w, l);
    }

    /// <summary>One key event. True: it was for the question, so the app below must not see it. Internal so a check can press keys without a keyboard.</summary>
    internal bool Handle(int message, UiNative.KBDLLHOOKSTRUCT key)
    {
        // Only a real key press answers: a program that sends keys must not be able to say yes.
        if ((key.flags & UiNative.LLKHF_INJECTED) != 0) return false;
        var down = message is UiNative.WM_KEYDOWN or UiNative.WM_SYSKEYDOWN;
        var now = up.Elapsed.TotalMilliseconds;
        if (key.vkCode == Enter && !enter) return false;
        if (key.vkCode is not (Enter or Esc))
        {
            if (down && key.vkCode is not (>= 0x10 and <= 0x12 or >= 0xA0 and <= 0xA5 or 0x5B or 0x5C or 0x14)) lastTyped = now;
            return false;
        }
        if (!down)
        {
            if (key.vkCode == Enter) enterWasDown = false;
            var ours = swallowed;
            swallowed = false;
            return ours;
        }
        if (done) return swallowed;                 // the key is still held after it answered
        if (key.vkCode == Esc) return Answer(false);
        var modifier = UiNative.Down(0x10) || UiNative.Down(0x11) || UiNative.Down(0x12) || UiNative.Down(0x5B) || UiNative.Down(0x5C);
        if (!Means(now, now - lastTyped, enterWasDown, modifier)) { lastTyped = now; return false; }
        return Answer(true);
    }

    private bool Answer(bool yes)
    {
        done = swallowed = true;
        answer(yes);
        return true;
    }

    public void Dispose()
    {
        if (hook != 0) UiNative.UnhookWindowsHookEx(hook);
    }
}
