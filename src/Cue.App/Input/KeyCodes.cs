// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
namespace Cue.App.Input;

/// <summary>Key names to Windows key codes. Accepts the usual other spellings too, since a name that is not known would lose the step.</summary>
internal static class KeyCodes
{
    public const ushort Shift = 0x10, Ctrl = 0x11, Alt = 0x12, Win = 0x5B, Enter = 0x0D, Tab = 0x09, Escape = 0x1B, Insert = 0x2D, Blank = 0xE8;

    private static readonly Dictionary<string, ushort> Named = Build();

    private static Dictionary<string, ushort> Build()
    {
        var map = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
        void Add(ushort vk, params string[] names) { foreach (var n in names) map[n] = vk; }
        Add(Ctrl, "ctrl", "control", "lctrl", "leftctrl"); Add(0xA3, "rightctrl", "rctrl");
        Add(Alt, "alt", "option", "lalt", "leftalt"); Add(0xA5, "rightalt", "ralt", "altgr");
        Add(Shift, "shift", "lshift", "leftshift"); Add(0xA1, "rightshift", "rshift");
        Add(Win, "win", "windows", "cmd", "command", "meta", "super", "lwin");
        Add(Enter, "enter", "return"); Add(Escape, "escape", "esc"); Add(Tab, "tab"); Add(0x20, "space", "spacebar");
        Add(0x08, "backspace", "back"); Add(0x2E, "delete", "del", "forwarddelete"); Add(Insert, "insert", "ins");
        Add(0x24, "home"); Add(0x23, "end"); Add(0x21, "pageup", "pgup", "prior"); Add(0x22, "pagedown", "pgdn", "pgdown", "next");
        Add(0x25, "left", "leftarrow", "arrowleft"); Add(0x26, "up", "uparrow", "arrowup"); Add(0x27, "right", "rightarrow", "arrowright"); Add(0x28, "down", "downarrow", "arrowdown");
        Add(0x2C, "printscreen", "prtsc", "prtscn", "printscrn", "snapshot"); Add(0x13, "pause", "break"); Add(0x91, "scrolllock"); Add(0x14, "capslock", "caps"); Add(0x90, "numlock");
        Add(0x5D, "menu", "apps", "contextmenu", "application");
        Add(0xAD, "volumemute", "mute"); Add(0xAE, "volumedown"); Add(0xAF, "volumeup");
        Add(0xB0, "nexttrack", "medianext"); Add(0xB1, "previoustrack", "prevtrack", "mediaprevious"); Add(0xB2, "mediastop"); Add(0xB3, "playpause", "mediaplaypause");
        Add(0xA6, "browserback"); Add(0xA7, "browserforward"); Add(0xA8, "browserrefresh");
        Add(0xBB, "plus", "equals", "equal"); Add(0xBD, "minus", "hyphen", "dash"); Add(0xBC, "comma"); Add(0xBE, "period", "dot");
        Add(0xBF, "slash"); Add(0xDC, "backslash"); Add(0xBA, "semicolon"); Add(0xDE, "quote", "apostrophe"); Add(0xC0, "backtick", "grave", "backquote", "tilde");
        Add(0xDB, "leftbracket", "openbracket", "bracketleft"); Add(0xDD, "rightbracket", "closebracket", "bracketright");
        for (int i = 0; i < 10; i++) Add((ushort)(0x60 + i), "numpad" + i, "num" + i);
        Add(0x6A, "multiply", "numpadmultiply"); Add(0x6B, "add", "numpadadd", "numpadplus"); Add(0x6D, "subtract", "numpadsubtract", "numpadminus");
        Add(0x6E, "decimal", "numpaddecimal"); Add(0x6F, "divide", "numpaddivide"); Add(Enter, "numpadenter");
        for (int i = 1; i <= 24; i++) Add((ushort)(0x70 + i - 1), "f" + i);
        return map;
    }

    /// <summary>Used when the owner's keyboard has no key for the character: where it is on a US keyboard.</summary>
    private static readonly Dictionary<char, ushort> Us = new()
    {
        ['='] = 0xBB, ['+'] = 0xBB, ['-'] = 0xBD, ['_'] = 0xBD, [']'] = 0xDD, ['['] = 0xDB, ['\''] = 0xDE, [';'] = 0xBA, [','] = 0xBC, ['/'] = 0xBF, ['?'] = 0xBF, ['.'] = 0xBE, ['\\'] = 0xDC, ['`'] = 0xC0,
    };

    /// <summary>These sit on the extended part of the keyboard, and apps can tell.</summary>
    private static readonly HashSet<ushort> ExtendedKeys =
    [
        0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x2C, 0x5B, 0x5C, 0x5D, 0x6F, 0x90, 0xA3, 0xA5,
        0xA6, 0xA7, 0xA8, 0xAD, 0xAE, 0xAF, 0xB0, 0xB1, 0xB2, 0xB3,
    ];

    public static bool Extended(ushort vk) => ExtendedKeys.Contains(vk);
    public static bool Modifier(ushort vk) => vk is Shift or Ctrl or Alt or Win or 0x5C or (>= 0xA0 and <= 0xA5);

    /// <summary>The key code, and whether the character needs Shift on this keyboard. Null for a name that means nothing.</summary>
    /// <param name="scan">VkKeyScanEx for the keyboard in use: the code in the low byte, Shift in bit 8. -1 when it has no such key.</param>
    public static (ushort Vk, bool Shift)? Find(string name, Func<char, short> scan)
    {
        if (Named.TryGetValue(name.Trim(), out var vk)) return (vk, false);
        if (name.Length != 1) return null;
        var c = char.ToLowerInvariant(name[0]);
        // Shortcuts go by the letter, on every keyboard.
        if (c is >= 'a' and <= 'z') return ((ushort)char.ToUpperInvariant(c), false);
        var found = scan(c);
        if (c is >= '0' and <= '9') return (c, found != -1 && (found & 0xFF) == c && (found & 0x100) != 0);
        if (found != -1 && (found & 0x600) == 0) return ((ushort)(found & 0xFF), (found & 0x100) != 0);
        return Us.TryGetValue(c, out var us) ? (us, c is '+' or '_' or '?') : null;
    }
}
