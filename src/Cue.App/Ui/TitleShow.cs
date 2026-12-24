using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Cue.Core;
using static Cue.App.Ui.UiNative;

namespace Cue.App.Ui;

/// <summary>The words of a title card: the scene's name, and under it where the owner stopped.</summary>
internal sealed class TitleView : Grid
{
    private const double Rise = 10;
    private readonly StackPanel words = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TranslateTransform way = new();

    public TitleView()
    {
        Theme.Dress(this);
        IsHitTestVisible = false;
        words.RenderTransform = way;
        Children.Add(words);
    }

    /// <param name="room">How much width there is, in units.</param>
    public void Fill(TitleCard card, double room)
    {
        words.Children.Clear();
        words.Children.Add(Sign(card.Name.Trim() is { Length: > 0 } name ? name : "Scene", Math.Min(room * 0.88, 1280)));
        // The one thing on the card that the owner does not know yet.
        if (card.LeftOff.Trim() is { Length: > 0 } left)
            words.Children.Add(new Even
            {
                Margin = new(0, 16, 0, 0), MaxWidth = Math.Min(room * 0.88, 560), MaxHeight = 90, HorizontalAlignment = HorizontalAlignment.Center,
                Child = new TextBlock
                {
                    Text = left.ReplaceLineEndings(" "), FontFamily = Theme.Text, FontSize = 21, LineHeight = 30, Foreground = Theme.Now.Soft, TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
                },
            });
        AutomationProperties.SetName(this, card.Name + ". " + card.LeftOff);
    }

    /// <summary>The name in one line, or in two when one would make it small. What is too long for that too gets smaller, and in the end dots.</summary>
    private static FrameworkElement Sign(string name, double widest)
    {
        const double large = 76, least = 56, smallest = 34;
        var t = new TextBlock
        {
            Text = name.ReplaceLineEndings(" "), FontFamily = Theme.Display, FontWeight = FontWeights.SemiBold, Foreground = Theme.Now.Ink, TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        void Size(double s) { t.FontSize = s; t.LineHeight = Math.Round(s * 84 / 76); }
        for (var s = large; s >= least; s -= 2)
        {
            Size(s);
            t.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            if (t.DesiredSize.Width <= widest) return t;
        }
        t.TextWrapping = TextWrapping.Wrap;
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        for (var s = large; s >= smallest; s -= 2)
        {
            Size(s);
            t.Measure(new(widest, double.PositiveInfinity));
            // A single word wider than the line is broken in the middle of a letter group, so it has to fit as well.
            if (t.DesiredSize.Height <= t.LineHeight * 2 + 1 && Longest(t) <= widest) break;
        }
        return new Even { MaxWidth = widest, MaxHeight = t.LineHeight * 2 + 1, HorizontalAlignment = HorizontalAlignment.Center, Child = t };
    }

    private static double Longest(TextBlock like)
    {
        var one = new TextBlock { Text = like.Text.Split(' ').MaxBy(w => w.Length), FontFamily = like.FontFamily, FontWeight = like.FontWeight, FontSize = like.FontSize };
        one.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        return one.DesiredSize.Width;
    }

    /// <summary>How much of the words is there, and how far they still have to come up. Both 0 to 1.</summary>
    public void Show(double there, double below) { words.Opacity = there; way.Y = Rise * below; }
}

/// <summary>
/// The title card over a whole monitor: a veil comes down over everything, the scene's name stands on it for a moment, and
/// both fade while the windows find their places. The veil is a plain window that Windows itself blends, so it costs
/// nothing even on a 4K screen; only the words are drawn by WPF, in a window no larger than they need.
/// </summary>
internal sealed class TitleShow : IDisposable
{
    private const double VeilIn = 0.16, WordsAfter = 0.04, WordsIn = 0.22, Out = 0.3;
    private readonly Veil veil = new();
    private readonly WordsWindow window = new();
    private double time = -1, hold;
    private double from, shown;          // how much of the veil was there already when this card came, and is there now
    private byte thick;                 // the veil at its fullest: shapes stay visible under it, their text does not mix with the words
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
        from = Playing ? shown : 0;             // one card after another: the veil stays, only the words change
        (calm, time, wasDown) = (still, 0, Pressed().Down);
        var words = card.LeftOff.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        hold = 1.1 + Math.Clamp((words - 4) * 0.07, 0, 0.9);      // a longer reminder gets a moment more to be read
        var (colour, share) = VeilOf(Theme.Now);
        thick = (byte)Math.Round(255 * share);
        var screen = where.Whole;
        // Its middle is a little above the middle of the screen, where the eye expects a title.
        int w = Math.Min(screen.Width, (int)(1440 * where.Scale)), h = Math.Min(screen.Height, (int)(520 * where.Scale));
        int x = screen.Left + (screen.Width - w) / 2, y = screen.Top + (int)((screen.Height - h) * 0.42);
        window.View.Fill(card, w / where.Scale);
        window.View.Show(0, 1);
        veil.Cover(screen, (uint)(colour.B << 16 | colour.G << 8 | colour.R), (byte)Math.Round(thick * from));
        veil.Exclude();
        SetWindowDisplayAffinity(window.Hwnd, Stage.HideFromCapture ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
        var place = new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
        window.Put(place);
        if (!window.IsVisible) window.Show();
        window.Put(place);
        Draw();
    }

