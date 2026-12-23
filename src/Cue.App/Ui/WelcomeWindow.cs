using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Cue.Core;

namespace Cue.App.Ui;

/// <summary>The first start: four steps, each with a lamp that lights when it is done. Closing it is fine; it comes back next time.</summary>
public sealed class WelcomeWindow : Window
{
    private readonly IWelcomeModel model;
    private readonly StackPanel steps = new();
    private readonly Border stand = new() { Margin = new(44, 34, 44, 0) };
    private readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal };
    private readonly (string Name, Func<UIElement> Build, Func<bool> Done)[] pages;
    private Action? refresh;
    private int page;
    private bool heardVoice, triedOut, finished, checking;
    private string lastWords = "", lit = "";

    public WelcomeWindow(IWelcomeModel model)
    {
        this.model = model;
        pages =
        [
            ("Claude", Claude, () => model.Claude.State is BrainState.Ready),
            ("Microphone", Microphone, () => heardVoice),
            ("Speech", Speech, () => model.Speech.Ready),
            ("Try it", TryIt, () => triedOut),
        ];
        Parts.Frame(this, "Welcome to Cue", 900, 620);
        Build();
        Go(0);
        model.Changed += OnChanged;
        model.Heard += OnHeard;
        Theme.Changed += OnTheme;
        // Back from the terminal: look again without being asked.
        Activated += (_, _) => { if (page == 0 && !pages[0].Done()) Check(); };
        Closed += (_, _) =>
        {
            model.Changed -= OnChanged; model.Heard -= OnHeard; Theme.Changed -= OnTheme;
            stand.Child = null;             // lets the microphone go
            // Whoever has seen it work is done, also when they close the window with the cross.
            Parts.Safely(() => model.Finish(finished || triedOut && pages[0].Done() && pages[2].Done()));
        };
    }

    /// <summary>Opens the window, or brings it back, in front of everything.</summary>
    public void Bring() => Parts.Bring(this);

    internal int Count => pages.Length;

    private void OnChanged() => Dispatcher.BeginInvoke(() => Parts.Safely(() => { refresh?.Invoke(); Lights(); }));
    private void OnHeard(string words) => Dispatcher.BeginInvoke(() => Parts.Safely(() => { triedOut = true; lastWords = words; if (page == 3) refresh?.Invoke(); Lights(); }));

    private void OnTheme()
    {
        Theme.Dress(this);
        Background = Theme.Now.Blackout;
        Foreground = Theme.Now.Limelight;
        Build();
        Go(page);
    }

    private void Build()
    {
        var sign = new TextBlock { Text = "CUE", FontFamily = Theme.Marquee, FontSize = 46, LineHeight = 48, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Foreground = Theme.Now.Limelight, Margin = new(12, 0, 0, 0) };
        var lamps = new Footlights(9) { Mode = Lamps.Steady, HorizontalAlignment = HorizontalAlignment.Left, Power = 1.35, Margin = new(8, -86, 0, 18) };
        lamps.Settle(0);
        Panel.SetZIndex(lamps, -1);
        var side = new StackPanel { Margin = new(18, 26, 10, 22) };
        (steps.Parent as Panel)?.Children.Remove(steps);
        side.Children.Add(sign); side.Children.Add(lamps); side.Children.Add(steps);
        var line = new Rectangle { Width = 1, Fill = Theme.Now.Rail, HorizontalAlignment = HorizontalAlignment.Right };
        (stand.Parent as Panel)?.Children.Remove(stand);
        (buttons.Parent as Border)?.Child = null;
        var foot = new Border { Padding = new(44, 16, 44, 26), Child = buttons };
        var right = new DockPanel();
        DockPanel.SetDock(foot, Dock.Bottom);
        right.Children.Add(foot);
        right.Children.Add(new ScrollViewer { Content = stand, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Grid.SetColumn(right, 1);
        Content = new Grid { Background = Theme.Now.Blackout, ColumnDefinitions = { new() { Width = new(208) }, new() }, Children = { side, line, right } };
    }

    internal void Go(int to)
    {
        page = Math.Clamp(to, 0, pages.Length - 1);
        refresh = null;
        stand.Child = pages[page].Build();
        lit = "";
        Lights();
        if (stand.Child is Panel { Children: [Panel { Children: [TextBlock title, ..] }] }) Parts.Announce(title);
    }

    /// <summary>
    /// The list on the left and the buttons below. Made anew only when they look different: during the download the model
    /// says "changed" several times a second, and a button that is replaced between press and release is never clicked.
    /// </summary>
    private void Lights()
    {
        // A download goes on by itself, so nothing is skipped by not waiting for it.
        var ready = pages[page].Done() || page == 2 && model.Speech.Busy;
        var now = $"{page} {ready} {string.Join(' ', pages.Select(p => p.Done()))}";
        if (now == lit) return;
        lit = now;
        var (inSteps, inButtons) = (steps.IsKeyboardFocusWithin, buttons.IsKeyboardFocusWithin);
        steps.Children.Clear();
        for (var i = 0; i < pages.Length; i++)
        {
            var at = i;
            var done = pages[i].Done();
            var lamp = new Ellipse { Width = 8, Height = 8, Fill = done ? Theme.Now.Amber : null, Stroke = done ? null : Theme.Now.Edge, StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 1, 12, 0) };
            var name = new TextBlock { Text = pages[i].Name, FontFamily = Theme.Text, FontSize = 14.5, FontWeight = i == page ? FontWeights.SemiBold : FontWeights.Normal, Foreground = i == page ? Theme.Now.Limelight : Theme.Now.Dimmer };
            var b = new Button { Style = Theme.Style("Cue.Quiet"), Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { lamp, name } }, Padding = new(12, 8, 12, 9), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(b, $"Step {i + 1}, {pages[i].Name}{(done ? ", done" : "")}");
            b.Click += (_, _) => Go(at);
            steps.Children.Add(b);
        }

        buttons.Children.Clear();
        var last = page == pages.Length - 1;
        var next = last ? Parts.Button("Start using Cue", () => { finished = true; Close(); }, "Cue.Main") : Parts.Button(ready ? "Next" : "Skip for now", () => Go(page + 1), ready ? "Cue.Main" : null);
        if (last || ready) next.IsDefault = true;
        buttons.Children.Add(next);
        if (page > 0) { var back = Parts.Button("Back", () => Go(page - 1), "Cue.Quiet"); back.Margin = new(8, 0, 0, 0); buttons.Children.Add(back); }
        // Whoever works with the keyboard goes on where they were.
        if (inButtons) next.Focus(); else if (inSteps) steps.Children[page].Focus();
    }

    private static Grid Page(string title, string lead, params UIElement[] rest)
    {
        var s = new StackPanel();
        s.Children.Add(Parts.Title(title));
        var words = Parts.Body(lead);
        words.Margin = new(0, 4, 0, 24);
        s.Children.Add(words);
        foreach (var e in rest) s.Children.Add(e);
        // MaxWidth on the panel itself would put it in the middle; the page starts at the left.
        return new() { ColumnDefinitions = { new() { MaxWidth = 580 }, new() { Width = new(0.0001, GridUnitType.Star) } }, Children = { s } };
    }

    // ---- 1: Claude ----

    private void Check()
    {
        if (checking) return;
        checking = true;
        refresh?.Invoke();
        Parts.Run(async () =>
        {
            try { await model.CheckClaudeAsync(); }
            finally { checking = false; refresh?.Invoke(); Lights(); }
        });
    }

    private UIElement Claude()
    {
        var body = new StackPanel();
        BrainHealth? shown = null;
        Button again = null!;
        void Fill()
        {
            var h = model.Claude;
            // The answer to the check decides. Coming back with a click on a button must not take that button away.
            if (shown is null || h != shown && !checking) Build(shown = h);
            again.Content = checking || h.State is BrainState.Starting ? "Checking" : "Check again";
        }
        void Build(BrainHealth h)
        {
            body.Children.Clear();
            // "Claude Code is not installed. Open PowerShell, run ...": the first half is enough here, the steps stand below.
            var words = SettingsWindow.ClaudeWords(h);
            if (h.State is BrainState.NotInstalled or BrainState.SignedOut && words.IndexOf(" Open ", StringComparison.Ordinal) is > 0 and var cut) words = words[..cut];
            body.Children.Add(Parts.Lamp(words, h.State switch { BrainState.Ready => true, BrainState.Starting => null, _ => false }));
            void Add(FrameworkElement e, double above) { e.Margin = new(21, above, 0, 0); body.Children.Add(e); }
            if (h.State is BrainState.NotInstalled)
            {
                Add(Parts.Body("Open PowerShell from the Start menu, paste this line and press Enter. It takes about a minute. Then come back here."), 14);
                Add(Command(model.InstallCommand), 10);
            }
            else if (h.State is BrainState.SignedOut)
            {
                var trouble = Parts.Note("");
                trouble.Foreground = Theme.Now.Standby;
                trouble.Visibility = Visibility.Collapsed;
                Add(Parts.Body("A terminal opens and takes you to the sign-in page. Use the account that has your Claude plan, then come back here."), 14);
                Add(Parts.Button("Open a terminal to sign in", () => Parts.Run(async () =>
                {
                    trouble.Text = await model.OpenSignInAsync() ?? "";
                    trouble.Visibility = trouble.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                }), "Cue.Main"), 14);
                Add(trouble, 8);
            }
            again = Parts.Button("Check again", Check);
            again.MinWidth = 112;
            if (h.State is not BrainState.Ready) Add(again, 16);
        }
        Fill();
        refresh = Fill;
        return Page("First, Claude", "Cue thinks with your own Claude plan, through Claude Code on this PC. There is no extra bill and no key to paste.", body);
    }

    /// <summary>A line to paste, with a button that copies it.</summary>
    private static Border Command(string text)
    {
        var line = new TextBox
        {
            Text = text, IsReadOnly = true, FontFamily = Theme.Mono, FontSize = 13, TextWrapping = TextWrapping.Wrap, Style = Theme.Style("Cue.Bare"), VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(line, "Install command");
        Button copy = null!;
        copy = Parts.Button("Copy", () => { ClipboardText.Put(text, false); copy.Content = "Copied"; });
        copy.Margin = new(14, 0, 0, 0);
        DockPanel.SetDock(copy, Dock.Right);
        return new() { Background = Theme.Now.Wings, BorderBrush = Theme.Now.Rail, BorderThickness = new(1), CornerRadius = new(8), Padding = new(14, 9, 9, 9), Child = new DockPanel { Children = { copy, line } } };
    }

    // ---- 2: microphone ----

    private UIElement Microphone()
    {
        var meter = new Meter(model, () => model.Microphone, !SystemParameters.ClientAreaAnimation) { Margin = new(0, 16, 0, 0) };
        meter.FirstHeard += () => { heardVoice = true; Lights(); };
        var privacy = Parts.Button("Open Windows' microphone settings", model.OpenMicrophonePrivacy);
        privacy.Margin = new(0, 14, 0, 0);
        privacy.Visibility = Visibility.Collapsed;
        meter.Problem += p => privacy.Visibility = p is null ? Visibility.Collapsed : Visibility.Visible;
        var pick = Parts.Pick("Microphone", new("", "Windows default"), model.Microphone ?? "", model.MicrophonesAsync, c => { model.Microphone = c.Id.Length == 0 ? null : c.Id; meter.Start(); });
        return Page("Can Cue hear you?", "Say anything. If the lights stay dark, press the microphone key on your keyboard, in case it is muted, or pick another microphone.", pick, meter, privacy);
    }

    // ---- 3: speech ----

    private UIElement Speech()
    {
        var body = new StackPanel();
        var lamps = new Footlights(41) { Mode = Lamps.Fill, HorizontalAlignment = HorizontalAlignment.Left, Calm = true };
        var words = Parts.Body("", false);
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        SpeechSetup? shown = null;
        void Fill()
        {
            var s = model.Speech;
            var going = shown is { Busy: true } && s.Busy;
            if (s == shown) return;
            shown = s;
            if (s.Busy)
            {
                lamps.Share = s.Fraction ?? 0.5;
                lamps.Settle(0);
                words.Text = (s.Doing.Length > 0 ? s.Doing : "Setting up speech") + (s.Fraction is { } f ? $", {(f * 100).ToString("0", CultureInfo.InvariantCulture)}%" : "");
            }
            if (going) return;          // only the lamps and the number moved; the Stop button stays the one that is being pressed
            body.Children.Clear();
            if (s.Ready) { body.Children.Add(Parts.Lamp("Speech is set up.", true)); return; }
            if (s.Busy)
            {
                words.Margin = new(0, 8, 0, 0);
                (lamps.Parent as Canvas)?.Children.Clear();
                Canvas.SetBottom(lamps, 0);
                body.Children.Add(new Canvas { Height = 26, Children = { lamps } });
                body.Children.Add(words);
                var stop = Parts.Button("Stop", model.CancelSpeech, "Cue.Quiet");
                stop.Margin = new(-10, 10, 0, 0);
                body.Children.Add(stop);
                return;
            }
            if (s.Problem is { } p) { var t = Parts.Lamp(p, false); t.Margin = new(0, 0, 0, 16); body.Children.Add(t); }
            body.Children.Add(Parts.Button(s.Problem is null ? $"Download speech ({model.SpeechSize})" : "Try again", model.SetUpSpeech, "Cue.Main"));
            var note = Parts.Note("You can go on with the next step while it downloads.");
            note.Margin = new(0, 12, 0, 0);
            body.Children.Add(note);
        }
        Fill();
        refresh = Fill;
        return Page("Speech stays here", "Cue turns your voice into text on this PC. No sound ever leaves it. The speech model is downloaded once.", body);
    }

    // ---- 4: try it ----

    private UIElement TryIt()
    {
        Parts.Safely(model.BeginTryOut);
        var how = new WrapPanel { Margin = new(0, 0, 0, 22) };
        TextBlock Word(string s) { var t = Parts.Label(s); t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new(0, 0, 10, 0); return t; }
        how.Children.Add(Word("Hold"));
        var cap = Parts.Cap(model.TalkKeyName);
        cap.Margin = new(0, 0, 10, 0);
        how.Children.Add(cap);
        how.Children.Add(Word("and say one of these. Then let go."));
        var tries = new StackPanel();
        foreach (var s in new[] { "What time is it in Tokyo?", "Turn the volume down to 20", "Open Notepad and write a short poem about rain" })
        {
            var t = Parts.Body("\u201C" + s + "\u201D", false);
            t.FontSize = 18; t.LineHeight = 26; t.FontFamily = Theme.Display;
            t.Margin = new(0, 0, 0, 8);
            tries.Children.Add(t);
        }
        var result = new Border { Margin = new(0, 18, 0, 0) };
        (string, bool?)? shown = null;
        void Fill()
        {
            (string Words, bool? Good) now = model.Speech is { Ready: false, Busy: true } s ? ($"Speech is still on its way. {s.Doing}. Try it as soon as that is done.", null)
                : !model.Speech.Ready ? ("Speech is not set up yet. Finish step 3 first.", false)
                : model.Claude.State is BrainState.NotInstalled or BrainState.SignedOut ? ("Claude is not ready yet. Finish step 1 first.", false)
                : model.Claude.State is not BrainState.Ready ? (SettingsWindow.ClaudeWords(model.Claude), model.Claude.State is BrainState.Starting ? null : false)
                : triedOut ? (lastWords.Length > 0 ? $"Cue heard \u201C{lastWords}\u201D." : "Cue heard you.", true)
                : ("Waiting for your first request.", null);
            if (now == shown) return;
            shown = now;
            result.Child = Parts.Lamp(now.Words, now.Good);
        }
        Fill();
        refresh = Fill;
        return Page("Your cue", $"Cue sits next to the clock, behind the small arrow. The key works in every app. {model.MoreTalkKeys}".TrimEnd(), how, tries, result);
    }
}
