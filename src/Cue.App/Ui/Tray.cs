// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Cue.Core;
using Microsoft.Win32;
using Color = System.Drawing.Color;
using Forms = System.Windows.Forms;
using MediaColor = System.Windows.Media.Color;
using Pen = System.Drawing.Pen;

namespace Cue.App.Ui;

/// <summary>The icon by the clock and its menu. A left click opens the typed box, a right click the menu.</summary>
public sealed class Tray : IDisposable
{
    public event Action? Talk;
    public event Action? Type;
    public event Action<string>? OpenScene;
    /// <summary>The open scene is to be put away.</summary>
    public event Action? WrapScene;
    public event Action<bool>? Pause;
    public event Action? OpenSettings;
    /// <summary>The line about a problem was clicked.</summary>
    public event Action? Fix;
    public event Action? Quit;

    private readonly Dispatcher ui;
    private Forms.NotifyIcon icon = null!;
    private Forms.ContextMenuStrip menu = null!;
    private Forms.ToolStripMenuItem talk = null!, type = null!, scenes = null!, usage = null!, pause = null!, problem = null!, waking = null!;
    private Icon? image;
    private TrayState state = new([], "");
    private bool gone;

    public Tray(Dispatcher ui)
    {
        this.ui = ui;
        if (ui.CheckAccess()) Build(); else ui.Invoke(Build);
    }

    /// <summary>For the checks.</summary>
    internal Forms.ContextMenuStrip Menu => menu;

