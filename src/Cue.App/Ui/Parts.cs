using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Cue.Core;

namespace Cue.App.Ui;

/// <summary>The pieces the settings and welcome windows are made of.</summary>
internal static class Parts
{
    private static Palette Now => Theme.Now;

    public static TextBlock Title(string text)
    {
        var t = new TextBlock { Text = text, FontFamily = Theme.Marquee, FontSize = 44, LineHeight = 48, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Foreground = Now.Limelight, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level1);
        return t;
    }

    public static TextBlock Body(string text, bool soft = true) => new()
    {
        Text = text, FontFamily = Theme.Text, FontSize = 14.5, LineHeight = 21, Foreground = soft ? Now.Dimmer : Now.Limelight, TextWrapping = TextWrapping.Wrap,
    };

    public static TextBlock Label(string text) => new() { Text = text, FontFamily = Theme.Text, FontSize = 15, LineHeight = 21, Foreground = Now.Limelight, TextWrapping = TextWrapping.Wrap };
    public static TextBlock Note(string text) => new() { Text = text, FontFamily = Theme.Text, FontSize = 13, LineHeight = 19, Foreground = Now.Dimmer, TextWrapping = TextWrapping.Wrap };

    /// <summary>A setting: what it is and what it means on the left, its control on the right. A hairline above.</summary>
    public static Border Row(string label, TextBlock? note, FrameworkElement? control)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Label(label) } };
        if (note is not null) { note.Margin = new(0, 2, 0, 0); words.Children.Add(note); }
        var row = new Grid { ColumnDefinitions = { new(), new() { Width = GridLength.Auto } }, Children = { words } };
        if (control is not null)
        {
            control.Margin = new(28, 0, 0, 0);
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            row.Children.Add(control);
            if (AutomationProperties.GetName(control).Length == 0) AutomationProperties.SetName(control, label);
            if (note is not null) AutomationProperties.SetHelpText(control, note.Text);
        }
        return Ruled(row);
    }

    /// <summary>A setting whose control needs the whole width under its name.</summary>
    public static Border Tall(string label, TextBlock? note, params FrameworkElement[] below)
    {
        var s = new StackPanel { Children = { Label(label) } };
        if (note is not null) { note.Margin = new(0, 2, 0, 0); s.Children.Add(note); }
        foreach (var e in below)
        {
            if (e.Margin == default) e.Margin = new(0, 12, 0, 0);
            s.Children.Add(e);
        }
        return Ruled(s);
    }

    private static Border Ruled(FrameworkElement inside) => new() { BorderBrush = Now.Rail, BorderThickness = new(0, 1, 0, 0), Padding = new(0, 16, 0, 18), Child = inside };

    public static Button Button(string text, Action click, string? style = null)
    {
        var b = new Button { Content = text, FontFamily = Theme.Text };
        if (style is not null && Theme.Style(style) is { } s) b.Style = s;
        b.Click += (_, _) => Safely(click);
        return b;
    }

    public static CheckBox Switch(bool on, Action<bool> changed)
    {
        var c = new CheckBox { IsChecked = on, Style = Theme.Style("Cue.Switch") };
        c.Checked += (_, _) => Safely(() => changed(true));
        c.Unchecked += (_, _) => Safely(() => changed(false));
        return c;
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
        var box = new Border { Background = Now.Wings, BorderBrush = Now.Rail, BorderThickness = new(1), CornerRadius = new(8), Padding = new(3), Child = row, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(box, name);
        return box;
    }

    /// <summary>The arrow keys go round inside one group, and Tab goes to the next one.</summary>
    public static void ArrowsInside(DependencyObject group)
    {
        System.Windows.Input.KeyboardNavigation.SetDirectionalNavigation(group, System.Windows.Input.KeyboardNavigationMode.Cycle);
        System.Windows.Input.KeyboardNavigation.SetTabNavigation(group, System.Windows.Input.KeyboardNavigationMode.Once);
    }

    /// <summary>A slider with its value in words beside it. The change is applied when the hand rests, not at every step.</summary>
    public static Grid Slider(string name, double from, double to, double step, double value, Func<double, string> say, Action<double> changed)
    {
        var s = new Slider { Minimum = from, Maximum = to, TickFrequency = step, IsSnapToTickEnabled = true, SmallChange = step, LargeChange = step * 5, Value = value, VerticalAlignment = VerticalAlignment.Center };
        var words = new TextBlock { Text = say(value), FontFamily = Theme.Text, FontSize = 14, Foreground = Now.Limelight, VerticalAlignment = VerticalAlignment.Center, Margin = new(18, 0, 0, 0), MinWidth = 92 };
        var rest = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        rest.Tick += (_, _) => { rest.Stop(); Safely(() => changed(Math.Round(s.Value, 3))); };
        s.ValueChanged += (_, _) => { words.Text = say(Math.Round(s.Value, 3)); AutomationProperties.SetItemStatus(s, words.Text); rest.Stop(); rest.Start(); };
        s.Unloaded += (_, _) => { if (rest.IsEnabled) { rest.Stop(); Safely(() => changed(Math.Round(s.Value, 3))); } };
        AutomationProperties.SetName(s, name);
        Grid.SetColumn(words, 1);
        return new() { ColumnDefinitions = { new(), new() { Width = GridLength.Auto } }, Children = { s, words } };
    }

    /// <summary>A list to pick from. <paramref name="load"/> may take a while; until then the current choice is shown.</summary>
    public static ComboBox Pick(string name, Choice first, string current, Func<Task<IReadOnlyList<Choice>>> load, Action<Choice> changed)
    {
        var box = new ComboBox { MinWidth = 300, MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left, FontFamily = Theme.Text };
        AutomationProperties.SetName(box, name);
        var filling = true;
        void Fill(IEnumerable<Choice> choices)
        {
            filling = true;
            box.Items.Clear();
            foreach (var c in choices) box.Items.Add(new ComboBoxItem { Content = c.Name, Tag = c });
            var at = box.Items.Cast<ComboBoxItem>().ToList().FindIndex(i => ((Choice)i.Tag).Id == current);
            box.SelectedIndex = Math.Max(0, at);
            filling = false;
        }
        Fill([first]);
        box.SelectionChanged += (_, _) =>
        {
            if (filling || box.SelectedItem is not ComboBoxItem { Tag: Choice c }) return;
            current = c.Id;
            Safely(() => changed(c));
        };
        Run(async () => Fill([first, .. await load()]));
        return box;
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
        t.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { Save(); e.Handled = true; } };
        return t;
    }

    /// <summary>A lamp and a sentence: lit is good, dark is not yet, red is trouble.</summary>
    public static DockPanel Lamp(string text, bool? good)
    {
        var lamp = new Ellipse { Width = 9, Height = 9, Fill = good switch { true => Now.Amber, false => Now.Standby, null => Now.Edge }, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 6, 12, 0) };
        DockPanel.SetDock(lamp, Dock.Left);
        var words = Body(text, false);
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        return new() { Children = { lamp, words } };
    }

    /// <summary>The label of a key, as a small key cap.</summary>
    public static Border Cap(string text) => new()
    {
        VerticalAlignment = VerticalAlignment.Center,
        BorderBrush = Now.Edge, BorderThickness = new(1, 1, 1, 2), CornerRadius = new(6), Padding = new(10, 4, 10, 5), Background = Now.Wings,
        Child = new TextBlock { Text = text, FontFamily = Theme.Text, FontSize = 13.5, Foreground = Now.Limelight },
    };

    /// <summary>Two steps for something that cannot be undone: the button asks, and forgets the question when left alone.</summary>
    public static Button Sure(string text, string ask, Action click)
    {
        var b = Button(text, () => { }, "Cue.Quiet");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += (_, _) => { timer.Stop(); b.Content = text; b.ClearValue(System.Windows.Controls.Control.ForegroundProperty); };
        b.Click += (_, _) =>
        {
            if (!timer.IsEnabled) { b.Content = ask; b.Foreground = Now.Standby; timer.Start(); return; }
            timer.Stop();
            Safely(click);
        };
        b.Unloaded += (_, _) => timer.Stop();
        return b;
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

    /// <summary>What every normal window of Cue has: ground, font, dark title bar, a size that fits the screen it opens on.</summary>
    public static void Frame(Window w, string title, double width, double height)
    {
        Theme.Dress(w);
        w.Title = title;
        w.Background = Now.Blackout;
        w.Foreground = Now.Limelight;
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
            if (!Now.HighContrast) { var c = Now.Blackout.Color; UiNative.DarkTitle(hwnd, (uint)(c.B << 16 | c.G << 8 | c.R)); }
            // In the middle of the monitor the owner is working on, in its own scale, never larger than its free part.
            var a = Area.OfFront();
            int pw = Math.Min(a.Work.Width - 24, (int)(width * a.Scale)), ph = Math.Min(a.Work.Height - 24, (int)(height * a.Scale));
            void Put() => UiNative.SetWindowPos(hwnd, 0, a.Work.Left + (a.Work.Width - pw) / 2, a.Work.Top + (a.Work.Height - ph) / 2, pw, ph, UiNative.SWP_NOZORDER | UiNative.SWP_NOACTIVATE);
            Put();
            w.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Put);      // once more, after WPF has reacted to the scale of that monitor
        });
    }

    /// <summary>Opens a window, or brings it back, in front of everything.</summary>
    public static void Bring(Window w)
    {
        w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
        UiNative.Raise(new WindowInteropHelper(w).Handle);
    }
}

