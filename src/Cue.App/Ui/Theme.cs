using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using Cue.Core;
using Cue.Core.Look;
using Microsoft.Win32;

namespace Cue.App.Ui;

/// <summary>The colours, as brushes: a light and a dark set, and one from Windows for high contrast. See docs/DESIGN.md.</summary>
internal sealed record Palette
{
    /// <summary>Paper: fields, and what is drawn on a colour.</summary>
    public required SolidColorBrush Ground { get; init; }
    /// <summary>The page of a window, and the cards on it that hold what belongs together.</summary>
    public required SolidColorBrush Page { get; init; }
    public required SolidColorBrush Card { get; init; }
    /// <summary>The list of pages beside it, where Windows does not lay its own glass behind it.</summary>
    public required SolidColorBrush Side { get; init; }
    /// <summary>The thin line around that pane, as strong at the top as at the foot.</summary>
    public required SolidColorBrush Rim { get; init; }
    /// <summary>The same as a veil over the glass that Windows lays behind it, so that its words can be read over any desktop.</summary>
    public SolidColorBrush SideVeil => Solid(Color.FromArgb(Dark ? (byte)0xB8 : (byte)0xB0, Side.Color.R, Side.Color.G, Side.Color.B));
    /// <summary>What opens above a window: lists, tooltips. Never see-through.</summary>
    public required SolidColorBrush Sheet { get; init; }
    /// <summary>Fields, code, the exact text of a question. See-through, so it sits as well on glass as on the ground.</summary>
    public required SolidColorBrush Field { get; init; }
    /// <summary>Under the pointer, and quiet buttons. See-through too.</summary>
    public required SolidColorBrush Hover { get; init; }
    public required SolidColorBrush Line { get; init; }
    /// <summary>Outlines of controls that must be seen (3:1).</summary>
    public required SolidColorBrush Edge { get; init; }
    public required SolidColorBrush Ink { get; init; }
    public required SolidColorBrush Soft { get; init; }
    /// <summary>The ground of quiet buttons, lists and segments, and what is raised from it: the chosen segment.</summary>
    public required SolidColorBrush Fill { get; init; }
    public required SolidColorBrush Raised { get; init; }
    public required SolidColorBrush OnRaised { get; init; }
    /// <summary>Around quiet buttons and lists. Only high contrast, which has no fills, shows it.</summary>
    public required SolidColorBrush Outline { get; init; }
    /// <summary>A switch: its slot when off and when on (a slider, too), and its knob.</summary>
    public required SolidColorBrush Off { get; init; }
    public required SolidColorBrush On { get; init; }
    public required SolidColorBrush Knob { get; init; }
    public required SolidColorBrush KnobOn { get; init; }
    /// <summary>The small shadow under what is raised.</summary>
    public required SolidColorBrush Lift { get; init; }
    /// <summary>Hints. Only on Ground, Card and Side.</summary>
    public required SolidColorBrush Faint { get; init; }
    /// <summary>The one main button: ink on paper, turned around.</summary>
    public required SolidColorBrush Main { get; init; }
    public required SolidColorBrush MainHot { get; init; }
    public required SolidColorBrush OnMain { get; init; }
    /// <summary>What is on, ticked, chosen or has the focus.</summary>
    public required SolidColorBrush Accent { get; init; }
    public required SolidColorBrush AccentHot { get; init; }
    public required SolidColorBrush OnAccent { get; init; }
    /// <summary>The ground of the page that is chosen in the list, on glass.</summary>
    public required SolidColorBrush Chosen { get; init; }
    public required SolidColorBrush OnChosen { get; init; }
    /// <summary>A chosen thing in a list that opens, in high contrast.</summary>
    public required SolidColorBrush Tint { get; init; }
    public required SolidColorBrush OnTint { get; init; }
    public required SolidColorBrush Link { get; init; }
    /// <summary>Always with words, never alone.</summary>
    public required SolidColorBrush Trouble { get; init; }
    /// <summary>The tint of the glass of the overlay, over what is blurred behind it. The same all over: painted light on it looks cheap.</summary>
    public required Color Glass { get; init; }
    /// <summary>The colour of its shadow.</summary>
    public uint GlassShade => Dark ? 0x000000u : 0x0B1A33u;
    /// <summary>The thin line just inside its edge, as strong at the top as at the foot. And the dark one just outside.</summary>
    public required SolidColorBrush GlassRim { get; init; }
    public required SolidColorBrush GlassEdge { get; init; }
    /// <summary>The same glass with nothing behind it to blur: where Windows is told to do without transparency, or cannot do it.</summary>
    public required SolidColorBrush Paper { get; init; }
    /// <summary>Second rank on glass. What lies behind may shine through, so it stands closer to the ink than <see cref="Soft"/>.</summary>
    public required SolidColorBrush GlassSoft { get; init; }
    /// <summary>A link on glass, for the same reason.</summary>
    public required SolidColorBrush GlassLink { get; init; }
    /// <summary>Hairlines on glass: see-through too, or they would vanish on some grounds.</summary>
    public required SolidColorBrush GlassLine { get; init; }
    /// <summary>The orb, and the orb when something went wrong.</summary>
    public required OrbInk Bead { get; init; }
    public required OrbInk BeadTrouble { get; init; }
    public bool HighContrast { get; init; }
    public bool Dark { get; init; }

