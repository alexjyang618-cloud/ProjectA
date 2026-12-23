using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Cue.Core;
using static Cue.App.Ui.UiNative;

namespace Cue.App.Ui;

/// <summary>The words of a title card: the scene's name like a sign lit from below, the lamps, and where the owner stopped.</summary>
internal sealed class TitleView : Grid
{
    private Footlights lamps = new(3);
    private readonly StackPanel words = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly System.Windows.Shapes.Rectangle glow = new() { IsHitTestVisible = false };

    public TitleView()
    {
        Theme.Dress(this);
        IsHitTestVisible = false;
        Children.Add(glow);
        Children.Add(words);
    }

    public void Fill(TitleCard card, double room)
    {
        words.Children.Clear();
        var light = Gel(card.Accent);
        var widest = Math.Min(room * 0.9, 1500);
        var name = Sign(card.Name.Trim().Length > 0 ? card.Name.Trim() : "Scene", widest, light);
        words.Children.Add(name);
        // The lamps stand right under the letters, as wide as they are, and shine up into them.
        const double larger = 1.4;
        name.Measure(new(widest, double.PositiveInfinity));
        lamps = new((int)(Math.Clamp(name.DesiredSize.Width, 260, widest) / larger / Footlights.Pitch))
        {
            Gel = light, Mode = Lamps.Steady, Share = 0, Power = 1.7, HorizontalAlignment = HorizontalAlignment.Center, LayoutTransform = new ScaleTransform(larger, larger),
        };
        lamps.Margin = new(0, 20 - lamps.Height * larger, 0, 0);
        words.Children.Add(lamps);
        Panel.SetZIndex(lamps, -1);
        // The one thing on the card that the owner does not know yet, so it is as large as a sentence may be.
        if (card.LeftOff.Trim().Length > 0)
            words.Children.Add(new Even
            {
                Margin = new(0, 18, 0, 0), MaxWidth = Math.Min(widest, 860), MaxHeight = 66, HorizontalAlignment = HorizontalAlignment.Center,
                Child = new TextBlock
                {
                    Text = card.LeftOff.Trim().ReplaceLineEndings(" "), FontFamily = Theme.Display, FontSize = 24, LineHeight = 33, Foreground = Theme.Now.Limelight, TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
                },
            });
        if (Theme.Now.HighContrast) glow.Fill = null;
        else
        {
            var g = new RadialGradientBrush { Center = new(0.5, 0.62), GradientOrigin = new(0.5, 0.62), RadiusX = 0.5, RadiusY = 0.38 };
            g.GradientStops.Add(new(Color.FromArgb(0x38, light.R, light.G, light.B), 0));
            g.GradientStops.Add(new(Color.FromArgb(0x12, light.R, light.G, light.B), 0.45));
            g.GradientStops.Add(new(Color.FromArgb(0, light.R, light.G, light.B), 1));
            g.Freeze();
            glow.Fill = g;
        }
        AutomationProperties.SetName(this, card.Name + ". " + card.LeftOff);
    }

    /// <summary>The scene's own colour as a light. A dark one is lifted until it can shine; no colour or a wrong one gives amber.</summary>
    internal static Color Gel(string accent)
    {
        var amber = Palette.Stage.Amber.Color;
        if (accent.Trim() is not { Length: > 0 } text) return amber;
        try
        {
            var c = (Color)ColorConverter.ConvertFromString(text.StartsWith('#') ? text : "#" + text);
            for (var i = 0; i < 12 && 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B < 150; i++) c = Footlights.Blend(c, Colors.White, 0.12);
            return Color.FromRgb(c.R, c.G, c.B);
        }
        catch (FormatException) { return amber; }
    }

