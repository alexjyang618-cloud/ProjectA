using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Cue.Core;

namespace Cue.App.Ui;

/// <summary>Settings: seven short pages in the look of the stage. Every change counts at once; there is nothing to save.</summary>
public sealed class SettingsWindow : Window
{
    private readonly ISettingsModel model;
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    private readonly StackPanel nav = new();
    private readonly (string Name, Func<StackPanel> Build)[] pages;
    /// <summary>Reads again what the page shows, when something changed elsewhere.</summary>
    private Action? refresh;
    private KeyRecorder? recorder;
    private int page = -1;

    public SettingsWindow(ISettingsModel model)
    {
        this.model = model;
        pages = [("Talking", Talking), ("Voice", Voice), ("Permission", Permission), ("Power", Power), ("Scenes", Scenes), ("Memory", Memory), ("This PC", ThisPc)];
        Parts.Frame(this, "Cue settings", 940, 680);
        Build();
        model.Changed += OnChanged;
        Theme.Changed += OnTheme;
        // A key that is being recorded must not stay caught when the owner goes somewhere else.
        Deactivated += (_, _) => StopRecording();
        Closed += (_, _) => { model.Changed -= OnChanged; Theme.Changed -= OnTheme; StopRecording(); scroll.Content = null; };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && recorder is null && !e.Handled && Keyboard.FocusedElement is not TextBox) { e.Handled = true; Close(); } };
    }

    /// <summary>Opens the window, or brings it back, in front of everything.</summary>
    public void Bring() => Parts.Bring(this);

    internal IReadOnlyList<string> Pages => [.. pages.Select(p => p.Name)];
    internal void Go(int to) => ((RadioButton)nav.Children[to]).IsChecked = true;

    private Settings Now => model.Settings;
    private void Change(Func<Settings, Settings> change) => model.Change(change);
    private void OnChanged() => Dispatcher.BeginInvoke(() => { if (refresh is { } r) Parts.Safely(r); });

    private void OnTheme()
    {
        Theme.Dress(this);
        Background = Theme.Now.Blackout;
        Foreground = Theme.Now.Limelight;
        var at = Math.Max(0, page);
        page = -1;
        Build();
        Go(at);
    }

    private void Build()
    {
        nav.Children.Clear();
        Parts.ArrowsInside(nav);
        for (var i = 0; i < pages.Length; i++)
        {
            var at = i;
            var item = new RadioButton { Content = pages[i].Name, GroupName = "pages" + GetHashCode(), Style = Theme.Style("Cue.Nav"), FontFamily = Theme.Text, Margin = new(0, 0, 0, 2) };
            AutomationProperties.SetName(item, pages[i].Name);
            item.Checked += (_, _) => Show(at);
            nav.Children.Add(item);
        }
        var sign = new TextBlock { Text = "CUE", FontFamily = Theme.Marquee, FontSize = 46, LineHeight = 48, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Foreground = Theme.Now.Limelight, Margin = new(12, 0, 0, 0) };
        var lamps = new Footlights(9) { Mode = Lamps.Steady, HorizontalAlignment = HorizontalAlignment.Left, Power = 1.35, Margin = new(8, -86, 0, 14) };
        lamps.Settle(0);
        var version = new TextBlock { Text = "Version " + model.Version, FontSize = 12.5, Foreground = Theme.Now.Dust, Margin = new(12, 0, 0, 0) };
        var side = new DockPanel { Margin = new(18, 26, 10, 22), LastChildFill = false };
        DockPanel.SetDock(version, Dock.Bottom);
        side.Children.Add(version);
        foreach (var e in new UIElement[] { sign, lamps, nav }) { DockPanel.SetDock(e, Dock.Top); side.Children.Add(e); }
        Panel.SetZIndex(lamps, -1);
        var line = new Rectangle { Width = 1, Fill = Theme.Now.Rail, HorizontalAlignment = HorizontalAlignment.Right };
        (scroll.Parent as Grid)?.Children.Remove(scroll);
        Grid.SetColumn(scroll, 1);
        Content = new Grid { Background = Theme.Now.Blackout, ColumnDefinitions = { new() { Width = new(208) }, new() }, Children = { side, line, scroll } };
        if (page < 0) Go(0);
    }

    private void Show(int to)
    {
        if (to == page) return;
        page = to;
        StopRecording();
        refresh = null;
        StackPanel content;
        try { content = pages[to].Build(); }
        catch (Exception e)
        {
            Log.Error("settings page", e);
            content = new() { Children = { Parts.Title(pages[to].Name), Parts.Body("This page could not be shown. Close the window and open it again.") } };
        }
        content.MaxWidth = 640;
        content.HorizontalAlignment = HorizontalAlignment.Stretch;
        content.Margin = new(40, 30, 40, 40);
        // MaxWidth centres by itself; the page starts at the left, next to its name.
        scroll.Content = new Grid { ColumnDefinitions = { new() { Width = new(1, GridUnitType.Star), MaxWidth = 720 }, new() { Width = new(0.0001, GridUnitType.Star) } }, Children = { content } };
        scroll.ScrollToTop();
    }

    private static StackPanel Page(string title, string lead, params UIElement?[] rows)
    {
        var s = new StackPanel();
        s.Children.Add(Parts.Title(title));
        var words = Parts.Body(lead);
        words.Margin = new(0, 4, 0, 22);
        s.Children.Add(words);
        foreach (var r in rows) if (r is not null) s.Children.Add(r);
        return s;
    }

    // ---- Talking ----

    private StackPanel Talking()
    {
        var keys = new WrapPanel();
        var hint = Parts.Note("");
        var test = new Footlights(15) { HorizontalAlignment = HorizontalAlignment.Left, Mode = Lamps.Steady, Share = 0, Calm = Calm };
        var testWords = Parts.Body("Hold a talk key to test it.");
        testWords.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetLiveSetting(testWords, AutomationLiveSetting.Polite);
        var type = new StackPanel { Orientation = Orientation.Horizontal };

        void Fill()
        {
            keys.Children.Clear();
            foreach (var k in Now.TalkKeys) keys.Children.Add(Removable(k, Now.TalkKeys.Count > 1));
            var add = Parts.Button("Add a key", () => Record(true, keys, hint, Fill));
            add.Margin = new(0, 0, 0, 8);
            keys.Children.Add(add);
            type.Children.Clear();
            type.Children.Add(Parts.Cap(KeyWords.Say(Now.TypeKey)));
            var change = Parts.Button("Change", () => Record(false, type, hint, Fill), "Cue.Quiet");
            change.Margin = new(6, 0, 0, 0);
            type.Children.Add(change);
            Problem();
        }
        void Problem()
        {
            hint.Text = model.KeyProblem ?? "";
            hint.Foreground = Theme.Now.Standby;
            hint.Visibility = hint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        StackPanel Removable(string key, bool can)
        {
            var one = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 0, 14, 8), Children = { Parts.Cap(KeyWords.Say(key)) } };
            if (!can) return one;
            var x = new Button { Style = Theme.Style("Cue.Quiet"), Content = Signs.Draw(Signs.Close, 13, Theme.Now.Dimmer), Padding = new(7), ToolTip = "Remove", VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(x, "Remove " + KeyWords.Say(key));
            x.Click += (_, _) => Parts.Safely(() => { Change(s => s with { TalkKeys = [.. s.TalkKeys.Where(k => k != key)] }); Fill(); });
            one.Children.Add(x);
            return one;
        }

        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        timer.Tick += (_, _) => { if (!test.Step(0.016) && test.Share <= 0) timer.Stop(); };
        void OnKey(bool down) => Dispatcher.BeginInvoke(() =>
        {
            test.Share = down ? 1 : 0;
            testWords.Text = down ? "Cue sees the key." : "That key works.";
            timer.Start();
        });
        test.Settle(0);
        test.Loaded += (_, _) => model.TalkKey += OnKey;
        test.Unloaded += (_, _) => { model.TalkKey -= OnKey; timer.Stop(); };
        var testRow = new Grid { ColumnDefinitions = { new() { Width = GridLength.Auto }, new() }, Height = 44, ClipToBounds = true };
        test.VerticalAlignment = VerticalAlignment.Bottom;
        test.Margin = new(0, -60, 18, 16);
        Grid.SetColumn(testWords, 1);
        testRow.Children.Add(test); testRow.Children.Add(testWords);

        var meter = new Meter(model, () => Now.Microphone, Calm);
        var mic = Parts.Pick("Microphone", new("", "Windows default"), Now.Microphone ?? "", model.MicrophonesAsync, c =>
        {
            Change(s => s with { Microphone = c.Id.Length == 0 ? null : c.Id });
            meter.Start();
        });
        Fill();
        refresh = () => { if (recorder is null) Problem(); };
        return Page("Talking", "Hold a talk key while you speak. Or tap it, speak, and stop.",
            Parts.Tall("Talk keys", Parts.Note("Each of these works. A key you add here stops doing its usual job."), keys, hint, testRow),
            Parts.Row("Key for typing instead", Parts.Note("Opens a box for a request in writing."), type),
            Parts.Tall("Microphone", null, mic, meter),
            Parts.Tall("After a tap, send when it is quiet for", Parts.Note("Longer if Cue cuts you off, shorter if it waits too long."),
                Parts.Slider("Quiet before sending", 0.4, 3, 0.1, Now.SilenceMs / 1000.0, v => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " seconds", v => Change(s => s with { SilenceMs = (int)Math.Round(v * 1000) }))));
    }

    private bool Calm => Now.ReducedMotion || !SystemParameters.ClientAreaAnimation;

    /// <summary>Turns the row of keys into "press the new key now" until a key came or the owner gave up.</summary>
    private void Record(bool talk, Panel row, TextBlock hint, Action done)
    {
        StopRecording();
        model.KeysPaused = true;
        row.Children.Clear();
        var ask = Parts.Body("Press the new key, or keys, now. Esc keeps things as they are.", false);
        ask.Margin = new(0, 6, 16, 8);
        AutomationProperties.SetLiveSetting(ask, AutomationLiveSetting.Assertive);
        row.Children.Add(ask);
        var stop = Parts.Button("Cancel", () => { StopRecording(); done(); }, "Cue.Quiet");
        stop.Focusable = false;
        row.Children.Add(stop);
        hint.Visibility = Visibility.Collapsed;
        whenStopped = done;
        // The hook calls in the middle of a key press: give Windows its answer first, then do the work.
        void Later(Action a) => Dispatcher.BeginInvoke(() => Parts.Safely(a));
        void Trouble(string text) { hint.Text = text; hint.Foreground = Theme.Now.Standby; hint.Visibility = Visibility.Visible; }
        recorder = new(talk, key => Later(() =>
        {
            if (talk && key == Now.TypeKey || !talk && Now.TalkKeys.Contains(key))
            {
                StopRecording();
                Trouble(KeyWords.Say(key) + " is in use on this page already.");
                return;
            }
            Change(s => talk ? s with { TalkKeys = [.. s.TalkKeys.Where(k => k != key), key] } : s with { TypeKey = key });
            StopRecording();
        }), text => Later(() => Trouble(text)), () => Later(StopRecording));
        if (!recorder.Works) { StopRecording(); Trouble("Cue could not listen for keys. Close and open Cue, then try again."); }
    }

    private Action? whenStopped;

    private void StopRecording()
    {
        if (recorder is not { } r) return;
        recorder = null;
        model.KeysPaused = false;
        // The keys that were pressed are still coming up; keep them away from Windows for that moment.
        Task.Delay(500).ContinueWith(_ => Dispatcher.BeginInvoke(r.Dispose), TaskScheduler.Default);
        var then = whenStopped;
        whenStopped = null;
        if (then is not null) Parts.Safely(then);
    }

    // ---- Voice ----

    private StackPanel Voice()
    {
        const string sample = "Your thesis is open, and the rain stops at four.";
        void Hear() => model.Preview(Now.Voice, Now.VoiceSpeed, sample);
        var speed = Parts.Slider("Speed", 0.6, 2, 0.1, Now.VoiceSpeed, v => v switch { < 0.95 => "Slower", < 1.05 => "Normal", _ => "Faster" } + $", {v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}\u00D7", v => { Change(s => s with { VoiceSpeed = v }); Hear(); });
        var voice = Parts.Pick("Voice", new("", "Best one on this PC"), Now.Voice, model.VoicesAsync, c => { Change(s => s with { Voice = c.Id }); Hear(); });
        var hear = Parts.Button("Hear it", Hear);
        return Page("Voice", "Short answers are spoken. Longer ones stay on the screen for you to read.",
            Parts.Tall("Speak answers", null, Parts.Segments("Speak answers", [new("always", "Always"), new("tapped", "After a tap"), new("never", "Never")], Now.Speak, v => Change(s => s with { Speak = v })),
                Parts.Note("After a tap: only when you tapped the talk key instead of holding it.")),
            Parts.Tall("Voice", null, voice),
            Parts.Tall("Speed", null, speed, hear),
            Parts.Row("Sounds", Parts.Note("Three quiet cues: listening, done, and a question for you."), Parts.Switch(Now.Sounds, on => { Change(s => s with { Sounds = on }); if (on) Ui.Sounds.Play("done"); })),
            Parts.Row("Turn other sound down", Parts.Note("Music and videos get quieter while you talk, so Cue hears you, and come back right after. Calls get quieter too."), Parts.Switch(Now.QuietOthers, on => Change(s => s with { QuietOthers = on }))));
    }

    // ---- Permission ----

    private StackPanel Permission()
    {
        var ask = Parts.Note("");
        void Ask() => ask.Text = Now.AskFirst
            ? "Before it sends, pays, deletes, installs or runs a command that changes something, Cue shows exactly what it is about to do and waits for your yes."
            : "Cue goes ahead without asking, also when it sends, pays or deletes. Password fields stay off limits.";
        Ask();
        return Page("Permission", "What Cue may do without you.",
            Parts.Row("Ask first", ask, Parts.Switch(Now.AskFirst, on => { Change(s => s with { AskFirst = on }); Ask(); })),
            Parts.Row("Pictures of the screen", Parts.Note("Cue reads names and text. When that is not enough, such as in a photo or a map, it may send Claude one picture of the window. A picture uses more of your plan."), Parts.Switch(Now.Pictures, on => Change(s => s with { Pictures = on }))),
            Parts.Row("Search the web", Parts.Note("For questions about today. A search takes about 6 seconds. Weather works without it."), Parts.Switch(Now.WebSearch, on => Change(s => s with { WebSearch = on }))));
    }

    // ---- Power ----

    private StackPanel Power()
    {
        var picks = new StackPanel { Margin = new(0, 0, 0, 14) };
        Parts.ArrowsInside(picks);
        foreach (var (id, name, words) in new[]
        {
            ("saver", "Saver", "Always the quick model. Good for commands, apps, windows and short answers. Uses the least of your plan."),
            ("auto", "Auto", "The quick model first, a stronger one when a request needs it. Right for most days."),
            ("best", "Best", "Starts on the stronger model. Better with long or subtle requests, and each one uses about 20 times as much of your plan as on Saver."),
        })
        {
            var note = Parts.Note(words);
            note.Margin = new(0, 2, 0, 0);
            var r = new RadioButton { Style = Theme.Style("Cue.Pick"), GroupName = "power" + GetHashCode(), IsChecked = Now.Power == id, Margin = new(0, 0, 0, 8), Content = new StackPanel { Children = { Parts.Label(name), note } } };
            r.Checked += (_, _) => Parts.Safely(() => Change(s => s with { Power = id }));
            AutomationProperties.SetName(r, name);
            AutomationProperties.SetHelpText(r, words);
            picks.Children.Add(r);
        }

        var today = new TextBlock { Text = " ", FontFamily = Theme.Marquee, FontSize = 40, LineHeight = 44, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Foreground = Theme.Now.Limelight };
        var price = Parts.Note(" ");
        var chart = new Border { MinHeight = 156 };
        IReadOnlyList<DayUse>? drawn = null;
        void Load() => Parts.Run(async () =>
        {
            var days = await model.UsageAsync();
            var day = DateOnly.FromDateTime(DateTime.Now);
            if (Same(days, ref drawn)) return;
            var now = days.Where(d => d.Day == day).ToList();
            today.Text = WeekChart.Count(now.Sum(d => d.Requests)) + " today";
            price.Text = $"{WeekChart.Money(now.Sum(d => d.Dollars))} at API prices. Your plan is not billed this. It shows how fast Cue uses up the plan's limits.";
            chart.Child = new WeekChart(days, day);
        });
        Load();
        refresh = Load;
        return Page("Power", "Cue runs on your Claude plan. A stronger model thinks better and uses the plan faster.",
            picks,
            Parts.Tall("Use", null, today, price, chart),
            Parts.Tall("Daily limit", Parts.Note("When a day passes this, Cue stays on the quick model until midnight. $3 is about 280 requests on the stronger model."),
                Parts.Slider("Daily limit", 0, 20, 0.5, Now.DailySoftLimit, v => v <= 0 ? "No limit" : v.ToString("$0.00", System.Globalization.CultureInfo.InvariantCulture) + " a day", v => Change(s => s with { DailySoftLimit = v }))));
    }

    // ---- Scenes ----

    private StackPanel Scenes()
    {
        var list = new StackPanel();
        var trouble = Parts.Note("");
        trouble.Foreground = Theme.Now.Standby;
        trouble.Visibility = Visibility.Collapsed;
        void Tell(string? problem) { trouble.Text = problem ?? ""; trouble.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible; }
        var renaming = false;
        IReadOnlyList<SceneRow>? listed = null;
        void Load() => Parts.Run(async () =>
        {
            var scenes = await model.ScenesAsync();
            if (renaming || Same(scenes, ref listed)) return;
            list.Children.Clear();
            if (scenes.Count == 0)
                list.Children.Add(Empty("No scenes yet.", "Put your windows where you want them and say \u201Csave this as thesis\u201D. Later, \u201Copen my thesis scene\u201D brings everything back."));
            foreach (var s in scenes) list.Children.Add(One(s));
        });
        Border One(SceneRow scene)
        {
            var name = Parts.Label(scene.Name);
            var about = Parts.Note(scene.About);
            var words = new StackPanel { Children = { name, about }, VerticalAlignment = VerticalAlignment.Center };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new(20, 0, -6, 0) };
            var open = Parts.Button("Open", () => model.OpenScene(scene.Name));
            AutomationProperties.SetName(open, "Open " + scene.Name);
            var rename = Parts.Button("Rename", () => { }, "Cue.Quiet");
            rename.Margin = new(6, 0, 0, 0);
            AutomationProperties.SetName(rename, "Rename " + scene.Name);
            var remove = Parts.Sure("Delete", "Delete it?", () => Parts.Run(async () => { Tell(await model.DeleteSceneAsync(scene.Name)); Load(); }));
            buttons.Children.Add(open); buttons.Children.Add(rename); buttons.Children.Add(remove);
            var lamp = new Ellipse { Width = 9, Height = 9, Fill = Palette.Solid(TitleView.Gel(scene.Accent)), Margin = new(1, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            var row = new Grid { ColumnDefinitions = { new() { Width = GridLength.Auto }, new(), new() { Width = GridLength.Auto } }, Children = { lamp, words, buttons } };
            Grid.SetColumn(words, 1); Grid.SetColumn(buttons, 2);

            rename.Click += (_, _) =>
            {
                renaming = true;
                var box = new TextBox { Text = scene.Name, MaxLength = 60, FontFamily = Theme.Text, Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
                AutomationProperties.SetName(box, "New name for " + scene.Name);
                words.Children.Clear();
                words.Children.Add(box);
                buttons.Visibility = Visibility.Collapsed;
                var over = false;
                void End(bool save)
                {
                    if (over) return;
                    over = true;
                    renaming = false;
                    listed = null;              // the box has to go, also when nothing changed
                    var to = box.Text.Trim();
                    Parts.Run(async () => { if (save && to.Length > 0 && to != scene.Name) Tell(await model.RenameSceneAsync(scene.Name, to)); Load(); });
                }
                box.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Escape) { e.Handled = true; End(e.Key == Key.Enter); } };
                box.LostKeyboardFocus += (_, _) => End(true);
                box.SelectAll();
                box.Focus();
            };
            return new() { BorderBrush = Theme.Now.Rail, BorderThickness = new(0, 1, 0, 0), Padding = new(0, 14, 0, 15), Child = row };
        }
        Load();
        refresh = Load;
        return Page("Scenes", "A scene is a set of apps, files and pages, each in its place. Cue also remembers where you stopped.", trouble, list);
    }

    /// <summary>
    /// Whether the page shows this already. The model says "something changed" several times a second while a download runs;
    /// a list that is built anew each time loses the click, the focus and the "Delete it?" that are under way in it.
    /// </summary>
    private static bool Same<T>(IReadOnlyList<T> now, ref IReadOnlyList<T>? shown)
    {
        if (shown is not null && now.SequenceEqual(shown)) return true;
        shown = [.. now];
        return false;
    }

    private static Border Empty(string head, string text)
    {
        var words = Parts.Note(text);
        words.Margin = new(0, 3, 0, 0);
        return new() { BorderBrush = Theme.Now.Rail, BorderThickness = new(0, 1, 0, 0), Padding = new(0, 18, 0, 18), Child = new StackPanel { Children = { Parts.Label(head), words } } };
    }

    // ---- Memory ----

    private StackPanel Memory()
    {
        var list = new StackPanel();
        IReadOnlyList<FactRow>? listed = null;
        void Load() => Parts.Run(async () =>
        {
            var facts = await model.FactsAsync();
            if (Same(facts, ref listed)) return;
            list.Children.Clear();
            if (facts.Count == 0) list.Children.Add(Empty("Nothing remembered yet.", "Say \u201Cremember that my car is a blue Golf\u201D, and Cue knows it from then on."));
            foreach (var f in facts)
            {
                var text = Parts.Body(f.Text, false);
                text.VerticalAlignment = VerticalAlignment.Center;
                var forget = Parts.Sure("Forget", "Forget it?", () => Parts.Run(async () => { await model.ForgetAsync(f.Id); Load(); }));
                forget.Margin = new(16, 0, -6, 0);
                AutomationProperties.SetName(forget, "Forget: " + f.Text);
                Grid.SetColumn(forget, 1);
                list.Children.Add(new Border { BorderBrush = Theme.Now.Rail, BorderThickness = new(0, 1, 0, 0), Padding = new(0, 10, 0, 10), Child = new Grid { ColumnDefinitions = { new(), new() { Width = GridLength.Auto } }, Children = { text, forget } } });
            }
        });
        Load();
        refresh = Load;
        var head = Parts.Label("Things you told Cue");
        head.Margin = new(0, 8, 0, 10);
        return Page("Memory", "Kept on this PC in a file of its own. Claude sees it with your requests.",
            Parts.Row("Your name", null, Parts.Field("Your name", Now.OwnerName, "Used when Cue writes for you.", v => Change(s => s with { OwnerName = v }))),
            Parts.Row("Home place", Parts.Note("For the weather and for \u201Cnear me\u201D."), Parts.Field("Home place", Now.HomePlace, "A city, such as Boston.", v => Change(s => s with { HomePlace = v }))),
            head, list);
    }

    // ---- This PC ----

    private StackPanel ThisPc()
    {
        var claude = new Border();
        var trouble = Parts.Note("");
        trouble.Foreground = Theme.Now.Standby;
        trouble.Visibility = Visibility.Collapsed;
        void Fill() => claude.Child = Parts.Lamp(ClaudeWords(model.Claude), model.Claude.State switch { BrainState.Ready => true, BrainState.Starting => null, _ => false });
        Fill();
        refresh = Fill;
        var check = Parts.Button("Check again", () => Parts.Run(model.CheckClaudeAsync));
        CheckBox start = null!;
        var undo = false;
        start = Parts.Switch(Now.StartWithWindows, on =>
        {
            if (undo) return;
            Parts.Run(async () =>
            {
                var problem = await model.StartWithWindowsAsync(on);
                trouble.Text = problem ?? "";
                trouble.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
                if (problem is null) return;
                undo = true; start.IsChecked = !on; undo = false;
            });
        });
        return Page("This PC", "How Cue behaves on this computer.",
            Parts.Tall("Claude Code", null, claude, check),
            Parts.Row("Start with Windows", trouble, start),
            Parts.Row("Reduced motion", Parts.Note("Nothing glides or fades. Cue also does this when Windows has animations switched off."), Parts.Switch(Now.ReducedMotion, on => Change(s => s with { ReducedMotion = on }))),
            Parts.Row("Logs", Parts.Note("What happened and how long it took. Never your words or what is on your screen."), Parts.Button("Open the folder", model.OpenLogs)));
    }

    internal static string ClaudeWords(BrainHealth h) => h.Message.Length > 0 ? h.Message : h.State switch
    {
        BrainState.Ready => "Claude Code is ready.",
        BrainState.Starting => "Looking for Claude Code.",
        BrainState.NotInstalled => "Claude Code is not installed on this PC yet.",
        BrainState.SignedOut => "Claude Code is installed but not signed in.",
        BrainState.LimitReached => "Your plan's limit is reached" + (h.LimitResets is { } t ? $". It resets at {t.ToLocalTime():HH:mm}." : " for now."),
        BrainState.Offline => "This PC is offline. Cue needs the internet to reach Claude.",
        _ => "Claude Code does not answer. Run claude in a terminal to see why.",
    };
}
