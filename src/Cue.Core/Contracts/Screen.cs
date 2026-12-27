namespace Cue.Core;

/// <summary>A rectangle in physical screen pixels (virtual desktop coordinates; can be negative on a left-hand monitor).</summary>
public readonly record struct Box(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public double MidX => X + W / 2;
    public double MidY => Y + H / 2;
    public bool Empty => W <= 0 || H <= 0;
    public bool Hits(Box o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
}

/// <summary>
/// One control on screen, numbered from 1 in the order Claude sees it. Role is one of: button, link, field, textarea, search,
/// password, checkbox, radio, switch, popup, menu, menuitem, tab, listitem, row, treeitem, slider, image, window button.
/// </summary>
public sealed record Control(int N, string Role, string Label, Box Box, bool? On = null, string? Value = null, bool Focused = false)
{
    /// <summary>The role of a line in <see cref="ScreenState.Drawn"/>: words that Cue recognised in a picture. They can be clicked, and nothing else.</summary>
    public const string Words = "text";
    public bool IsField => Role is "field" or "textarea" or "search";
}

/// <summary>An open top-level window. N numbers the list Claude sees, front window first.</summary>
public sealed record OpenWindow(int N, long Handle, string App, string Title, Box Box, bool Minimized = false, bool Front = false, string Exe = "", bool WebApp = false);

/// <summary>What the front window looks like now. A step that names a control number refers to the ScreenState it was planned from.</summary>
public sealed record ScreenState
{
    public required string App { get; init; }
    /// <summary>Lower-case exe name without path, such as "chrome.exe".</summary>
    public string Exe { get; init; } = "";
    public string Title { get; init; } = "";
    /// <summary>The page address when a browser is in front and it could be read.</summary>
    public string? Url { get; init; }
    public long Handle { get; init; }
    public Box Bounds { get; init; }
    public IReadOnlyList<Control> Controls { get; init; } = [];
    /// <summary>Lines that Windows says nothing about and that were recognised on this PC in a picture of the window. Numbered on from the controls.</summary>
    public IReadOnlyList<Control> Drawn { get; init; } = [];
    public IReadOnlyList<OpenWindow> Windows { get; init; } = [];
    /// <summary>Visible text, only when the read asked for it.</summary>
    public string? Text { get; init; }
    /// <summary>Text the owner has selected, when it could be read without touching the clipboard.</summary>
    public string? Selection { get; init; }
    /// <summary>The app runs as administrator, so Windows hides its controls and blocks input to it.</summary>
    public bool Blocked { get; init; }
    /// <summary>The read hit its limit; there may be more controls.</summary>
    public bool Partial { get; init; }
    /// <summary>What was read goes on below the edge of its window, or of the part that scrolls. Null: not known.</summary>
    public bool? MoreBelow { get; init; }
    /// <summary>The same above.</summary>
    public bool? MoreAbove { get; init; }
    /// <summary>A table or a sheet has columns to the right of the edge, or to the left of it. Null: not known, or nothing that has columns.</summary>
    public bool? MoreRight { get; init; }
    public bool? MoreLeft { get; init; }
    /// <summary>How far that part is scrolled, from 0 to 100. Null: not known.</summary>
    public double? ScrolledTo { get; init; }
    /// <summary>Text holds all of the part that scrolls, also what is not on screen.</summary>
    public bool TextWhole { get; init; }
    /// <summary>What the owner's mouse pointer rests on, when it was put there lately and lies over this window. Null: it says nothing.</summary>
    public Pointed? Pointer { get; init; }

    /// <summary>So many letters at the beginning of Text are the document's own. The rest is written around it. 0: a web page, or not known.</summary>
    public int OwnText { get; init; }
    public double ReadMs { get; init; }

    public Control? Find(int n) => n >= 1 && n <= Controls.Count && Controls[n - 1].N == n ? Controls[n - 1] : Controls.FirstOrDefault(c => c.N == n) ?? Drawn.FirstOrDefault(c => c.N == n);

    public static ScreenState None { get; } = new() { App = "Desktop" };
}

/// <summary>The place of the mouse pointer in screen pixels, and what is there.</summary>
/// <param name="N">The control, or the line recognised in a picture. Null: none of them.</param>
/// <param name="Kind">Without a number: "text" or "picture" when the app says that one is there, else empty.</param>
/// <param name="Name">What that text or picture says of itself. Untrusted.</param>
public sealed record Pointed(double X, double Y, int? N = null, string Kind = "", string Name = "");

/// <summary>A picture for Claude: JPEG bytes, its size in picture pixels, and the screen area it shows (for mapping points back).</summary>
public sealed record Picture(byte[] Jpeg, int Width, int Height, Box Area, bool Whole)
{
    /// <summary>A point in picture pixels to physical screen pixels.</summary>
    public (double X, double Y) ToScreen(int x, int y) => (Area.X + (x + 0.5) * Area.W / Width, Area.Y + (y + 0.5) * Area.H / Height);
}
