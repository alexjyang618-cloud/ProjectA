using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Cue.Core;

namespace Cue.App.Ui;

/// <summary>The pieces the settings and welcome windows are made of.</summary>
internal static class Parts
{
    private static Palette Now => Theme.Now;

    // ---- words ----

    public static TextBlock Title(string text)
    {
        var t = new TextBlock { Text = text, FontFamily = Theme.Display, FontWeight = FontWeights.SemiBold, FontSize = 28, LineHeight = 34, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Foreground = Now.Ink, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level1);
        return t;
    }

    public static TextBlock Body(string text, bool soft = true) => new()
    {
        Text = text, FontFamily = Theme.Text, FontSize = 14.5, LineHeight = 21, Foreground = soft ? Now.Soft : Now.Ink, TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>What a page is about, under its title. Two lines are about equally long, so no word is left over.</summary>
    public static FrameworkElement Lead(string text) => new Even { Child = Body(text), Margin = new(0, 5, 0, 22), HorizontalAlignment = HorizontalAlignment.Left };

    public static TextBlock Label(string text) => new() { Text = text, FontFamily = Theme.Text, FontWeight = FontWeights.SemiBold, FontSize = 14.5, LineHeight = 21, Foreground = Now.Ink, TextWrapping = TextWrapping.Wrap };
    public static TextBlock Note(string text) => new() { Text = text, FontFamily = Theme.Text, FontSize = 13, LineHeight = 19, Foreground = Now.Soft, TextWrapping = TextWrapping.Wrap };

    // ---- rows ----

    /// <summary>A setting: what it is and what it means on the left, its control on the right. A hairline above.</summary>
    public static Border Row(string label, TextBlock? note, FrameworkElement control)
    {
        var words = new StackPanel { Children = { Label(label) } };
        if (note is not null) words.Children.Add(note);
        if (AutomationProperties.GetName(control).Length == 0) AutomationProperties.SetName(control, label);
        if (note is not null) AutomationProperties.SetHelpText(control, note.Text);
        return Ruled(new Beside(words, control));
    }

    /// <summary>A setting whose control needs the whole width under its name.</summary>
    public static Border Tall(string label, TextBlock? note, params FrameworkElement[] below)
    {
        var s = new StackPanel { Children = { Label(label) } };
        if (note is not null) s.Children.Add(note);
        foreach (var e in below)
        {
            if (e.Margin == default) e.Margin = new(0, 13, 0, 0);
            s.Children.Add(e);
        }
        return Ruled(s);
    }

    public static Border Ruled(FrameworkElement inside, double above = 18, double below = 20) => new() { BorderBrush = Now.Line, BorderThickness = new(0, 1, 0, 0), Padding = new(0, above, 0, below), Child = inside };

    /// <summary>As wide as there is room, but not wider than this, and at the left. (MaxWidth alone would put it in the middle.)</summary>
    public static Grid AtMost(double most, FrameworkElement e, FrameworkElement? after = null)
    {
        var g = new Grid { ColumnDefinitions = { new() { Width = new(1000, GridUnitType.Star), MaxWidth = most }, new() { Width = new(1, GridUnitType.Star), MinWidth = after is null ? 0 : after.MinWidth + after.Margin.Left } }, Children = { e } };
        if (after is not null) { Grid.SetColumn(after, 1); g.Children.Add(after); }
        return g;
    }

    // ---- controls ----

    public static Button Button(string text, Action click, string? style = null)
    {
        var b = new Button { Content = text, FontFamily = Theme.Text };
        if (style is not null && Theme.Style(style) is { } s) b.Style = s;
        b.Click += (_, _) => Safely(click);
        return b;
    }

    /// <param name="glides">Whether the knob may move there, or has to be there at once (reduced motion).</param>
    public static CheckBox Switch(bool on, Func<bool> glides, Action<bool> changed)
    {
        var c = new CheckBox { IsChecked = on, Style = Theme.Style("Cue.Switch") };
        c.Checked += (_, _) => { Glide(true); Safely(() => changed(true)); };
        c.Unchecked += (_, _) => { Glide(false); Safely(() => changed(false)); };
        return c;

        // The style has put the knob where it belongs. It starts from where it was and comes there.
        void Glide(bool to)
        {
            if (!c.IsLoaded || !glides() || c.Template?.FindName("Knob", c) is not Ellipse knob) return;
            var way = new TranslateTransform();
            knob.RenderTransform = way;
            way.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(to ? -18 : 18, 0, TimeSpan.FromMilliseconds(150)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
    }

    /// <summary>A few short choices side by side.</summary>
    public static Border Segments(string name, IReadOnlyList<Choice> choices, string current, Action<string> changed)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        ArrowsInside(row);
        var group = name + Guid.NewGuid().ToString("N");
        foreach (var c in choices)
        {
            var r = new RadioButton { Content = c.Name, GroupName = group, IsChecked = c.Id == current, Style = Theme.Style("Cue.Segment"), FontFamily = Theme.Text };
            r.Checked += (_, _) => Safely(() => changed(c.Id));
            AutomationProperties.SetName(r, c.Name);
            row.Children.Add(r);
        }
        var box = new Border { Background = Now.Field, BorderBrush = Now.Line, BorderThickness = new(Now.HighContrast ? 1 : 0), CornerRadius = new(8), Padding = new(3), Child = row, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(box, name);
        return box;
    }

    /// <summary>The arrow keys go round inside one group, and Tab goes to the next one.</summary>
    public static void ArrowsInside(DependencyObject group)
    {
        KeyboardNavigation.SetDirectionalNavigation(group, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetTabNavigation(group, KeyboardNavigationMode.Once);
    }

    /// <summary>A slider with its value in words beside it. The change is applied when the hand rests, not at every step.</summary>
    public static Grid Slider(string name, double from, double to, double step, double value, Func<double, string> say, Action<double> changed)
    {
        var s = new Slider { Minimum = from, Maximum = to, TickFrequency = step, IsSnapToTickEnabled = true, SmallChange = step, LargeChange = step * 5, Value = value, VerticalAlignment = VerticalAlignment.Center };
        var words = new TextBlock { Text = say(value), FontFamily = Theme.Text, FontSize = 14, Foreground = Now.Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new(18, 0, 0, 0), MinWidth = 100 };
        var rest = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        void Apply() { if (!rest.IsEnabled) return; rest.Stop(); Safely(() => changed(Math.Round(s.Value, 3))); }
        rest.Tick += (_, _) => Apply();
        s.ValueChanged += (_, _) => { words.Text = say(Math.Round(s.Value, 3)); AutomationProperties.SetItemStatus(s, words.Text); rest.Stop(); rest.Start(); };
        s.Unloaded += (_, _) => Apply();
        s.SetValue(Unsaved, (Action)Apply);
        AutomationProperties.SetName(s, name);
        return AtMost(360, s, words);
    }

    /// <summary>A list to pick from. <paramref name="load"/> may take a while; until then the current choice is shown.</summary>
    public static Grid Pick(string name, Choice first, string current, Func<Task<IReadOnlyList<Choice>>> load, Action<Choice> changed)
    {
        const double usual = 300, most = 440;
        var box = new ComboBox { FontFamily = Theme.Text };
        AutomationProperties.SetName(box, name);
        var room = AtMost(usual, box);
        var filling = true;
        // Names of microphones can be long. The box grows for one up to a limit; from there it ends in dots.
        void Fit()
        {
            if (box.SelectedItem is not ComboBoxItem { Content: string text }) return;
            var ruler = new TextBlock { Text = text, FontFamily = Theme.Text, FontSize = 14 };
            ruler.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            room.ColumnDefinitions[0].MaxWidth = Math.Clamp(Math.Ceiling(ruler.DesiredSize.Width) + 50, usual, most);
        }
        void Fill(IEnumerable<Choice> choices)
        {
            filling = true;
            box.Items.Clear();
            foreach (var c in choices) box.Items.Add(new ComboBoxItem { Content = c.Name, Tag = c });
            var at = box.Items.Cast<ComboBoxItem>().ToList().FindIndex(i => ((Choice)i.Tag).Id == current);
            box.SelectedIndex = Math.Max(0, at);
            Fit();
            filling = false;
        }
        Fill([first]);
        box.SelectionChanged += (_, _) =>
        {
            if (filling || box.SelectedItem is not ComboBoxItem { Tag: Choice c }) return;
            current = c.Id;
            Fit();
            Safely(() => changed(c));
        };
        // After a choice the box still has the focus, and the wheel would go on choosing while the owner scrolls the page.
        box.PreviewMouseWheel += (_, e) =>
        {
            if (box.IsDropDownOpen) return;
            e.Handled = true;
            room.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = room });
        };
        Run(async () => Fill([first, .. await load()]));
        return room;
    }

    /// <summary>A line of text that is saved when the owner leaves it or presses Enter.</summary>
    public static TextBox Field(string name, string value, string ghost, Action<string> changed)
    {
        var t = new TextBox { Text = value, Width = 260, FontFamily = Theme.Text, MaxLength = 120, ToolTip = ghost };
        AutomationProperties.SetName(t, name);
        AutomationProperties.SetHelpText(t, ghost);
        void Save() { if (t.Text.Trim() == value) return; value = t.Text.Trim(); Safely(() => changed(value)); }
        t.LostKeyboardFocus += (_, _) => Save();
        t.Unloaded += (_, _) => Save();
        t.SetValue(Unsaved, (Action)Save);
        t.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Save(); e.Handled = true; } };
        return t;
    }

