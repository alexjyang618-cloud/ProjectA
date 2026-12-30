using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Cue.Core;
using Cue.Core.Voice;

namespace Cue.App.Ui;

/// <summary>Settings: seven short pages. Every change counts at once; there is nothing to save.</summary>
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
        // Esc closes the window, but first what is open in it: a text being typed, a list that is unfolded.
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && recorder is null && !e.Handled && Keyboard.FocusedElement is not (TextBox or PasswordBox or ComboBoxItem or ComboBox { IsDropDownOpen: true })) { e.Handled = true; Close(); } };
        scroll.SizeChanged += (_, _) => Fit();
    }

    /// <summary>Opens the window, or brings it back, in front of everything.</summary>
    public void Bring() => Parts.Bring(this);

    internal IReadOnlyList<string> Pages => [.. pages.Select(p => p.Name)];
    internal void Go(int to) => ((RadioButton)nav.Children[to]).IsChecked = true;

    private Settings Now => model.Settings;
    private void Change(Func<Settings, Settings> change) => model.Change(change);
    private void OnChanged() => Dispatcher.BeginInvoke(() => { if (refresh is { } r) Parts.Safely(r); });

    /// <summary>Light became dark: the same page again, with what was being typed in it and as far down as it was.</summary>
    private void OnTheme() => Parts.Safely(() =>
    {
        var (at, down) = (Math.Max(0, page), scroll.VerticalOffset);
        var back = Parts.Keep(this);
        rename?.Pause();
        Parts.Paint(this);
        page = -1;
        Build();
        Go(at);
        back();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => scroll.ScrollToVerticalOffset(down));
    });

    private void Build()
    {
        nav.Children.Clear();
        Parts.ArrowsInside(nav);
        for (var i = 0; i < pages.Length; i++)
        {
            var at = i;
            var sign = Signs.Draw(Signs.Of(pages[i].Name), 17, Theme.Now.Accent, 1.35);
            sign.Margin = new(0, 0, 10, 0);
            // In high contrast the chosen page has the colour that its sign would have.
            if (Theme.Now.HighContrast && sign is Viewbox { Child: Shape line }) line.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding(nameof(Foreground)) { RelativeSource = new(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(RadioButton), 1) });
            var name = new StackPanel { Orientation = Orientation.Horizontal, Children = { sign, new TextBlock { Text = pages[i].Name, VerticalAlignment = VerticalAlignment.Center } } };
            var item = new RadioButton { Content = name, GroupName = "pages" + GetHashCode(), Style = Theme.Style("Cue.Nav"), FontFamily = Theme.Text, Margin = new(0, 0, 0, 2) };
            AutomationProperties.SetName(item, pages[i].Name);
            item.Checked += (_, _) => Show(at);
            nav.Children.Add(item);
        }
        var version = new TextBlock { Text = "Version " + model.Version, FontSize = 12.5, Foreground = Theme.Now.Soft, Margin = new(12, 8, 0, 0) };
        (nav.Parent as ContentControl)?.Content = null;
        (scroll.Parent as Grid)?.Children.Remove(scroll);
        Content = Parts.Halves(nav, version, scroll);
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
        scroll.Content = Parts.AtMost(Widest, content);
        Fit();
        scroll.ScrollToTop();
    }

    private const double Widest = 640;

    /// <summary>The room around the page. A narrow window needs it for the words.</summary>
    private void Fit()
    {
        if (scroll.Content is Grid page) { var side = scroll.ActualWidth is > 0 and < 480 ? 28 : 44; page.Margin = new(side, 28, side, 40); }
    }

    /// <summary>A button without an outline stands a little over the edge, so that its words end where the lines end.</summary>
    private static readonly Thickness OverTheEdge = new(0, 0, -10, 0);

    private static StackPanel Page(string title, string lead, params UIElement?[] rows)
    {
        var s = new StackPanel();
        s.Children.Add(Parts.Title(title));
        s.Children.Add(Parts.Lead(lead));
        foreach (var e in Parts.Grouped(rows)) s.Children.Add(e);
        return s;
    }

    // ---- Talking ----

    private StackPanel Talking()
    {
        var keys = new WrapPanel { Margin = new(0, 13, 0, -8) };       // each key has 8 below it, for a second line
        var hint = Parts.Note("");
        var type = new WrapPanel();
        var dictate = new WrapPanel { Margin = new(0, 13, 0, -8) };
        var dictateHint = Parts.Note("");
        dictateHint.Visibility = Visibility.Collapsed;
        void FillDictate()
        {
            dictate.Children.Clear();
            dictateHint.Visibility = Visibility.Collapsed;
            foreach (var k in Now.DictateKeys)
            {
                var chip = Parts.Chip(KeyWords.Say(k), Off(k, () => Change(s => s with { DictateKeys = [.. s.DictateKeys.Where(d => d != k)] }), dictate, FillDictate));
                chip.Margin = new(0, 0, 8, 8);
                dictate.Children.Add(chip);
            }
            var add = Parts.Button("Add a key", () => Record(true, dictate, dictateHint, FillDictate, KeyRole.Dictate));
            add.Margin = new(0, 0, 0, 8);
            dictate.Children.Add(add);
        }
        void Fill()
        {
            keys.Children.Clear();
            foreach (var k in Now.TalkKeys)
            {
                var chip = Parts.Chip(KeyWords.Say(k), Now.TalkKeys.Count > 1 ? Remove(k) : null);
                chip.Margin = new(0, 0, 8, 8);
                keys.Children.Add(chip);
            }
            var add = Parts.Button("Add a key", () => Record(true, keys, hint, Fill));
            add.Margin = new(0, 0, 0, 8);
            keys.Children.Add(add);
            type.Children.Clear();
            var one = Parts.Chip(KeyWords.Say(Now.TypeKey));
            one.Margin = new(0, 0, 10, 0);
            type.Children.Add(one);
            type.Children.Add(Parts.Button("Change", () => Record(false, type, hint, Fill)));
            Problem();
        }
        void Problem()
        {
            hint.Text = model.KeyProblem ?? "";
            hint.Foreground = Theme.Now.Trouble;
            hint.Visibility = hint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        Button Remove(string key) => Off(key, () => Change(s => s with { TalkKeys = [.. s.TalkKeys.Where(k => k != key)] }), keys, Fill);
        static Button Off(string key, Action remove, Panel row, Action fill)
        {
            var x = new Button { Style = Theme.Style("Cue.Quiet"), Content = Signs.Draw(Signs.Close, 13, Theme.Now.Soft), Padding = new(0), MinHeight = 0, Width = 22, Height = 22, ToolTip = "Remove", VerticalAlignment = VerticalAlignment.Center };
            x.Resources["Cue.Radius"] = new CornerRadius(6);
            AutomationProperties.SetName(x, "Remove " + KeyWords.Say(key));
            x.Click += (_, _) => Parts.Safely(() =>
            {
                var hand = x.IsKeyboardFocused;
                remove();
                fill();
                if (hand) row.Children[^1].Focus();           // whoever works with the keyboard goes on from there
            });
            return x;
        }

        // The model says that a talk key went down or up, not which one. So the words and a mark of their own show it, and no chip lights up.
        var mark = new Border { Child = Parts.Mark(null), VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 11, 2) };
        var testWords = Parts.Body("Hold a talk key to test it.");
        AutomationProperties.SetLiveSetting(testWords, AutomationLiveSetting.Polite);
        Grid.SetColumn(testWords, 1);
        var test = new Grid { ColumnDefinitions = { new() { Width = GridLength.Auto }, new() }, Margin = new(0, 14, 0, 0), Children = { mark, testWords } };
        void OnKey(bool down) => Dispatcher.BeginInvoke(() =>
        {
            mark.Child = down ? new Ellipse { Width = 16, Height = 16, Fill = Theme.Now.Ink } : Parts.Mark(true);
            testWords.Text = down ? "Cue sees the key." : "That key works.";
            testWords.Foreground = Theme.Now.Ink;
            Parts.Announce(testWords);
        });
        test.Loaded += (_, _) => model.TalkKey += OnKey;
        test.Unloaded += (_, _) => model.TalkKey -= OnKey;

        Meter meter = null!;
        var mic = Parts.Pick("Microphone", new("", "Windows default"), Now.Microphone ?? "", model.MicrophonesAsync, c =>
        {
            Change(s => s with { Microphone = c.Id.Length == 0 ? null : c.Id });
            meter.Start();
        });
        meter = new(model, () => Now.Microphone, Calm, mic) { Margin = new(-Orb.Collar, 8, 0, -4) };
        var micMode = Parts.Pick("Sound of the microphone", new("default", "As for every app"), Now.MicMode,
            () => Task.FromResult<IReadOnlyList<Choice>>([new("speech", "Windows setting for speech"), new("raw", "Without effects")]),
            c => { Change(s => s with { MicMode = c.Id }); meter.Start(); });
        Fill();
        FillDictate();
        var (takes, count) = Takes();
        var names = new MisheardBox(model);
        var (mine, know) = OnlyMine();
        var own = OwnWordsBox.Make(() => Now, Change, out var words);
        var (wake, look) = Waking(know);
        refresh = () => { if (recorder is null) Problem(); count(); names.Fill(); know(); words(); look(); };
        return Page("Talking", "Hold a talk key while you speak. Or tap it, speak, and stop.",
            Parts.Heading("Keys"),
            Parts.Tall("Talk keys", Parts.Note("Each of these works. A key you add here stops doing its usual job."), keys, hint, test),
            Parts.Tall("Dictation keys", Parts.Note($"Hold one and speak: Cue types your words where the cursor is. {(Now.ThroughApi ? "It costs nothing" : "It uses nothing of your Claude plan")} unless you switch on tidying below. Say “new line” or “new paragraph” for a break."), dictate, dictateHint),
            Parts.Row("Tidy what I dictate", Parts.Note("Claude takes out false starts and puts punctuation right before the words are typed. That uses a little of your plan, or costs a little with an API key, and takes about half a second longer."),
                Switch(Now.DictateTidy, on => Change(s => s with { DictateTidy = on }))),
            Parts.Row("Key for typing instead", Parts.Note("Opens a box for a request in writing. Right after you spoke, it holds what Cue heard, so you can fix a word. The up arrow goes through your last requests."), type),
            Parts.Heading("Sound"),
            Parts.Tall("Microphone", null, meter),
            Parts.Tall("Sound of the microphone", Parts.Note("If Cue often mishears you, try another one. Which is best differs per laptop."), micMode),
            Parts.Row("Find the best sound", Parts.Note("Read a few sentences aloud, and Cue tells you which of the three it understands best."), Parts.Button("Try them", FindSound)),
            takes,
            Parts.Heading("Listening"),
            Parts.Tall("After a tap, send when it is quiet for", Parts.Note("Longer if Cue cuts you off, shorter if it waits too long."),
                Parts.Slider("Quiet before sending", 0.4, 3, 0.1, Now.SilenceMs / 1000.0, v => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " seconds", v => Change(s => s with { SilenceMs = (int)Math.Round(v * 1000) }))),
            wake,
            Parts.Row("Keep listening after an answer", Parts.Note("For about six seconds a follow-up needs no key. Windows shows its microphone sign meanwhile, and Cue may take words from the room for a request."),
                Switch(Now.OpenMic, on => { Change(s => s with { OpenMic = on }); know(); })),
            mine,
            Parts.Row("Finish my word when I let go early", Parts.Note("Cue listens up to half a second longer when the key comes up in the middle of a word. A television in the room can then add a word."),
                Switch(Now.RunOn, on => Change(s => s with { RunOn = on }))),
            Parts.Row("Start before I finish", Parts.Note($"Cue asks Claude as soon as you pause. If you go on talking, that answer is thrown away, which {(Now.ThroughApi ? "costs a little more" : "uses a little more of your plan")}."),
                Switch(Now.HeadStart, on => Change(s => s with { HeadStart = on }))),
            Parts.Heading("Words"),
            own,
            names.Row);
    }

    private SoundCheckWindow? soundCheck;

    private void FindSound()
    {
        if (soundCheck is null)
        {
            // Built anew, the page shows the sound that was chosen there.
            soundCheck = new(model, OnTheme) { Owner = this };
            soundCheck.Closed += (_, _) => soundCheck = null;
        }
        Parts.Bring(soundCheck);
    }

    /// <summary>The switch that keeps the last requests with their sound, what is there now, and the way to be rid of it.</summary>
    private (Border Row, Action Count) Takes()
    {
        var kept = Parts.Note("");
        var trouble = Parts.Note("");
        trouble.Foreground = Theme.Now.Trouble;
        trouble.Visibility = Visibility.Collapsed;
        StackPanel buttons = null!, below = null!;
        var open = Parts.Button("Open folder", model.OpenTakes);
        var delete = Parts.Sure("Delete now", "Delete them?", () => Parts.Run(async () =>
        {
            var problem = await model.DeleteTakesAsync();
            trouble.Text = problem ?? "";
            trouble.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
            if (problem is not null) Parts.Announce(trouble);
            Count();
        }));
        delete.Margin = new(6, 0, 0, 0);
        buttons = new() { Orientation = Orientation.Horizontal, Margin = new(0, 10, 0, 0), Children = { open, delete } };
        below = new StackPanel { Margin = new(0, 10, 0, 0), Children = { kept, trouble, buttons } };
        void Count()
        {
            var n = model.KeptTakes;
            kept.Text = n switch { 0 => "None is kept right now.", 1 => "1 is kept right now.", _ => $"{n} are kept right now." };
            buttons.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
            // Also with the switch off when some are left, because another program had them open.
            below.Visibility = Now.KeepTakes || n > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        var row = Parts.Row("Keep the last 20 requests", Parts.Note("To find out why Cue mishears. The sound of each request and the words Cue heard are then on this PC's disk, and nowhere else, and the microphone stays on a second longer each time. Switching it off deletes them."),
            Switch(Now.KeepTakes, on => { Change(s => s with { KeepTakes = on }); Count(); }));
        var beside = row.Child;
        row.Child = null;
        row.Child = new StackPanel { Children = { beside, below } };
        Count();
        return (row, Count);
    }

    /// <summary>The switch under "Keep listening after an answer", there while that or the wake word is on, and how far Cue is with it.</summary>
    private (Border Row, Action Know) OnlyMine()
    {
        var state = Parts.Note("");
        AutomationProperties.SetLiveSetting(state, AutomationLiveSetting.Polite);
        state.Margin = new(0, 10, 0, 0);
        Border row = null!;
        void Know()
        {
            row.Visibility = Now.OpenMic || Now.WakeWord ? Visibility.Visible : Visibility.Collapsed;
            var words = Now.OnlyMyVoice ? model.OwnVoice : "";
            state.Visibility = words.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (state.Text == words) return;
            state.Text = words;
            if (words.Length > 0) Parts.Announce(state);
        }
        row = Parts.Row("Only my voice", Parts.Note($"After an answer, and for the wake word, a voice also has to sound like yours. For that Cue downloads a small model ({Core.Voice.ModelFiles.Speaker.SizeText}) and learns from the requests you hold the talk key for. It keeps numbers that describe your voice, no sound and no words, on this PC and nowhere else. Switching this off, or both switches above, deletes them."),
            Switch(Now.OnlyMyVoice, on => { Change(s => s with { OnlyMyVoice = on }); Know(); }));
        var beside = row.Child;
        row.Child = null;
        row.Child = new StackPanel { Children = { beside, state } };
        Know();
        return (row, Know);
    }

    /// <summary>The switch for "Hey Cue", and under it what still keeps that from working.</summary>
    private (Border Row, Action Look) Waking(Action changed)
    {
        var state = Parts.Note("");
        AutomationProperties.SetLiveSetting(state, AutomationLiveSetting.Polite);
        state.Margin = new(0, 10, 0, 0);
        void Look()
        {
            var words = Now.WakeWord ? model.WakeWord : "";
            state.Visibility = words.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (state.Text == words) return;
            state.Text = words;
            if (words.Length > 0) Parts.Announce(state);
        }
        var row = Parts.Row("Wake word", Parts.Note($"Say “Hey Cue” and then what you want, with no key. The microphone stays on for that, so Windows shows its microphone sign all the time, and it uses a little of the battery. The sound is checked on this PC and is not kept. Anybody in the room can say it. For this Cue downloads a small model ({Core.Voice.ModelFiles.Wake.SizeText}). Switching it off deletes that."),
            Switch(Now.WakeWord, on => { Change(s => s with { WakeWord = on }); Look(); changed(); }));
        var beside = row.Child;
        row.Child = null;
        row.Child = new StackPanel { Children = { beside, state } };
        Look();
        return (row, Look);
    }

    private CheckBox Switch(bool on, Action<bool> changed) => Parts.Switch(on, () => !Calm, changed);
    private bool Calm => Now.ReducedMotion || !SystemParameters.ClientAreaAnimation;

    /// <summary>Turns the row of keys into "press the new key now" until a key came or the owner gave up.</summary>
    private void Record(bool talk, Panel row, TextBlock hint, Action done, KeyRole? kind = null)
    {
        StopRecording();
        model.KeysPaused = true;
        row.Children.Clear();
        var ask = Parts.Body("Press the new key, or keys, now. Esc keeps things as they are.", false);
        ask.Margin = new(0, 7, 16, talk ? 8 : 4);
        row.Children.Add(ask);
        Parts.Announce(ask);
        var stop = Parts.Button("Cancel", () => { StopRecording(); done(); });
        stop.Margin = new(0, 0, 0, talk ? 8 : 0);         // as high as the keys that stood here, so nothing below moves
        stop.Focusable = false;
        row.Children.Add(stop);
        hint.Visibility = Visibility.Collapsed;
        whenStopped = done;
        // The hook calls in the middle of a key press: give Windows its answer first, then do the work.
        void Later(Action a) => Dispatcher.BeginInvoke(() => Parts.Safely(a));
        void Trouble(string text) { hint.Text = text; hint.Foreground = Theme.Now.Trouble; hint.Visibility = Visibility.Visible; Parts.Announce(hint); }
        recorder = new(talk, key => Later(() =>
        {
            var role = kind ?? (talk ? KeyRole.Talk : KeyRole.Type);
            if (KeyRoles.Other(Now, key, role) is not null)
            {
                StopRecording();
                Trouble(KeyWords.Say(key) + " is in use on this page already.");
                return;
            }
            Change(s => KeyRoles.With(s, key, role));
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
            Parts.Row("Sounds", Parts.Note("Three quiet cues: listening, done, and a question for you."), Switch(Now.Sounds, on => { Change(s => s with { Sounds = on }); if (on) Ui.Sounds.Play("done"); })),
            Parts.Row("Turn other sound down", Parts.Note("Music and videos get quieter while you talk, so Cue hears you, and come back right after. Calls get quieter too."), Switch(Now.QuietOthers, on => Change(s => s with { QuietOthers = on }))));
    }

    // ---- Permission ----

    /// <summary>
    /// The levels are names for sets of the switches below them. So a level sets the switches, and a switch moves the choice to the level that fits,
    /// or to "Custom", which is only there while none does.
    /// </summary>
    private StackPanel Permission()
    {
        var picks = new StackPanel { Margin = new(0, 0, 0, 12) };
        Parts.ArrowsInside(picks);
        List<(Level Level, RadioButton Card, TextBlock Words)> cards = [];
        List<(Kinds Kind, CheckBox Switch)> switches = [];
        var showing = false;
        foreach (var (level, name, words) in new[]
        {
            (Level.Full, "Full access", "Cue never asks first. If a web page or a mail tricks it, no question stops it either."),
            (Level.PayAndSend, "Payments and sending", "Cue asks before it pays or sends. It deletes, installs and changes settings without asking."),
            (Level.Careful, "Careful", "Cue asks before it pays, sends, deletes, installs, or touches security and accounts."),
            (Level.EveryTime, "Ask every time", "Like Careful, and Cue also asks once per request, before it does anything at all."),
            (Level.Custom, "Custom", "Your own choice of the switches below."),
        })
        {
            var note = Parts.Note(words);
            AutomationProperties.SetName(note, $"{name}. {words}");
            var card = new RadioButton { Style = Theme.Style("Cue.Pick"), GroupName = "permission" + GetHashCode(), Margin = new(0, 0, 0, 8), Content = new StackPanel { Children = { Parts.Label(name), note } } };
            card.Checked += (_, _) => Parts.Safely(() => Set(level.Asks() ?? Now.Asks, false));
            AutomationProperties.SetName(card, name);
            AutomationProperties.SetHelpText(card, words);
            cards.Add((level, card, note));
            picks.Children.Add(card);
        }
        Border Kind(Kinds kind, string name, string words)
        {
            var on = Switch(false, on => Set(on ? Now.Asks | kind : Now.Asks & ~kind, true));
            AutomationProperties.SetName(on, "Ask before: " + name);
            switches.Add((kind, on));
            var row = Parts.Row(name, Parts.Note(words), on);
            // Six of one sort: nearer to each other than settings that have nothing to do with each other.
            row.Padding = new(0, 11, Parts.Inset, 13);
            return row;
        }
        var ask = Parts.Rows();
        foreach (var row in new[]
        {
            Kind(Kinds.Pay, "Payments", "Buying, ordering, subscribing, moving money."),
            Kind(Kinds.Send, "Sending", "Mail, messages, posts, calls, forms, sharing, and your text or files on a web page."),
            Kind(Kinds.Delete, "Deleting", "Files, mail, scenes, and work that is not saved. Also before the PC restarts or shuts down."),
            Kind(Kinds.Run, "Installing and running", "Programs, and commands that change something."),
            Kind(Kinds.Secure, "Security and accounts", "Protection, permissions, sign-outs, Wi-Fi, passwords, and reading what you copied."),
            Kind(Kinds.Rest, "Everything else", "Opening, clicking, typing. One question per request, not one per click. What you say outright, such as “volume 40”, needs none."),
        }) ask.Children.Add(row);
        void Set(Kinds asks, bool bySwitch)
        {
            if (showing) return;
            var before = Levels.Of(Now.Asks);
            Change(s => s with { Asks = asks });
            var above = picks.ActualHeight;
            Show();
            if (!bySwitch || Levels.Of(asks) is var level && level == before) return;
            // "Custom" comes and goes above the switches. They stay under the hand that is on one of them.
            scroll.UpdateLayout();
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + picks.ActualHeight - above);
            // Whoever does not see the page hears that another level is chosen now.
            Parts.Announce(cards.Single(c => c.Level == level).Words);
        }
        void Show()
        {
            var (asks, level) = (Now.Asks, Levels.Of(Now.Asks));
            showing = true;
            foreach (var (kind, on) in switches) on.IsChecked = asks.HasFlag(kind);
            foreach (var (of, card, _) in cards)
            {
                card.IsChecked = of == level;
                if (of == Level.Custom) card.Visibility = level == of ? Visibility.Visible : Visibility.Collapsed;
            }
            showing = false;
        }
        Show();
        refresh = Show;
        var never = Parts.Note("Whatever you choose, Cue never types into password fields, never looks into a password manager, and refuses commands that wipe a disk or switch off protection.");
        never.Margin = new(Parts.Inset, -6, Parts.Inset, 20);
        return Page("Permission", "What Cue may do without asking you.",
            picks,
            Parts.Heading("Ask me before"),
            ask,
            never,
            Parts.Row("Pictures of the screen", Parts.Note($"Cue reads names and text. When that is not enough, such as in a photo or a map, it may send Claude one picture of the window. A picture {(Now.ThroughApi ? "costs a little more" : "uses more of your plan")}."), Switch(Now.Pictures, on => Change(s => s with { Pictures = on }))),
            Parts.Row("Search the web", Parts.Note($"For questions about today. A search {(Now.ThroughApi ? "costs about a cent" : "takes about 6 seconds")}. Weather works without it."), Switch(Now.WebSearch, on => Change(s => s with { WebSearch = on }))));
    }

    // ---- Power ----

    private StackPanel Power()
    {
        var picks = new StackPanel { Margin = new(0, 0, 0, 16) };
        var api = Now.ThroughApi;
        Parts.ArrowsInside(picks);
        foreach (var (id, name, words) in new[]
        {
            ("saver", "Saver", "Always the quick model. Good for commands, apps, windows and short answers. " + (api ? "Costs the least." : "Uses the least of your plan.")),
            ("auto", "Auto", "The quick model first, a stronger one when a request needs it. Right for most days."),
            ("best", "Best", "Starts on the stronger model. Better with long or subtle requests, and each one " + (api ? "costs" : "uses") + " about 20 times as much" + (api ? "" : " of your plan") + " as on Saver."),
        })
        {
            var note = Parts.Note(words);
            var r = new RadioButton { Style = Theme.Style("Cue.Pick"), GroupName = "power" + GetHashCode(), IsChecked = Now.Power == id, Margin = new(0, 0, 0, 8), Content = new StackPanel { Children = { Parts.Label(name), note } } };
            r.Checked += (_, _) => Parts.Safely(() => Change(s => s with { Power = id }));
            AutomationProperties.SetName(r, name);
            AutomationProperties.SetHelpText(r, words);
            picks.Children.Add(r);
        }

        var today = new TextBlock { Text = " ", FontFamily = Theme.Display, FontWeight = FontWeights.SemiBold, FontSize = 24, LineHeight = 30, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Foreground = Theme.Now.Ink };
        var price = Parts.Note(" ");
        price.Margin = new(0, 2, 0, 0);
        var chart = new Border { MinHeight = 156 };
        IReadOnlyList<DayUse>? drawn = null;
        void Load() => Parts.Run(async () =>
        {
            var days = await model.UsageAsync();
            var day = DateOnly.FromDateTime(DateTime.Now);
            if (Same(days, ref drawn)) return;
            var now = days.Where(d => d.Day == day).ToList();
            today.Text = WeekChart.Count(now.Sum(d => d.Requests)) + " today";
            price.Text = Price(now.Sum(d => d.Dollars), now.Sum(d => d.Billed), api);
            chart.Child = new WeekChart(days, day);
        });
        Load();
        refresh = Load;
        return Page("Power", api ? "Cue runs on your API account. A stronger model thinks better and costs more." : "Cue runs on your Claude plan. A stronger model thinks better and uses the plan faster.",
            picks,
            Parts.Heading("Use"),
            Parts.Tall("This week", null, today, price, chart),
            Parts.Tall("Daily limit", Parts.Note("When a day passes this, Cue stays on the quick model until midnight. $3 is about 280 requests on the stronger model." + (api ? " It does not stop the bill: a limit that does is at platform.claude.com." : "")),
                Parts.Slider("Daily limit", 0, 20, 0.5, Now.DailySoftLimit, v => v <= 0 ? "No limit" : v.ToString("$0.00", System.Globalization.CultureInfo.InvariantCulture) + " a day", v => Change(s => s with { DailySoftLimit = v }))));
    }

    /// <summary>What a day's use means for the owner's money. Whoever changed over during the day has both kinds.</summary>
    private static string Price(double all, double billed, bool api) =>
        billed <= 0 && api ? $"Nothing billed to your API account yet today.{(all > 0 ? " Your plan covered what was used." : "")}"
        : billed <= 0 ? $"{WeekChart.Money(all)} at API prices. Your plan is not billed this. It shows how fast Cue uses up the plan's limits."
        : billed >= all ? $"{Capital(WeekChart.Money(billed))}, billed to your API account."
        : $"{Capital(WeekChart.Money(all))} at API prices. Of this, {WeekChart.Money(billed)} is billed to your API account. Your plan covers the rest.";

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    // ---- Scenes ----

    private StackPanel Scenes()
    {
        var list = Parts.Rows();
        var trouble = Parts.Note("");
        trouble.Foreground = Theme.Now.Trouble;
        trouble.Visibility = Visibility.Collapsed;
        void Tell(string? problem) { trouble.Text = problem ?? ""; trouble.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible; if (problem is not null) Parts.Announce(trouble); }
        IReadOnlyList<SceneRow>? listed = null;
        void Load() => Parts.Run(async () =>
        {
            var scenes = await model.ScenesAsync();
            if (refresh != Load) return;            // the page is gone, or was built anew: the box for a new name belongs to that one
            if (rename is { Going: true } || Same(scenes, ref listed)) return;
            list.Children.Clear();
            if (scenes.Count == 0)
                list.Children.Add(Empty("No scenes yet.", "Put your windows where you want them and say \u201Csave this as thesis\u201D. Later, \u201Copen my thesis scene\u201D brings everything back."));
            foreach (var s in scenes) list.Children.Add(One(s));
            if (rename is { } left && scenes.All(s => s.Name != left.Scene)) rename = null;
        });
        Border One(SceneRow scene)
        {
            var words = new StackPanel { Children = { Parts.Label(scene.Name), Parts.Note(scene.Open ? "Open now, " + scene.About : scene.About) }, VerticalAlignment = VerticalAlignment.Center };
            if (scene.Mood.Length > 0) words.Children.Add(Parts.Note(scene.Mood));
            var dot = new Ellipse { Width = 9, Height = 9, Fill = Parts.Tone(scene.Accent), Margin = new(3, 0, 15, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(words, 1);
            var about = new Grid { ColumnDefinitions = { new() { Width = GridLength.Auto }, new() }, Children = { dot, words } };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = OverTheEdge };
            var open = Parts.Button("Open", () => model.OpenScene(scene.Name));
            AutomationProperties.SetName(open, "Open " + scene.Name);
            if (scene.Open)
            {
                var wrap = Parts.Button("Wrap up", model.WrapScene);
                wrap.Margin = new(0, 0, 6, 0);
                AutomationProperties.SetName(wrap, "Wrap up " + scene.Name);
                buttons.Children.Add(wrap);
            }
            var other = Parts.Button("Rename", () => Rename(scene.Name, scene.Name.Length, true), "Cue.Quiet");
            other.Margin = new(6, 0, 0, 0);
            AutomationProperties.SetName(other, "Rename " + scene.Name);
            var remove = Parts.Sure("Delete", "Delete it?", () => Parts.Run(async () => { Tell(await model.DeleteSceneAsync(scene.Name)); Load(); }));
            buttons.Children.Add(open); buttons.Children.Add(other); buttons.Children.Add(remove);
            if (scene.Mood.Length > 0)
            {
                var mood = Parts.Button(scene.MoodOn ? "Switch this off" : "Switch this on", () => Parts.Run(async () => { Tell(await model.SceneMoodAsync(scene.Name, !scene.MoodOn)); Load(); }), "Cue.Quiet");
                mood.Margin = OverTheEdge with { Left = -10, Top = 4, Right = 0 };
                mood.HorizontalAlignment = HorizontalAlignment.Left;
                AutomationProperties.SetName(mood, $"{(scene.MoodOn ? "Switch off" : "Switch on")} what {scene.Name} does to sound and dark mode");
                words.Children.Add(mood);
            }
            // It was being renamed when the window was built anew: go on where the owner was.
            if (rename is { Going: false } r && r.Scene == scene.Name) Rename(r.Text, r.Cursor, false);
            return Parts.Ruled(new Beside(about, buttons), 14, 15);

            void Rename(string text, int cursor, bool all)
            {
                var box = new TextBox { Text = text, MaxLength = 60, FontFamily = Theme.Text };
                AutomationProperties.SetName(box, "New name for " + scene.Name);
                var now = rename = new(scene.Name, box);
                words.Children.Clear();
                words.Children.Add(Parts.AtMost(320, box));
                buttons.Visibility = Visibility.Collapsed;
                void End(bool save)
                {
                    if (!now.Going) return;
                    now.Pause();
                    if (rename == now) rename = null;
                    listed = null;              // the box has to go, also when nothing changed
                    var to = box.Text.Trim();
                    Parts.Run(async () => { if (save && to.Length > 0 && to != scene.Name) Tell(await model.RenameSceneAsync(scene.Name, to)); Load(); });
                }
                box.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Escape) { e.Handled = true; End(e.Key == Key.Enter); } };
                box.LostKeyboardFocus += (_, e) => { if (e.NewFocus is not (System.Windows.Controls.ContextMenu or MenuItem)) End(true); };      // its own menu, to paste
                if (all) box.SelectAll(); else box.CaretIndex = cursor;
                if (box.IsLoaded || all) box.Focus(); else box.Loaded += (_, _) => { if (now.Going) box.Focus(); };
            }
        }
        refresh = Load;
        Load();
        return Page("Scenes", "A scene is a set of apps, files and pages, each in its place. Cue also remembers where you stopped.", trouble, list);
    }

    /// <summary>A scene that is being given another name. It is kept here and not on the page, so it outlives the page when that is built anew.</summary>
    private sealed class Renaming(string scene, TextBox box)
    {
        public string Scene => scene;
        public string Text => box.Text;
        public int Cursor => box.CaretIndex;
        /// <summary>False once the box is on its way out: what happens to it then means nothing.</summary>
        public bool Going { get; private set; } = true;
        public void Pause() => Going = false;
    }

    private Renaming? rename;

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

    private static Border Empty(string head, string text) => Parts.Ruled(new StackPanel { Children = { Parts.Label(head), Parts.Note(text) } });

    // ---- Memory ----

    private StackPanel Memory()
    {
        var list = Parts.Rows();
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
                text.Margin = new(0, 2, 0, 0);
                var forget = Parts.Sure("Forget", "Forget it?", () => Parts.Run(async () => { await model.ForgetAsync(f.Id); Load(); }));
                forget.Margin = OverTheEdge with { Left = -10 };
                AutomationProperties.SetName(forget, "Forget: " + f.Text);
                list.Children.Add(Parts.Ruled(new Beside(text, forget), 11, 12));
            }
        });
        Load();
        var notes = NotesBox.Make(() => Now, Change, model.VaultsAsync);
        var (routines, again) = RoutinesList.Make(model);
        var (schedules, soon) = SchedulesList.Make(model);
        refresh = () => { Load(); notes.Update(); again(); soon(); };
        return Page("Memory", "Kept on this PC in a file of its own. Claude sees it with your requests.",
            Parts.Row("Your name", null, Parts.Field("Your name", Now.OwnerName, "Used when Cue writes for you.", v => Change(s => s with { OwnerName = v }))),
            Parts.Row("Home place", Parts.Note("For the weather and for \u201Cnear me\u201D."), Parts.Field("Home place", Now.HomePlace, "A city, such as Boston.", v => Change(s => s with { HomePlace = v }))),
            notes.Row,
            Parts.Heading("Things you told Cue"), list,
            Parts.Heading("Routines"), routines,
            Parts.Heading("On a schedule"), schedules,
            Parts.Heading("Lately"),
            Parts.Ruled(Parts.Note("Cue also keeps your last three jobs for an hour, in memory only, so you can add to them. Say \u201Cforget what you did\u201D to clear them.")));
    }

    // ---- This PC ----

    private StackPanel ThisPc()
    {
        var claude = new Border();
        var key = new ApiKeyBox(model);
        Border code = null!, api = null!;
        var trouble = Parts.Note("");
        trouble.Foreground = Theme.Now.Trouble;
        trouble.Visibility = Visibility.Collapsed;
        void Fill()
        {
            (code.Visibility, api.Visibility) = model.ThroughApi ? (Visibility.Collapsed, Visibility.Visible) : (Visibility.Visible, Visibility.Collapsed);
            if (model.ThroughApi) key.Fill();
            else claude.Child = Parts.Marked(ClaudeWords(model.Claude), model.Claude.State switch { BrainState.Ready => model.Claude.Message.Length == 0, BrainState.Starting => null, _ => false });
        }
        var way = Parts.Segments("Think with", [new("claude-code", "Claude Code"), new("api", "An API key")], model.ThroughApi ? "api" : "claude-code", id => { model.ThinkThroughApi(id == "api"); Fill(); });
        code = Parts.Tall("Claude Code", null, claude, Parts.Button("Check again", () => Parts.Run(model.CheckClaudeAsync)));
        api = Parts.Tall("API key", Parts.Note(ApiKeyBox.Cost + " You get a key at platform.claude.com. It stays on this PC, locked to your Windows account."), key);
        Fill();
        refresh = Fill;
        CheckBox start = null!;
        bool undo = false, touched = false;
        start = Switch(Now.StartWithWindows, on =>
        {
            if (undo) return;
            touched = true;
            Parts.Run(async () =>
            {
                var problem = await model.StartWithWindowsAsync(on);
                trouble.Text = problem ?? "";
                trouble.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
                if (problem is null) return;
                undo = true; start.IsChecked = !on; undo = false;
            });
        });
        // It may have been switched off in Task Manager, or be gone with an uninstall.
        Parts.Run(async () =>
        {
            if (await model.StartsWithWindowsAsync() is not { } on || touched) return;
            undo = true; start.IsChecked = on; undo = false;
        });
        return Page("This PC", "How Cue behaves on this computer.",
            Parts.Tall("Think with", Parts.Note("Claude Code uses your Claude plan. With an API key you need no plan and pay for each request."), way),
            code,
            api,
            Parts.Heading("Windows"),
            Parts.Row("Start with Windows", trouble, start),
            Parts.Row("Reduced motion", Parts.Note("Nothing glides or fades. Cue also does this when Windows has animations switched off."), Switch(Now.ReducedMotion, on => Change(s => s with { ReducedMotion = on }))),
            Parts.Row("Show Cue's pointer", Parts.Note("Cue works with a blue pointer of its own, and yours stays with you. Switched off, it clicks without showing where."), Switch(Now.CuePointer, on => Change(s => s with { CuePointer = on }))),
            Parts.Row("Logs", Parts.Note("What happened and how long it took. Never your words or what is on your screen."), Parts.Button("Open the folder", model.OpenLogs)));
    }

    internal static string ClaudeWords(BrainHealth h, bool api = false) => h.Message.Length > 0 ? h.Message : h.State switch
    {
        BrainState.Ready when api => "The API key works.",
        BrainState.Starting when api => "Checking the key.",
        BrainState.SignedOut when api => "Cue has no API key yet.",
        BrainState.LimitReached when api => "Your API account takes no more requests right now.",
        not BrainState.Offline when api => "The API does not answer. Try again in a moment.",
        BrainState.Ready => "Claude Code is ready.",
        BrainState.Starting => "Looking for Claude Code.",
        BrainState.NotInstalled => "Claude Code is not installed on this PC yet.",
        BrainState.SignedOut => "Claude Code is installed but not signed in.",
        BrainState.LimitReached => "Your plan's limit is reached" + (h.LimitResets is { } t ? $". It resets at {t.ToLocalTime():t}." : " for now."),
        BrainState.Offline => "This PC is offline. Cue needs the internet to reach Claude.",
        _ => "Claude Code does not answer. Run claude in a terminal to see why.",
    };
}
