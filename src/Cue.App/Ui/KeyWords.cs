// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Runtime.InteropServices;
using Cue.Core;

namespace Cue.App.Ui;

/// <summary>Key names of the settings ("ctrl+alt+space", "rightctrl") as people say them ("Ctrl+Alt+Space", "Right Ctrl").</summary>
public static class KeyWords
{
    public static string Say(string key) => string.Join('+', key.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(One));

    /// <summary>The first two talk keys in a sentence: "Right Ctrl or the Copilot key". A keyboard often has only one of them.</summary>
    public static string Either(IReadOnlyList<string> keys) => string.Join(" or ", keys.Take(2).Select(k => k == "copilot" ? "the Copilot key" : Say(k)));

    private static string One(string k) => k switch
    {
        "rightctrl" => "Right Ctrl", "capslock" => "Caps Lock", "copilot" => "Copilot key", "win" => "Windows", "esc" => "Esc",
        "pageup" => "Page Up", "pagedown" => "Page Down", "printscreen" => "Print Screen",
        { Length: 1 } => k.ToUpperInvariant(),
        _ => char.ToUpperInvariant(k[0]) + k[1..],
    };
}

/// <summary>
/// Waits for the owner to press a new key or combination and names it as the settings do. The hook is newer than all of
/// Cue's others and keeps every key to itself, so neither Windows (the Start menu) nor Cue's own talk key reacts meanwhile.
/// </summary>
internal sealed class KeyRecorder : IDisposable
{
    private const int Shift = 1, Ctrl = 2, Alt = 4, Win = 8;
    private readonly UiNative.HookProc proc;
    private readonly nint hook;
    private readonly HashSet<uint> down = [];
    private readonly Action<string> done, trouble;
    private readonly Action cancelled;
    private readonly bool talk;
    private int held, most;             // modifiers down now, and all that were down together
    private bool finished, onlyRightCtrl;

    /// <param name="talk">A talk key may be a single key made for it; the typed-box key is always a combination.</param>
    /// <param name="trouble">Told in a sentence why a key cannot be used; recording goes on.</param>
    public KeyRecorder(bool talk, Action<string> done, Action<string> trouble, Action cancelled)
    {
        (this.talk, this.done, this.trouble, this.cancelled) = (talk, done, trouble, cancelled);
        proc = OnKey;
        hook = UiNative.SetWindowsHookExW(UiNative.WH_KEYBOARD_LL, proc, UiNative.GetModuleHandleW(null), 0);
        if (hook == 0) Log.Info("key recorder", $"no hook ({Marshal.GetLastWin32Error()})");
    }

    public bool Works => hook != 0;

    private nint OnKey(int code, nint w, nint l)
    {
        try
        {
            if (code == 0)
            {
                var k = Marshal.PtrToStructure<UiNative.KBDLLHOOKSTRUCT>(l);
                // The Copilot key arrives as injected keys on some laptops, so injected ones count here: nothing is approved by them.
                if (Handle(k.vkCode, (int)w is UiNative.WM_KEYDOWN or UiNative.WM_SYSKEYDOWN)) return 1;
            }
        }
        catch (Exception e) { Log.Error("key recorder", e); }
        return UiNative.CallNextHookEx(hook, code, w, l);
    }