    public static Palette Light { get; } = new()
    {
        Page = Hex("#F2F4F7"), Card = Hex("#FFFFFF"), Fill = Hex("#12112244"), Outline = Hex("#00FFFFFF"), Raised = Hex("#FFFFFF"), OnRaised = Hex("#11151C"), Off = Hex("#D3D9E2"), On = Hex("#1068D8"), Knob = Hex("#FFFFFF"), KnobOn = Hex("#FFFFFF"), Lift = Hex("#2E0B1A33"), Chosen = Hex("#1C112244"), OnChosen = Hex("#11151C"),
        Ground = Hex("#FFFFFF"), Side = Hex("#E8ECF2"), Rim = Hex("#140B1A33"), Sheet = Hex("#FFFFFF"), Field = Hex("#0F112244"), Hover = Hex("#1A112244"), Line = Hex("#E4E8EE"), Edge = Hex("#8490A1"),
        Ink = Hex("#11151C"), Soft = Hex("#4A5463"), Faint = Hex("#5F6B7B"), Main = Hex("#11151C"), MainHot = Hex("#2B323E"), OnMain = Hex("#FFFFFF"),
        Accent = Hex("#1068D8"), AccentHot = Hex("#0C57B8"), OnAccent = Hex("#FFFFFF"), Tint = Hex("#DFEAFA"), OnTint = Hex("#11151C"), Link = Hex("#0F62C9"), Trouble = Hex("#C4302B"),
        Glass = Of("#94FBFCFE"), GlassRim = Hex("#8CFFFFFF"), GlassEdge = Hex("#1F0B1A33"), Paper = Hex("#F7F9FC"), GlassSoft = Hex("#333C49"), GlassLink = Hex("#0A4CA6"), GlassLine = Hex("#24112244"),
        Bead = new()
        {
            Dots = 0xF0101828, Paper = 0xFFE9EDF3, Tint = 0x80FBFCFE, Edge = 0x8CFFFFFF, Hair = 0x1F0B1A33, Shade = 0xFF0B1A33, Shadow = 0.20, Track = 0x24112244, Arc = 0xFF11151C,
        },
        BeadTrouble = Red with { Hair = 0x1F0B1A33, Shade = 0xFF0B1A33, Shadow = 0.20 },
    };

    public static Palette Night { get; } = new()
    {
        Page = Hex("#1B1E24"), Card = Hex("#262A33"), Fill = Hex("#1AFFFFFF"), Outline = Hex("#00FFFFFF"), Raised = Hex("#5A6270"), OnRaised = Hex("#FFFFFF"), Off = Hex("#434A57"), On = Hex("#3585EA"), Knob = Hex("#F3F5F8"), KnobOn = Hex("#FFFFFF"), Lift = Hex("#66000000"), Chosen = Hex("#26FFFFFF"), OnChosen = Hex("#FFFFFF"),
        Ground = Hex("#1B1E24"), Side = Hex("#23272F"), Rim = Hex("#1AFFFFFF"), Sheet = Hex("#282C35"), Field = Hex("#14FFFFFF"), Hover = Hex("#24FFFFFF"), Line = Hex("#363C47"), Edge = Hex("#7A8596"),
        Ink = Hex("#F3F5F8"), Soft = Hex("#B9C1CD"), Faint = Hex("#9AA3B0"), Main = Hex("#F3F5F8"), MainHot = Hex("#D7DCE4"), OnMain = Hex("#11151C"),
        Accent = Hex("#6CB0FF"), AccentHot = Hex("#93C5FF"), OnAccent = Hex("#0B1220"), Tint = Hex("#25354B"), OnTint = Hex("#F3F5F8"), Link = Hex("#8CC2FF"), Trouble = Hex("#FF8A80"),
        Glass = Of("#94181C24"), GlassRim = Hex("#26FFFFFF"), GlassEdge = Hex("#66000000"), Paper = Hex("#262A33"), GlassSoft = Hex("#CDD4DE"), GlassLink = Hex("#9CCBFF"), GlassLine = Hex("#29FFFFFF"),
        Bead = new()
        {
            Dots = 0xF7FFFFFF, Paper = 0xFF333A46, Tint = 0x8C181C24, Edge = 0x26FFFFFF, Hair = 0x66000000, Shade = 0xFF000000, Shadow = 0.40, Track = 0x3DFFFFFF, Arc = 0xFFF3F5F8,
        },
        BeadTrouble = Red with { Hair = 0x66000000, Shade = 0xFF000000, Shadow = 0.40 }, Dark = true,
    };