/// <summary>The microphone as a row of footlights, with a sentence that says whether Cue hears anything.</summary>
internal sealed class Meter : StackPanel
{
    private readonly IMicrophoneModel model;
    private readonly Func<string?> which;
    private readonly bool calm;
    private readonly Footlights lamps = new(49);
    private readonly TextBlock words = Parts.Note("Say something. The lights follow your voice.");
    private double level, loud;
    private TimeSpan last;
    private bool on;

    /// <summary>The microphone could not be used, or can be again.</summary>
    public event Action<string?>? Problem;
    /// <summary>A voice was heard since the meter started.</summary>
    public bool Heard { get; private set; }
    public event Action? FirstHeard;

    public Meter(IMicrophoneModel model, Func<string?> which, bool calm)
    {
        (this.model, this.which, this.calm) = (model, which, calm);
        lamps.Mode = Lamps.Voice;
        lamps.Calm = calm;
        // A canvas does not cut off light at the edge of the row, as other panels do with what is too wide for them.
        var floor = new Canvas { Children = { lamps } };
        floor.SizeChanged += (_, e) => { lamps.Span = e.NewSize.Width - 40; Canvas.SetLeft(lamps, (e.NewSize.Width - lamps.Width) / 2); lamps.InvalidateVisual(); };
        Canvas.SetBottom(lamps, 7);
        Children.Add(new Border { Background = Theme.Now.Wings, BorderBrush = Theme.Now.Rail, BorderThickness = new(Theme.Now.HighContrast ? 1 : 0), CornerRadius = new(8), Height = 76, ClipToBounds = true, Child = floor });
        words.Margin = new(0, 8, 0, 0);
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        Children.Add(words);
        Loaded += (_, _) =>
        {
            if (Window.GetWindow(this) is { } w && w != home) { home = w; w.StateChanged += OnState; w.Deactivated += OnAway; w.Activated += OnBack; }
            Start();
        };
        Unloaded += (_, _) =>
        {
            if (home is { } w) { w.StateChanged -= OnState; w.Deactivated -= OnAway; w.Activated -= OnBack; }
            home = null;
            Stop();
        };
    }