    /// <summary>The colour of the veil and how much of the screen it hides. High contrast has nothing see-through.</summary>
    internal static (Color Colour, double Share) VeilOf(Palette now) =>
        now.HighContrast ? (now.Ground.Color, 1) : now.Dark ? (Color.FromRgb(0x14, 0x17, 0x1D), 0.88) : (Color.FromRgb(0xF6, 0xF9, 0xFD), 0.90);

    /// <summary>One frame. True while it plays.</summary>
    public bool Step(double dt)
    {
        if (time < 0) return false;
        time += dt;
        // A click or Esc means: enough, let me at it. While windows open a frame can take longer than a tap, so one between two looks counts too.
        var (down, since) = Pressed();
        if ((down || since) && !wasDown) hold = Math.Min(hold, time);
        wasDown = down;
        if (time >= hold + (calm ? 0 : Out)) { Close(); return false; }
        Draw();
        return true;
    }

    private static (bool Down, bool Since) Pressed()
    {
        // All three every time: asking is also what makes Windows forget the taps before.
        var (left, right, esc) = (Tapped(0x01), Tapped(0x02), Tapped(0x1B));
        return (left.Down || right.Down || esc.Down, left.Since || right.Since || esc.Since);
    }

    private void Draw()
    {
        var left = calm ? 1 : 1 - Ease.Between(hold, hold + Out, time);
        shown = (calm ? 1 : Math.Max(from, Ease.Out(time / VeilIn))) * left;
        veil.Fade((byte)Math.Round(thick * shown));
        if (calm) { window.View.Show(1, 0); return; }
        var up = (time - WordsAfter) / WordsIn;
        window.View.Show(Ease.Between(0, 1, up) * left, 1 - Ease.Out(up));
    }

    public void Close()
    {
        time = -1;
        veil.Hide();
        window.View.Show(0, 1);
        window.Hide();
    }

    public void Dispose()
    {
        time = -1;
        veil.Dispose();
        window.Close();
    }

    /// <summary>One plain window of a single colour that Windows blends over the desktop. The pointer goes through it.</summary>
    private sealed class Veil : IDisposable
    {
        private const string Class = "CueVeil";
        private delegate nint WndProc(nint hwnd, uint message, nint w, nint l);
        private const uint WM_ERASEBKGND = 0x14;
        private static readonly WndProc Proc = OnMessage;           // kept, or it would be collected while Windows still calls it
        private static readonly Dictionary<nint, nint> Paints = [];
        private static bool registered;
        private readonly nint hwnd;
        private int thick = -1;

        public Veil()
        {
            var self = GetModuleHandleW(null);
            if (!registered)
            {
                var c = new WNDCLASSEXW { cbSize = Marshal.SizeOf<WNDCLASSEXW>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc), hInstance = self, lpszClassName = Class };
                registered = RegisterClassExW(ref c) != 0;
            }
            hwnd = CreateWindowExW((uint)(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST), Class, "", unchecked((uint)WS_POPUP), 0, 0, 1, 1, 0, 0, self, 0);
            if (hwnd == 0) Log.Info("title", $"no veil ({Marshal.GetLastWin32Error()})");
        }

        private static nint OnMessage(nint hwnd, uint message, nint w, nint l)
        {
            if (message != WM_ERASEBKGND || !Paints.TryGetValue(hwnd, out var brush)) return DefWindowProcW(hwnd, message, w, l);
            GetClientRect(hwnd, out var r);
            FillRect(w, ref r, brush);
            return 1;
        }

        /// <summary>Lies over this monitor in this colour, as thick as it is to begin with.</summary>
        public void Cover(RECT screen, uint bgr, byte alpha)
        {
            if (hwnd == 0) return;
            Fade(alpha);
            if (Paints.Remove(hwnd, out var old)) DeleteObject(old);
            Paints[hwnd] = CreateSolidBrush(bgr);
            SetWindowPos(hwnd, HWND_TOPMOST, screen.Left, screen.Top, screen.Width, screen.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            InvalidateRect(hwnd, 0, true);
        }

        public void Fade(byte alpha)
        {
            if (hwnd == 0 || alpha == thick) return;            // most frames only hold it
            if (SetLayeredWindowAttributes(hwnd, 0, alpha, LWA_ALPHA)) thick = alpha;
        }
        public void Exclude() { if (hwnd != 0) SetWindowDisplayAffinity(hwnd, Stage.HideFromCapture ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE); }
        public void Hide() { if (hwnd != 0) ShowWindow(hwnd, SW_HIDE); }

        public void Dispose()
        {
            if (hwnd == 0) return;
            DestroyWindow(hwnd);
            if (Paints.Remove(hwnd, out var brush)) DeleteObject(brush);
        }
    }
}