    /// <summary>One line as large as fits, or two lines when one would be too small to be a sign.</summary>
    private static TextBlock Sign(string name, double widest, Color light)
    {
        var t = new TextBlock { Text = name.ToUpperInvariant(), FontFamily = Theme.Marquee, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
        void Size(double s) { t.FontSize = s; t.LineHeight = Math.Round(s * 1.02); }
        for (double s = 168; s >= 84; s -= 6)
        {
            Size(s);
            t.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            if (t.DesiredSize.Width <= widest) return Lit(t, light);
        }
        t.TextWrapping = TextWrapping.Wrap;
        t.MaxWidth = widest;
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        for (double s = 116; s >= 44; s -= 6)
        {
            Size(s);
            t.Measure(new(widest, double.PositiveInfinity));
            if (t.DesiredSize.Height <= t.LineHeight * 2 + 1) break;
        }
        t.MaxHeight = t.LineHeight * 2 + 1;
        return Lit(t, light);
    }

    private static TextBlock Lit(TextBlock t, Color light)
    {
        if (Theme.Now.HighContrast) { t.Foreground = Theme.Now.Limelight; return t; }
        // Lit from the lamps below: warm at the foot of the letters, a little cooler and darker at the top.
        var ink = new LinearGradientBrush { StartPoint = new(0, 1), EndPoint = new(0, 0) };
        ink.GradientStops.Add(new(Footlights.Blend(light, Colors.White, 0.55), 0.12));
        ink.GradientStops.Add(new(Palette.Stage.Limelight.Color, 0.5));
        ink.GradientStops.Add(new(Color.FromRgb(0xC4, 0xC8, 0xD2), 0.95));
        ink.Freeze();
        t.Foreground = ink;
        return t;
    }

    /// <param name="open">0 to 1: the lamps come on from the middle outwards.</param>
    public void Light(double open, double dt, bool calm)
    {
        lamps.Calm = calm;
        lamps.Share = open;
        if (calm) lamps.Settle(0); else lamps.Step(dt);
    }
}

/// <summary>
/// The title card over a whole monitor: the house goes dark, the name lights up, then the dark parts in the middle and
/// shows the scene. The dark is two plain windows that Windows itself blends and moves, so it costs nothing to animate even
/// on a 4K screen; only the words are drawn by WPF, in a window no larger than they need.
/// </summary>
internal sealed class TitleShow : IDisposable
{
    private const double Fall = 0.16, Up = 0.22, Part = 0.48;
    private const byte Dark = 222;                                  // the windows below stay visible as shapes while they glide, and their text does not mix with the words
    private readonly Drape left = new(0x1A1310), right = new(0x1A1310);   // Blackout, as BGR
    private readonly Drape seamLeft = new(0x86BEFF), seamRight = new(0x86BEFF);
    private readonly WordsWindow window = new();
    private Area area;
    private double time = -1, hold;
    private bool calm, wasDown;

    public bool Playing => time >= 0;

    private sealed class WordsWindow : Window
    {
        public TitleView View { get; } = new();
        public nint Hwnd { get; }

        public WordsWindow()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true;
            ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize; Focusable = false; IsHitTestVisible = false;
            Width = 10; Height = 10; Left = -32000; Top = -32000; Title = "Cue";
            Content = View;
            Hwnd = new WindowInteropHelper(this).EnsureHandle();
            SetWindowLongPtr(Hwnd, GWL_EXSTYLE, (nint)((long)GetWindowLongPtr(Hwnd, GWL_EXSTYLE) | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST));
            HwndSource.FromHwnd(Hwnd)?.AddHook((nint h, int m, nint w, nint l, ref bool handled) =>
            {
                if (m == WM_DPICHANGED) Dispatcher.BeginInvoke(() => { if (place is { } r) Put(r); });
                return 0;
            });
        }

        private RECT? place;
        public void Put(RECT r) { place = r; SetWindowPos(Hwnd, HWND_TOPMOST, r.Left, r.Top, r.Width, r.Height, SWP_NOACTIVATE); }
    }

