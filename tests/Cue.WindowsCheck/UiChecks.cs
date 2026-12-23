using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Cue.App.Ui;
using Cue.Core;

namespace Cue.WindowsCheck;

/// <summary>
/// Draws everything Cue shows into PNG files, and measures the real overlay. Every check runs on a thread with a running
/// Dispatcher (an STA thread). Pictures show the same state over a white and a black desktop, side by side.
/// </summary>
public static class UiChecks
{
    private const string Weather = """
        ## Boston this week
        Mostly dry, with **one wet day**. Take a coat on Thursday.

        | Day | Sky | High | Low | Rain |
        |---|---|--:|--:|--:|
        | Wed | Sunny | 41° | 28° | 0% |
        | Thu | Rain from noon, heavy by the evening | 44° | 35° | 90% |
        | Fri | Clearing | 39° | 27° | 20% |
        | Sat | Sunny and cold | 33° | 19° | 0% |

        Source: [Open-Meteo](https://open-meteo.com/)
        """;
    private const string Essay = """
        # Moving the thesis to LaTeX
        You can keep writing in Word until the last chapter. The move itself takes about an hour when you do it *in this order*.

        1. Export the bibliography from Zotero with `Better BibTeX`, so the keys stay the same.
        2. Convert each chapter:
           ```powershell
           pandoc chapter1.docx -o chapter1.tex --extract-media=figures
           ```
        3. Put the chapters in one main file and compile twice.
           - Tables wider than the page need `tabularx`.
           - Figures end up in `figures/media`.

        ### Before you start
        - [x] Accept all tracked changes
        - [ ] Make a copy of the folder
        - [ ] Check that every figure has a caption

        > Your department asks for 1.5 line spacing and 12 point type. The template already has both.

        ---
        More: [Pandoc manual](https://pandoc.org/MANUAL.html), https://www.overleaf.com/learn/latex/Bibliography_management_with_biblatex, ~~the old guide~~ and [a file](file:///C:/Windows/notepad.exe) that must not open.
        """;
    private const string Command = """Get-ChildItem "$env:USERPROFILE\Downloads" -File | Where-Object LastWriteTime -lt (Get-Date).AddDays(-90) | Remove-Item""";
    private const string Message = "Hi Mara, I am running about 20 minutes late. Please start without me, I will read the first section on the train. Alex";
    private const string LongWords = "okay so what I want is to find a laptop for my sister that is good for photo editing and under twelve hundred dollars and it should not weigh more than three pounds and have a really good screen and then open the three best ones next to each other in the browser and also make me a small table in a note so I can send it to her tonight before she goes to bed";

    private static readonly double[] Quiet = [0.02, 0.01, 0.03, 0.02], Talk = [0.62, 0.5, 0.42, 0.7, 0.55, 0.3, 0.2, 0.42, 0.5, 0.26, 0.12, 0.2, 0.3, 0.16, 0.08, 0.1, 0.05];

    private sealed record State(string Name, Show Show, double[]? Voice = null, double Share = 1, double Width = 900, double Height = 420);

