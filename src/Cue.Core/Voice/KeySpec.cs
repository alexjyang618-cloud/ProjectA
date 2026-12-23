namespace Cue.Core.Voice;

[Flags]
public enum Mods { None = 0, Ctrl = 1, Alt = 2, Shift = 4, Win = 8 }

/// <summary>
/// A key the owner chose, as saved in the settings: one key ("rightctrl", "copilot", "capslock", "f13"), modifiers held
/// together ("ctrl+win") or a combination ("ctrl+alt+space").
/// </summary>
/// <param name="Main">Virtual key code, or 0 when only modifiers count.</param>
public sealed record KeySpec(string Id, uint Main, Mods Mods)
{
    public const uint Escape = 0x1B, F23 = 0x86;

    /// <summary>Modifiers alone, held together.</summary>
    public bool Chord => Main == 0;
    /// <summary>The key is itself a modifier, such as the right Ctrl key: other programs still see it.</summary>
    public bool OnModifier => ModOf(Main) != Mods.None;
    /// <summary>Kept from other programs: Caps Lock must not switch capitals on, and no program should get the space of Ctrl+Alt+Space.</summary>
    public bool Swallow => Main != 0 && !OnModifier;
    public bool Copilot => Id == "copilot";
    /// <summary>Letting go of Win alone opens Start, and of Alt alone the menu bar. A meaningless key in between stops both.</summary>
    public bool NeedsMask => Copilot || (Mods & (Mods.Win | Mods.Alt)) != 0 || ModOf(Main) is Mods.Alt or Mods.Win;

    /// <summary>Null when the text names no usable key.</summary>
    public static KeySpec? Parse(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var parts = id.ToLowerInvariant().Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        if (parts is ["copilot"]) return new("copilot", F23, Mods.None);
        var mods = Mods.None;
        uint main = 0;
        for (var i = 0; i < parts.Length; i++)
        {
            if (ModNamed(parts[i]) is var m && m != Mods.None && (parts.Length > 1 || i > 0)) mods |= m;
            else if (main == 0 && Codes.TryGetValue(parts[i], out var code)) main = code;
            else return null;
        }
        // One modifier of either side as the only key would fire at every shortcut.
        if (main == 0 && System.Numerics.BitOperations.PopCount((uint)mods) < 2) return null;
        var name = main == 0 ? Join(mods, null) : Join(mods, NameOf(main));
        return new(name, main, mods);
    }

    /// <summary>For the settings window: "Right Ctrl", "Ctrl + Win", "Copilot key".</summary>
    public string Label => Copilot ? "Copilot key" : string.Join(" + ", Id.Split('+').Select(p => Labels.TryGetValue(p, out var l) ? l : p.Length == 1 || p[0] == 'f' && char.IsDigit(p[^1]) ? p.ToUpperInvariant() : char.ToUpperInvariant(p[0]) + p[1..]));

    /// <summary>
    /// May this be a talk key or the typing key? Letters, digits and editing keys need a modifier other than Shift, and
    /// the left-hand modifiers alone are part of too many shortcuts.
    /// </summary>
    public bool Sensible => Chord || (Mods & ~Mods.Shift) != 0 && !OnModifier || Mods == Mods.None && (Lonely.Contains(Id) || Main is >= 0x70 and <= 0x87);

    private static readonly HashSet<string> Lonely = ["rightctrl", "rightalt", "rightshift", "copilot", "capslock", "scrolllock", "pause", "insert", "menu"];

    private static readonly Dictionary<string, string> Labels = new()
    {
        ["rightctrl"] = "Right Ctrl", ["rightalt"] = "Right Alt", ["rightshift"] = "Right Shift", ["leftctrl"] = "Left Ctrl", ["leftalt"] = "Left Alt", ["leftshift"] = "Left Shift",
        ["leftwin"] = "Left Win", ["rightwin"] = "Right Win", ["capslock"] = "Caps Lock", ["scrolllock"] = "Scroll Lock", ["numlock"] = "Num Lock", ["menu"] = "Menu key", ["pageup"] = "Page Up", ["pagedown"] = "Page Down",
        ["printscreen"] = "Print Screen",
    };

    public static Mods ModOf(uint vk) => vk switch
    {
        0x11 or 0xA2 or 0xA3 => Mods.Ctrl, 0x12 or 0xA4 or 0xA5 => Mods.Alt, 0x10 or 0xA0 or 0xA1 => Mods.Shift, 0x5B or 0x5C => Mods.Win, _ => Mods.None,
    };

    private static Mods ModNamed(string s) => s switch { "ctrl" or "control" => Mods.Ctrl, "alt" => Mods.Alt, "shift" => Mods.Shift, "win" or "windows" or "super" => Mods.Win, _ => Mods.None };

    public static string Join(Mods mods, string? main)
    {
        var parts = new List<string>();
        if (mods.HasFlag(Mods.Ctrl)) parts.Add("ctrl");
        if (mods.HasFlag(Mods.Alt)) parts.Add("alt");
        if (mods.HasFlag(Mods.Shift)) parts.Add("shift");
        if (mods.HasFlag(Mods.Win)) parts.Add("win");
        if (main is not null) parts.Add(main);
        return string.Join('+', parts);
    }

    public static string? NameOf(uint vk) => Names.GetValueOrDefault(vk);

    private static readonly Dictionary<string, uint> Codes = MakeCodes();
    private static readonly Dictionary<uint, string> Names = MakeNames();

    private static Dictionary<string, uint> MakeCodes()
    {
        var d = new Dictionary<string, uint>
        {
            ["rightctrl"] = 0xA3, ["leftctrl"] = 0xA2, ["rightalt"] = 0xA5, ["leftalt"] = 0xA4, ["rightshift"] = 0xA1, ["leftshift"] = 0xA0, ["leftwin"] = 0x5B, ["rightwin"] = 0x5C,
            ["capslock"] = 0x14, ["scrolllock"] = 0x91, ["numlock"] = 0x90, ["pause"] = 0x13, ["insert"] = 0x2D, ["menu"] = 0x5D, ["space"] = 0x20, ["tab"] = 0x09, ["enter"] = 0x0D, ["backspace"] = 0x08,
            ["delete"] = 0x2E, ["home"] = 0x24, ["end"] = 0x23, ["pageup"] = 0x21, ["pagedown"] = 0x22, ["up"] = 0x26, ["down"] = 0x28, ["left"] = 0x25, ["right"] = 0x27, ["printscreen"] = 0x2C, ["esc"] = Escape,
            [";"] = 0xBA, ["="] = 0xBB, [","] = 0xBC, ["-"] = 0xBD, ["."] = 0xBE, ["/"] = 0xBF, ["`"] = 0xC0, ["["] = 0xDB, ["\\"] = 0xDC, ["]"] = 0xDD, ["'"] = 0xDE,
        };
        for (var c = 'a'; c <= 'z'; c++) d[c.ToString()] = (uint)(c - 'a' + 0x41);
        for (var c = '0'; c <= '9'; c++) d[c.ToString()] = c;
        for (var f = 1; f <= 24; f++) d["f" + f] = (uint)(0x70 + f - 1);
        for (var n = 0; n <= 9; n++) d["num" + n] = (uint)(0x60 + n);
        return d;
    }

    private static Dictionary<uint, string> MakeNames()
    {
        var d = new Dictionary<uint, string>();
        foreach (var (name, code) in Codes) d.TryAdd(code, name);
        return d;
    }
}