    /// <summary>Red glass, the same by day and by night: it has to be known at once.</summary>
    private static OrbInk Red => new()
    {
        Dots = 0xFFFFFFFF, Paper = 0xFFD2342F, Tint = 0xDBD2342F, Edge = 0x59FFFFFF, Track = 0x4DFFFFFF, Arc = 0xFFFFFFFF,
    };

    /// <summary>These colours for words that stand on glass.</summary>
    public Palette OnGlass => HighContrast ? this : this with { Soft = GlassSoft, Faint = GlassSoft, Link = GlassLink, Line = GlassLine };

    public static Palette FromWindows() => Contrast(SystemColors.WindowColor, SystemColors.WindowTextColor, SystemColors.HighlightColor, SystemColors.HighlightTextColor, SystemColors.HotTrackColor);

    /// <summary>High contrast has five colours, and everything is one of them.</summary>
    public static Palette Contrast(Color window, Color text, Color chosen, Color onChosen, Color link)
    {
        SolidColorBrush w = Solid(window), t = Solid(text), c = Solid(chosen), o = Solid(onChosen);
        uint Bits(Color c) => 0xFF000000 | (uint)(c.R << 16 | c.G << 8 | c.B);
        // The disc in the colour of the text with dots in that of the window, and an edge that keeps it apart from both.
        var flat = new OrbInk { Dots = Bits(window), Paper = Bits(text), Edge = Bits(window), Track = Bits(window), Arc = Bits(text), Flat = true };
        return new()
        {
            Page = w, Card = w, Fill = w, Outline = t, Raised = c, OnRaised = o, Off = w, On = c, Knob = t, KnobOn = o, Lift = w, Chosen = c, OnChosen = o,
            Ground = w, Side = w, Rim = t, Sheet = w, Field = w, Hover = w, Line = t, Edge = t, Ink = t, Soft = t, Faint = t, Main = c, MainHot = c, OnMain = o,
            Accent = c, AccentHot = c, OnAccent = o, Tint = c, OnTint = o, Link = Solid(link), Trouble = t, Glass = window, GlassRim = w, GlassEdge = t, Paper = w, GlassSoft = t, GlassLink = Solid(link), GlassLine = t,
            Bead = flat, BeadTrouble = flat, HighContrast = true, Dark = window.R + window.G + window.B < 384,
        };
    }

    public static SolidColorBrush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static Color Of(string s) => (Color)ColorConverter.ConvertFromString(s);
    private static SolidColorBrush Hex(string s) => Solid(Of(s));

    /// <summary>The brushes under the names Styles.xaml uses.</summary>
    public ResourceDictionary ForXaml() => new()
    {
        ["Cue.Page"] = Page, ["Cue.Card"] = Card, ["Cue.Fill"] = Fill, ["Cue.Outline"] = Outline, ["Cue.Raised"] = Raised, ["Cue.OnRaised"] = OnRaised, ["Cue.Off"] = Off, ["Cue.On"] = On, ["Cue.Knob"] = Knob, ["Cue.KnobOn"] = KnobOn, ["Cue.Lift"] = Lift, ["Cue.Chosen"] = Chosen, ["Cue.OnChosen"] = OnChosen,
        ["Cue.Ground"] = Ground, ["Cue.Side"] = Side, ["Cue.Sheet"] = Sheet, ["Cue.Field"] = Field, ["Cue.Hover"] = Hover, ["Cue.Line"] = Line, ["Cue.Edge"] = Edge,
        ["Cue.Ink"] = Ink, ["Cue.Soft"] = Soft, ["Cue.Faint"] = Faint, ["Cue.MainGround"] = Main, ["Cue.MainHot"] = MainHot, ["Cue.OnMain"] = OnMain,
        ["Cue.Accent"] = Accent, ["Cue.AccentHot"] = AccentHot, ["Cue.OnAccent"] = OnAccent, ["Cue.Tint"] = Tint, ["Cue.OnTint"] = OnTint, ["Cue.Link"] = Link, ["Cue.Trouble"] = Trouble,
    };
}