    /// <summary>One key going down or up. Internal so a check can press keys without a keyboard. True: keep it from everyone else.</summary>
    internal bool Handle(uint vk, bool isDown)
    {
        if (finished) return down.Remove(vk) || isDown;     // the rest of the keys that were pressed belong to the recording too
        var modifier = vk switch { 0xA0 or 0xA1 or 0x10 => Shift, 0xA2 or 0xA3 or 0x11 => Ctrl, 0xA4 or 0xA5 or 0x12 => Alt, 0x5B or 0x5C => Win, _ => 0 };
        if (isDown)
        {
            if (!down.Add(vk)) return true;                 // held down: Windows repeats it
            if (modifier != 0)
            {
                onlyRightCtrl = vk == 0xA3 && down.Count == 1;
                held |= modifier; most |= modifier;
                return true;
            }
            onlyRightCtrl = false;
            if (vk == 0x1B && held == 0) { finished = true; cancelled(); return true; }
            if (vk == 0x86 && held == (Win | Shift)) { Take("copilot"); return true; }     // the Copilot key is Win+Shift+F23
            Offer(held, vk);
            return true;
        }
        down.Remove(vk);
        if (modifier == 0) return true;
        held &= ~modifier;
        // Letting go of modifiers that were never joined by a letter: they are the key themselves.
        if (down.Count == 0 && most != 0)
        {
            var all = most;
            most = 0;
            if (onlyRightCtrl && talk) Take("rightctrl");
            else if (talk && int.PopCount(all) >= 2) Take(Names(all));
            else trouble(talk ? "That key alone is used all the time. Try right Ctrl, Caps Lock, F13 to F24, or two keys together such as Ctrl and Windows."
                : "Add a letter or the space bar, such as Ctrl+Alt+Space.");
        }
        return true;
    }

    private void Offer(int mods, uint vk)
    {
        most = 0;
        var name = Name(vk);
        if (name is null) { trouble("Cue does not know that key. Try another one."); return; }
        if (mods == 0 || mods == Shift)
        {
            var alone = name is "capslock" || (vk is >= 0x7C and <= 0x87);
            if (alone && talk && mods == 0) { Take(name); return; }
            trouble(talk ? "That key alone is needed for typing. Hold Ctrl, Alt or Windows with it." : "Hold Ctrl, Alt or Windows with it, such as Ctrl+Alt+Space.");
            return;
        }
        var all = Names(mods) + "+" + name;
        if (Taken.Contains(all)) { trouble(KeyWords.Say(all) + " already does something in Windows or in most apps. Try another one."); return; }
        Take(all);
    }

    /// <summary>Combinations that must keep their usual meaning.</summary>
    private static readonly HashSet<string> Taken =
    [
        "ctrl+c", "ctrl+v", "ctrl+x", "ctrl+z", "ctrl+y", "ctrl+a", "ctrl+s", "ctrl+f", "ctrl+p", "ctrl+n", "ctrl+t", "ctrl+w", "ctrl+o", "ctrl+b", "ctrl+i", "ctrl+u",
        "alt+f4", "alt+tab", "alt+space", "ctrl+esc", "ctrl+shift+esc", "ctrl+alt+delete", "win+l", "win+d", "win+e", "win+r", "win+v", "win+tab", "win+space",
        "ctrl+tab", "ctrl+enter", "ctrl+backspace", "ctrl+left", "ctrl+right", "ctrl+up", "ctrl+down",
    ];

    private void Take(string name) { finished = true; done(name); }

    private static string Names(int mods)
    {
        var parts = new List<string>();
        if ((mods & Ctrl) != 0) parts.Add("ctrl");
        if ((mods & Alt) != 0) parts.Add("alt");
        if ((mods & Shift) != 0) parts.Add("shift");
        if ((mods & Win) != 0) parts.Add("win");
        return string.Join('+', parts);
    }

    private static string? Name(uint vk) => vk switch
    {
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)(vk + 32)).ToString(),
        >= 0x70 and <= 0x87 => $"f{vk - 0x6F}",
        0x20 => "space", 0x09 => "tab", 0x0D => "enter", 0x1B => "esc", 0x08 => "backspace", 0x14 => "capslock",
        0x2D => "insert", 0x2E => "delete", 0x24 => "home", 0x23 => "end", 0x21 => "pageup", 0x22 => "pagedown",
        0x25 => "left", 0x26 => "up", 0x27 => "right", 0x28 => "down",
        _ => null,
    };

    public void Dispose()
    {
        if (hook != 0) UiNative.UnhookWindowsHookEx(hook);
    }
}