    private static readonly State[] States =
    [
        new("listening-empty", new() { Mode = Mode.Listening }, Quiet),
        new("listening", new() { Mode = Mode.Listening, Heard = "open my thesis scene and turn the volume" }, Talk),
        new("listening-long", new() { Mode = Mode.Listening, Heard = LongWords }, Talk),
        new("thinking", new() { Mode = Mode.Thinking, Heard = "what is the weather in Boston this week", Tier = Tier.Quick }),
        new("thinking-deep", new() { Mode = Mode.Thinking, Heard = "compare these two contracts and tell me what changed", Tier = Tier.Deep }),
        new("acting", new() { Mode = Mode.Acting, Heard = "find a jazz playlist and make it quiet", Line = "Opening Spotify" }),
        new("acting-trail", new() { Mode = Mode.Acting, Heard = "find a jazz playlist and make it quiet", Line = "Pressing play", Trail = ["Opened Spotify", "Searched for late night jazz", "Opened the playlist Late Night Jazz", "Set the volume to 25"] }),
        new("acting-scene", new() { Mode = Mode.Acting, Heard = "open my thesis scene", Line = "Setting the stage for Thesis", Progress = 0.6, Trail = ["Opened chapter3.docx", "Opened Zotero"] }),
        new("answer-short", new() { Mode = Mode.Answer, Heard = "how many ounces in a cup", Line = "Eight fluid ounces." }),
        new("answer-ending", new() { Mode = Mode.Answer, Heard = "how many ounces in a cup", Line = "Eight fluid ounces." }, Share: 0.4),
        new("answer-long", new() { Mode = Mode.Answer, Heard = "why is my laptop fan so loud", Line = "Chrome is using most of the processor right now, mainly one tab with a video call. Closing that tab, or the call, should make the fan slow down within a minute." }),
        new("answer-table", new() { Mode = Mode.Answer, Heard = "what is the weather in Boston this week", Line = "Dry except Thursday, when it rains from noon.", Card = Weather }, Height: 640),
        new("answer-card", new() { Mode = Mode.Answer, Heard = "how do I move my thesis to latex", Line = "About an hour, in this order.", Card = Essay }, Height: 860),
        new("answer-card-small-screen", new() { Mode = Mode.Answer, Heard = "how do I move my thesis to latex", Line = "About an hour, in this order.", Card = Essay }, Width: 640, Height: 440),
        new("asking-command", new() { Mode = Mode.Asking, Heard = "clean up my downloads", Line = "Delete the files in Downloads that are older than 90 days?", Detail = Command, YesNo = true }, Share: 0.7),
        new("asking-message", new() { Mode = Mode.Asking, Heard = "tell Mara I am late", Line = "Send this message to Mara?", Detail = Message, YesNo = true }),
        new("asking-short", new() { Mode = Mode.Asking, Line = "Empty the recycle bin?", YesNo = true }),
        new("asking-hidden-characters", new() { Mode = Mode.Asking, Line = "Open this address?", Detail = "https://exam\u200Bple.com/\u202Egnp.exe", YesNo = true }),
        new("error", new() { Mode = Mode.Error, Heard = "open my thesis scene", Line = "Claude Code is signed out. Open a terminal, run claude, and sign in." }),
    ];

    /// <summary>Every state of the overlay, at 100% and 150%.</summary>
    public static Task<(bool Ok, string Note)> StagePictures(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var made = 0;
        foreach (var s in States)
            foreach (var scale in new[] { 1.0, 1.5 })
            {
                Pair(System.IO.Path.Combine(outDir, $"stage-{s.Name}-{scale * 100:0}.png"), s.Width, s.Height, scale, () =>
                {
                    var view = Fresh(s.Width, s.Height);
                    view.Share = s.Show.Progress ?? s.Share;
                    view.Enter(StageActs.For(s.Show, view, null), StageActs.Light(s.Show));
                    return (view, () => view.Settle(1.35, s.Voice));
                });
                made++;
            }
        return Task.FromResult((true, $"{made} pictures"));
    }

    /// <summary>The typed box, a question with a typed answer, and toasts with and without the stage.</summary>
    public static Task<(bool Ok, string Note)> TypingAndToastPictures(string outDir)
    {
        Directory.CreateDirectory(outDir);
        foreach (var scale in new[] { 1.0, 1.5 })
        {
            void One(string name, Action<StageView> fill, double height = 420) => Pair(System.IO.Path.Combine(outDir, $"stage-{name}-{scale * 100:0}.png"), 900, height, scale, () =>
            {
                var view = Fresh(900, height);
                fill(view);
                return (view, () => view.Settle(1.35));
            });
            static TypeAct Box(string question, string text) => new(question, text, ["open my thesis scene"], _ => { }, () => { });
            One("typing-empty", v => v.Enter(Box("", ""), Lamps.Waiting));
            One("typing", v => v.Enter(Box("", "find the pdf my landlord sent in March and open it next to the lease"), Lamps.Waiting));
            One("asking-words", v => v.Enter(Box("Which Sam do you mean, Sam Ortiz or Sam Lindqvist?", ""), Lamps.Waiting));
            One("toast", v => v.Say("Pasta", "Your 10 minute timer is done.", () => { }));
            One("toast-over-stage", v =>
            {
                v.Enter(new DoingAct(new() { Mode = Mode.Acting, Heard = "open my thesis scene", Line = "Opening chapter3.docx" }), Lamps.Chase);
                v.Say("Call mom", "You asked me to remind you at 17:30. This is a longer reminder, to see how two or three lines of text sit in the small panel above the stage.", () => { });
            });
        }
        return Task.FromResult((true, "10 pictures"));
    }