/// <summary>What every window of Cue shares: the palette in force, the fonts and the control styles.</summary>
internal static class Theme
{
    private const string Personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private static Palette? windows;
    private static bool contrast = SystemParameters.HighContrast;
    private static bool dark = Reads("AppsUseLightTheme", 1) == 0;

    /// <summary>The colours to use now: light or dark as Windows is set for apps, or those of high contrast. Windows rebuild when <see cref="Changed"/> comes.</summary>
    public static Palette Now => Forced ?? (SystemParameters.HighContrast ? windows ??= Palette.FromWindows() : dark ? Palette.Night : Palette.Light);
    /// <summary>For what is drawn right on another program: the colours that are seen there, which need not be those of Windows' mode. A dark player on a light desktop.</summary>
    /// <param name="ground">It is dark there. Null: not known.</param>
    public static Palette On(bool? ground) => Now is var now && (now.HighContrast || ground is null) ? now : ground.Value ? Palette.Night : Palette.Light;
    /// <summary>For the checks: draw with these colours whatever Windows is set to.</summary>
    internal static Palette? Forced { get; set; }
    /// <summary>For the checks: as if the owner had just changed Windows' colours.</summary>
    internal static void Force(Palette? palette) { Forced = palette; Tell(); }

    /// <summary>Whether anything may be see-through: not with Windows' "Transparency effects" off.</summary>
    public static bool Transparency => Clear ?? clear.See;
    /// <summary>Whether Windows gives its own windows acrylic just now. Not while it saves energy, and not over a remote connection.</summary>
    public static bool Acrylic => Clear ?? clear.Blurs;
    private static (bool See, bool Blurs) clear = MayBeClear();
    /// <summary>For the checks: as if Windows were set that way.</summary>
    internal static bool? Clear { get; set; }

    /// <summary>The owner looks at this PC from another one.</summary>
    public static bool Remote => SystemParameters.IsRemoteSession;
    /// <summary>Windows saves energy.</summary>
    public static bool Saving => UiNative.GetSystemPowerStatus(out var power) && power.Saver == 1;

    private static (bool, bool) MayBeClear() => Reads("EnableTransparency", 1) != 0 ? (true, !Remote && !Saving) : (false, false);

    /// <summary>Light became dark, high contrast went on or off, or its colours changed. On the UI thread.</summary>
    public static event Action? Changed;