    private Window? home;
    /// <summary>A minimized window does not listen.</summary>
    private void OnState(object? sender, EventArgs e) { if (home?.WindowState == WindowState.Minimized) Stop(); else if (!on) Start(); }

    /// <summary>The microphone is let go while the owner is somewhere else. Back from Windows' settings, it is tried again.</summary>
    private void OnAway(object? sender, EventArgs e)
    {
        if (!on) return;
        Stop();
        lamps.Level = 0;
        lamps.Settle(0);
    }

    private void OnBack(object? sender, EventArgs e) { if (!on) Start(); }

    /// <summary>Starts, or starts again with another microphone.</summary>
    public void Start()
    {
        if (!on)
        {
            on = true;
            model.Level += OnLevel;
            CompositionTarget.Rendering += OnFrame;
        }
        Parts.Run(async () =>
        {
            var problem = await model.StartMeterAsync(which());
            if (!on) { model.StopMeter(); return; }     // the page went away while the microphone was opening
            words.Text = problem ?? (Heard ? "Cue hears you." : "Say something. The lights follow your voice.");
            words.Foreground = problem is null ? Theme.Now.Dimmer : Theme.Now.Standby;
            lamps.Mode = problem is null ? Lamps.Voice : Lamps.Trouble;
            Problem?.Invoke(problem);
        });
    }

    private void Stop()
    {
        if (!on) return;
        on = false;
        model.Level -= OnLevel;
        CompositionTarget.Rendering -= OnFrame;
        Parts.Safely(model.StopMeter);
    }

    private void OnLevel(double l) => Volatile.Write(ref level, l);