    /// <summary>The words of the title card over the dark, for short, long and very long names, with and without a colour.</summary>
    public static Task<(bool Ok, string Note)> TitlePictures(string outDir)
    {
        Directory.CreateDirectory(outDir);
        (string Name, TitleCard Card, double W, double H)[] cards =
        [
            ("thesis", new("Thesis", "You were rewriting the second paragraph of chapter 3.", ""), 1536, 960),
            ("shopping", new("Laptop shopping", "", "#7FB7FF"), 1536, 960),
            ("long", new("Quarterly planning with the Berlin and Boston teams", "Three open questions on the budget sheet, and Mara still has to send the numbers for the second half of the year.", "#0B3D2E"), 1024, 768),
        ];
        foreach (var (name, card, w, h) in cards)
            Pair(System.IO.Path.Combine(outDir, $"title-{name}.png"), w, h, 1, () =>
            {
                var view = new TitleView { Width = Math.Min(w, 1640), Height = 520, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, (h - 520) * 0.42, 0, 0) };
                view.Fill(card, w);
                var house = new Grid { Width = w, Height = h };
                house.Children.Add(new Rectangle { Fill = Palette.Stage.Blackout, Opacity = 208 / 255.0 });
                house.Children.Add(view);
                return (house, () => view.Light(1, 0, true));
            });
        return Task.FromResult((true, $"{cards.Length} pictures"));
    }

    // ---- the real overlay ----

    /// <summary>
    /// The real window on the real screen: how long from Render to the first frame, and a picture of the screen for each
    /// state while it moves. HideFromCapture is off here, or the pictures would not show it.
    /// </summary>
    public static async Task<(bool Ok, string Note)> LiveStage(string outDir)
    {
        Directory.CreateDirectory(outDir);
        Stage.HideFromCapture = false;
        using var stage = new Stage(Dispatcher.CurrentDispatcher, () => new Settings { Sounds = false });
        await Task.Delay(1500);                      // the rehearsal

        var first = new List<double>();
        for (var i = 0; i < 5; i++)
        {
            first.Add(await FirstFrame(() => stage.Render(new() { Mode = Mode.Listening })));
            await Task.Delay(150);
            stage.Render(new());
            await Task.Delay(500);
            if (stage.Visible) return (false, "the stage did not go dark after Hidden");
        }

        using var talk = new Timer(_ => stage.Level(0.25 + 0.5 * Math.Abs(Math.Sin(Environment.TickCount64 / 130.0))), null, 0, 33);
        var n = 0;
        async Task Shot(Show show, int wait = 450) { stage.Render(show); await Task.Delay(wait); Screen(System.IO.Path.Combine(outDir, $"live-{++n:00}-{show.Mode.ToString().ToLowerInvariant()}.png")); }
        await Shot(new() { Mode = Mode.Listening });
        await Shot(new() { Mode = Mode.Listening, Heard = "what is the weather in" });
        await Shot(new() { Mode = Mode.Listening, Heard = LongWords });
        talk.Change(Timeout.Infinite, Timeout.Infinite);
        await Shot(new() { Mode = Mode.Thinking, Heard = "what is the weather in Boston this week" });
        await Shot(new() { Mode = Mode.Acting, Heard = "what is the weather in Boston this week", Line = "Looking up the weather" }, 60);     // in the middle of the change
        await Shot(new() { Mode = Mode.Acting, Heard = "what is the weather in Boston this week", Line = "Looking up the weather", Progress = 0.4, Trail = ["Asked Open-Meteo"] });
        await Shot(States.First(s => s.Name == "answer-table").Show, 900);
        stage.Toast("Pasta", "Your 10 minute timer is done.");
        await Task.Delay(500);
        Screen(System.IO.Path.Combine(outDir, $"live-{++n:00}-toast.png"));
        stage.Render(new());
        await Task.Delay(500);

        stage.Title(new("Thesis", "You were rewriting the second paragraph of chapter 3.", ""));
        foreach (var wait in new[] { 120, 500, 750, 200, 200 })
        {
            await Task.Delay(wait);
            Screen(System.IO.Path.Combine(outDir, $"live-{++n:00}-title.png"));
        }
        await Task.Delay(1200);
        var worst = first.Max();
        return (worst < 50, $"first frame after Render: {string.Join(", ", first.Select(f => f.ToString("0")))} ms (limit 50); {n} screen pictures");
    }

    /// <summary>Questions end the right way: the buttons, being stopped, a second question waiting, Hidden, and time of the typed one.</summary>
    public static async Task<(bool Ok, string Note)> Questions(string outDir)
    {
        Directory.CreateDirectory(outDir);
        Stage.HideFromCapture = false;
        using var stage = new Stage(Dispatcher.CurrentDispatcher, () => new Settings { Sounds = false });
        await Task.Delay(1200);
        var wrong = new List<string>();

        stage.Render(new() { Mode = Mode.Acting, Heard = "clean up my downloads", Line = "Looking at Downloads" });
        await Task.Delay(200);
        var yes = stage.ConfirmAsync("Delete the files in Downloads that are older than 90 days?", Command, default);
        await Task.Delay(500);
        Screen(System.IO.Path.Combine(outDir, "live-asking.png"));
        stage.Render(new() { Mode = Mode.Acting, Line = "Something else" });        // must not push the question away
        await Task.Delay(150);
        if (yes.IsCompleted) wrong.Add("a Render ended the question");
        Press(stage, "Yes");
        if (!await yes.WaitAsync(TimeSpan.FromSeconds(2))) wrong.Add("the Yes button did not say yes");

        var no = stage.ConfirmAsync("Empty the recycle bin?", null, default);
        await Task.Delay(300);
        Press(stage, "No");
        if (await no.WaitAsync(TimeSpan.FromSeconds(2))) wrong.Add("the No button said yes");

        using var stop = new CancellationTokenSource();
        var stopped = stage.ConfirmAsync("Send it?", Message, stop.Token);
        var waiting = stage.ConfirmAsync("And this one?", null, default);
        await Task.Delay(300);
        stop.Cancel();
        if (await stopped.WaitAsync(TimeSpan.FromSeconds(2))) wrong.Add("a stopped question said yes");
        await Task.Delay(300);
        if (waiting.IsCompleted) wrong.Add("the second question did not wait for its answer");
        stage.Render(new());                                                         // the request was stopped
        if (await waiting.WaitAsync(TimeSpan.FromSeconds(2))) wrong.Add("Hidden said yes");

        var words = stage.AskAsync("Which Sam do you mean?", default);
        await Task.Delay(500);
        Screen(System.IO.Path.Combine(outDir, "live-asking-words.png"));
        Type(stage, "Sam Ortiz");
        if (await words.WaitAsync(TimeSpan.FromSeconds(2)) != "Sam Ortiz") wrong.Add("the typed answer did not arrive");

        if (AnswerKeys.Means(200, 9999, false, false)) wrong.Add("an Enter right after the question counts");
        if (AnswerKeys.Means(2000, 300, false, false)) wrong.Add("an Enter while typing counts");
        if (!AnswerKeys.Means(2000, 9999, false, false)) wrong.Add("a plain Enter does not count");
        stage.Render(new());
        await Task.Delay(300);
        return (wrong.Count == 0, wrong.Count == 0 ? "yes, no, stopped, waiting, hidden and typed all end right" : string.Join("; ", wrong));
    }

    /// <summary>The typed box opens with the focus, keeps an unsent line, sends, remembers, and gives the focus back.</summary>
    public static async Task<(bool Ok, string Note)> TypedBox(string outDir)
    {
        Directory.CreateDirectory(outDir);
        Stage.HideFromCapture = false;
        var other = new Window { Width = 500, Height = 300, Left = 100, Top = 100, Title = "The app below", Content = new TextBox { Text = "The app below" } };
        other.Show();
        other.Activate();
        await Task.Delay(400);
        using var stage = new Stage(Dispatcher.CurrentDispatcher, () => new Settings { Sounds = false });
        await Task.Delay(1200);
        var wrong = new List<string>();
        var sent = new List<string>();
        var frontWhenSent = false;
        stage.Submitted += t => { sent.Add(t); frontWhenSent = other.IsActive; };

        stage.OpenTypeBox();
        await Task.Delay(500);
        var focus = Acting(stage) is TypeAct { Box.IsKeyboardFocused: true };
        Screen(System.IO.Path.Combine(outDir, "live-typing.png"));
        ((TypeAct)Acting(stage)!).Box.Text = "half a thought";
        stage.ToggleTypeBox();
        await Task.Delay(400);
        if (stage.Visible) wrong.Add("the box did not close");
        stage.OpenTypeBox();
        await Task.Delay(400);
        if ((Acting(stage) as TypeAct)?.Box.Text != "half a thought") wrong.Add("the unsent line was lost");
        Type(stage, "volume 40");
        await Task.Delay(500);
        if (sent is not ["volume 40"]) wrong.Add("Submitted came " + sent.Count + " times");
        if (Acting(stage) is not WordsAct) wrong.Add("the stage does not think about the typed line");
        stage.Render(new());
        await Task.Delay(400);
        stage.OpenTypeBox();
        await Task.Delay(400);
        if (Acting(stage) is TypeAct again)
        {
            Key(again.Box, System.Windows.Input.Key.Up);
            if (again.Box.Text != "volume 40") wrong.Add("the up arrow did not bring back the last line");
            Key(again.Box, System.Windows.Input.Key.Escape);
        }
        else wrong.Add("the box did not open again");
        await Task.Delay(400);
        if (stage.Visible) wrong.Add("Esc did not close the box");
        if (!focus) wrong.Add("the box had no focus");
        if (!frontWhenSent) wrong.Add("the app below was not in front again when the line was sent");
        other.Close();
        return (wrong.Count == 0, wrong.Count == 0 ? "opens focused, keeps, sends, recalls, closes, gives the focus back" : string.Join("; ", wrong));
    }

    private static Act? Acting(Stage stage) => stage.View.Act;

    private static void Press(Stage stage, string name)
    {
        var button = Inside<Button>(stage.View).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == name);
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    private static void Type(Stage stage, string text)
    {
        var box = ((TypeAct)Acting(stage)!).Box;
        box.Text = text;
        Key(box, System.Windows.Input.Key.Enter);
    }

    private static void Key(UIElement to, System.Windows.Input.Key key) =>
        to.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(to)!, 0, key) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });

    private static IEnumerable<T> Inside<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var deeper in Inside<T>(child)) yield return deeper;
        }
    }

    /// <summary>Milliseconds from the call until WPF has built the first frame that shows something.</summary>
    private static async Task<double> FirstFrame(Action show)
    {
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var clock = Stopwatch.StartNew();
        var done = new TaskCompletionSource<double>();
        void Frame(object? s, EventArgs e)
        {
            if (!PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>().Any(h => h.RootVisual is StageWindow { IsVisible: true })) return;
            CompositionTarget.Rendering -= Frame;
            // Rendering comes before layout and drawing of the frame; Loaded priority comes right after them.
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Loaded, () => done.TrySetResult(clock.Elapsed.TotalMilliseconds));
        }
        CompositionTarget.Rendering += Frame;
        show();
        return await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>The primary screen as it is now.</summary>
    private static void Screen(string path)
    {
        var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        using var image = new System.Drawing.Bitmap(b.Width, b.Height);
        using (var g = System.Drawing.Graphics.FromImage(image)) g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size);
        image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    private static StageView Fresh(double width, double height) => new() { Width = width, Height = height };

    // ---- drawing ----

    /// <summary>The same thing over a white and a black desktop, next to each other.</summary>
    private static void Pair(string path, double width, double height, double scale, Func<(FrameworkElement What, Action Ready)> make)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var ready = new List<Action>();
        foreach (var dark in new[] { false, true })
        {
            var (what, then) = make();
            ready.Add(then);
            var cell = new Grid { Width = width, Height = height, ClipToBounds = true };
            cell.Children.Add(Desktop(width, height, dark));
            cell.Children.Add(what);
            row.Children.Add(cell);
        }
        Draw(path, row, width * 2, height, scale, () => ready.ForEach(r => r()));
    }

    private static void Draw(string path, FrameworkElement what, double width, double height, double scale, Action? ready = null)
    {
        void Lay() { what.Measure(new(width, height)); what.Arrange(new(0, 0, width, height)); what.UpdateLayout(); }
        Lay();
        ready?.Invoke();
        Lay();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(what);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        png.Save(file);
    }

    /// <summary>Something like a document (white) or a code editor (black) to stand behind.</summary>
    private static Canvas Desktop(double width, double height, bool dark)
    {
        var c = new Canvas { Width = width, Height = height, Background = dark ? Brushes.Black : Brushes.White };
        var ink = new SolidColorBrush(dark ? Color.FromRgb(0x3A, 0x3A, 0x3A) : Color.FromRgb(0xC9, 0xCC, 0xD1));
        for (var y = 20; y < height; y += 22)
        {
            var bar = new Rectangle { Width = width * (0.35 + 0.5 * Math.Abs(Math.Sin(y * 0.7))), Height = 8, Fill = ink };
            Canvas.SetLeft(bar, 30); Canvas.SetTop(bar, y);
            c.Children.Add(bar);
        }
        return c;
    }
}