    static Theme()
    {
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(SystemParameters.HighContrast)) return;
            // It is also said when nothing about it changed, with any other change of Windows' look.
            var was = contrast;
            contrast = SystemParameters.HighContrast;
            if (!was && !contrast) return;
            windows = null;
            Tell();
        };
    }

    /// <summary>Windows says that some setting of its look changed. Cue's own window hears it and asks here. On the UI thread.</summary>
    public static void Recheck()
    {
        var (nowDark, nowClear) = (Reads("AppsUseLightTheme", 1) == 0, MayBeClear());
        // Another high contrast theme keeps "high contrast" on and only brings other colours.
        var recoloured = windows is { } w && SystemParameters.HighContrast && (w.Ground.Color != SystemColors.WindowColor || w.Ink.Color != SystemColors.WindowTextColor || w.Accent.Color != SystemColors.HighlightColor);
        if (nowDark == dark && nowClear == clear && !recoloured) return;
        (dark, clear) = (nowDark, nowClear);
        if (recoloured) windows = null;
        Tell();
    }

    private static void Tell() { try { Changed?.Invoke(); } catch (Exception x) { Log.Error("theme", x); } }

    private static int Reads(string value, int or)
    {
        try { return Registry.GetValue(Personalize, value, or) is int i ? i : or; }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException) { return or; }
    }

    // ---- fonts ----

    private static readonly string[] Files = ["inter-regular", "inter-medium", "inter-semibold", "inter-display-semibold", "inter-regular-ext", "inter-medium-ext", "inter-semibold-ext", "inter-display-semibold-ext"];
    private static readonly Lazy<(FontFamily Text, FontFamily Display)> Fonts = new(LoadFonts);

    /// <summary>Everything that is read. Regular, Medium and SemiBold are drawn weights; others would be faked.</summary>
    public static FontFamily Text => Fonts.Value.Text;
    /// <summary>Large type, from about 24 up. SemiBold only.</summary>
    public static FontFamily Display => Fonts.Value.Display;
    public static FontFamily Mono { get; } = new("Cascadia Mono, Consolas, Courier New");

    /// <summary>
    /// WPF reads a font only from a file or a compiled resource, so the fonts inside the app are written once to Cue's own
    /// folder. Its name holds a hash: new versions get a new folder and never fight with files in use. Letters that Inter does
    /// not have come from Windows' own font, one by one.
    /// </summary>
    private static (FontFamily, FontFamily) LoadFonts()
    {
        const string text = "Segoe UI Variable Text, Segoe UI", display = "Segoe UI Variable Display, Segoe UI Semibold, Segoe UI";
        try
        {
            var fonts = Files.Select(f => (Name: f + ".ttf", Bytes: Assets.Bytes(f) ?? [])).ToList();
            if (fonts.Any(f => f.Bytes.Length == 0)) return (new(text), new(display));
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var f in fonts) hash.AppendData(f.Bytes);
            var home = Path.Combine(DataFolders.Default.Local, "ui");
            var folder = Path.Combine(home, Convert.ToHexString(hash.GetHashAndReset())[..10].ToLowerInvariant());
            Directory.CreateDirectory(folder);
            foreach (var (name, bytes) in fonts)
            {
                var file = Path.Combine(folder, name);
                if (!File.Exists(file) || new FileInfo(file).Length != bytes.Length)
                {
                    // Outside the folder until it is whole: WPF reads every file in it.
                    var part = Path.Combine(home, $"{name}.{Environment.ProcessId}");
                    File.WriteAllBytes(part, bytes);
                    File.Move(part, file, true);
                }
            }
            // Throws when a file is not a font. Only now that all are there: to look at one, WPF reads its whole folder, and Windows
            // remembers what was in it.
            foreach (var (name, _) in fonts) _ = new GlyphTypeface(new Uri(Path.Combine(folder, name)));
            var here = new Uri(folder + Path.DirectorySeparatorChar);
            return (new(here, $"./#Cue Inter, ./#Cue Inter Ext, {text}"), new(here, $"./#Cue Inter Display, ./#Cue Inter Display Ext, {display}"));
        }
        catch (Exception e) { Log.Error("fonts", e); return (new(text), new(display)); }
    }

    /// <summary>Reads the fonts from disk away from the UI thread, before a window needs them.</summary>
    public static Task WarmAsync() => Task.Run(() => { _ = Fonts.Value; Cue.Core.Look.OrbField.Warm(); });

    // ---- styles ----

    private static ResourceDictionary? styles;
    private static bool noStyles;
    /// <summary>The control styles from Styles.xaml, or null when they cannot be read: then controls keep the look of Windows.</summary>
    private static ResourceDictionary? Styles()
    {
        if (styles is not null || noStyles) return styles;
        try { styles = (ResourceDictionary)Application.LoadComponent(new Uri("/Cue;component/Ui/Styles.xaml", UriKind.Relative)); }
        catch (Exception e) { noStyles = true; Log.Error("styles", e); }
        return styles;
    }

    /// <summary>Gives an element (and everything in it) Cue's brushes and styles. Call again after <see cref="Changed"/>.</summary>
    public static void Dress(FrameworkElement e)
    {
        e.Resources.MergedDictionaries.Clear();
        e.Resources.MergedDictionaries.Add(Now.ForXaml());
        if (Styles() is { } s) e.Resources.MergedDictionaries.Add(s);
        TextOptions.SetTextFormattingMode(e, TextFormattingMode.Ideal);
        e.UseLayoutRounding = true;
        e.SnapsToDevicePixels = true;
        // Layout runs left to right in every Windows language, and the text is English.
        e.Language = System.Windows.Markup.XmlLanguage.GetLanguage("en-US");
    }

    public static Style? Style(string key) => Styles()?[key] as Style;
}