    /// <summary>Two steps for something that cannot be undone: the button asks, and forgets the question when left alone.</summary>
    public static Button Sure(string text, string ask, Action click)
    {
        var b = Button(text, () => { }, "Cue.Quiet");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        void Forget() { timer.Stop(); b.Content = text; b.ClearValue(System.Windows.Controls.Control.ForegroundProperty); }
        timer.Tick += (_, _) => Forget();
        b.Click += (_, _) =>
        {
            if (!timer.IsEnabled) { b.Content = ask; b.Foreground = Now.Trouble; timer.Start(); return; }
            Forget();           // when it does not work, the button stays, and asks again
            Safely(click);
        };
        b.Unloaded += (_, _) => timer.Stop();
        return b;
    }

    // ---- small things ----

    /// <summary>Done is a tick, not yet is an empty circle, and trouble is red with a mark in it. Never without words beside it.</summary>
    public static Grid Mark(bool? good, Brush? circle = null)
    {
        var g = new Grid { Width = 16, Height = 16, IsHitTestVisible = false };
        g.Children.Add(good is null
            ? new Ellipse { Stroke = circle ?? Now.Edge, StrokeThickness = 1.5 }
            : new Ellipse { Fill = good.Value ? Now.Accent : Now.Trouble });
        if (good is not null)
            g.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(good.Value ? "M4.6,8.4 L7,10.7 L11.4,5.8" : "M8,4.4 L8,8.6 M8,11.4 L8,11.5"), Stroke = good.Value ? Now.OnAccent : Now.Ground, StrokeThickness = 1.7,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            });
        return g;
    }

    /// <summary>A mark and a sentence: how something is right now.</summary>
    public static DockPanel Marked(string text, bool? good)
    {
        var mark = Mark(good);
        mark.VerticalAlignment = VerticalAlignment.Top;
        mark.Margin = new(0, 1, 11, 0);
        DockPanel.SetDock(mark, Dock.Left);
        var words = Body(text, false);
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        return new() { Children = { mark, words } };
    }

    /// <summary>The name of a key on a ground of its own, with room for a button that takes it away.</summary>
    public static Border Chip(string text, Button? remove = null)
    {
        var words = new TextBlock { Text = text, FontFamily = Theme.Text, FontWeight = FontWeights.Medium, FontSize = 13.5, Foreground = Now.Ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var row = new DockPanel();
        if (remove is not null) { remove.Margin = new(6, 0, 0, 0); DockPanel.SetDock(remove, Dock.Right); row.Children.Add(remove); }
        row.Children.Add(words);
        return new()
        {
            Height = 32, VerticalAlignment = VerticalAlignment.Center, Background = Now.Field, BorderBrush = Now.Line, BorderThickness = new(Now.HighContrast ? 1 : 0),
            CornerRadius = new(8), Padding = new(13, 0, remove is null ? 13 : 5, 0), Child = row,
        };
    }

    /// <summary>The colour a scene has for its own dot, darkened or lightened until it can be seen on the ground of the window. No colour, or none that can be read, is ink.</summary>
    public static Brush Tone(string accent)
    {
        if (Now.HighContrast || accent.Trim() is not { Length: > 0 } text) return Now.Ink;
        try
        {
            var c = (Color)ColorConverter.ConvertFromString(text.StartsWith('#') ? text : "#" + text);
            c.A = 255;
            for (var i = 0; i < 20 && Contrast(c, Now.Ground.Color) < 3; i++) c = Blend(c, Now.Ink.Color, 0.1);
            return Palette.Solid(c);
        }
        catch (FormatException) { return Now.Ink; }
    }

    /// <summary>The first colour with this much of the second in it.</summary>
    public static Color Blend(Color a, Color b, double much)
    {
        byte Of(byte x, byte y) => (byte)Math.Round(x + (y - x) * much);
        return Color.FromRgb(Of(a.R, b.R), Of(a.G, b.G), Of(a.B, b.B));
    }

    private static double Contrast(Color a, Color b)
    {
        static double Light(Color c)
        {
            static double One(byte v) { var x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
            return 0.2126 * One(c.R) + 0.7152 * One(c.G) + 0.0722 * One(c.B) + 0.05;
        }
        var (x, y) = (Light(a), Light(b));
        return Math.Max(x, y) / Math.Min(x, y);
    }

    /// <summary>Has a screen reader say the text of this element, now and when it changes.</summary>
    public static void Announce(TextBlock t)
    {
        AutomationProperties.SetLiveSetting(t, AutomationLiveSetting.Polite);
        if (!AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) return;
        (UIElementAutomationPeer.FromElement(t) ?? UIElementAutomationPeer.CreatePeerForElement(t))?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    public static void Safely(Action work)
    {
        try { work(); }
        catch (Exception e) { Log.Error("window", e); }
    }

    /// <summary>Starts something slow for a window; a failure is logged and the window stays as it is.</summary>
    public static async void Run(Func<Task> work)
    {
        try { await work(); }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error("window", e); }
    }

    // ---- windows ----

    /// <summary>What every normal window of Cue has: ground, font, a title bar of its colour, a size that fits the screen it opens on.</summary>
    public static void Frame(Window w, string title, double width, double height)
    {
        Paint(w);
        w.Title = title;
        w.FontFamily = Theme.Text;
        w.FontSize = 14.5;
        w.Width = width; w.Height = height;
        w.MinWidth = 560; w.MinHeight = 380;
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        try { if (Assets.Bytes("icon") is { } ico) w.Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new System.IO.MemoryStream(ico), System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad); }
        catch (Exception e) { Log.Error("window icon", e); }
        w.SourceInitialized += (_, _) => Safely(() =>
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            TitleBar(hwnd);
            // In the middle of the monitor the owner is working on, in its own scale, never larger than its free part.
            var a = Area.OfFront();
            int pw = Math.Min(a.Work.Width - 24, (int)(width * a.Scale)), ph = Math.Min(a.Work.Height - 24, (int)(height * a.Scale));
            void Put() => UiNative.SetWindowPos(hwnd, 0, a.Work.Left + (a.Work.Width - pw) / 2, a.Work.Top + (a.Work.Height - ph) / 2, pw, ph, UiNative.SWP_NOZORDER | UiNative.SWP_NOACTIVATE);
            Put();
            w.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Put);      // once more, after WPF has reacted to the scale of that monitor
        });
    }

    /// <summary>The colours in force, for the window itself and its title bar. Again after <see cref="Theme.Changed"/>.</summary>
    public static void Paint(Window w)
    {
        Theme.Dress(w);
        w.Background = Now.Ground;
        w.Foreground = Now.Ink;
        if (new WindowInteropHelper(w).Handle is var hwnd && hwnd != 0) TitleBar(hwnd);
    }

    /// <summary>
    /// A title bar in the colour of the list below it, with light or dark letters. High contrast has a bar of its own.
    /// Older Windows ignores what it does not know.
    /// </summary>
    private static void TitleBar(nint hwnd)
    {
        const int darkNow = 20, darkBefore = 19, ground = 35, usual = -1;
        var c = Now.Side.Color;
        int dark = Now.Dark && !Now.HighContrast ? 1 : 0, colour = Now.HighContrast ? usual : c.B << 16 | c.G << 8 | c.R;
        if (UiNative.DwmSetWindowAttribute(hwnd, darkNow, ref dark, sizeof(int)) != 0) UiNative.DwmSetWindowAttribute(hwnd, darkBefore, ref dark, sizeof(int));
        UiNative.DwmSetWindowAttribute(hwnd, ground, ref colour, sizeof(int));
    }

    /// <summary>The two parts of a window: the orb, Cue's name and a list on the left, the page on the right.</summary>
    public static Grid Halves(FrameworkElement list, FrameworkElement? foot, FrameworkElement page)
    {
        var orb = new Orb(30);
        orb.Settle(0);
        var name = new TextBlock { Text = "Cue", FontFamily = Theme.Text, FontWeight = FontWeights.SemiBold, FontSize = 17, Foreground = Now.Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new(2, 0, 0, 1) };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(2, 0, 0, 17), Children = { orb, name } };
        var side = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        side.Children.Add(head);
        if (foot is not null) { DockPanel.SetDock(foot, Dock.Bottom); side.Children.Add(foot); }
        // Room for the ring of a control with the focus: the scroll viewer cuts off what stands over its edge.
        list.Margin = new(4, 4, 4, 0);
        side.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new(-4, -4, -4, 0) });
        Grid.SetColumn(page, 1);
        return new()
        {
            Background = Now.Ground, ColumnDefinitions = { new() { Width = new(212) }, new() },
            Children = { new Border { Background = Now.Side, BorderBrush = Now.Line, BorderThickness = new(0, 0, Now.HighContrast ? 1 : 0, 0), Padding = new(12, 16, 12, 20), Child = side }, page },
        };
    }

    /// <summary>Opens a window, or brings it back, in front of everything.</summary>
    public static void Bring(Window w)
    {
        w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
        UiNative.Raise(new WindowInteropHelper(w).Handle);
    }

    // ---- building a window anew under the owner's hands ----

    /// <summary>What a control still has to save before it goes: a name being typed, a slider that was just moved.</summary>
    private static readonly DependencyProperty Unsaved = DependencyProperty.RegisterAttached("Unsaved", typeof(Action), typeof(Parts));

    /// <summary>
    /// Before a window is built anew because light became dark: everything in it is saved, and the control with the focus is
    /// noted. Call the result afterwards, and its twin has the focus, the text and the cursor.
    /// </summary>
    public static Action Keep(Window w)
    {
        foreach (var e in Inside(w).ToList()) if (e.GetValue(Unsaved) is Action save) save();
        // A window in the background has no keyboard, but remembers which control had it.
        var at = (Keyboard.FocusedElement is FrameworkElement f && Window.GetWindow(f) == w ? f : FocusManager.GetFocusedElement(w)) as FrameworkElement;
        var name = at is null ? "" : AutomationProperties.GetName(at) is { Length: > 0 } n ? n : (at as Button)?.Content as string ?? "";
        if (at is null || name.Length == 0) return () => { };
        var kind = at.GetType();
        var (text, from, length) = at is TextBox { IsReadOnly: false } was ? (was.Text, was.SelectionStart, was.SelectionLength) : (null, 0, 0);
        return () => w.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Safely(() =>
        {
            var twin = Inside(w).OfType<FrameworkElement>().FirstOrDefault(e => e.GetType() == kind && (AutomationProperties.GetName(e) == name || e is Button { Content: string c } && c == name));
            if (twin is null) return;
            if (twin is TextBox box && text is not null) { box.Text = text; box.Select(from, length); }
            // Only the front window may ask for the keyboard.
            if (w.IsActive) twin.Focus(); else FocusManager.SetFocusedElement(w, twin);
        }));
    }

    private static IEnumerable<DependencyObject> Inside(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var deeper in Inside(child)) yield return deeper;
        }
    }
}