    private void OnFrame(object? sender, EventArgs e)
    {
        var at = ((RenderingEventArgs)e).RenderingTime;
        if ((at - last).TotalSeconds is >= 0 and < 0.03) return;     // 30 times a second is enough for light
        var dt = Math.Clamp((at - last).TotalSeconds, 0, 0.05);
        last = at;
        lamps.Level = Volatile.Read(ref level);
        lamps.Step(dt);
        // A voice, not a click: loud enough for a quarter of a second in all.
        if (Heard || lamps.Mode is not Lamps.Voice) return;
        if (lamps.Level > 0.12) loud += dt;
        if (loud < 0.25) return;
        Heard = true;
        words.Text = "Cue hears you.";
        FirstHeard?.Invoke();
    }

    /// <summary>For pictures.</summary>
    public void Still(IReadOnlyList<double> voice) { lamps.Hear(voice); lamps.Settle(0); }
}

/// <summary>
/// Seven days of use: one lamp a day with its light as high as the use. One measure, one colour; today is lit, the days before
/// are the same gel turned down. The value of today and of the busiest day stand at their bars, the rest on hover.
/// </summary>
internal sealed class WeekChart : Grid
{
    private const double High = 104, Thick = 18;

    public WeekChart(IReadOnlyList<DayUse> days, DateOnly today)
    {
        Height = High + 52;
        AutomationProperties.SetName(this, "Use in the last 7 days");
        var byDay = days.GroupBy(d => d.Day).ToDictionary(g => g.Key, g => new DayUse(g.Key, g.Sum(x => x.Requests), g.Sum(x => x.Dollars)));
        var week = Enumerable.Range(0, 7).Select(i => today.AddDays(i - 6)).Select(d => byDay.GetValueOrDefault(d) ?? new(d, 0, 0)).ToList();
        var most = Math.Max(week.Max(d => d.Dollars), 0.0001);
        var busiest = week.FindLastIndex(d => d.Dollars == most);
        var now = Theme.Now;
        var past = now.HighContrast ? now.Amber : Palette.Solid(Color.FromRgb(0xA0, 0x78, 0x56));
        for (var i = 0; i < 7; i++)
        {
            ColumnDefinitions.Add(new());
            var d = week[i];
            var isToday = i == 6;
            var height = d.Dollars <= 0 ? 0 : Math.Max(4, High * d.Dollars / most);
            var column = new Grid { Background = Brushes.Transparent, RowDefinitions = { new(), new() { Height = GridLength.Auto }, new() { Height = GridLength.Auto } } };
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            if (d.Dollars > 0 && (isToday || i == busiest))
                stack.Children.Add(new TextBlock { Text = Money(d.Dollars), FontFamily = Theme.Text, FontSize = 12.5, Foreground = isToday ? now.Limelight : now.Dimmer, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 0, 0, 4) });
            var bar = new Border { Width = Thick, Height = height, CornerRadius = new(4, 4, 0, 0), Background = isToday ? now.Amber : past, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(bar);
            column.Children.Add(stack);
            var foot = new Rectangle { Height = 1, Fill = now.Rail };
            SetRow(foot, 1);
            column.Children.Add(foot);
            var name = new TextBlock
            {
                Text = isToday ? "Today" : d.Day.ToString("ddd", CultureInfo.InvariantCulture), FontFamily = Theme.Text, FontSize = 12.5, Foreground = isToday ? now.Limelight : now.Dimmer, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 7, 0, 0),
            };
            SetRow(name, 2);
            column.Children.Add(name);
            var words = $"{(isToday ? "Today" : d.Day.ToString("dddd", CultureInfo.InvariantCulture))}: {Count(d.Requests)}, {Money(d.Dollars)}";
            column.ToolTip = words;
            ToolTipService.SetInitialShowDelay(column, 80);
            column.MouseEnter += (_, _) => bar.Background = now.AmberHot;
            column.MouseLeave += (_, _) => bar.Background = isToday ? now.Amber : past;
            AutomationProperties.SetName(name, words);          // a screen reader reads the week as seven sentences
            SetColumn(column, i);
            Children.Add(column);
        }
    }

    public static string Money(double d) => d <= 0 ? "$0" : d < 0.01 ? "under $0.01" : d.ToString("$0.00", CultureInfo.InvariantCulture);
    public static string Count(int n) => n == 1 ? "1 request" : $"{n.ToString("N0", CultureInfo.InvariantCulture)} requests";
}
