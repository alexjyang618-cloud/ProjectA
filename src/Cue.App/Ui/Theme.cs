using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using Cue.Core;
using Microsoft.Win32;

namespace Cue.App.Ui;

/// <summary>The colours, as brushes: a light and a dark set, and one from Windows for high contrast. See docs/DESIGN.md.</summary>
internal sealed class Palette
{
    /// <summary>The ground of a window.</summary>
    public required SolidColorBrush Ground { get; init; }
    /// <summary>The list of pages beside it.</summary>
    public required SolidColorBrush Side { get; init; }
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
    /// <summary>Hints. Only on Ground and Side.</summary>
    public required SolidColorBrush Faint { get; init; }
    /// <summary>The one main button: ink on paper, turned around.</summary>
    public required SolidColorBrush Main { get; init; }
    public required SolidColorBrush MainHot { get; init; }
    public required SolidColorBrush OnMain { get; init; }
    /// <summary>What is on, ticked, chosen or has the focus.</summary>
    public required SolidColorBrush Accent { get; init; }
    public required SolidColorBrush AccentHot { get; init; }
    public required SolidColorBrush OnAccent { get; init; }
    /// <summary>The ground of the page that is chosen.</summary>
    public required SolidColorBrush Tint { get; init; }
    public required SolidColorBrush OnTint { get; init; }
    public required SolidColorBrush Link { get; init; }
    /// <summary>Always with words, never alone.</summary>
    public required SolidColorBrush Trouble { get; init; }
    /// <summary>The milk in the glass of the overlay, over what is blurred behind it.</summary>
    public required SolidColorBrush Glass { get; init; }
    /// <summary>The bright line just inside its edge, and the dark one just outside.</summary>
    public required SolidColorBrush GlassRim { get; init; }
    public required SolidColorBrush GlassEdge { get; init; }
    /// <summary>The same milk with nothing behind it to blur: where Windows is told to do without transparency, or the screen cannot be read.</summary>
    public required SolidColorBrush Paper { get; init; }
    public required SolidColorBrush Orb { get; init; }
    public required SolidColorBrush OrbTrouble { get; init; }
    public required SolidColorBrush OrbDots { get; init; }
    /// <summary>Keeps the orb apart from a dark window.</summary>
    public required SolidColorBrush OrbEdge { get; init; }
    public bool HighContrast { get; init; }
    public bool Dark { get; init; }

    public static Palette Light { get; } = new()
    {
        Ground = Hex("#FFFFFF"), Side = Hex("#F4F6F9"), Sheet = Hex("#FFFFFF"), Field = Hex("#0F112244"), Hover = Hex("#1A112244"), Line = Hex("#E3E8EF"), Edge = Hex("#8490A1"),
        Ink = Hex("#11151C"), Soft = Hex("#4A5463"), Faint = Hex("#5F6B7B"), Main = Hex("#11151C"), MainHot = Hex("#2B323E"), OnMain = Hex("#FFFFFF"),
        Accent = Hex("#1068D8"), AccentHot = Hex("#0C57B8"), OnAccent = Hex("#FFFFFF"), Tint = Hex("#DFEAFA"), OnTint = Hex("#11151C"), Link = Hex("#0F62C9"), Trouble = Hex("#C4302B"),
        Glass = Hex("#CCFAFBFD"), GlassRim = Hex("#80FFFFFF"), GlassEdge = Hex("#17112244"), Paper = Hex("#FBFCFF"),
        Orb = Hex("#11151C"), OrbTrouble = Hex("#D2342F"), OrbDots = Hex("#FFFFFF"), OrbEdge = Hex("#29FFFFFF"),
    };

    public static Palette Night { get; } = new()
    {
        Ground = Hex("#1B1E24"), Side = Hex("#16181D"), Sheet = Hex("#282C35"), Field = Hex("#14FFFFFF"), Hover = Hex("#24FFFFFF"), Line = Hex("#30353F"), Edge = Hex("#7A8596"),
        Ink = Hex("#F3F5F8"), Soft = Hex("#B9C1CD"), Faint = Hex("#9AA3B0"), Main = Hex("#F3F5F8"), MainHot = Hex("#D7DCE4"), OnMain = Hex("#11151C"),
        Accent = Hex("#6CB0FF"), AccentHot = Hex("#93C5FF"), OnAccent = Hex("#0B1220"), Tint = Hex("#25354B"), OnTint = Hex("#F3F5F8"), Link = Hex("#8CC2FF"), Trouble = Hex("#FF8A80"),
        Glass = Hex("#DB20242C"), GlassRim = Hex("#1AFFFFFF"), GlassEdge = Hex("#59000000"), Paper = Hex("#20242C"),
        Orb = Hex("#11151C"), OrbTrouble = Hex("#D2342F"), OrbDots = Hex("#FFFFFF"), OrbEdge = Hex("#29FFFFFF"), Dark = true,
    };

    public static Palette FromWindows() => Contrast(SystemColors.WindowColor, SystemColors.WindowTextColor, SystemColors.HighlightColor, SystemColors.HighlightTextColor, SystemColors.HotTrackColor);

    /// <summary>High contrast has five colours, and everything is one of them.</summary>
    public static Palette Contrast(Color window, Color text, Color chosen, Color onChosen, Color link)
    {
        SolidColorBrush w = Solid(window), t = Solid(text), c = Solid(chosen), o = Solid(onChosen);
        return new()
        {
            Ground = w, Side = w, Sheet = w, Field = w, Hover = w, Line = t, Edge = t, Ink = t, Soft = t, Faint = t, Main = c, MainHot = c, OnMain = o,
            Accent = c, AccentHot = c, OnAccent = o, Tint = c, OnTint = o, Link = Solid(link), Trouble = t, Glass = w, GlassRim = w, GlassEdge = t, Paper = w,
            Orb = t, OrbTrouble = t, OrbDots = w, OrbEdge = w, HighContrast = true, Dark = window.R + window.G + window.B < 384,
        };
    }

    public static SolidColorBrush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static SolidColorBrush Hex(string s) => Solid((Color)ColorConverter.ConvertFromString(s));

    /// <summary>The brushes under the names Styles.xaml uses.</summary>
    public ResourceDictionary ForXaml() => new()
    {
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

    /// <summary>Windows' "Transparency effects". Off means: nothing see-through, so no glass.</summary>
    public static bool Transparency { get; private set; } = Reads("EnableTransparency", 1) != 0;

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
        var (nowDark, nowClear) = (Reads("AppsUseLightTheme", 1) == 0, Reads("EnableTransparency", 1) != 0);
        // Another high contrast theme keeps "high contrast" on and only brings other colours.
        var recoloured = windows is { } w && SystemParameters.HighContrast && (w.Ground.Color != SystemColors.WindowColor || w.Ink.Color != SystemColors.WindowTextColor || w.Accent.Color != SystemColors.HighlightColor);
        if (nowDark == dark && nowClear == Transparency && !recoloured) return;
        (dark, Transparency) = (nowDark, nowClear);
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
