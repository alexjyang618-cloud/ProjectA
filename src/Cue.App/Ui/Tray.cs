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
    public event Action<bool>? Pause;
    public event Action? OpenSettings;
    /// <summary>The line about a problem was clicked.</summary>
    public event Action? Fix;
    public event Action? Quit;

    private readonly Dispatcher ui;
    private Forms.NotifyIcon icon = null!;
    private Forms.ContextMenuStrip menu = null!;
    private Forms.ToolStripMenuItem talk = null!, type = null!, scenes = null!, usage = null!, pause = null!, problem = null!;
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
        pause = Item("Pause", () => Pause?.Invoke(!state.Paused));
        menu.Items.AddRange([problem, talk, type, scenes, new Forms.ToolStripSeparator(), usage, pause, Item("Settings", () => OpenSettings?.Invoke()), new Forms.ToolStripSeparator(), Item("Quit Cue", () => Quit?.Invoke())]);
        menu.Opening += (_, _) => Dress();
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
        foreach (var name in state.Scenes.Take(20)) scenes.DropDownItems.Add(Item(Short(name, 48).Replace("&", "&&"), () => OpenScene?.Invoke(name)));
        if (state.Scenes.Count == 0) scenes.DropDownItems.Add(new Forms.ToolStripMenuItem("No scenes yet. Say \"save this as a scene\".") { Enabled = false });
        ((Forms.ToolStripDropDownMenu)scenes.DropDown).ShowImageMargin = false;
        usage.Text = state.UsageToday; usage.Visible = state.UsageToday.Length > 0;
        pause.Text = state.Paused ? "Resume" : "Pause";
        icon.Text = Short(state.Problem is { } p ? "Cue: " + p : state.Paused ? "Cue is paused. Right-click to resume." : state.Waiting ? "Cue: finish the welcome window first" : $"Cue: hold {state.TalkKey} and speak", 120);
        Redraw();
    }

    private static string Short(string s, int most) => s.Length <= most ? s : s[..(most - 3)].TrimEnd() + "...";

    private void Dress()
    {
        var plain = SystemParameters.HighContrast;
        menu.RenderMode = Forms.ToolStripRenderMode.System;
        if (!plain) menu.Renderer = new Painter();
        foreach (var strip in new Forms.ToolStrip[] { menu, scenes.DropDown })
        {
            strip.BackColor = plain ? System.Drawing.SystemColors.Menu : Painter.Ground;
            strip.ForeColor = plain ? System.Drawing.SystemColors.MenuText : Painter.Ink;
            strip.Font = menu.Font;
        }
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

    /// <summary>The stage in small: its round shoulders and three lamps at the foot. Paused: all of it turned down. Trouble: a red lamp at the corner.</summary>
    internal static BitmapSource Draw(int size, bool lightTaskbar, bool paused, bool trouble)
    {
        var ink = lightTaskbar ? MediaColor.FromRgb(0x1B, 0x1D, 0x22) : Colors.White;
        var lamp = Solid(paused ? MediaColor.FromArgb(150, ink.R, ink.G, ink.B) : lightTaskbar ? MediaColor.FromRgb(0xB4, 0x52, 0x09) : MediaColor.FromRgb(0xFF, 0xBE, 0x86));
        var picture = new DrawingVisual();
        using (var dc = picture.RenderOpen())
        {
            // Laid out in whole pixels of the size Windows asks for (20 and 24 on most laptops), so every edge is sharp.
            int edge = size < 24 ? 1 : (size + 8) / 24, line = (int)Math.Round(size / 11.0), inner = size - 2 * (edge + line);
            int dot = 2 * Math.Max(1, size / 12), gap = Math.Max(1, (inner - 3 * dot) / 4), first = (size - 3 * dot - 2 * gap) / 2;
            double near = edge + line / 2.0, far = size - near, foot = size - edge, round = size * 0.31;
            Geometry arch = Geometry.Parse(FormattableString.Invariant($"M{near},{foot} L{near},{near + round} A{round},{round} 0 0 1 {near + round},{near} L{far - round},{near} A{round},{round} 0 0 1 {far},{near + round} L{far},{foot}"));
            arch = arch.GetWidenedPathGeometry(new(System.Windows.Media.Brushes.Black, line) { LineJoin = PenLineJoin.Round });
            // The red lamp gets a little room around it, so it does not melt into the arch.
            var at = new System.Windows.Point(size * 0.79, size * 0.21);
            if (trouble) arch = Geometry.Combine(arch, new EllipseGeometry(at, size * 0.275, size * 0.275), GeometryCombineMode.Exclude, null);
            dc.DrawGeometry(Solid(paused ? MediaColor.FromArgb(150, ink.R, ink.G, ink.B) : ink), null, arch);
            for (var i = 0; i < 3; i++) dc.DrawRoundedRectangle(lamp, null, new(first + i * (dot + gap), foot - dot, dot, dot), dot > 2 ? dot / 2.0 : 0, dot > 2 ? dot / 2.0 : 0);
            if (trouble) dc.DrawEllipse(Solid(lightTaskbar ? MediaColor.FromRgb(0xC4, 0x2B, 0x1C) : MediaColor.FromRgb(0xFF, 0x7A, 0x68)), null, at, size * 0.19, size * 0.19);
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(picture);
        var plain = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        plain.Freeze();
        return plain;

        static SolidColorBrush Solid(MediaColor c) => Palette.Solid(c);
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

    /// <summary>Paints the menu in the colours of the stage.</summary>
    private sealed class Painter() : Forms.ToolStripProfessionalRenderer(new Colours())
    {
        public static readonly Color Ground = From(Palette.Stage.Wings), Ink = From(Palette.Stage.Limelight);
        private static readonly Color Soft = From(Palette.Stage.Dimmer), Hot = From(Palette.Stage.Rail);

        private static Color From(System.Windows.Media.SolidColorBrush b) => Color.FromArgb(b.Color.R, b.Color.G, b.Color.B);

        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(3, 1, e.Item.Width - 6, e.Item.Height - 2);
            const float round = 10;
            using var shape = new GraphicsPath();
            shape.AddArc(r.X, r.Y, round, round, 180, 90); shape.AddArc(r.Right - round, r.Y, round, round, 270, 90);
            shape.AddArc(r.Right - round, r.Bottom - round, round, round, 0, 90); shape.AddArc(r.X, r.Bottom - round, round, round, 90, 90);
            shape.CloseFigure();
            using var fill = new SolidBrush(Hot);
            e.Graphics.FillPath(fill, shape);
        }

        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            // The name in full colour, the key beside it (and what cannot be clicked) in the softer one.
            var key = e.Item is Forms.ToolStripMenuItem m && e.Text == m.ShortcutKeyDisplayString;
            e.TextColor = !e.Item.Enabled || key ? Soft : Ink;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            Forms.TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, e.TextColor, e.TextFormat);
        }

        protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
        {
            using var line = new Pen(Hot);
            e.Graphics.DrawLine(line, 10, e.Item.Height / 2, e.Item.Width - 10, e.Item.Height / 2);
        }

        protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e) { e.ArrowColor = Soft; base.OnRenderArrow(e); }

        private sealed class Colours : Forms.ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground => Ground;
            public override Color MenuBorder => From(Palette.Stage.Edge);
            public override Color ImageMarginGradientBegin => Ground;
            public override Color ImageMarginGradientMiddle => Ground;
            public override Color ImageMarginGradientEnd => Ground;
        }
    }
}