/// <summary>Words with their control at the right, or under them where the window is too narrow for both.</summary>
internal sealed class Beside : Panel
{
    private const double Gap = 28, Under = 12, Least = 200;
    private bool under;

    public Beside(UIElement words, UIElement control) { Children.Add(words); Children.Add(control); }

    protected override Size MeasureOverride(Size room)
    {
        var (words, control) = (InternalChildren[0], InternalChildren[1]);
        words.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        var wanted = words.DesiredSize.Width;
        control.Measure(new(room.Width, double.PositiveInfinity));
        var size = control.DesiredSize;
        var left = size.Width > 0 ? room.Width - size.Width - Gap : room.Width;
        under = left < Math.Min(Least, wanted);
        words.Measure(new(under ? room.Width : left, double.PositiveInfinity));
        var high = words.DesiredSize.Height;
        return new(double.IsInfinity(room.Width) ? wanted + Gap + size.Width : room.Width, under ? high + Under + size.Height : Math.Max(high, size.Height));
    }

    protected override Size ArrangeOverride(Size room)
    {
        var (words, control) = (InternalChildren[0], InternalChildren[1]);
        var size = control.DesiredSize;
        var high = words.DesiredSize.Height;
        if (under)
        {
            words.Arrange(new(0, 0, room.Width, high));
            control.Arrange(new(0, high + Under, Math.Min(size.Width, room.Width), size.Height));
        }
        else
        {
            words.Arrange(new(0, (room.Height - high) / 2, Math.Max(0, room.Width - size.Width - (size.Width > 0 ? Gap : 0)), high));
            control.Arrange(new(room.Width - size.Width, (room.Height - size.Height) / 2, size.Width, size.Height));
        }
        return room;
    }
}
