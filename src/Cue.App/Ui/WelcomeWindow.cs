using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Cue.Core;
using Cue.Core.Look;

namespace Cue.App.Ui;

/// <summary>The first start: four steps, each with a tick when it is done. Closing it is fine; it comes back next time.</summary>
public sealed class WelcomeWindow : Window
{
    private readonly IWelcomeModel model;
    private readonly StackPanel steps = new();
    private readonly Border stand = new();
    private readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal };
    private readonly (string Name, Func<UIElement> Build, Func<bool> Done)[] pages;
    private Action? refresh;
    private int page;
    private bool heardVoice, triedOut, finished, checking;
    private string lastWords = "", drawn = "";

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

    private void OnChanged() => Dispatcher.BeginInvoke(() => Parts.Safely(() => { refresh?.Invoke(); Steps(); }));
    private void OnHeard(string words) => Dispatcher.BeginInvoke(() => Parts.Safely(() => { triedOut = true; lastWords = words; if (page == 3) refresh?.Invoke(); Steps(); }));

    /// <summary>Light became dark: the same step again, with the focus where it was.</summary>
    private void OnTheme() => Parts.Safely(() =>
    {
        var back = Parts.Keep(this);
        Parts.Paint(this);
        Build();
        Go(page);
        back();
    });

    private void Build()
    {
        // What stays leaves its old place first.
        if (steps.Parent is ContentControl list) list.Content = null;
        if (stand.Parent is ContentControl old) old.Content = null;
        if (buttons.Parent is Border under) under.Child = null;
        var foot = new Border { Child = buttons };
        var right = new DockPanel();
        DockPanel.SetDock(foot, Dock.Bottom);
        right.Children.Add(foot);
        var scroll = new ScrollViewer { Content = stand, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        // A line over the buttons, but only where words go on under them.
        foot.BorderThickness = new(0, 1, 0, 0);
        scroll.ScrollChanged += (_, _) => foot.BorderBrush = scroll.ScrollableHeight > 0 ? Theme.Now.Line : null;
        right.Children.Add(scroll);
        // A narrow window needs its room for the words.
        void Fit() { var side = right.ActualWidth is > 0 and < 480 ? 28 : 44; stand.Margin = new(side, 28, side, 12); foot.Padding = new(side, 13, side, 28); }
        Fit();
        right.SizeChanged += (_, _) => Fit();
        Content = Parts.Halves(steps, null, right);
    }

    internal void Go(int to)
    {
        page = Math.Clamp(to, 0, pages.Length - 1);
        refresh = null;
        stand.Child = pages[page].Build();
        drawn = "";
        Steps();
        if (stand.Child is Panel { Children: [Panel { Children: [TextBlock title, ..] }] }) Parts.Announce(title);
    }

    /// <summary>
    /// The list on the left and the buttons below. Made anew only when they look different: during the download the model
    /// says "changed" several times a second, and a button that is replaced between press and release is never clicked.
    /// </summary>
    private void Steps()
    {
        // A download goes on by itself, so nothing is skipped by not waiting for it.
        var ready = pages[page].Done() || page == 2 && model.Speech.Busy;
        var now = $"{page} {ready} {string.Join(' ', pages.Select(p => p.Done()))}";
        if (now == drawn) return;
        drawn = now;
        var (inSteps, inButtons) = (steps.IsKeyboardFocusWithin, buttons.IsKeyboardFocusWithin);
        var held = (System.Windows.Input.Keyboard.FocusedElement as Button)?.Content as string;
        steps.Children.Clear();
        for (var i = 0; i < pages.Length; i++)
        {
            var at = i;
            var done = pages[i].Done();
            var mark = Parts.Mark(done ? true : null, i != page ? null : Theme.Now.HighContrast ? Theme.Now.OnChosen : Theme.Now.Soft);
            mark.Margin = new(0, 1, 11, 0);
            var ink = i == page ? Theme.Now.OnChosen : Theme.Now.Ink;
            var name = new TextBlock { Text = pages[i].Name, FontFamily = Theme.Text, FontSize = 14, FontWeight = i == page ? FontWeights.SemiBold : FontWeights.Normal, Foreground = ink, VerticalAlignment = VerticalAlignment.Center };
            var b = new Button { Style = Theme.Style("Cue.Quiet"), Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { mark, name } }, Padding = new(10, 0, 10, 0), MinHeight = 34, Margin = new(0, 0, 0, 2), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
            if (i == page) b.Background = Theme.Now.Chosen;
            AutomationProperties.SetName(b, $"Step {i + 1}, {pages[i].Name}{(done ? ", done" : "")}{(i == page ? ", open now" : "")}");
            b.Click += (_, _) => Go(at);
            steps.Children.Add(b);
        }

        buttons.Children.Clear();
        var last = page == pages.Length - 1;
        var next = last ? Parts.Button("Start using Cue", () => { finished = true; Close(); }, "Cue.Main") : Parts.Button(ready ? "Next" : "Skip for now", () => Go(page + 1), ready ? "Cue.Main" : null);
        next.MinHeight = 36;
        if (last || ready) next.IsDefault = true;
        buttons.Children.Add(next);
        if (page > 0) { var back = Parts.Button("Back", () => Go(page - 1), "Cue.Quiet"); back.Margin = new(8, 0, 0, 0); back.MinHeight = 36; buttons.Children.Add(back); }
        // Whoever works with the keyboard goes on where they were.
        if (inButtons) (buttons.Children.OfType<Button>().FirstOrDefault(b => b.Content as string == held) ?? next).Focus(); else if (inSteps) steps.Children[page].Focus();
    }

    private static Grid Page(string title, string lead, params UIElement[] rest)
    {
        var s = new StackPanel();
        s.Children.Add(Parts.Title(title));
        s.Children.Add(Parts.Lead(lead));
        foreach (var e in Parts.Grouped(rest)) s.Children.Add(e);
        return Parts.AtMost(580, s);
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
            finally { checking = false; refresh?.Invoke(); Steps(); }
        });
    }

    private UIElement Claude()
    {
        if (model.ThroughApi) return WithKey();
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
            body.Children.Add(Parts.Marked(words, h.State switch { BrainState.Ready => h.Message.Length == 0, BrainState.Starting => null, _ => false }));
            void Add(FrameworkElement e, double above) { e.Margin = new(27, above, 0, 0); body.Children.Add(e); }
            if (h.State is BrainState.NotInstalled)
            {
                Add(Parts.Body("Open PowerShell from the Start menu, paste this line and press Enter. It takes about a minute. Then come back here."), 14);
                Add(Command(model.InstallCommand), 10);
            }
            else if (h.State is BrainState.SignedOut)
            {
                var trouble = Parts.Note("");
                trouble.Foreground = Theme.Now.Trouble;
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
            if (h.State is BrainState.Ready) return;
            var other = Parts.Button("Use an API key instead", () => Way(true), "Cue.Quiet");
            other.Margin = new(8, 0, 0, 0);
            Add(new WrapPanel { Children = { again, other } }, 16);
        }
        Fill();
        refresh = Fill;
        return Page("First, Claude", "Cue thinks with your own Claude plan, through Claude Code on this PC. There is no extra bill and no key to paste.", Parts.Plain(body));
    }

    /// <summary>The same step for an owner without a plan, or who would rather pay for each request.</summary>
    private UIElement WithKey()
    {
        var key = new ApiKeyBox(model);
        var other = Parts.Button("Use Claude Code and your plan instead", () => Way(false), "Cue.Quiet");
        other.HorizontalAlignment = HorizontalAlignment.Left;
        other.Margin = new(Parts.Inset - 10, 0, 0, 0);
        refresh = key.Fill;
        return Page("First, Claude", $"Cue thinks with your own API key. You get one at platform.claude.com. {ApiKeyBox.Cost}", Parts.Plain(key), other);
    }

    private void Way(bool api) { model.ThinkThroughApi(api); Go(0); }

    /// <summary>A line to paste, with a button that copies it.</summary>
    private static Border Command(string text)
    {
        var line = new TextBox
        {
            Text = text, IsReadOnly = true, IsTabStop = false, FontFamily = Theme.Mono, FontSize = 13, TextWrapping = TextWrapping.Wrap, Style = Theme.Style("Cue.Bare"), VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(line, "Install command");
        Button copy = null!;
        copy = Parts.Button("Copy", () => { ClipboardText.Put(text, false); copy.Content = "Copied"; });
        copy.Margin = new(14, 0, 0, 0);
        DockPanel.SetDock(copy, Dock.Right);
        return new() { Background = Theme.Now.Field, BorderBrush = Theme.Now.Line, BorderThickness = new(Theme.Now.HighContrast ? 1 : 0), CornerRadius = new(8), Padding = new(14, 7, 7, 7), Child = new DockPanel { Children = { copy, line } } };
    }

    // ---- 2: microphone ----

    private UIElement Microphone()
    {
        Meter meter = null!;
        var pick = Parts.Pick("Microphone", new("", "Windows default"), model.Microphone ?? "", model.MicrophonesAsync, c => { model.Microphone = c.Id.Length == 0 ? null : c.Id; meter.Start(); });
        meter = new(model, () => model.Microphone, Calm, pick) { Margin = new(-Orb.Collar, 0, 0, 0) };
        meter.FirstHeard += () => { heardVoice = true; Steps(); };
        var privacy = Parts.Button("Open Windows' microphone settings", model.OpenMicrophonePrivacy);
        privacy.Margin = new(0, 0, 0, 0);
        privacy.Visibility = Visibility.Collapsed;
        meter.Problem += p => privacy.Visibility = p is null ? Visibility.Collapsed : Visibility.Visible;
        return Page("Can Cue hear you?", "Say anything. If the orb does not move, press the microphone key on your keyboard, in case it is muted, or pick another microphone.", Parts.Plain(meter), privacy);
    }

    private static bool Calm => !SystemParameters.ClientAreaAnimation;

    // ---- 3: speech ----

    private const string Meanwhile = "You can go on with the next step while it downloads.";

    private UIElement Speech()
    {
        var body = new StackPanel();
        // The ring around the orb is how much has arrived. When nobody knows that, there is no ring, and the orb works all the same.
        var orb = new Orb { Look = OrbLook.Working, Calm = Calm, VerticalAlignment = VerticalAlignment.Top };
        orb.Settle(0);
        var frames = new OrbFrames(orb);
        var words = Parts.Label("");
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        SpeechSetup? shown = null;
        void Fill()
        {
            var s = model.Speech;
            var (going, before) = (shown is { Busy: true } && s.Busy, shown?.Doing);
            if (s == shown) return;
            shown = s;
            if (s.Busy)
            {
                orb.Ring = s.Fraction;
                frames.Wake();
                if (!going || s.Doing != before) Parts.Announce(words);     // not at every per cent
                words.Text = (s.Doing.Length > 0 ? s.Doing : "Setting up speech") + (s.Fraction is { } f ? $", {(f * 100).ToString("0", CultureInfo.InvariantCulture)}%" : "");
            }
            if (going) return;          // only the ring and the number moved; the Stop button stays the one that is being pressed
            body.Children.Clear();
            if (s.Ready) { body.Children.Add(Parts.Marked("Speech is set up.", true)); return; }
            if (s.Busy)
            {
                (words.Parent as Panel)?.Children.Clear();
                (orb.Parent as Panel)?.Children.Clear();
                var stop = Parts.Button("Stop", model.CancelSpeech);
                stop.Margin = new(0, 12, 0, 0);
                var beside = new StackPanel { Margin = new(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { words, Parts.Note(Meanwhile), stop } };
                Grid.SetColumn(beside, 1);
                body.Children.Add(new Grid { ColumnDefinitions = { new() { Width = GridLength.Auto }, new() }, Margin = new(-2, 0, 0, 0), Children = { orb, beside } });
                return;
            }
            if (s.Problem is { } p) { var t = Parts.Marked(p, false); t.Margin = new(0, 0, 0, 16); body.Children.Add(t); }
            body.Children.Add(Parts.Button(s.Problem is null ? $"Download speech ({model.SpeechSize})" : "Try again", model.SetUpSpeech, "Cue.Main"));
            var note = Parts.Note(Meanwhile);
            note.Margin = new(0, 12, 0, 0);
            body.Children.Add(note);
        }
        Fill();
        refresh = Fill;
        return Page("Speech stays here", "Cue turns your voice into text on this PC. No sound ever leaves it. The speech model is downloaded once.", Parts.Plain(body));
    }

    // ---- 4: try it ----

    private UIElement TryIt()
    {
        Parts.Safely(model.BeginTryOut);
        var how = new WrapPanel { Margin = new(0, 0, 0, 8) };
        TextBlock Word(string s) { var t = Parts.Body(s, false); t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new(0, 0, 9, 6); return t; }
        how.Children.Add(Word("Hold"));
        var key = Parts.Chip(model.TalkKeyName);
        key.Margin = new(0, 0, 9, 6);
        how.Children.Add(key);
        how.Children.Add(Word("and say one of these. Then let go."));
        var tries = Parts.Rows();
        foreach (var s in new[] { "What time is it in Tokyo?", "Turn the volume down to 20", "Open Notepad and write a short poem about rain" })
        {
            var t = Parts.Body("\u201C" + s + "\u201D", false);
            t.FontSize = 16; t.LineHeight = 24;
            tries.Children.Add(Parts.Ruled(t, 12, 13));
        }
        var result = Parts.Ruled(new Border(), 16, 17);
        (string, bool?)? shown = null;
        void Fill()
        {
            (string Words, bool? Good) now = model.Speech is { Ready: false, Busy: true } s ? ($"Speech is still on its way. {s.Doing}. Try it as soon as that is done.", null)
                : !model.Speech.Ready ? ("Speech is not set up yet. Finish step 3 first.", false)
                : model.Claude.State is BrainState.NotInstalled or BrainState.SignedOut ? ("Claude is not ready yet. Finish step 1 first.", false)
                : model.Claude.State is not BrainState.Ready ? (SettingsWindow.ClaudeWords(model.Claude), model.Claude.State is BrainState.Starting ? null : false)
                : triedOut ? (lastWords.Length > 0 ? $"Cue heard \u201C{lastWords}\u201D. Whenever a word is wrong, press {model.TypeKeyName} and fix it." : "Cue heard you.", true)
                : ("Waiting for your first request.", null);
            if (now == shown) return;
            shown = now;
            result.Child = Parts.Marked(now.Words, now.Good);
        }
        Fill();
        refresh = Fill;
        return Page("Your cue", $"Cue sits next to the clock, behind the small arrow. The key works in every app. {model.MoreTalkKeys}".TrimEnd(), how, tries, result);
    }
}