    private void Build()
    {
        menu = new() { ShowImageMargin = false, ShowCheckMargin = false, Padding = new(4, 6, 4, 6) };
        menu.Font = new Font("Segoe UI", 9.75f);
        problem = Item("", () => Fix?.Invoke());
        problem.Visible = false;
        talk = Item("Talk", () => Talk?.Invoke());
        type = Item("Type", () => Type?.Invoke());
        scenes = Item("Scenes", null);
        usage = Item("", null);
        usage.Enabled = false;
        waking = Item("Listening for “Hey Cue”", null);
        waking.Enabled = false;
        pause = Item("Pause", () => Pause?.Invoke(!state.Paused));
        menu.Items.AddRange([problem, talk, type, scenes, new Forms.ToolStripSeparator(), waking, usage, pause, Item("Settings", () => OpenSettings?.Invoke()), new Forms.ToolStripSeparator(), Item("Quit Cue", () => Quit?.Invoke())]);
        menu.Opening += (_, _) => Dress();
        menu.Opened += Round;
        scenes.DropDown.Opened += Round;
        icon = new() { Text = "Cue", ContextMenuStrip = menu };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Safely(() => Type?.Invoke()); };
        SystemEvents.UserPreferenceChanged += OnPreference;
        Fill();
        icon.Visible = true;
    }

    private static Forms.ToolStripMenuItem Item(string text, Action? click)
    {
        var item = new Forms.ToolStripMenuItem(text) { Padding = new(6, 4, 6, 4) };
        if (click is not null) item.Click += (_, _) => Safely(click);
        return item;
    }

    /// <summary>From any thread.</summary>
    public void Update(TrayState now) => ui.BeginInvoke(() => Safely(() => { if (gone) return; state = now; Fill(); }));

    private void Fill()
    {
        problem.Text = Short(state.Problem ?? "", 70).Replace("&", "&&");
        problem.Visible = state.Problem is not null;
        // A key that does nothing now is not shown.
        var works = !state.Paused && !state.Waiting;
        talk.Text = "Talk"; talk.ShortcutKeyDisplayString = works ? "Hold " + state.TalkKey : ""; talk.Enabled = !state.Paused;
        type.Text = "Type"; type.ShortcutKeyDisplayString = works ? state.TypeKey : "";
        scenes.DropDownItems.Clear();
        if (state.OpenNow is { } now)
        {
            scenes.DropDownItems.Add(new Forms.ToolStripMenuItem($"{Short(now, 40).Replace("&", "&&")} is open") { Enabled = false, Padding = new(6, 4, 6, 4) });
            scenes.DropDownItems.Add(Item("Wrap up", () => WrapScene?.Invoke()));
            scenes.DropDownItems.Add(new Forms.ToolStripSeparator());
        }
        foreach (var name in state.Scenes.Take(20)) scenes.DropDownItems.Add(Item(Short(name, 48).Replace("&", "&&"), () => OpenScene?.Invoke(name)));
        if (state.Scenes.Count == 0) scenes.DropDownItems.Add(new Forms.ToolStripMenuItem("No scenes yet. Say \"save this as a scene\".") { Enabled = false });
        if (state.Scenes.Count > 20) scenes.DropDownItems.Add(Item($"{state.Scenes.Count - 20} more in Settings", () => OpenSettings?.Invoke()));
        ((Forms.ToolStripDropDownMenu)scenes.DropDown).ShowImageMargin = false;
        usage.Text = state.UsageToday; usage.Visible = state.UsageToday.Length > 0;
        waking.Visible = state.Waking;
        pause.Text = state.Paused ? "Resume" : "Pause";
        icon.Text = Short(state.Problem is { } p ? "Cue: " + p : state.Paused ? "Cue is paused. Right-click to resume." : state.Waiting ? "Cue: finish the welcome window first" : $"Cue: hold {state.TalkKey} and speak", 120);
        Redraw();
    }

    private static string Short(string s, int most) => s.Length <= most ? s : s[..(most - 3)].TrimEnd() + "...";

    /// <summary>The menu in the colours that are in force now: light, dark, or Windows' own in high contrast.</summary>
    private void Dress()
    {
        var now = Theme.Now;
        menu.RenderMode = Forms.ToolStripRenderMode.System;
        var painter = now.HighContrast ? null : new Painter(now);
        if (painter is not null) menu.Renderer = painter;
        foreach (var strip in new Forms.ToolStrip[] { menu, scenes.DropDown })
        {
            strip.BackColor = painter?.Ground ?? System.Drawing.SystemColors.Menu;
            strip.ForeColor = painter?.Ink ?? System.Drawing.SystemColors.MenuText;
            strip.Font = menu.Font;
        }
    }

    /// <summary>Windows 11 rounds the corners of its own menus, and draws the line around them. Windows 10 does neither.</summary>
    private static bool Rounds { get; } = Environment.OSVersion.Version.Build >= 22000;

    private static void Round(object? sender, EventArgs e)
    {
        const int corners = 33, border = 34, small = 3, usual = -1;
        if (!Rounds || sender is not Forms.ToolStripDropDown { IsHandleCreated: true } strip) return;
        int shape = small, line = usual;
        if (Theme.Now is { HighContrast: false } now) { var c = now.Line.Color; line = c.B << 16 | c.G << 8 | c.R; }
        UiNative.DwmSetWindowAttribute(strip.Handle, corners, ref shape, sizeof(int));
        UiNative.DwmSetWindowAttribute(strip.Handle, border, ref line, sizeof(int));
    }

    // ---- the icon ----

    /// <summary>Explorer says light or dark for the taskbar apart from the apps' own theme.</summary>
    private static bool LightTaskbar()
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1; }
        catch (Exception e) when (e is System.Security.SecurityException or System.IO.IOException or UnauthorizedAccessException) { return false; }
    }

    private void OnPreference(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
            ui.BeginInvoke(() => Safely(() => { if (!gone) Redraw(); }));
    }

    private void Redraw()
    {
        var size = Math.Max(16, Forms.SystemInformation.SmallIconSize.Width);
        using var file = new System.IO.MemoryStream(Ico(Draw(size, LightTaskbar(), state.Paused, state.Problem is not null)));
        var mine = new Icon(file);
        icon.Icon = mine;
        image?.Dispose();
        image = mine;
    }

    /// <summary>
    /// The dots of the orb for each size Windows may ask for, in whole pixels, so every edge is sharp: how far they are apart,
    /// across and down, and how wide each one is, row by row. The app's own icon has the same (Assets/make_icon.py).
    /// </summary>
    private static (int Across, int Down, string[] Rows) Dots(int size) => size switch
    {
        < 20 => (4, 4, ["22", "222", "22"]),
        < 24 => (4, 4, ["222", "2222", "222"]),
        < 32 => (4, 4, ["222", "2222", "22222", "2222", "222"]),
        < 40 => (6, 5, ["222", "2442", "24442", "2442", "222"]),
        < 48 => (8, 7, ["222", "2442", "24642", "2442", "222"]),
        _ => (8, 7, ["444", "4664", "46664", "4664", "444"]),
    };

    /// <summary>The orb in small: a disc in the ink of the taskbar, and its dots are holes. Paused: turned down. Trouble: a red dot at the corner.</summary>
    internal static BitmapSource Draw(int size, bool lightTaskbar, bool paused, bool trouble)
    {
        var ink = lightTaskbar ? Palette.Light.Ink.Color : Colors.White;
        if (paused) ink.A = 110;
        double middle = size / 2.0;
        Geometry orb = new EllipseGeometry(new(middle, middle), middle, middle);
        var holes = new GeometryGroup();
        var (across, down, rows) = Dots(size);
        for (var y = 0; y < rows.Length; y++)
            for (var x = 0; x < rows[y].Length; x++)
            {
                var wide = rows[y][x] - '0';
                var spot = new Rect((int)middle + (2 * x - rows[y].Length + 1) * across / 2 - wide / 2, (int)middle + (2 * y - rows.Length + 1) * down / 2 - wide / 2, wide, wide);
                holes.Children.Add(wide > 2 ? new EllipseGeometry(spot) : new RectangleGeometry(spot));      // two pixels are a square, or they would be a smudge
            }
        orb = Geometry.Combine(orb, holes, GeometryCombineMode.Exclude, null);
        // The red dot has a little room around it, so it does not melt into the disc.
        var at = new System.Windows.Point(size * 0.80, size * 0.20);
        if (trouble) orb = Geometry.Combine(orb, new EllipseGeometry(at, size * 0.285, size * 0.285), GeometryCombineMode.Exclude, null);
        var picture = new DrawingVisual();
        using (var dc = picture.RenderOpen())
        {
            dc.DrawGeometry(Palette.Solid(ink), null, orb);
            if (trouble) dc.DrawEllipse((lightTaskbar ? Palette.Light : Palette.Night).Trouble, null, at, size * 0.20, size * 0.20);
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(picture);
        var plain = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        plain.Freeze();
        return plain;
    }

    /// <summary>One picture as the bytes of an .ico file: a head, a bitmap head of double height, the pixels from the bottom up and an empty mask.</summary>
    internal static byte[] Ico(BitmapSource picture)
    {
        int n = picture.PixelWidth, stride = n * 4, mask = (n + 31) / 32 * 4 * n;
        var pixels = new byte[stride * n];
        picture.CopyPixels(pixels, stride, 0);
        using var file = new System.IO.MemoryStream();
        using var w = new System.IO.BinaryWriter(file);
        w.Write((short)0); w.Write((short)1); w.Write((short)1);
        w.Write((byte)(n >= 256 ? 0 : n)); w.Write((byte)(n >= 256 ? 0 : n)); w.Write((short)0); w.Write((short)1); w.Write((short)32);
        w.Write(40 + pixels.Length + mask); w.Write(22);
        w.Write(40); w.Write(n); w.Write(n * 2); w.Write((short)1); w.Write((short)32); w.Write(0); w.Write(pixels.Length + mask); w.Write(0L); w.Write(0L);
        for (var y = n - 1; y >= 0; y--) w.Write(pixels, y * stride, stride);
        w.Write(new byte[mask]);
        w.Flush();
        return file.ToArray();
    }

    private static void Safely(Action work)
    {
        try { work(); }
        catch (Exception e) { Log.Error("tray", e); }
    }

    public void Dispose()
    {
        void Close()
        {
            if (gone) return;
            gone = true;
            SystemEvents.UserPreferenceChanged -= OnPreference;
            icon.Visible = false;       // or the icon stays by the clock until the pointer passes over it
            icon.Dispose();
            menu.Dispose();
            image?.Dispose();
        }
        if (ui.CheckAccess()) Safely(Close);
        else if (!ui.HasShutdownStarted) try { ui.Invoke(Close, DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(2)); } catch (Exception e) when (e is TaskCanceledException or TimeoutException) { }
    }

    /// <summary>Paints the menu in the colours of a palette.</summary>
    private sealed class Painter(Palette now) : Forms.ToolStripProfessionalRenderer(new Colours(now))
    {
        public Color Ground { get; } = From(now.Sheet);
        public Color Ink { get; } = From(now.Ink);
        private readonly Color soft = From(now.Soft), line = From(now.Line), hot = Over(now.Hover, now.Sheet);

        private static Color From(SolidColorBrush b) => Color.FromArgb(b.Color.R, b.Color.G, b.Color.B);

        /// <summary>A see-through colour as it looks on its ground.</summary>
        private static Color Over(SolidColorBrush top, SolidColorBrush ground)
        {
            var c = Parts.Blend(ground.Color, top.Color, top.Color.A / 255.0);
            return Color.FromArgb(c.R, c.G, c.B);
        }

        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            // As far from the right edge of the menu as from the left. The item itself may be wider than what can be seen of it.
            var r = new RectangleF(3, 1, (e.ToolStrip?.Width ?? e.Item.Width) - 2 * (3 + (e.ToolStrip is null ? 0 : e.Item.Bounds.X)), e.Item.Height - 2);
            const float round = 12;
            using var shape = new GraphicsPath();
            shape.AddArc(r.X, r.Y, round, round, 180, 90); shape.AddArc(r.Right - round, r.Y, round, round, 270, 90);
            shape.AddArc(r.Right - round, r.Bottom - round, round, round, 0, 90); shape.AddArc(r.X, r.Bottom - round, round, round, 90, 90);
            shape.CloseFigure();
            using var fill = new SolidBrush(hot);
            e.Graphics.FillPath(fill, shape);
        }

        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            // The name in full colour, the key beside it (and what cannot be clicked) in the softer one.
            var key = e.Item is Forms.ToolStripMenuItem m && e.Text == m.ShortcutKeyDisplayString;
            e.TextColor = !e.Item.Enabled || key ? soft : Ink;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            // In the middle of the item, whatever the height of the font that Windows has.
            Forms.TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, new Rectangle(e.TextRectangle.X, 0, e.TextRectangle.Width, e.Item.Height), e.TextColor, e.TextFormat & ~Forms.TextFormatFlags.Bottom | Forms.TextFormatFlags.VerticalCenter);
        }

        protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(line);
            e.Graphics.DrawLine(pen, 10, e.Item.Height / 2, e.Item.Width - 10, e.Item.Height / 2);
        }

        protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e) { e.ArrowColor = soft; base.OnRenderArrow(e); }

        private sealed class Colours(Palette now) : Forms.ProfessionalColorTable
        {
            private readonly Color ground = From(now.Sheet);
            public override Color ToolStripDropDownBackground => ground;
            /// <summary>Where Windows draws the line itself, a second one would be cut off at the round corners.</summary>
            public override Color MenuBorder { get; } = From(Rounds ? now.Sheet : now.Line);
            public override Color ImageMarginGradientBegin => ground;
            public override Color ImageMarginGradientMiddle => ground;
            public override Color ImageMarginGradientEnd => ground;
        }
    }
}
