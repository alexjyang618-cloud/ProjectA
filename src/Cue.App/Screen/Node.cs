using Cue.Core;

namespace Cue.App.Screen;

/// <summary>
/// One element as UI Automation described it, before Cue decides whether it is worth a number. Plain values only, so the
/// rules in <see cref="Choose"/> run and can be checked without Windows.
/// </summary>
internal sealed class Node
{
    /// <summary>The live UI Automation element (an IUIAutomationElement).</summary>
    public object? Element { get; init; }
    /// <summary>Place in the walk. Parents come before their children.</summary>
    public int Order { get; set; }
    /// <summary>The UI Automation control type id, see <see cref="Kind"/>.</summary>
    public int Type { get; init; }
    public string Name { get; init; } = "";
    public string Help { get; init; } = "";
    public string Aria { get; init; } = "";
    public string AriaProps { get; init; } = "";
    public string Framework { get; init; } = "";
    public string Id { get; init; } = "";
    public string Class { get; init; } = "";
    public Box Box { get; init; }
    public bool Enabled { get; init; } = true;
    public bool Password { get; init; }
    public bool Focused { get; set; }
    public bool Focusable { get; init; }
    public bool Invokes { get; init; }
    public bool Toggles { get; init; }
    public bool Selects { get; init; }
    public bool Expands { get; init; }
    public bool Texts { get; init; }
    public bool Values { get; init; }
    public bool ReadOnly { get; init; }
    public bool Ranges { get; init; }
    /// <summary>0 off, 1 on, 2 in between.</summary>
    public int Toggle { get; init; }
    public bool Selected { get; init; }
    /// <summary>A drop-down that has no value of its own gets the name of its chosen entry, see <see cref="Uia.NameTheChosen"/>.</summary>
    public string Value { get; set; } = "";
    public double Range { get; init; }
    public bool Dialog { get; init; }
    /// <summary>Drop-downs of Windows' own kind only: Open takes typed text as well, Fixed only one of its entries.</summary>
    public bool Open { get; init; }
    public bool Fixed { get; init; }
    /// <summary>In a menu, drop-down or pop-up window above the front window.</summary>
    public bool Popup { get; init; }
    /// <summary>Documents only: there is something in it. A browser shows an empty one until its page is awake.</summary>
    public bool HasKids { get; set; }
    /// <summary>Text of the parts inside, for a control without a name of its own.</summary>
    public string Inside { get; set; } = "";

    /// <summary>Drawn by a browser engine: a web page, or an app built like one.</summary>
    public bool Web => Framework is "Chrome" or "Gecko" or "InternetExplorer";
    /// <summary>A web page is a Document that holds the page's controls, not a text area.</summary>
    public bool Page => Type == Kind.Document && (Web || Aria is "document" or "application");
    /// <summary>Text can go in here, as the app itself says.</summary>
    public bool Editable => Type switch
    {
        Kind.Edit => !(Values && ReadOnly),
        Kind.Document => Page ? Values && !ReadOnly : !(Values && ReadOnly),
        // Those of Windows programs that can be typed into do not all have a text interface. A web page's has, or it takes no text.
        Kind.ComboBox => !Fixed && (Texts || Open || Framework == "WPF" && Values) && !(Values && ReadOnly),
        Kind.Spinner => Web && !(Values && ReadOnly),
        // A rich text box on a web page is often a plain box that the page made editable.
        Kind.Group or Kind.Text or Kind.Custom or Kind.Pane => Web && Focusable && Values && !ReadOnly,
        _ => false,
    };
}

/// <summary>UI Automation control types.</summary>
internal static class Kind
{
    public const int Button = 50000, CheckBox = 50002, ComboBox = 50003, Edit = 50004, Link = 50005, Image = 50006, ListItem = 50007, List = 50008,
        Menu = 50009, MenuBar = 50010, MenuItem = 50011, ProgressBar = 50012, Radio = 50013, ScrollBar = 50014, Slider = 50015, Spinner = 50016,
        StatusBar = 50017, TabItem = 50019, Text = 50020, ToolTip = 50022, TreeItem = 50024, Custom = 50025, Group = 50026, Thumb = 50027,
        DataItem = 50029, Document = 50030, SplitButton = 50031, Window = 50032, Pane = 50033, HeaderItem = 50035, TitleBar = 50037, Separator = 50038;
}
