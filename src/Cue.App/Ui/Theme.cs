using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using Cue.Core;

namespace Cue.App.Ui;

/// <summary>The colours, as brushes. One set for the stage, one from Windows for high contrast. See docs/DESIGN.md.</summary>
internal sealed class Palette
{
    public required SolidColorBrush Blackout { get; init; }
    public required SolidColorBrush Wings { get; init; }
    public required SolidColorBrush Raised { get; init; }
    public required SolidColorBrush Rail { get; init; }
    public required SolidColorBrush Edge { get; init; }
    public required SolidColorBrush Limelight { get; init; }
    public required SolidColorBrush Dimmer { get; init; }
    public required SolidColorBrush Dust { get; init; }
    public required SolidColorBrush Amber { get; init; }
    public required SolidColorBrush AmberHot { get; init; }
    public required SolidColorBrush OnAmber { get; init; }
    public required SolidColorBrush Link { get; init; }
    public required SolidColorBrush Standby { get; init; }
    public bool HighContrast { get; init; }

    public static Palette Stage { get; } = new()
    {
        Blackout = Hex("#10131A"), Wings = Hex("#191E28"), Raised = Hex("#232A37"), Rail = Hex("#2C3442"), Edge = Hex("#6B7486"),
        Limelight = Hex("#F4EFE6"), Dimmer = Hex("#ABB2C0"), Dust = Hex("#949CAC"),
        Amber = Hex("#FFBE86"), AmberHot = Hex("#FFD3AB"), OnAmber = Hex("#1A1209"), Link = Hex("#FFBE86"), Standby = Hex("#FF9384"),
    };

    public static Palette FromWindows() => new()
    {
        Blackout = Solid(SystemColors.WindowColor), Wings = Solid(SystemColors.WindowColor), Raised = Solid(SystemColors.WindowColor),
        Rail = Solid(SystemColors.WindowTextColor), Edge = Solid(SystemColors.WindowTextColor),
        Limelight = Solid(SystemColors.WindowTextColor), Dimmer = Solid(SystemColors.WindowTextColor), Dust = Solid(SystemColors.WindowTextColor),
        Amber = Solid(SystemColors.HighlightColor), AmberHot = Solid(SystemColors.HighlightColor), OnAmber = Solid(SystemColors.HighlightTextColor),
        Link = Solid(SystemColors.HotTrackColor), Standby = Solid(SystemColors.WindowTextColor), HighContrast = true,
    };

    public static SolidColorBrush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static SolidColorBrush Hex(string s) => Solid((Color)ColorConverter.ConvertFromString(s));

    /// <summary>The brushes under the names Styles.xaml uses.</summary>
    public ResourceDictionary ForXaml() => new()
    {
        ["Cue.Blackout"] = Blackout, ["Cue.Wings"] = Wings, ["Cue.Raised"] = Raised, ["Cue.Rail"] = Rail, ["Cue.Edge"] = Edge,
        ["Cue.Limelight"] = Limelight, ["Cue.Dimmer"] = Dimmer, ["Cue.Dust"] = Dust, ["Cue.Amber"] = Amber, ["Cue.AmberHot"] = AmberHot,
        ["Cue.OnAmber"] = OnAmber, ["Cue.Link"] = Link, ["Cue.Standby"] = Standby,
    };
}

/// <summary>What every window of Cue shares: the palette in force, the fonts and the control styles.</summary>
internal static class Theme
{
    private static Palette? windows;
    /// <summary>The colours to use now. Follows high contrast; windows rebuild when <see cref="Changed"/> comes.</summary>
    public static Palette Now => Forced ?? (SystemParameters.HighContrast ? windows ??= Palette.FromWindows() : Palette.Stage);
    /// <summary>For the checks: draw with these colours whatever Windows is set to.</summary>
    internal static Palette? Forced { get; set; }

    /// <summary>High contrast went on or off, or its colours changed. On the UI thread.</summary>
    public static event Action? Changed;

    static Theme()
    {
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(SystemParameters.HighContrast)) return;
            windows = null;
            try { Changed?.Invoke(); } catch (Exception x) { Log.Error("theme", x); }
        };
    }

    public static FontFamily Text { get; } = new("Segoe UI Variable Text, Segoe UI");
    public static FontFamily Display { get; } = new("Segoe UI Variable Display, Segoe UI");
    public static FontFamily Mono { get; } = new("Cascadia Mono, Consolas, Courier New");

    private static FontFamily? marquee;
    /// <summary>The sign letters. A plain condensed face of Windows until <see cref="LoadFont"/> is done, or when it fails.</summary>
    public static FontFamily Marquee => marquee ??= LoadFont();

    /// <summary>
    /// WPF reads a font only from a file or a compiled resource, so the font inside the app is written once to Cue's own
    /// folder. The name holds a hash: a new version of the font gets a new file and never fights with one in use.
    /// </summary>
    public static FontFamily LoadFont()
    {
        const string fallback = "Bahnschrift, Segoe UI Semibold, Segoe UI";
        try
        {
            if (Assets.Bytes("marquee") is not { Length: > 0 } bytes) return new(fallback);
            var folder = Path.Combine(DataFolders.Default.Local, "ui", Convert.ToHexString(SHA256.HashData(bytes))[..10].ToLowerInvariant());
            var file = Path.Combine(folder, "marquee.ttf");
            if (!File.Exists(file) || new FileInfo(file).Length != bytes.Length)
            {
                Directory.CreateDirectory(folder);
                var part = file + "." + Environment.ProcessId;
                File.WriteAllBytes(part, bytes);
                File.Move(part, file, true);
            }
            _ = new GlyphTypeface(new Uri(file));   // throws when the file is not a font
            return new(new Uri(folder + Path.DirectorySeparatorChar), "./#Cue Marquee, " + fallback);
        }
        catch (Exception e) { Log.Error("title font", e); return new(fallback); }
    }

    /// <summary>Reads the font from disk away from the UI thread, before a window needs it.</summary>
    public static Task WarmAsync() => Task.Run(() => { marquee ??= LoadFont(); });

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