    public void Open(TitleCard card, Area where, bool still)
    {
        (area, calm, time, wasDown) = (where, still, 0, Pressed());
        var words = card.LeftOff.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        hold = 1.1 + Math.Clamp((words - 4) * 0.07, 0, 0.9);      // a longer reminder gets a moment more to be read
        var screen = area.Whole;
        int w = Math.Min(screen.Width, (int)(1640 * area.Scale)), h = Math.Min(screen.Height, (int)(520 * area.Scale));
        int x = screen.Left + (screen.Width - w) / 2, y = screen.Top + (int)((screen.Height - h) * 0.42);
        var light = TitleView.Gel(card.Accent);
        var bgr = (uint)(light.B << 16 | light.G << 8 | light.R);
        seamLeft.Paint(bgr); seamRight.Paint(bgr);
        window.View.Fill(card, w / area.Scale);
        window.View.Opacity = 0;
        window.View.Light(0, 0, calm);
        Curtain(0, SWP_NOACTIVATE);
        foreach (var d in new[] { left, right, seamLeft, seamRight }) { d.Fade(0); d.Hide(false); d.Exclude(); }
        SetWindowDisplayAffinity(window.Hwnd, Stage.HideFromCapture ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
        var place = new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
        window.Put(place);
        if (!window.IsVisible) window.Show();
        window.Put(place);
        Draw(0);
    }

    /// <summary>One frame. True while it plays.</summary>
    public bool Step(double dt)
    {
        if (time < 0) return false;
        time += dt;
        // A click or Esc means: enough, let me at it.
        var down = Pressed();
        if (down && !wasDown) hold = Math.Min(hold, time);
        wasDown = down;
        if (time >= hold + (calm ? 0 : Part)) { Close(); return false; }
        Draw(dt);
        return true;
    }

    private static bool Pressed() => Down(0x01) || Down(0x02) || Down(0x1B);

    private void Draw(double dt)
    {
        var gone = calm ? 0 : Ease.InOut((time - hold) / Part);
        var dark = calm ? 1 : Ease.Out(time / Fall);
        var fade = (byte)Math.Round(Dark * dark * (1 - 0.35 * gone));
        left.Fade(fade); right.Fade(fade);
        var seam = gone <= 0 ? (byte)0 : (byte)Math.Round(230 * Math.Pow(1 - gone, 1.5));
        seamLeft.Fade(seam); seamRight.Fade(seam);
        if (gone > 0) Curtain(gone, SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOOWNERZORDER);    // the order stays, or the dark would climb over the words and the stage
        window.View.Opacity = calm ? 1 : Ease.Between(0.05, 0.05 + Up, time) * (1 - Ease.Clamp((time - hold) / 0.2));
        window.View.Light(calm ? 1 : Ease.Out((time - 0.1) / 0.55), dt, calm);
    }

    /// <summary>Parts the dark from the middle: 0 is closed, 1 is open. The halves get narrower instead of moving, so nothing slides over the monitor next door.</summary>
    private void Curtain(double open, uint flags)
    {
        var s = area.Whole;
        var middle = s.Left + s.Width / 2;
        var away = (int)Math.Round(s.Width / 2.0 * open);
        var line = Math.Max(2, (int)Math.Round(2 * area.Scale));
        var batch = BeginDeferWindowPos(4);
        batch = left.Move(batch, s.Left, s.Top, Math.Max(1, middle - away - s.Left), s.Height, flags);
        batch = right.Move(batch, Math.Min(s.Right - 1, middle + away), s.Top, Math.Max(1, s.Right - middle - away), s.Height, flags);
        batch = seamLeft.Move(batch, Math.Max(s.Left, middle - away - line), s.Top, line, s.Height, flags);
        batch = seamRight.Move(batch, Math.Min(s.Right - line, middle + away), s.Top, line, s.Height, flags);
        if (batch != 0) EndDeferWindowPos(batch);
    }

    public void Close()
    {
        time = -1;
        foreach (var d in new[] { left, right, seamLeft, seamRight }) d.Hide(true);
        window.View.Opacity = 0;
        window.Hide();
    }

    public void Dispose()
    {
        foreach (var d in new[] { left, right, seamLeft, seamRight }) d.Dispose();
        window.Close();
    }

    /// <summary>One plain window of a single colour that Windows blends over the desktop. The pointer goes through it.</summary>
    private sealed class Drape : IDisposable
    {
        private const string Class = "CueDark";
        private delegate nint WndProc(nint hwnd, uint message, nint w, nint l);
        private const uint WM_ERASEBKGND = 0x14;
        private static readonly WndProc Proc = OnMessage;           // kept, or it would be collected while Windows still calls it
        private static readonly Dictionary<nint, nint> Paints = [];
        private static bool registered;
        private readonly nint hwnd;

        public Drape(uint bgr)
        {
            var self = GetModuleHandleW(null);
            if (!registered)
            {
                var c = new WNDCLASSEXW { cbSize = Marshal.SizeOf<WNDCLASSEXW>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc), hInstance = self, lpszClassName = Class };
                registered = RegisterClassExW(ref c) != 0;
            }
            hwnd = CreateWindowExW((uint)(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST), Class, "", unchecked((uint)WS_POPUP), 0, 0, 1, 1, 0, 0, self, 0);
            if (hwnd == 0) { Log.Info("title", $"no dark window ({Marshal.GetLastWin32Error()})"); return; }
            Paint(bgr);
        }

        private static nint OnMessage(nint hwnd, uint message, nint w, nint l)
        {
            if (message != WM_ERASEBKGND || !Paints.TryGetValue(hwnd, out var brush)) return DefWindowProcW(hwnd, message, w, l);
            GetClientRect(hwnd, out var r);
            FillRect(w, ref r, brush);
            return 1;
        }

        public void Paint(uint bgr)
        {
            if (hwnd == 0) return;
            if (Paints.Remove(hwnd, out var old)) DeleteObject(old);
            Paints[hwnd] = CreateSolidBrush(bgr);
            InvalidateRect(hwnd, 0, true);
        }

        public void Fade(byte alpha) { if (hwnd != 0) SetLayeredWindowAttributes(hwnd, 0, alpha, LWA_ALPHA); }
        public void Exclude() { if (hwnd != 0) SetWindowDisplayAffinity(hwnd, Stage.HideFromCapture ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE); }
        public void Hide(bool hide) { if (hwnd != 0) ShowWindow(hwnd, hide ? SW_HIDE : SW_SHOWNA); }

        public nint Move(nint batch, int x, int y, int w, int h, uint flags) =>
            hwnd == 0 || batch == 0 ? batch : DeferWindowPos(batch, hwnd, HWND_TOPMOST, x, y, w, h, flags);

        public void Dispose()
        {
            if (hwnd == 0) return;
            DestroyWindow(hwnd);
            if (Paints.Remove(hwnd, out var brush)) DeleteObject(brush);
        }
    }
}
