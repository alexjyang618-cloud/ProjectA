using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Cue.App.Screen;
using Cue.App.Ui;
using Cue.Core;
using Cue.Core.Look;
using ScreenPrint = Cue.Core.Sight.ScreenPrint;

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


    private sealed record State(string Name, Show Show, double Level = 0, double? Share = null, double Width = 640, double Height = 420, string Hint = "", string? Said = null);

    private static readonly State[] States =
    [
        new("listening-empty", new() { Mode = Mode.Listening }, 0.05),
        new("listening-first-time", new() { Mode = Mode.Listening }, 0.05, Hint: "Let go when you are done. After a tap, just stop talking."),
        new("listening", new() { Mode = Mode.Listening, Heard = "open my thesis scene and turn the volume" }, 0.6),
        new("listening-long", new() { Mode = Mode.Listening, Heard = LongWords }, 0.6),
        new("thinking", new() { Mode = Mode.Thinking, Heard = "what is the weather in Boston this week", Tier = Tier.Quick }),
        new("thinking-deep", new() { Mode = Mode.Thinking, Heard = "compare these two contracts and tell me what changed", Tier = Tier.Deep }),
        new("acting", new() { Mode = Mode.Acting, Heard = "find a jazz playlist and make it quiet", Line = "Opening Spotify", Doing = Doing.Working }),
        new("clicking", new() { Mode = Mode.Acting, Line = "Clicking \u201CReply\u201D", Doing = Doing.Clicking }),
        new("typing-into", new() { Mode = Mode.Acting, Line = "Typing into \u201CMessage\u201D", Doing = Doing.Typing }),
        new("reading", new() { Mode = Mode.Thinking, Line = "Reading the screen", Doing = Doing.Reading }),
        new("searching", new() { Mode = Mode.Thinking, Line = "Searching the web", Doing = Doing.Searching }),
        new("command", new() { Mode = Mode.Acting, Line = "Running a command", Doing = Doing.Command }),
        new("slow", new() { Mode = Mode.Thinking, Line = "Claude is slow to answer. Still waiting", Doing = Doing.Slow }),
        new("showing", new() { Mode = Mode.Acting, Line = "Your turn", Doing = Doing.Showing, Yours = true }),
        new("long-step", new() { Mode = Mode.Acting, Line = "Clicking \u201CAccept the invitation and add it to your calendar\u201D in the window", Doing = Doing.Clicking }),
        new("acting-trail", new() { Mode = Mode.Acting, Heard = "find a jazz playlist and make it quiet", Line = "Pressing play", Trail = ["Opened Spotify", "Searched for late night jazz", "Opened the playlist Late Night Jazz", "Set the volume to 25"] }),
        new("acting-scene", new() { Mode = Mode.Acting, Heard = "open my thesis scene", Line = "Setting the stage for Thesis", Progress = 0.6, Trail = ["Opened chapter3.docx", "Opened Zotero"], Doing = Doing.Scene }),
        new("answer-short", new() { Mode = Mode.Answer, Heard = "how many ounces in a cup", Line = "Eight fluid ounces." }, Share: 1),
        new("answer-ending", new() { Mode = Mode.Answer, Heard = "how many ounces in a cup", Line = "Eight fluid ounces." }, Share: 0.4),
        new("answer-open", new() { Mode = Mode.Answer, Heard = "how many ounces in a cup", Line = "Eight fluid ounces.", Open = true }, Share: 0.8),
        new("answer-long-open", new() { Mode = Mode.Answer, Heard = "why is my laptop fan so loud", Line = "Chrome is using most of the processor right now, mainly one tab with a video call. Closing that tab, or the call, should make the fan slow down within a minute.", Open = true }, Share: 0.8),
        new("answer-table-open", new() { Mode = Mode.Answer, Heard = "what is the weather in Boston this week", Line = "Dry except Thursday, when it rains from noon.", Card = Weather, Open = true }, Height: 680, Share: 0.8),
        new("answer-long", new() { Mode = Mode.Answer, Heard = "why is my laptop fan so loud", Line = "Chrome is using most of the processor right now, mainly one tab with a video call. Closing that tab, or the call, should make the fan slow down within a minute." }),
        new("answer-table", new() { Mode = Mode.Answer, Heard = "what is the weather in Boston this week", Line = "Dry except Thursday, when it rains from noon.", Card = Weather }, Height: 640),
        new("answer-card", new() { Mode = Mode.Answer, Heard = "how do I move my thesis to latex", Line = "About an hour, in this order.", Card = Essay }, Height: 860),
        new("answer-card-small-screen", new() { Mode = Mode.Answer, Heard = "how do I move my thesis to latex", Line = "About an hour, in this order.", Card = Essay }, Width: 640, Height: 440),
        new("asking-command", new() { Mode = Mode.Asking, Heard = "clean up my downloads", Line = "Delete the files in Downloads that are older than 90 days?", Detail = Command, YesNo = true }, Share: 0.7),
        new("asking-message", new() { Mode = Mode.Asking, Heard = "tell Mara I am late", Line = "Send this message to Mara?", Detail = Message, YesNo = true }),
        new("asking-voice", new() { Mode = Mode.Asking, Heard = "tell Mara I am late", Line = "Send this message to Mara?", Detail = Message, YesNo = true }, 0.6, Said: "yes send"),
        new("asking-short", new() { Mode = Mode.Asking, Line = "Empty the recycle bin?", YesNo = true }),
        new("asking-hidden-characters", new() { Mode = Mode.Asking, Line = "Open this address?", Detail = "https://exam\u200Bple.com/\u202Egnp.exe", YesNo = true }),
        new("asking-long-small-screen", new() { Mode = Mode.Asking, Heard = "clean up my photos", Line = "Run this script?", Detail = string.Join('\n', Enumerable.Range(1, 40).Select(i => $"Move-Item \"D:\\Photos\\IMG_{i:0000}.jpg\" \"D:\\Photos\\2025\\\"")), YesNo = true }, Width: 640, Height: 440),
        new("error", new() { Mode = Mode.Error, Heard = "open my thesis scene", Line = "Claude Code is signed out. Open a terminal, run claude, and sign in." }),
        new("error-long", new() { Mode = Mode.Error, Heard = "what is on my calendar", Line = "Claude Code is not installed. Open PowerShell, run \"irm https://claude.ai/install.ps1 | iex\", sign in, and try again." }),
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
                    Fill(view, s);
                    return (view, () => view.Settle(1.35, s.Level, scale));
                });
                made++;
            }
        return Task.FromResult((true, $"{made} pictures"));
    }

    private static void Fill(StageView view, State s)
    {
        view.Share = s.Show.Progress ?? s.Share;
        view.Enter(StageActs.For(s.Show, view, null, s.Hint), StageActs.Look(s.Show), s.Show.Mode is Mode.Error);
        if (s.Name == "acting-trail") { view.Act!.Near(true); view.Renew(); }
        if (s.Said is not null) { view.Act!.Hear(s.Said); view.Shine(OrbLook.Listening); }
    }

    /// <summary>The states that differ most, with Windows in dark mode.</summary>
    public static Task<(bool Ok, string Note)> DarkPictures(string outDir)
    {
        Directory.CreateDirectory(outDir);
        string[] names = ["listening", "thinking", "acting-trail", "acting-scene", "answer-short", "answer-ending", "answer-long", "answer-card", "answer-table", "asking-command", "asking-message", "error"];
        try
        {
            Theme.Forced = Palette.Night;
            foreach (var s in States.Where(s => names.Contains(s.Name)))
                Pair(System.IO.Path.Combine(outDir, $"dark-{s.Name}.png"), s.Width, s.Height, 1, () =>
                {
                    var view = Fresh(s.Width, s.Height);
                    Fill(view, s);
                    return (view, () => view.Settle(1.35, s.Level));
                });
        }
        finally { Theme.Forced = null; }
        return Task.FromResult((true, $"{names.Length} pictures"));
    }

    /// <summary>
    /// Every text on the glass can be read (4.5 to 1), whatever is behind it: over black, white, a document, code, a photo and strong colours, light and
    /// dark, each act with its real ground under each of its words. And reckoned for every colour there is, as Windows blends it.
    /// </summary>
    public static Task<(bool Ok, string Note)> GlassCanBeRead(string outDir)
    {
        var wrong = new List<string>();
        var least = new Dictionary<string, (double Ratio, string Where)>();
        const double enough = 4.5, width = 640;
        static IEnumerable<Color> Inks(TextBlock t) =>
            new[] { t.Foreground }.Concat(t.Inlines.OfType<System.Windows.Documents.Inline>().Select(i => i.Foreground)).OfType<SolidColorBrush>().Select(b => b.Color).Distinct();
        string[] grounds = ["black", "white", "paper", "code", "photo", "#FF0000", "#00FF00", "#0000FF", "#FFFF00", "#FF00FF", "#7F7F7F"];
        string[] acts = ["listening-empty", "thinking-deep", "acting-trail", "answer-short", "answer-open", "answer-long-open", "answer-table", "answer-card", "asking-command", "asking-message", "error"];
        try
        {
            foreach (var palette in new[] { Palette.Light, Palette.Night })
            {
                Theme.Forced = palette;
                foreach (var ground in grounds)
                {
                    var worst = (Ratio: 99.0, Where: "");
                    foreach (var s in States.Where(s => acts.Contains(s.Name)))
                    {
                        var view = Fresh(width, s.Height);
                        var cell = new Grid { Width = width, Height = s.Height, ClipToBounds = true, Children = { Desktop(width, s.Height, ground), view } };
                        Shot(cell, width, s.Height, 1);
                        Fill(view, s);
                        view.Show(Frost.Of(Shot(Desktop(width, s.Height, ground), width, s.Height, 1), 1), new(0, 0, width, s.Height));
                        view.Settle(1.35, s.Level);
                        Shot(cell, width, s.Height, 1);
                        var texts = Inside<TextBlock>(view).Where(t => t.IsVisible || t.ActualWidth > 0).Where(t => t.Text.Length + t.Inlines.Count > 0 && t.ActualWidth > 2 && t.Visibility == Visibility.Visible && t.Opacity > 0.9)
                            .Select(t => (Text: t, Box: t.TransformToAncestor(view).TransformBounds(new(0, 0, t.ActualWidth, t.ActualHeight)))).ToList();
                        foreach (var (t, _) in texts) t.Opacity = 0;
                        var bare = Shot(cell, width, s.Height, 1);
                        var px = new byte[bare.PixelWidth * bare.PixelHeight * 4];
                        bare.CopyPixels(px, bare.PixelWidth * 4, 0);
                        foreach (var (t, box) in texts)
                            foreach (var ink in Inks(t))
                                for (var y = Math.Max(0, (int)box.Top + 2); y < Math.Min(bare.PixelHeight, (int)box.Bottom - 2); y += 2)
                                    for (var x = Math.Max(0, (int)box.Left); x < Math.Min(bare.PixelWidth, (int)box.Right); x += 3)
                                    {
                                        var at = (y * bare.PixelWidth + x) * 4;
                                        var ratio = GlassTone.Contrast((ink.R / 255.0, ink.G / 255.0, ink.B / 255.0), (px[at + 2] / 255.0, px[at + 1] / 255.0, px[at] / 255.0));
                                        if (ratio < worst.Ratio) worst = (ratio, $"\"{(t.Text.Length > 24 ? t.Text[..24] : t.Text)}\" in {s.Name}");
                                    }
                    }
                    least[(palette.Dark ? "dark" : "light") + " over " + ground] = worst;
                    if (worst.Ratio < enough) wrong.Add($"{worst.Ratio:0.0} to 1 for {worst.Where} over {ground}, {(palette.Dark ? "dark" : "light")}");
                }
            }
        }
        finally { Theme.Forced = null; }

        // Every colour behind it, in steps of a sixteenth, as Windows' own glass is toned and the tint covers it.
        var all = new List<string>();
        foreach (var palette in new[] { Palette.Light.OnGlass, Palette.Night.OnGlass })
        {
            static uint Bits(Color c) => (uint)(c.A << 24 | c.R << 16 | c.G << 8 | c.B);
            var worst = 99.0;
            for (var n = 0; n < 17 * 17 * 17; n++)
            {
                var behind = GlassTone.Of(n % 17 / 16.0, n / 17 % 17 / 16.0, n / 289 / 16.0, palette.Dark);
                var pane = GlassTone.Over(Bits(palette.Glass), behind);
                foreach (var under in new[] { pane, GlassTone.Over(Bits(palette.Field.Color), pane) })
                    foreach (var ink in new[] { palette.Ink, palette.Soft, palette.Link })
                        worst = Math.Min(worst, GlassTone.Contrast((ink.Color.R / 255.0, ink.Color.G / 255.0, ink.Color.B / 255.0), under));
            }
            all.Add($"{(palette.Dark ? "dark" : "light")} {worst:0.0}");
            if (worst < enough) wrong.Add($"over some colour only {worst:0.00} to 1 ({(palette.Dark ? "dark" : "light")})");
        }
        var said = "the least contrast: " + string.Join(", ", least.Select(l => $"{l.Key} {l.Value.Ratio:0.0}")) + "; over any colour at all: " + string.Join(", ", all);
        return Task.FromResult((wrong.Count == 0, wrong.Count == 0 ? said : string.Join("; ", wrong) + ". " + said));
    }

    /// <summary>
    /// High contrast: the same states with colours a high contrast theme of Windows uses, and once with whatever Windows
    /// says now. Nothing may depend on a colour of Cue's own.
    /// </summary>
    public static async Task<(bool Ok, string Note)> HighContrastPictures(string outDir)
    {
        Directory.CreateDirectory(outDir);
        static SolidColorBrush B(byte r, byte g, byte b) => Palette.Solid(Color.FromRgb(r, g, b));
        var (black, white, yellow, blue) = (B(0, 0, 0), B(255, 255, 255), B(255, 255, 0), B(0x1A, 0xEB, 0xFF));
        var night = Palette.Contrast(black.Color, white.Color, blue.Color, black.Color, yellow.Color);
        try
        {
            foreach (var (name, palette) in new[] { ("dark", night), ("windows", Palette.FromWindows()) })
            {
                Theme.Forced = palette;
                foreach (var state in new[] { "listening", "acting-trail", "answer-table", "asking-command", "error" })
                {
                    var s = States.First(x => x.Name == state);
                    Pair(System.IO.Path.Combine(outDir, $"contrast-{name}-{state}.png"), s.Width, s.Height, 1, () =>
                    {
                        var view = Fresh(s.Width, s.Height);
                        Fill(view, s);
                        return (view, () => view.Settle(1.35, s.Level));
                    });
                }
            }
            Theme.Forced = night;
            var window = new SettingsWindow(new PretendSettings());
            window.Show();
            foreach (var i in new[] { 0, 3 }) { window.Go(i); await Task.Delay(300); Window(System.IO.Path.Combine(outDir, $"contrast-settings-{i + 1}.png"), window, 1); }
            window.Close();
        }
        finally { Theme.Forced = null; }
        return (true, "12 pictures");
    }

    /// <summary>With reduced motion a new state is complete in its first frame, and nothing keeps drawing frames.</summary>
    public static async Task<(bool Ok, string Note)> ReducedMotion(string outDir)
    {
        using var stage = new Stage(Dispatcher.CurrentDispatcher, () => new Settings { Sounds = false, ReducedMotion = true });
        await Task.Delay(1200);
        await FirstFrame(() => stage.Render(new() { Mode = Mode.Acting, Line = "Opening Spotify", Trail = ["One", "Two", "Three"] }));
        var early = stage.View.Panel;
        await Task.Delay(400);
        var late = stage.View.Panel;
        var frames = 0;
        void Count(object? s, EventArgs e) => frames++;
        // Subscribing makes WPF draw frames itself, so what is counted is whether the picture still changes.
        var before = stage.View.Panel;
        CompositionTarget.Rendering += Count;
        await Task.Delay(300);
        CompositionTarget.Rendering -= Count;
        stage.Render(new());
        await Task.Delay(120);
        var gone = !stage.Visible && stage.View.Dark;
        return (early == late && before == late && gone, $"first frame {early.Height:0}, later {late.Height:0} high; gone at once: {gone}");
    }

    /// <summary>The typed box, a question with a typed answer, and toasts with and without the stage.</summary>
    public static Task<(bool Ok, string Note)> TypingAndToastPictures(string outDir)
    {
        Directory.CreateDirectory(outDir);
        foreach (var scale in new[] { 1.0, 1.5 })
        {
            void One(string name, Action<StageView> fill, double height = 300) => Pair(System.IO.Path.Combine(outDir, $"stage-{name}-{scale * 100:0}.png"), 640, height, scale, () =>
            {
                var view = Fresh(640, height);
                fill(view);
                return (view, () => view.Settle(1.35, 0, scale));
            });
            static TypeAct Box(string question, string text) => new(question, text, new(["open my thesis scene"]), _ => { }, () => { });
            One("typing-empty", v => v.Enter(Box("", ""), OrbLook.Rest));
            One("typing", v => v.Enter(Box("", "find the pdf my landlord sent in March and open it next to the lease"), OrbLook.Rest));
            One("asking-words", v => v.Enter(Box("Which Sam do you mean, Sam Ortiz or Sam Lindqvist?", ""), OrbLook.Waiting));
            One("toast", v => v.Say("Pasta", "Your 10 minute timer is done.", () => { }));
            One("ringing", v => v.Say("Timers", "Pasta, at 5:30 PM\n10 minute timer, at 5:31 PM", () => { }, [("Stop", true, () => { }), ("Snooze 5 minutes", false, () => { })]));
            One("toast-over-stage", v =>
            {
                v.Enter(StageActs.For(new() { Mode = Mode.Acting, Line = "Opening chapter3.docx" }, v, null), OrbLook.Scene);
                v.Say("Call mom", "You asked me to remind you at 17:30. This is a longer reminder, to see how two or three lines of text sit in the small panel above the stage.", () => { });
            });
        }
        return Task.FromResult((true, "12 pictures"));
    }

    /// <summary>What rings stays, comes back after another message, tells which button was pressed, and goes when it is told to. Nothing sounds.</summary>
    public static async Task<(bool Ok, string Note)> WhatRingsStays(string outDir)
    {
        Stage.HideFromCapture = false;
        var wrong = new List<string>();
        var pressed = new List<bool>();
        using var stage = new Stage(Dispatcher.CurrentDispatcher, () => new Settings { Sounds = false });
        stage.RingAnswered += pressed.Add;
        for (var i = 0; i < 400 && stage.View.Act is null; i++) await Task.Delay(5);
        bool Says(string text) => Inside<TextBlock>(stage.View).Any(t => t.Text == text);
        stage.Ringing(new("Timer", "Pasta"));
        await Task.Delay(700);
        if (!stage.View.NoteUp || !Says("Pasta")) wrong.Add("it did not come");
        stage.Toast("Cue", "Something else.");
        await Task.Delay(700);
        if (!Says("Something else.")) wrong.Add("another message did not come over it");
        for (var i = 0; i < 100 && !Says("Pasta"); i++) await Task.Delay(100);
        if (!stage.View.NoteUp || !Says("Pasta")) wrong.Add("it did not come back after another message");
        foreach (var word in new[] { "Snooze 5 minutes", "Stop" })
            if (Inside<Button>(stage.View).FirstOrDefault(b => System.Windows.Automation.AutomationProperties.GetName(b) == word) is { } b) b.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); else wrong.Add($"there is no button \"{word}\"");
        if (!pressed.SequenceEqual([true, false])) wrong.Add("the buttons said " + string.Join(", ", pressed));
        stage.Ringing(new("Timer", "Pasta. It rang at 5:30 PM.", Quiet: true));
        await Task.Delay(1500);
        if (!stage.View.NoteUp) wrong.Add("it went when it fell silent");
        stage.Ringing(null);
        await Task.Delay(1500);
        if (stage.View.NoteUp || !stage.Asleep) wrong.Add($"it did not go: {stage.Restless}");
        return (wrong.Count == 0, wrong.Count == 0 ? "it stays, comes back and goes" : string.Join("; ", wrong));
    }

    /// <summary>The title card on its veil, light and dark, over a white and a black desktop: short, long and very long names.</summary>
    public static Task<(bool Ok, string Note)> TitlePictures(string outDir)
    {
        Directory.CreateDirectory(outDir);
        (string Name, TitleCard Card, double W, double H)[] cards =
        [
            ("thesis", new("Thesis", "You stopped in chapter 3, halfway through the section on sampling.", ""), 1200, 680),
            ("shopping", new("Laptop shopping", "", "#7FB7FF"), 1536, 960),
            ("long", new("Quarterly planning with the Berlin and Boston teams", "Three open questions on the budget sheet, and Mara still has to send the numbers for the second half of the year.", "#0B3D2E"), 1024, 768),
            ("longest", new("Donaudampfschifffahrtsgesellschaftskapitaenspatent and everything else that has to be renewed before the first of January this year", string.Join(' ', Enumerable.Repeat("You were still reading.", 20)), ""), 1024, 768),
        ];
        var n = 0;
        try
        {
            foreach (var palette in new[] { Palette.Light, Palette.Night })
                foreach (var (name, card, w, h) in cards)
                {
                    Theme.Forced = palette;
                    Pair(System.IO.Path.Combine(outDir, $"title-{name}-{(palette.Dark ? "dark" : "light")}.png"), w, h, 1, () =>
                    {
                        var view = new TitleView { Width = Math.Min(w, 1440), Height = 520, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, (h - 520) * 0.42, 0, 0) };
                        view.Fill(card, w);
                        var (colour, share) = TitleShow.VeilOf(palette);
                        var room = new Grid { Width = w, Height = h };
                        room.Children.Add(new Rectangle { Fill = Palette.Solid(colour), Opacity = share });
                        room.Children.Add(view);
                        return (room, () => view.Show(1, 0));
                    });
                    n++;
                }
        }
        finally { Theme.Forced = null; }
        return Task.FromResult((true, $"{n} pictures"));
    }

    /// <summary>
    /// The real title card over the real screen: it covers the monitor, takes no focus, leaves by itself or at Esc, and
    /// nothing of it is left. A second card in the middle of the first does not let the desktop flash through.
    /// </summary>
    public static async Task<(bool Ok, string Note)> TitleComesAndGoes(string outDir)
    {
        Directory.CreateDirectory(outDir);
        Stage.HideFromCapture = false;
        var wrong = new List<string>();
        var other = new Window { Width = 700, Height = 460, Left = 100, Top = 100, Title = "The app below", Content = new TextBox { Text = "The app below" } };
        other.Show();
        other.Activate();
        await Task.Delay(300);
        using var show = new TitleShow();
        var veil = FindWindowW("CueVeil", null);
        byte Thick() => GetLayeredWindowAttributes(veil, out _, out var alpha, out _) ? alpha : (byte)0;
        var clock = Stopwatch.StartNew();
        var last = 0.0;
        void Frame(object? s, EventArgs e) { var now = clock.Elapsed.TotalSeconds; show.Step(now - last); last = now; }
        void Open(string name, string left, bool calm) { last = clock.Elapsed.TotalSeconds; show.Open(new(name, left, ""), Area.OfFront(), calm); }
        void Gone(string when) { if (show.Playing || IsWindowVisible(veil)) wrong.Add("the title card is still there " + when); }
        CompositionTarget.Rendering += Frame;
        try
        {
            foreach (var calm in new[] { false, true })
            {
                Open("Thesis", "You stopped in chapter 3, halfway through the section on sampling.", calm);
                if (calm && Thick() < 200) wrong.Add("with reduced motion the veil is not there at once");
                await Task.Delay(500);
                Screen(System.IO.Path.Combine(outDir, $"live-title{(calm ? "-calm" : "")}.png"));
                UiNative.GetWindowRect(veil, out var r);
                var whole = Area.OfFront().Whole;
                if (!IsWindowVisible(veil) || Thick() is < 200 or 255 || (r.Left, r.Top, r.Right, r.Bottom) != (whole.Left, whole.Top, whole.Right, whole.Bottom)) wrong.Add($"the veil does not lie over the monitor ({r.Width} x {r.Height}, {Thick()})");
                if (!other.IsActive) wrong.Add("the title card took the focus");
                Open("Laptop shopping", "", calm);
                if (Thick() < 200) wrong.Add("the desktop flashes through between two cards");
                await Task.Delay(700);
                if (!show.Playing) wrong.Add("the second card has not its whole time");
                await Task.Delay(1100);
                Gone("after its time");
                Open("Thesis", "", calm);
                await Task.Delay(300);
                Esc(0);
                await Task.Delay(60);
                Esc(2);
                await Task.Delay(450);
                Gone("after Esc");
                // Shorter than a frame: opening a scene's windows can hold one up for longer than a tap takes.
                Open("Thesis", "", calm);
                await Task.Delay(300);
                Esc(0);
                Thread.Sleep(20);
                Esc(2);
                await Task.Delay(450);
                Gone("after a tap of Esc between two frames");
            }
        }
        finally { CompositionTarget.Rendering -= Frame; other.Close(); }
        return (wrong.Count == 0, wrong.Count == 0 ? "covers the monitor, takes no focus, leaves by itself and at Esc" : string.Join("; ", wrong));

        static void Esc(uint flags) { if (flags == 0) Fence.Keys(); UiNative.SendInput(1, [new() { type = 1, u = new() { ki = new() { wVk = 0x1B, dwFlags = flags } } }], System.Runtime.InteropServices.Marshal.SizeOf<UiNative.INPUT>()); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern nint FindWindowW(string type, string? title);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(nint hwnd, out uint key, out byte alpha, out uint flags);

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

        // As the owner has it, left out of screenshots, the glass gets its picture from another thread. Where Cue has to be seen in pictures, as
        // in the rest of this check, it takes one before it shows, and that costs a frame or two.
        async Task<List<double>?> Firsts(bool hidden)
        {
            Stage.HideFromCapture = hidden;
            var all = new List<double>();
            for (var i = 0; i < 5; i++)
            {
                all.Add(await FirstFrame(() => stage.Render(new() { Mode = Mode.Listening })));
                await Task.Delay(150);
                stage.Render(new());
                await Task.Delay(500);
                if (stage.Visible) return null;
            }
            return all;
        }
        if (await Firsts(true) is not { } first || await Firsts(false) is not { } seen) return (false, "the stage did not go dark after Hidden");

        using var talk = new Timer(_ => stage.Level(0.25 + 0.5 * Math.Abs(Math.Sin(Environment.TickCount64 / 130.0))), null, 0, 33);
        var n = 0;
        async Task Shot(Show show, int wait = 450) { stage.Render(show); await Task.Delay(wait); Screen(System.IO.Path.Combine(outDir, $"live-{++n:00}-{show.Mode.ToString().ToLowerInvariant()}.png")); }
        await Shot(new() { Mode = Mode.Listening });
        await Shot(new() { Mode = Mode.Listening, Heard = "what is the weather in" });
        var cost = new List<string> { await Cost(stage, "listening") };
        var smooth = await Smoothness(stage);
        await Shot(new() { Mode = Mode.Listening, Heard = LongWords });
        talk.Change(Timeout.Infinite, Timeout.Infinite);
        await Shot(new() { Mode = Mode.Thinking, Heard = "what is the weather in Boston this week" });
        cost.Add(await Cost(stage, "thinking"));
        await Shot(new() { Mode = Mode.Acting, Heard = "what is the weather in Boston this week", Line = "Looking up the weather" }, 60);     // in the middle of the change
        await Task.Delay(400);
        cost.Add(await Cost(stage, "acting"));
        await Shot(new() { Mode = Mode.Acting, Heard = "what is the weather in Boston this week", Line = "Looking up the weather", Progress = 0.4, Trail = ["Asked Open-Meteo"] });
        await Shot(States.First(s => s.Name == "answer-table").Show, 900);
        cost.Add(await Cost(stage, "a card"));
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
        for (var i = 0; i < 80 && !stage.Asleep; i++) await Task.Delay(100);           // the toast has its time
        var asleep = stage.Asleep;
        using var me = Process.GetCurrentProcess();
        var before = me.TotalProcessorTime;
        await Task.Delay(1000);
        me.Refresh();
        cost.Add($"darkness: {(me.TotalProcessorTime - before).TotalMilliseconds:0} ms of processor");
        var worst = first.Order().ElementAt(3);      // four of five: once in a while the machine itself stands still
        return (worst < 50 && asleep, $"{(asleep ? "" : "frames or timers go on in the dark; ")}first frame after Render: {string.Join(", ", first.Select(f => f.ToString("0")))} ms (limit 50), {string.Join(", ", seen.Select(f => f.ToString("0")))} ms where it has to be in pictures; {smooth}; a second of {string.Join(", ", cost)}; {n} screen pictures");
    }

    /// <summary>
    /// The orb and the text come down as two things: the orb first, each a little too far and back. They go up with the text
    /// first, and a new request in the middle of that turns them round without a jump.
    /// </summary>
    public static async Task<(bool Ok, string Note)> TheyDropAndGo(string outDir)
    {
        Directory.CreateDirectory(outDir);
        Stage.HideFromCapture = false;
        using var stage = new Stage(Dispatcher.CurrentDispatcher, () => new Settings { Sounds = false });
        await Task.Delay(1500);
        var wrong = new List<string>();
        var seen = new List<(double At, double Orb, double Text)>();
        var clock = Stopwatch.StartNew();
        void Look(object? s, EventArgs e) => seen.Add((clock.Elapsed.TotalMilliseconds, stage.View.OrbTop, stage.View.Panel.Top));
        async Task<List<(double At, double Orb, double Text)>> Watch(Action start, int ms) { seen.Clear(); clock.Restart(); start(); await Task.Delay(ms); return [.. seen]; }
        CompositionTarget.Rendering += Look;
        var down = await Watch(() => stage.Render(new() { Mode = Mode.Listening }), 1000);
        double orbHome = down[^1].Orb, textHome = down[^1].Text;
        double Crosses(List<(double At, double Orb, double Text)> way, Func<(double At, double Orb, double Text), double> of, double home) => way.FirstOrDefault(w => of(w) >= home).At;
        double orbOver = down.Max(d => d.Orb) - orbHome, textOver = down.Max(d => d.Text) - textHome, orbAt = Crosses(down, d => d.Orb, orbHome), textAt = Crosses(down, d => d.Text, textHome);
        if (orbHome != 6 || textHome != 82) wrong.Add($"they came to rest at {orbHome:0.0} and {textHome:0.0}, not at 6 and 82");
        if (orbOver is < 3 or > 10 || textOver is < 3 or > 11) wrong.Add($"they went {orbOver:0.0} and {textOver:0.0} too far");
        if (textAt - orbAt is < 20 or > 200) wrong.Add($"the text came {textAt - orbAt:0} ms after the orb");
        var up = await Watch(() => stage.Render(new()), 800);
        if (stage.View.Up || !stage.View.Dark) wrong.Add("they did not go");
        if (up.Max(d => d.Text) - textHome is < 0.5 or > 9) wrong.Add($"the text dipped {up.Max(d => d.Text) - textHome:0.0} before it went");
        // Round and round, faster than the movement.
        var turns = await Watch(() => _ = Again(), 1900);
        async Task Again() { for (var i = 0; i < 8; i++) { stage.Render(i % 2 == 0 ? new() { Mode = Mode.Listening, Heard = "open" } : new()); await Task.Delay(160); } stage.Render(new() { Mode = Mode.Listening }); }
        CompositionTarget.Rendering -= Look;
        var jump = turns.Zip(turns.Skip(1), (a, b) => Math.Abs(b.Orb - a.Orb) / Math.Max(16, b.At - a.At)).DefaultIfEmpty(0).Max();
        if (jump > 2.5) wrong.Add($"the orb jumped: {jump:0.0} units in a ms");
        if (stage.View.OrbTop != 6 || stage.View.Panel.Top != 82) wrong.Add("after going back and forth they are not in their places");
        stage.Render(new());
        for (var i = 0; i < 30 && !stage.Asleep; i++) await Task.Delay(50);
        if (!stage.Asleep) wrong.Add($"frames go on after they went (dark {stage.View.Dark}, {stage.Restless})");
        return (wrong.Count == 0, wrong.Count == 0 ? $"the orb is there after {orbAt:0} ms and goes {orbOver:0.0} too far, the text after {textAt:0} ms and {textOver:0.0}; gone in 0.4 s" : string.Join("; ", wrong));
    }

    /// <summary>What comes after something else looks as if it had come alone: nothing of the one before is left in its size, its colour or the orb.</summary>
    public static async Task<(bool Ok, string Note)> OneThingAfterAnother(string outDir)
    {
        Directory.CreateDirectory(outDir);
        Stage.HideFromCapture = false;
        var wrong = new List<string>();
        using var stage = new Stage(Dispatcher.CurrentDispatcher, () => new Settings { Sounds = false });
        var view = stage.View;
        // A message in the middle of the rehearsal: nothing of the rehearsal may stay on the screen.
        for (var i = 0; i < 400 && view.Act is null; i++) await Task.Delay(5);
        stage.Toast("Pasta", "Your timer is done.");
        await Task.Delay(700);
        if (view.Up || !view.NoteUp || view.Opacity != 1 || view.Look is not OrbLook.Rest) wrong.Add($"after the rehearsal: text {view.Up}, message {view.NoteUp}, the orb {view.Look}");

        if (Inside<TextBlock>(view).First(t => t.Text == "Your timer is done.").ActualHeight > 20) wrong.Add("a short message is broken into two lines");

        // The owner talks while the message hangs there, and it comes to nothing.
        stage.Render(new() { Mode = Mode.Listening });
        await Task.Delay(500);
        stage.Render(new());
        await Task.Delay(500);
        if (view.Look is not OrbLook.Rest || !view.NoteUp) wrong.Add($"the orb goes on with {view.Look} over a message");

        const string wish = "find the cheapest flight to Lisbon in the second week of March and put it into my calendar";
        stage.Render(new() { Mode = Mode.Thinking, Heard = wish });
        await Task.Delay(500);
        var high = view.Panel.Height;
        stage.Render(new() { Mode = Mode.Acting, Heard = wish, Line = "Opening Spotify", Doing = Doing.Working });
        await Task.Delay(700);
        if (high < 50 || view.Panel.Height != 36) wrong.Add($"the pill was {high:0} high for two lines and is {view.Panel.Height:0} for one");

        // The same error twice, as with a dead microphone.
        for (var i = 0; i < 2; i++) { stage.Render(new() { Mode = Mode.Error, Line = "No microphone is connected." }); await Task.Delay(300); }
        if (!view.Orb.Trouble) wrong.Add("the second time, the error is not red");
        stage.Render(new() { Mode = Mode.Listening });
        await Task.Delay(300);
        if (view.Orb.Trouble) wrong.Add("the orb is still red while it listens");

        // A long thing to approve: the buttons and the hint are whole, and below them is the edge of the card.
        var command = string.Join("\n", Enumerable.Range(1, 60).Select(i => $"Move-Item \"D:\\Photos\\IMG_{i:0000}.jpg\" \"D:\\Photos\\2025\\\""));
        var yes = stage.ConfirmAsync("Run this script?", command, default);
        await Task.Delay(900);
        Screen(System.IO.Path.Combine(outDir, "live-long-question.png"));
        double Foot(FrameworkElement e) => e.TransformToAncestor(view).TransformBounds(new(0, 0, e.ActualWidth, e.ActualHeight)).Bottom;
        var button = Inside<Button>(view).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Yes");
        if (Math.Abs(view.Panel.Bottom - Foot(button) - view.Act!.Pad.Bottom) > 1.5) wrong.Add($"the buttons end {view.Panel.Bottom - Foot(button):0} above the edge of the card, not {view.Act.Pad.Bottom:0}");
        if (!Inside<TextBlock>(view).Any(t => t.Text.StartsWith("Scroll to", StringComparison.Ordinal) && t.IsVisible)) wrong.Add("nothing says that there is more to read");
        Press(stage, "No");
        await yes;

        // A timer rings under a card that is as high as the screen.
        var card = string.Join("\n\n", Enumerable.Range(1, 60).Select(i => $"Paragraph {i} of a long answer that fills the card from top to bottom."));
        stage.Render(new() { Mode = Mode.Answer, Line = "Here is all of it.", Card = card });
        await Task.Delay(700);
        stage.Toast("Call mom", "You asked me to remind you.");
        await Task.Delay(900);
        Screen(System.IO.Path.Combine(outDir, "live-message-under-card.png"));
        if (view.Note.Bottom > view.ActualHeight || view.Note.Top < view.Panel.Bottom) wrong.Add($"the message is at {view.Note.Top:0} to {view.Note.Bottom:0} of {view.ActualHeight:0}, under a card that ends at {view.Panel.Bottom:0}");
        stage.Render(new());
        await Task.Delay(300);
        return (wrong.Count == 0, wrong.Count == 0 ? "sizes, colours and the orb belong to what is there" : string.Join("; ", wrong));
    }

    /// <summary>Under the pointer the pill opens to the steps so far; a click there still belongs to the app below; and the stop button's place is told.</summary>
    public static async Task<(bool Ok, string Note)> StepsUnderThePointer(string outDir)
    {
        Directory.CreateDirectory(outDir);
        Stage.HideFromCapture = false;
        using var stage = new Stage(Dispatcher.CurrentDispatcher, () => new Settings { Sounds = false });
        await Task.Delay(1300);
        var wrong = new List<string>();
        var stop = (0, 0, 0, 0);
        stage.StopAt += (l, t, r, b) => stop = (l, t, r, b);
        void Point(double x, double y) => System.Windows.Forms.Cursor.Position = new((int)x, (int)y);
        Point(5, 700);
        string[] trail = ["Opened Spotify", "Searched for late night jazz", "Opened the playlist", "Set the volume to 25"];
        stage.Render(new() { Mode = Mode.Acting, Line = "Pressing play", Trail = trail, Doing = Doing.Clicking });
        await Task.Delay(900);
        var closed = stage.View.Panel;
        UiNative.GetWindowRect(stage.Handle, out var me);
        var scale = VisualTreeHelper.GetDpi(stage.View).DpiScaleX;
        if (stop.Item3 - stop.Item1 < 20 * scale || stop.Item2 < me.Top + closed.Top * scale - 6 || stop.Item4 > me.Top + closed.Bottom * scale + 6) wrong.Add($"the stop button is said to be at {stop}");
        if (closed.Height != 36) wrong.Add($"the pill is {closed.Height} high");
        // Reaching for the stop button: the pill must not open and carry it away. And where it was a moment ago still counts.
        // On a busy machine it takes longer to come down. The owner aims at what stands still.
        for (int i = 0, still = 0; i < 100 && still < 8; i++) { var last = stop; await Task.Delay(60); still = stop == last ? still + 1 : 0; }
        int aimX = (stop.Item1 + stop.Item3) / 2, aimY = (stop.Item2 + stop.Item4) / 2;
        for (var i = 8; i >= 0; i--) { Point(aimX + i * 9, aimY + i * 12); await Task.Delay(16); }
        await Task.Delay(400);
        bool Hits() => aimX >= stop.Item1 && aimX < stop.Item3 && aimY >= stop.Item2 && aimY < stop.Item4;
        if (stage.View.Panel.Height != 36 || !Hits()) wrong.Add($"the stop button moved away from the pointer that came for it at {aimX}, {aimY}: it is at {stop}, the pill at {stage.View.Panel}, before {closed}");
        stage.Render(new() { Mode = Mode.Acting, Line = "Pressing play in the window of the player", Trail = trail, Doing = Doing.Clicking });
        await Task.Delay(200);
        if (!Hits()) wrong.Add("a new step took the stop button away in the moment of the click");
        await Task.Delay(600);
        if (Hits()) wrong.Add("the old place of the stop button still counts after a second");
        Point(5, 700);
        stage.Render(new() { Mode = Mode.Acting, Line = "Pressing play", Trail = trail, Doing = Doing.Clicking });
        await Task.Delay(700);
        Point(me.Left + (closed.Left + 30) * scale, me.Top + (closed.Top + 18) * scale);
        await Task.Delay(700);
        Screen(System.IO.Path.Combine(outDir, "live-steps.png"));
        var open = stage.View.Panel;
        if (open.Height < 110 || !Inside<TextBlock>(stage.View).Any(t => t.Text == trail[0])) wrong.Add($"it did not open ({open.Height:0} high)");
        if ((UiNative.GetWindowLongPtr(stage.Handle, UiNative.GWL_EXSTYLE) & (nint)UiNative.WS_EX_TRANSPARENT) == 0) wrong.Add("open, it catches the clicks of Cue");
        stage.Render(new() { Mode = Mode.Acting, Line = "Turning it down", Trail = [.. trail, "Pressed play"], Doing = Doing.Working });
        await Task.Delay(400);
        if (!Inside<TextBlock>(stage.View).Any(t => t.Text == "Pressed play") || Math.Abs(stage.View.Panel.Height - open.Height - 24) > 1) wrong.Add($"a new step does not show in the open pill, which is now {stage.View.Panel.Height:0} high");
        Point(5, 700);
        await Task.Delay(700);
        if (stage.View.Panel.Height != 36) wrong.Add("it did not close");
        stage.Render(new() { Mode = Mode.Answer, Line = "Done." });
        await Task.Delay(200);
        if (stop != (0, 0, 0, 0)) wrong.Add("there is nothing to stop, but the stop button has a place");
        stage.Render(new());
        await Task.Delay(500);
        return (wrong.Count == 0, wrong.Count == 0 ? $"opens from {closed.Width:0} x {closed.Height:0} to {open.Width:0} x {open.Height:0} and closes again" : string.Join("; ", wrong));
    }

    /// <summary>
    /// The glass shows what is behind it, blurred, and nothing of Cue itself; and the glow lies on the border of the screen
    /// while Cue works, and only then.
    /// </summary>
    public static async Task<(bool Ok, string Note)> GlassAndGlow(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var wrong = new List<string>();
        var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        var ground = new Grid { Background = Brushes.White };
        var red = new Rectangle { Fill = new SolidColorBrush(Color.FromRgb(230, 60, 40)), HorizontalAlignment = HorizontalAlignment.Left };
        ground.Children.Add(red);
        ground.Children.Add(new TextBlock { Text = string.Concat(Enumerable.Repeat("Words behind the glass that nobody should be able to read through it. ", 60)), FontSize = 15, TextWrapping = TextWrapping.Wrap });
        var other = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Left = 0, Top = 0, Title = "The app below", Content = ground };
        other.SourceInitialized += (_, _) => UiNative.SetWindowPos(new System.Windows.Interop.WindowInteropHelper(other).Handle, 0, b.Left, b.Top, b.Width, b.Height, UiNative.SWP_NOZORDER);
        other.Show();
        red.Width = other.ActualWidth / 2;
        await Task.Delay(500);

        static System.Drawing.Color At(System.Drawing.Bitmap from, double x, double y, int around = 3)
        {
            int r = 0, g = 0, bl = 0, n = 0;
            for (var i = -around; i <= around; i++)
                for (var k = -around; k <= around; k++)
                {
                    int px = Math.Clamp((int)x + i, 0, from.Width - 1), py = Math.Clamp((int)y + k, 0, from.Height - 1);
                    var c = from.GetPixel(px, py); r += c.R; g += c.G; bl += c.B; n++;
                }
            return System.Drawing.Color.FromArgb(r / n, g / n, bl / n);
        }
        static System.Drawing.Bitmap Take(System.Drawing.Rectangle b)
        {
            var image = new System.Drawing.Bitmap(b.Width, b.Height);
            using (var g = System.Drawing.Graphics.FromImage(image)) g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size);
            return image;
        }

        // As in a recording: Cue can be seen, and the glass has one picture from before.
        Stage.HideFromCapture = false;
        using (var stage = new Stage(Dispatcher.CurrentDispatcher, () => new Settings { Sounds = false }))
        {
            await Task.Delay(1500);
            using var bare = Take(b);
            stage.Render(new() { Mode = Mode.Listening, Heard = "open my thesis scene and turn the volume" });
            await Task.Delay(900);
            using var listening = Take(b);
            listening.Save(System.IO.Path.Combine(outDir, "live-glass.png"), System.Drawing.Imaging.ImageFormat.Png);
            UiNative.GetWindowRect(stage.Handle, out var me);
            var scale = VisualTreeHelper.GetDpi(stage.View).DpiScaleX;
            var pill = stage.View.Panel;
            if (stage.Lens is null && stage.Behind.Picture is null) wrong.Add("the glass has no picture");
            // Between the text and the lower edge there is only glass.
            double y = me.Top + (pill.Bottom - 5) * scale - b.Top, l = me.Left + (pill.Left + 26) * scale - b.Left, r = me.Left + (pill.Right - 26) * scale - b.Left;
            var (left, right) = (At(listening, l, y, 1), At(listening, r, y, 1));
            if (left.R - left.B < 14 || left.R < 200) wrong.Add($"the glass over red is {left}");
            if (Math.Abs(right.R - right.B) > 14 || right.R < 215) wrong.Add($"the glass over white is {right}");
            foreach (var (x, v) in new[] { (3, b.Height / 2), (b.Width - 4, b.Height / 2) })
                if (Math.Abs(At(listening, x, v).B - At(bare, x, v).B) > 3) wrong.Add("the border glows although Cue only listens");
            stage.Render(new() { Mode = Mode.Acting, Line = "Opening Spotify", Doing = Doing.Working });
            await Task.Delay(1400);
            using var working = Take(b);
            working.Save(System.IO.Path.Combine(outDir, "live-glow.png"), System.Drawing.Imaging.ImageFormat.Png);
            // On white, a light blue takes red away. All four sides, and not in the middle.
            int Blue(System.Drawing.Bitmap now, double x, double y) => At(bare, x, y, 6).R - At(now, x, y, 6).R;
            var edge = Blue(working, b.Width - 8, b.Height * 0.6);
            if (edge is < 12 or > 110) wrong.Add($"the glow takes {edge} of 255 from the red at the right edge");
            if (Blue(working, b.Width * 0.75, b.Height * 0.6) > 3) wrong.Add("the glow reaches into the middle");
            foreach (var (x, v, name) in new[] { (b.Width * 0.75, b.Height - 8.0, "bottom"), (b.Width * 0.8, 8.0, "top") }) if (Blue(working, x, v) < 10) wrong.Add($"no glow at the {name}");
            stage.Render(new() { Mode = Mode.Answer, Line = "Done." });
            await Task.Delay(1100);
            using var after = Take(b);
            if (Math.Abs(Blue(after, b.Width - 8, b.Height * 0.6)) > 3) wrong.Add("the glow stays after the work");
            stage.Render(new());
            await Task.Delay(600);
        }

        // As the owner has it: left out of screenshots, and the glass follows what happens behind it.
        var follows = "it cannot be hidden from screenshots here, so the glass keeps one picture";
        Stage.HideFromCapture = true;
        try
        {
            using var stage = new Stage(Dispatcher.CurrentDispatcher, () => new Settings { Sounds = false });
            await Task.Delay(1500);
            using var bare = Take(b);
            stage.Render(new() { Mode = Mode.Acting, Line = "Opening Spotify", Doing = Doing.Working });
            await Task.Delay(1200);
            if (stage.Behind.Follows)
            {
                using var now = Take(b);
                var differs = 0;
                for (var y = 0; y < 200; y += 3) for (var x = b.Width / 2 - 200; x < b.Width / 2 + 200; x += 3) if (Math.Abs(now.GetPixel(x, y).G - bare.GetPixel(x, y).G) > 12) differs++;
                if (differs > 20) wrong.Add($"Cue can be seen in a screenshot ({differs} places)");
                if (stage.Lens is { } lens)
                {
                    // Windows blends it, and Cue never looks. Only for this check the windows are let into a picture.
                    var before = Frost.Reads;
                    if (!lens.Unseen) wrong.Add("the window with the glass is in screenshots");
                    async Task<System.Drawing.Color> Pane()
                    {
                        UiNative.Hide(stage.Handle, false); UiNative.Hide(lens.Handle, false);
                        await Task.Delay(200);
                        using var shot = Take(b);
                        UiNative.Hide(stage.Handle, true); UiNative.Hide(lens.Handle, true);
                        UiNative.GetWindowRect(stage.Handle, out var at);
                        var (unit, place) = (VisualTreeHelper.GetDpi(stage.View).DpiScaleX, stage.View.Panel);
                        return At(shot, at.Left + (place.Right - 40) * unit - b.Left, at.Top + (place.Bottom - 5) * unit - b.Top, 1);
                    }
                    var white = await Pane();
                    red.Width = other.ActualWidth;
                    await Task.Delay(400);
                    var reddish = await Pane();
                    if (reddish.R - reddish.B - (white.R - white.B) < 15) wrong.Add($"the glass does not follow what is behind it ({white} to {reddish})");
                    if (Frost.Reads != before) wrong.Add($"the screen was read {Frost.Reads - before} times although Windows blends the glass");
                    stage.Render(new());
                    await Task.Delay(600);
                    follows = $"Windows blends the glass, it follows the screen ({white.G} to {reddish.G} of green) without a look at it, and Cue is in no screenshot";
                    goto known;
                }
                static double Redness(BitmapSource? p)
                {
                    if (p is null) return double.NaN;
                    var px = new byte[p.PixelWidth * p.PixelHeight * 4];
                    p.CopyPixels(px, p.PixelWidth * 4, 0);
                    double sum = 0;
                    for (var i = 0; i < px.Length; i += 4) sum += px[i + 2] - px[i];
                    return sum / (px.Length / 4.0);
                }
                var first = Redness(stage.Behind.Picture);
                await Task.Delay(1500);
                var second = Redness(stage.Behind.Picture);
                if (Math.Abs(first - second) > 3) wrong.Add($"the glass drifts although nothing changes ({first:0} to {second:0}): it sees itself");
                red.Width = other.ActualWidth;
                await Task.Delay(700);
                // While the orb turns Cue looks only every one and a half seconds.
                var third = Redness(stage.Behind.Picture);
                for (var i = 0; i < 40 && third - second < 40; i++) { await Task.Delay(50); third = Redness(stage.Behind.Picture); }
                if (third - second < 40) wrong.Add($"the glass does not follow what is behind it ({second:0} to {third:0})");
                // Away for a moment only, and nothing behind it changed: it is glass again all the same. Also over black.
                stage.Render(new());
                for (var i = 0; i < 60 && stage.Behind.Picture is not null; i++) await Task.Delay(20);
                stage.Render(new() { Mode = Mode.Listening });
                await Task.Delay(500);
                if (stage.Behind.Picture is null) wrong.Add("the glass is plain after it was away for a moment");
                stage.Render(new());
                ground.Children.Clear(); ground.Background = Brushes.Black;
                await Task.Delay(1200);
                stage.Render(new() { Mode = Mode.Listening });
                await Task.Delay(500);
                if (stage.Behind.Picture is null) wrong.Add("the glass is plain over a black screen");
                follows = $"Cue blurs the glass itself ({GlassWay.Against(Lens.Facts) ?? "Windows cannot at all"}), it follows the screen ({second:0} to {third:0}), and Cue is in no screenshot";
            }
            else if (stage.Behind.Picture is null) wrong.Add("there is no picture for the glass");
            known:
            stage.Render(new());
            await Task.Delay(600);
            if (stage.Behind.Picture is not null) wrong.Add("a picture of the screen is kept after the overlay went");
        }
        finally { Stage.HideFromCapture = false; other.Close(); }
        return (wrong.Count == 0, wrong.Count == 0 ? follows + "; the border glows on all sides while Cue works, and only then" : string.Join("; ", wrong));
    }

    /// <summary>
    /// Notepad stands small under the overlay, and a new step comes up exactly when Cue looks whether Notepad still changes. What Cue draws there is no
    /// change, whether screenshots may have it or not. When the orb counted, each settling took over 700 ms, of which 450 were for "a small thing that never stops".
    /// </summary>
    public static Task<(bool Ok, string Note)> WhatCueDrawsIsNoChange(string outDir) => ScreenInputChecks.WithNotepad(outDir, "Some words.", async (hwnd, _) =>
    {
        var wrong = new List<string>();
        var said = new List<string>();
        var b = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
        // In a window as large as the screen the orb is no more than the four parts that a blinking cursor may have, and nothing would be proved.
        UiNative.SetWindowPos(hwnd, 0, b.Left + (b.Width - 900) / 2, b.Top, 900, 620, UiNative.SWP_NOZORDER | UiNative.SWP_NOACTIVATE);
        await Task.Delay(500);
        var area = ScreenNative.Bounds(hwnd);
        Task<(long Ms, int Most)> Settle() => Task.Run(() =>
        {
            using var gone = new Camera.WithoutUs();
            var (motion, clock, most) = (new Motion(130), Stopwatch.StartNew(), 0);
            Glance? last = null;
            while (clock.ElapsedMilliseconds < 2000)
            {
                var now = new Glance(hwnd, "", 0, Camera.Print(area, gone.Stayed, hwnd) ?? throw new InvalidOperationException("the screen cannot be copied"));
                most = Math.Max(most, last?.Changed(now).Count ?? 0);
                last = now;
                if (motion.Still(now, clock.ElapsedMilliseconds)) break;
                Thread.Sleep(40);
            }
            return (clock.ElapsedMilliseconds, most);
        });
        try
        {
            var alone = await Settle();
            said.Add($"without the overlay {alone.Ms} ms");
            foreach (var hidden in new[] { false, true })
            {
                Stage.HideFromCapture = hidden;
                using var stage = new Stage(Dispatcher.CurrentDispatcher, () => new Settings { Sounds = false });
                await Task.Delay(1700);
                var (each, most, under) = (new List<long>(), 0, 0);
                for (var i = 0; i < 10; i++)
                {
                    stage.Render(new() { Mode = Mode.Acting, Line = $"Step {i} of the list", Doing = Doing.Working });
                    var (ms, parts) = await Settle();
                    each.Add(ms); most = Math.Max(most, parts);
                    UiNative.GetWindowRect(stage.Handle, out var me);
                    var cells = Enumerable.Repeat(1u, ScreenPrint.Columns * ScreenPrint.Rows).ToArray();
                    ScreenPrint.Blank(cells, area, stage.View.Covers(new(me.Left, me.Top, me.Width, me.Height), VisualTreeHelper.GetDpi(stage.View).DpiScaleX));
                    under = Math.Max(under, cells.Count(c => c == ScreenPrint.Covered));
                    // Every second time the overlay goes and comes again, and its windows are shown anew.
                    if (i % 2 == 0) continue;
                    stage.Render(new());
                    for (var k = 0; k < 40 && !stage.Asleep; k++) await Task.Delay(50);
                }
                var how = $"{(hidden ? "left out of screenshots" : "as in a recording")}{(stage.Lens is null ? ", drawn by WPF" : "")}";
                said.Add($"{how}: {string.Join(", ", each)} ms, at most {most} parts changed, and the overlay lies over {under}");
                if (under <= Motion.Tiny) wrong.Add($"{how}: the overlay lies over {under} parts of Notepad, so nothing is proved");
                // Notepad alone comes to four, by its cursor. In a recording a fifth was seen once in ten looks, and that one settled in time as well: what
                // costs the owner time is a change that goes on, and the time below says so. Left out of screenshots, as they have it, it stays strict.
                if (hidden && most > Motion.Tiny) wrong.Add($"{how}: {most} parts changed although Notepad did nothing");
                if (each.Max() >= 450) wrong.Add($"{how}: settling took {each.Max()} ms");
            }
        }
        finally { Stage.HideFromCapture = false; }
        return (wrong.Count == 0, string.Join("; ", wrong.Concat(said)));
    });

    /// <summary>What Windows says about its blur on this PC, and what follows from it. Shows nothing: a window is made to ask for, and stays hidden.</summary>
    public static async Task<(bool Ok, string Note)> WindowsSaysWhetherItBlurs(string outDir)
    {
        var clock = Stopwatch.StartNew();
        using var lens = await Task.Run(Lens.Open);
        var opened = clock.Elapsed.TotalMilliseconds;
        if (lens is null) return (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000), "Windows cannot do it here at all, so Cue blurs the glass itself");
        clock.Restart();
        var facts = Lens.Facts;
        var asked = clock.Elapsed.TotalMilliseconds;
        var (against, used) = (GlassWay.Against(facts), Lens.Trusted(lens) is not null);
        // Every Windows has its stand-in for a graphics card, somewhere in the list. Where there is a card and Windows 11 gives no answer, something is wrong
        // with the question, and the owner would be without Windows' glass for nothing.
        var known = (facts.NoCard || facts is { Effects: not null, Fast: not null }) && Lens.Cards.Any(c => GlassWay.StandIn(c.Maker, c.Flags));
        return (known && used == against is null, $"{(against is null ? "Windows blurs it" : $"Cue blurs it itself: {against}")}; {facts}; cards {string.Join(", ", Lens.Cards.Select(c => $"{c.Maker:X4}{(c.Flags == 0 ? "" : $" ({c.Flags})")}"))}; ready after {opened:0} ms, asked in {asked:0.00} ms");
    }

    /// <summary>
    /// While Cue runs, somebody connects from afar and leaves again, and Windows begins to save energy. What is up stays as it is, and the next time the glass is
    /// blended by the other one: it drops in as always, and never hangs there without a picture of what is behind it.
    /// </summary>
    public static async Task<(bool Ok, string Note)> TheGlassChangesOver(string outDir)
    {
        using (var one = await Task.Run(Lens.Open)) if (one is null) return (true, "Windows cannot blend the glass here at all, so nothing changes over");
        var wrong = new List<string>();
        var fine = new GlassFacts(true, true, false, false, false);
        Stage.HideFromCapture = true;
        Lens.Pretended = fine;
        try
        {
            using var stage = new Stage(Dispatcher.CurrentDispatcher, () => new Settings { Sounds = false });
            await Task.Delay(1500);
            foreach (var facts in new[] { fine, fine with { Remote = true }, fine, fine with { Saving = true }, fine with { NoCard = true }, fine with { Fast = false }, fine })
            {
                Lens.Pretended = facts;
                var expected = GlassWay.Against(facts) is null;
                var highest = double.PositiveInfinity;
                void Look(object? s, EventArgs e) => highest = Math.Min(highest, stage.View.Panel.Top);
                CompositionTarget.Rendering += Look;
                stage.Render(new() { Mode = Mode.Listening });
                await Task.Delay(1000);
                CompositionTarget.Rendering -= Look;
                if (highest > 0) wrong.Add($"with {facts} it was there at once instead of dropping in");
                if (stage.Lens is not null != expected) wrong.Add($"with {facts} the glass is blended by {(expected ? "Cue" : "Windows")}");
                if (!expected && stage.Behind is { Follows: true, Picture: null }) wrong.Add($"with {facts} there is no picture for the glass");
                if (expected && stage.Behind.Picture is not null) wrong.Add("the screen is looked at although Windows blends the glass");
                if (stage.View.OrbTop != 6 || stage.View.Panel.Top != 82) wrong.Add($"with {facts} they hang at {stage.View.OrbTop:0.0} and {stage.View.Panel.Top:0.0}");
                // Not in the middle of something.
                Lens.Pretended = expected ? fine with { Remote = true } : fine;
                var before = stage.Lens;
                stage.Render(new() { Mode = Mode.Acting, Line = "Opening Spotify", Doing = Doing.Working });
                await Task.Delay(200);
                if (stage.Lens != before) wrong.Add("it changed over while something was up");
                stage.Render(new());
                for (var i = 0; i < 60 && !stage.Asleep; i++) await Task.Delay(30);
                if (!stage.Asleep) wrong.Add($"with {facts} it does not come to rest: {stage.Restless}");
            }
        }
        finally { Lens.Pretended = null; Stage.HideFromCapture = false; }
        return (wrong.Count == 0, wrong.Count == 0 ? "back and forth, each time only when something new comes up" : string.Join("; ", wrong));
    }

    /// <summary>
    /// The orb turns for some seconds over a page that scrolls. Where Windows blends the glass, WPF draws nothing meanwhile, nobody reads the
    /// screen, and there is a picture for each refresh. Where it does not, the screen is hardly read. How many came late is up to the machine too.
    /// </summary>
    public static async Task<(bool Ok, string Note)> TheOrbTurnsEvenly(string outDir)
    {
        var wrong = new List<string>();
        var said = new List<string>();
        var page = new TranslateTransform();
        var words = new TextBlock { Text = string.Concat(Enumerable.Repeat("A page that scrolls behind the glass while the orb turns. ", 400)), FontSize = 15, TextWrapping = TextWrapping.Wrap, RenderTransform = page, Width = 700 };
        var behind = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false, Topmost = true, Background = Brushes.White, Width = 700, Height = 400, Title = "A page", Content = new Canvas { Children = { words } } };
        var middle = Area.Around(new Box(400, 300, 10, 10));
        behind.Left = middle.Work.Left / middle.Scale + (middle.Work.Width / middle.Scale - 700) / 2; behind.Top = middle.Work.Top / middle.Scale;
        behind.Show();
        page.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(0, -600, TimeSpan.FromSeconds(2)) { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
        Stage.HideFromCapture = true;
        try
        {
            foreach (var windows in new[] { true, false })
            {
                Lens.Forbidden = !windows;
                using var stage = new Stage(Dispatcher.CurrentDispatcher, () => new Settings { Sounds = false });
                await Task.Delay(1700);
                stage.Render(new() { Mode = Mode.Acting, Line = "Opening Spotify", Doing = Doing.Working });
                await Task.Delay(1500);
                if (windows && stage.Lens is null) { said.Add($"Windows does not blend the glass here ({GlassWay.Against(Lens.Facts) ?? "it cannot at all"})"); continue; }
                using var me = Process.GetCurrentProcess();
                var (reads, drawn, busy, pictures, clock) = (Frost.Reads, Glass.Drawn, me.TotalProcessorTime, stage.View.Pictures, Stopwatch.StartNew());
                await Task.Delay(5000);
                me.Refresh();
                var s = clock.Elapsed.TotalSeconds;
                var (each, looks) = ((stage.View.Pictures - pictures) / s, Frost.Reads - reads);
                said.Add($"{(windows ? "blended by Windows" : "drawn by WPF")}: {each:0.0} pictures a second of {1 / LensNative.Refresh():0}, {looks} looks at the screen, glass drawn {Glass.Drawn - drawn} times, {(me.TotalProcessorTime - busy).TotalMilliseconds / s / 10:0.0}% of a core with the page");
                if (windows && (each < 0.9 / LensNative.Refresh() || looks > 0 || Glass.Drawn != drawn)) wrong.Add("something else is drawn while the orb turns, or pictures are missing");
                if (!windows && looks > 5) wrong.Add($"{looks} looks at the screen while the orb turns");
                stage.Render(new());
                for (var i = 0; i < 40 && !stage.Asleep; i++) await Task.Delay(50);
                if (!stage.Asleep) wrong.Add("it does not come to rest");
            }
        }
        finally { Lens.Forbidden = false; Stage.HideFromCapture = false; behind.Close(); }
        return (wrong.Count == 0, string.Join("; ", wrong.Concat(said)));
    }

    /// <summary>The ring and its words over a light and a dark app, in both sets of colours, at 100 and 150 %, and on its way in.</summary>
    public static Task<(bool Ok, string Note)> RingPictures(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var made = 0;
        (string Name, Box Control, string Words)[] marks =
        [
            ("button", new(280, 60, 96, 30), "Click Layout"), ("icon", new(300, 90, 20, 20), "The settings are here"), ("field", new(60, 150, 480, 34), "Type a word from its name"),
            ("foot", new(260, 262, 120, 30), "Click here to make the PDF, and then choose the folder in which it is to be kept"),
        ];
        try
        {
            foreach (var night in new[] { false, true })
                foreach (var (name, control, words) in marks)
                    foreach (var scale in new[] { 1.0, 1.5 })
                        foreach (var ms in scale > 1 ? new[] { 1000 } : [90, 1000])
                        {
                            Theme.Force(night ? Palette.Night : Palette.Light);
                            Pair(System.IO.Path.Combine(outDir, $"ring-{name}-{(night ? "dark" : "light")}-{scale * 100:0}{(ms < 1000 ? "-coming" : "")}.png"), 640, 300, scale, () =>
                            {
                                var view = new RingView { Width = 640, Height = 300 };
                                return (view, () =>
                                {
                                    var size = view.Say(words);
                                    var px = new Box(control.X * scale, control.Y * scale, control.W * scale, control.H * scale);
                                    var spot = RingSpot.Of(px, new(0, 0, 640 * scale, 300 * scale), scale, size.Width, size.Height);
                                    Rect In(Box b) => new(b.X / scale, b.Y / scale, b.W / scale, b.H / scale);
                                    view.Put(In(spot.Ring), spot.Corner / scale, In(spot.Words), spot.Side, scale);
                                    view.Come(ms >= 1000);
                                    for (var t = 0; t < ms; t += 10) view.Step(0.01);
                                });
                            });
                            made++;
                        }
        }
        finally { Theme.Force(null); }
        return Task.FromResult((true, $"{made} pictures"));
    }

    /// <summary>
    /// The numbers over a white page with a toolbar and a form, a dark one with a list, and a photo, and on plain grounds: 1, 12 and 140 of them, at 100
    /// and 150 %, in both sets of colours. Which controls get one and where it stands is worked out as for a real window.
    /// </summary>
    public static Task<(bool Ok, string Note)> NumbersPictures(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var wrong = new List<string>();
        var made = 0;
        void Over(string name, FrameworkElement page, List<Cue.Core.Control> controls, double w, double h, double scale)
        {
            var seen = new ScreenState
            {
                App = "Page", Exe = "page.exe", Handle = 1, Bounds = new(0, 0, w * scale, h * scale),
                Controls = [.. controls.Select((c, i) => c with { N = i + 1, Box = new(Math.Round(c.Box.X * scale), Math.Round(c.Box.Y * scale), Math.Round(c.Box.W * scale), Math.Round(c.Box.H * scale)) })],
            };
            var marks = NumberSpots.Marks(seen, [new(seen.Bounds, scale)]);
            if (marks.Count < controls.Count * 0.9) wrong.Add($"{name}: {marks.Count} numbers for {controls.Count} controls");
            var view = new NumbersView { Width = w, Height = h };
            var cell = new Grid { Width = w, Height = h, ClipToBounds = true };
            cell.Children.Add(page);
            cell.Children.Add(view);
            Draw(System.IO.Path.Combine(outDir, $"numbers-{name}-{scale * 100:0}.png"), cell, w, h, scale, () => { view.Draw([.. marks.Select(m => (m.N, m.Badge))], (0, 0), scale); view.Come(true); });
            made++;
        }
        // The figures are read on the pill. The pill is told from the page by itself or by its white edge, whichever is stronger there.
        static (double, double, double) Part(Color c) => (c.R / 255.0, c.G / 255.0, c.B / 255.0);
        var (pill, white) = (Part(Palette.Light.Accent.Color), (1.0, 1.0, 1.0));
        var figures = GlassTone.Contrast(white, pill);
        if (figures < 4.5) wrong.Add($"the figures have only {figures:0.0} to 1");
        foreach (var (name, page) in new[] { ("white", white), ("black", (0.0, 0.0, 0.0)), ("grey", (0.5, 0.5, 0.5)) })
            if (Math.Max(GlassTone.Contrast(page, pill), GlassTone.Contrast(page, white)) is < 3 and var low) wrong.Add($"on {name} the pill has only {low:0.0} to 1");
        try
        {
            foreach (var night in new[] { false, true })
                foreach (var scale in new[] { 1.0, 1.5 })
                {
                    Theme.Force(night ? Palette.Night : Palette.Light);
                    var how = night ? "dark" : "light";
                    foreach (var count in new[] { 1, 12, 140 })
                        foreach (var kind in new[] { "form", "list", "photo" })
                        {
                            var (page, controls) = Pressable(kind, count, 900, 620);
                            Over($"{kind}-{count}-{how}", page, controls, 900, 620, scale);
                        }
                    // One, two and three figures beside each other on what makes it hardest to see them.
                    foreach (var ground in new[] { "white", "black", "#808080", "#1068D8" })
                    {
                        var page = Desktop(330, 60, ground);
                        List<(int N, Box Badge)> marks = [];
                        double x = 12;
                        foreach (var n in new[] { 1, 4, 7, 8, 11, 12, 48, 100, 111, 188 }) { var (bw, bh) = NumberSpots.Size(n, scale); marks.Add((n, new(Math.Round(x * scale), Math.Round(20 * scale), bw, bh))); x += bw / scale + 6; }
                        var view = new NumbersView { Width = 330, Height = 60 };
                        var cell = new Grid { Width = 330, Height = 60 };
                        cell.Children.Add(page); cell.Children.Add(view);
                        Draw(System.IO.Path.Combine(outDir, $"numbers-on-{ground.TrimStart('#')}-{how}-{scale * 100:0}.png"), cell, 330, 60, scale, () => { view.Draw(marks, (0, 0), scale); view.Come(true); });
                        made++;
                    }
                }
        }
        finally { Theme.Force(null); }
        return Task.FromResult((wrong.Count == 0, string.Join("; ", wrong.Append($"{made} pictures"))));
    }

    /// <summary>A page that is made up, and what can be pressed on it, in units. The first so many controls only; the page is always whole.</summary>
    private static (FrameworkElement Page, List<Cue.Core.Control> Controls) Pressable(string kind, int count, double width, double height)
    {
        var all = new Canvas { Width = width, Height = height, ClipToBounds = true };
        var found = new List<Cue.Core.Control>();
        var dark = kind == "list";
        SolidColorBrush Of(string c) => new((Color)ColorConverter.ConvertFromString(c));
        var (ground, bar, ink, soft, edge) = dark ? ("#1B1D22", "#25282F", "#E8EAEE", "#9AA1AD", "#3A3F49") : ("#FFFFFF", "#F3F4F6", "#1D2027", "#697180", "#C9CED8");
        void Put(FrameworkElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); all.Children.Add(e); }
        void Text(string t, double x, double y, double size = 13, string? colour = null) => Put(new TextBlock { Text = t, FontSize = size, FontFamily = new("Segoe UI"), Foreground = Of(colour ?? ink) }, x, y);
        void Block(double x, double y, double w, double h, string? fill, string? line, double round = 4) => Put(new Border { Width = w, Height = h, CornerRadius = new(round), Background = fill is null ? null : Of(fill), BorderBrush = line is null ? null : Of(line), BorderThickness = new(line is null ? 0 : 1) }, x, y);
        void Press(string role, string label, double x, double y, double w, double h) => found.Add(new(0, role, label, new(x, y, w, h)));
        void Sign(int i, double x, double y, double side) => Put(new TextBlock { Text = ((char)(0xE700 + new[] { 0x10, 0x4D, 0x74, 0x8B, 0xA7, 0xA6, 0x16, 0x21, 0x13, 0x22, 0x28, 0x2D }[i % 12])).ToString(), FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16, Width = side, TextAlignment = TextAlignment.Center, Foreground = Of(ink) }, x, y + (side - 16) / 2);
        void Icon(int i, double x, double y, double side) { Sign(i, x, y, side); Press("button", "", x, y, side, side); }
        void Button(string t, double x, double y, double w, bool main = false) { Block(x, y, w, 32, main ? "#1068D8" : bar, main ? null : edge); Put(new TextBlock { Text = t, Width = w, TextAlignment = TextAlignment.Center, FontSize = 13, FontFamily = new("Segoe UI"), Foreground = Of(main ? "#FFFFFF" : ink) }, x, y + 7); Press("button", t, x, y, w, 32); }

        if (kind == "photo") all.Children.Add(Desktop(width, height, "photo")); else Block(0, 0, width, height, ground, null, 0);
        if (kind == "photo")
        {
            Block(300, 556, 300, 48, "#D0202226", null, 10);
            ink = "#FFFFFF";
            Button("Share", 780, 14, 100, true);
            for (var i = 0; i < 6; i++) Icon(i, 312 + i * 46, 560, 40);
            Icon(6, 840, 290, 40); Icon(7, 20, 290, 40);
            for (var i = 0; i < 16 * 9; i++) { double x = 90 + i % 16 * 45, y = 60 + i / 16 * 52; if (count > 20) Block(x, y, 40, 46, "#50FFFFFF", "#90FFFFFF"); Press("listitem", $"Photo {i + 1}", x, y, 40, 46); }
        }
        else if (kind == "list")
        {
            Block(0, 0, 200, height, bar, null, 0);
            Button("New message", 14, 12, 172, true);
            foreach (var (t, i) in new[] { "Inbox", "Starred", "Sent mail", "Drafts", "Archive", "Junk", "Bin" }.Select((t, i) => (t, i))) { Sign(i, 14, 56 + i * 34, 32); Text(t, 52, 63 + i * 34); Press("listitem", t, 6, 56 + i * 34, 188, 32); }
            string[] who = ["Maya Okafor", "The library", "Jonas Berg", "Rail tickets", "Ines Duarte", "Team lunch", "Book club"];
            string[] what = ["The second chapter, with my notes", "Two books are due on Friday", "Pictures from the lake", "Your seat is 41, coach B", "Can we move it to Tuesday?", "Who brings the bread this time", "Next: a very long novel"];
            for (var i = 0; i < 17; i++)
            {
                double y = 12 + i * 35;
                if (i % 2 == 0) Block(208, y, 684, 34, "#20232A", null);
                Text(who[i % 7], 250, y + 8); Text(what[i % 7], 390, y + 8, 13, soft);
                Press("row", $"{who[i % 7]} {i}", 208, y, 684, 34);
                Block(220, y + 9, 16, 16, null, soft, 3); Press("checkbox", "", 220, y + 9, 16, 16);
                for (var k = 0; k < 6; k++) Icon(i + k, 700 + k * 31, y + 2, 30);
            }
        }
        else
        {
            Block(0, 0, width, 44, bar, null, 0);
            for (var i = 0; i < 6; i++) Icon(i, 8 + i * 36, 6, 32);
            Button("Save", 330, 6, 72, true); Button("Share", 410, 6, 72);
            Text("Name", 24, 74, 13, soft); Block(24, 94, 320, 34, ground, edge); Text("Maya Okafor", 34, 102); Press("field", "Name", 24, 94, 320, 34);
            Text("Street", 24, 142, 13, soft); Block(24, 162, 320, 34, ground, edge); Press("field", "Street", 24, 162, 320, 34);
            Block(24, 216, 18, 18, ground, "#697180", 3); Text("Send me the letter as well", 50, 215); Press("checkbox", "Send me the letter as well", 24, 214, 210, 22);
            Text("Read the terms", 24, 254, 13, "#0F62C9"); Press("link", "Read the terms", 24, 253, 88, 19);
            Button("Cancel", 24, 292, 96); Button("Continue", 130, 292, 110, true);
            for (var i = 6; i < 18; i++) Icon(i, 488 + (i - 6) * 34, 6, 32);
            for (var i = 0; i < 23; i++) for (var k = 0; k < 4; k++) { double x = 380 + k * 128, y = 70 + i * 23; Text($"{new[] { "Chapter", "Figure", "Table", "Note" }[k]} {i + 1}", x, y, 13, "#0F62C9"); Press("link", $"{k}-{i}", x, y, 62, 18); }
            for (var i = 0; i < 24; i++) { double x = 24 + i % 8 * 40, y = 350 + i / 8 * 40; Block(x, y, 36, 34, bar, edge); Text($"{i + 1}", x + 10, y + 8); Press("button", $"{i + 1}", x, y, 36, 34); }
        }
        return (all, [.. found.Take(count)]);
    }

    /// <summary>The line around a heart, on what is white, black, blue and a pattern: half way round, done, and while it takes the place of the box.</summary>
    public static Task<(bool Ok, string Note)> TracedPictures(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var wrong = new List<string>();
        var made = 0;
        try
        {
            foreach (var (name, ground, ink) in new[] { ("white", Brushes.White, Brushes.Black), ("black", Brushes.Black, Brushes.White), ("blue", new SolidColorBrush(Color.FromRgb(0, 149, 246)), Brushes.White) })
                foreach (var scale in new[] { 1.0, 1.5, 2.0 })
                {
                    // Only WPF draws here: the picture that is traced is this drawing and not the screen.
                    int side = (int)(64 * scale);
                    var drawn = new DrawingVisual();
                    using (var dc = drawn.RenderOpen())
                    {
                        dc.DrawRectangle(ground, null, new(0, 0, side, side));
                        dc.PushTransform(new ScaleTransform(scale, scale));
                        dc.DrawGeometry(null, new Pen(ink, 2), Geometry.Parse("M32,43 L22,33 A6.5,6.5 0 0 1 32,24 A6.5,6.5 0 0 1 42,33 Z"));
                    }
                    var shot = new System.Windows.Media.Imaging.RenderTargetBitmap(side, side, 96, 96, PixelFormats.Pbgra32);
                    shot.Render(drawn);
                    var pixels = new uint[side * side];
                    shot.CopyPixels(pixels, side * 4, 0);
                    for (var i = 0; i < pixels.Length; i++) pixels[i] &= 0xFFFFFF;
                    var control = new Box(12 * scale, 12 * scale, 40 * scale, 40 * scale);
                    var found = Tracer.Trace(pixels, side, side, control, scale);
                    if (found.Path is null) { wrong.Add($"no shape on {name} at {scale * 100:0} %"); continue; }
                    foreach (var (step, seconds) in new[] { ("half", 0.2), ("done", 1.0), ("swap", 1.1) })
                    {
                        var view = new RingView { Width = 240, Height = 140 };
                        var words = view.Say("The like button is here");
                        var at = new Rect(100, 20, 40, 40);
                        var screen = new Rect(0, 0, 240, 140);
                        view.Put(Rect.Inflate(at, 8.5, 8.5), 18, new(120 - words.Width / 2, 84, words.Width, words.Height), (0, 1), scale);
                        view.Trace(step == "swap" ? null : found.Path, 1 / scale, at.TopLeft, screen, found.Dark, false);
                        view.Come(false);
                        for (var t = 0.0; t < Math.Min(1, seconds); t += 0.01) view.Step(0.01);
                        if (step == "swap") { view.Trace(found.Path, 1 / scale, at.TopLeft, screen, found.Dark, false); for (var t = 0; t < 10; t++) view.Step(0.01); }
                        var page = new Canvas { Width = 240, Height = 140, Background = ground };
                        var icon = new System.Windows.Shapes.Path { Data = Geometry.Parse("M32,43 L22,33 A6.5,6.5 0 0 1 32,24 A6.5,6.5 0 0 1 42,33 Z"), Stroke = ink, StrokeThickness = 2 };
                        Canvas.SetLeft(icon, 88); Canvas.SetTop(icon, 8);
                        page.Children.Add(icon); page.Children.Add(view);
                        page.Measure(new(240, 140)); page.Arrange(new(0, 0, 240, 140)); page.UpdateLayout();
                        var picture = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(240 * scale), (int)(140 * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                        picture.Render(page);
                        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));
                        using var file = File.Create(System.IO.Path.Combine(outDir, $"traced-{name}-{scale * 100:0}-{step}.png"));
                        png.Save(file);
                        made++;
                    }
                }
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException) { wrong.Add(e.Message); }
        return Task.FromResult((wrong.Count == 0, wrong.Count == 0 ? $"{made} pictures, a shape in each" : string.Join("; ", wrong)));
    }

    /// <summary>
    /// The real ring around a button of a real window: it stands around it, goes with it, lets a click through to it, does not take the front,
    /// is in no screenshot and not read by Cue, and goes when the button goes. The window belongs to a program of its own, as Cue never reads its own.
    /// </summary>
    public static async Task<(bool Ok, string Note)> TheRing(string outDir)
    {
        Directory.CreateDirectory(outDir);
        // As the owner has it. The checks before this one leave it off for their pictures.
        Stage.HideFromCapture = true;
        var wrong = new List<string>();
        const string script = """
            Add-Type -AssemblyName System.Windows.Forms
            $f = New-Object Windows.Forms.Form -Property @{ Text = 'Ring check'; Width = 640; Height = 420; StartPosition = 'Manual'; Left = 200; Top = 260 }
            $b = New-Object Windows.Forms.Button -Property @{ Text = 'Archive'; Left = 60; Top = 60; Width = 120; Height = 32 }
            $m = New-Object Windows.Forms.Button -Property @{ Text = 'Move'; Left = 60; Top = 300; Width = 120; Height = 32 }
            $m.Add_Click({ $f.Left += 120 })
            $b.Add_Click({ $f.Text = 'Clicked'; $b.Visible = $false })
            $f.Controls.AddRange(@($b, $m)); $f.Add_Shown({ $f.Activate() }); [Windows.Forms.Application]::Run($f)
            """;
        using var app = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-Sta", "-WindowStyle", "Hidden", "-Command", script }, CreateNoWindow = true, UseShellExecute = false })!;
        using var eyes = new Cue.App.Screen.Eyes();
        using var ring = new Ring(Dispatcher.CurrentDispatcher, eyes, () => new Settings());
        using var pointer = new CuePointer(Dispatcher.CurrentDispatcher, () => new Settings(), () => null);
        pointer.Join(ring);
        pointer.Begin();
        var seen = new List<bool>();
        ring.Sight += on => { lock (seen) seen.Add(on); };
        async Task<bool> Until(Func<bool> done, int ms) { for (var c = Stopwatch.StartNew(); c.ElapsedMilliseconds < ms; await Task.Delay(30)) if (done()) return true; return done(); }
        static void Press(double x, double y)
        {
            System.Windows.Forms.Cursor.Position = new((int)x, (int)y);
            Fence.Pointer();
            mouse_event(2, 0, 0, 0, 0); mouse_event(4, 0, 0, 0, 0);
        }
        try
        {
            ScreenState state = ScreenState.None;
            // A look that begins just before the window comes up is one of the desktop, although the button has the keyboard already.
            for (var i = 0; i < 40 && !(state.Title == "Ring check" && state.Controls.Any(c => c.Label == "Archive")); i++) { await Task.Delay(250); state = await eyes.LookAsync(false, CancellationToken.None); }
            if (state.Controls.FirstOrDefault(c => c.Label == "Archive") is not { } button) return (false, "the window of the check never came up");
            var front = UiNative.GetForegroundWindow();
            ring.Show(new("Click Archive", button.Box, state, button));
            if (!await Until(() => ring.Now is not null && ring.View.Up && !ring.View.Moving, 3000)) return (false, "the ring never came");
            // Cue's own pointer sets off with the ring, points at the same button, and Windows looks through both.
            if (pointer.Motion.Dark) wrong.Add("Cue's pointer does not set off with the ring");
            if (!await Until(() => !pointer.Motion.Dark && !pointer.Motion.Moving, 1500)) wrong.Add("Cue's pointer does not come to rest at the ring");
            var tip = pointer.Motion.Target;
            if (Math.Abs(tip.X - button.Box.MidX) > button.Box.W || Math.Abs(tip.Y - button.Box.MidY) > button.Box.H * 1.5) wrong.Add($"Cue's pointer is at {tip.X},{tip.Y} and the button at {button.Box}");
            foreach (var (px, py) in new[] { (tip.X, tip.Y), (button.Box.MidX, button.Box.MidY) })
                if (Cue.App.Screen.AppWindow.Own(Cue.App.Screen.ScreenNative.WindowFromPoint(new() { X = (int)px, Y = (int)py }))) wrong.Add($"Windows finds a window of Cue at {px},{py}");
            // Only for the picture of this check.
            UiNative.Hide(ring.Handle, false);
            await Task.Delay(300);
            Screen(System.IO.Path.Combine(outDir, "live-ring.png"));
            UiNative.Hide(ring.Handle, true);
            if (UiNative.GetForegroundWindow() != front) wrong.Add("it took the front");
            var again = await eyes.LookAsync(true, CancellationToken.None);
            if (again.Handle != state.Handle || (again.Text ?? "").Contains("Click Archive") || again.Controls.Any(c => c.Label.Contains("Click Archive"))) wrong.Add("Cue reads its own ring");

            // The window moves: the ring goes with it.
            var move = state.Controls.First(c => c.Label == "Move");
            var before = ring.Now!.Value;
            Press(move.Box.MidX, move.Box.MidY);
            if (!await Until(() => ring.Now is { } n && Math.Abs(n.X - before.X - 120) < 3, 2000)) wrong.Add($"it did not go with its window ({before.X} to {ring.Now?.X})");
            await Task.Delay(400);

            // A click in the middle of it lands on the button, and with the button the ring goes.
            var at = ring.Now ?? before;
            Press(at.MidX, at.MidY);
            if (!await Until(() => { app.Refresh(); return app.HasExited || ring.Now is null; }, 3000)) wrong.Add($"it stays although its button is gone, or the click did not come through (the title is \"{app.MainWindowTitle}\")");
            if (!await Until(() => ring.View.Dark, 1000)) wrong.Add("it can still be seen");
            lock (seen) if (!seen.SequenceEqual([true, false])) wrong.Add("it said: " + string.Join(", ", seen));
        }
        finally { Stage.HideFromCapture = false; ring.Hide(); try { app.Kill(true); } catch (InvalidOperationException) { } }
        return (wrong.Count == 0, wrong.Count == 0 ? "it stands around the button, goes with it, lets the click through and leaves with it" : string.Join("; ", wrong));
    }

    /// <summary>Cue's own pointer on the point of a click and at a ripple, over a light and a dark app, in all colours, at the scales Windows has.</summary>
    public static Task<(bool Ok, string Note)> CuePointerPictures(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var made = 0;
        try
        {
            foreach (var (name, palette) in new[] { ("light", Palette.Light), ("dark", Palette.Night), ("contrast", Palette.Contrast(Colors.Black, Colors.White, Colors.Cyan, Colors.Black, Colors.Yellow)) })
                foreach (var scale in new[] { 1, 1.25, 1.5, 1.75 })
                    foreach (var ripple in new double?[] { null, 0.4 })
                    {
                        Theme.Force(palette);
                        Pair(System.IO.Path.Combine(outDir, $"pointer-{name}-{scale * 100:0}{(ripple is null ? "" : "-click")}.png"), 104, 104, scale, () =>
                        {
                            var view = new CuePointerView { Width = 104, Height = 104 };
                            return (view, () =>
                            {
                                var spot = PointerSpot.On(500, 500, new(0, 0, 1920, 1080), scale);
                                view.Put(new(spot.X, spot.Y, spot.Heading, 1, 1, scale, 500, 500, ripple), (spot.X, spot.Y), 52, scale);
                            });
                        });
                        made++;
                    }
        }
        finally { Theme.Force(null); }
        return Task.FromResult((true, $"{made} pictures"));
    }

    /// <summary>
    /// The real window of Cue's own pointer: it comes to where it is told, lets clicks through, is in no screenshot, leaves the front and the
    /// real pointer alone, draws no frame while it rests, and is gone at the end. Nothing is clicked.
    /// </summary>
    public static async Task<(bool Ok, string Note)> TheCuePointer(string outDir)
    {
        // As the owner has it. The checks before this one leave it off for their pictures.
        Stage.HideFromCapture = true;
        try { return await ItComesPointsAndGoes(); }
        finally { Stage.HideFromCapture = false; }
    }

    private static async Task<(bool Ok, string Note)> ItComesPointsAndGoes()
    {
        var wrong = new List<string>();
        using var pointer = new CuePointer(Dispatcher.CurrentDispatcher, () => new Settings(), () => null);
        async Task<bool> Until(Func<bool> done, int ms) { for (var c = Stopwatch.StartNew(); c.ElapsedMilliseconds < ms; await Task.Delay(20)) if (done()) return true; return done(); }
        var front = UiNative.GetForegroundWindow();
        UiNative.GetCursorPos(out var mouse);
        pointer.FlyTo(300, 300);
        await Task.Delay(60);
        if (!pointer.Motion.Dark) wrong.Add("it comes without a request");
        pointer.Begin(); pointer.FlyTo(300, 300); pointer.Click();
        if (!await Until(() => !pointer.Motion.Dark && !pointer.Motion.Moving, 3000)) return (false, "it never came to rest");
        await Task.Delay(100);
        var spot = pointer.Motion.Target;
        UiNative.GetWindowRect(pointer.Handle, out var at);
        if (Math.Abs((at.Left + at.Right) / 2.0 - spot.X) > 1 || Math.Abs((at.Top + at.Bottom) / 2.0 - spot.Y) > 1) wrong.Add($"its window is at {at.Left},{at.Top} {at.Width}x{at.Height}, its tip should be at {spot.X},{spot.Y}");
        if (!UiNative.GetWindowDisplayAffinity(pointer.Handle, out var hidden) || hidden != UiNative.WDA_EXCLUDEFROMCAPTURE) wrong.Add("it is in screenshots");
        const long through = UiNative.WS_EX_TRANSPARENT | UiNative.WS_EX_LAYERED | UiNative.WS_EX_NOACTIVATE;
        if (((long)UiNative.GetWindowLongPtr(pointer.Handle, UiNative.GWL_EXSTYLE) & through) != through) wrong.Add("it does not let everything through");
        if (UiNative.GetForegroundWindow() != front) wrong.Add("it took the front");
        UiNative.GetCursorPos(out var after);
        if (after.X != mouse.X || after.Y != mouse.Y) wrong.Add("the real pointer moved");
        pointer.End();
        if (!await Until(() => pointer.Motion.Dark && pointer.Asleep, 3000)) wrong.Add("it stays after the end, or goes on drawing");
        return (wrong.Count == 0, wrong.Count == 0 ? "it comes, points, rests and goes, and touches nothing" : string.Join("; ", wrong));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, uint data, nuint extra);

    /// <summary>
    /// While a download runs, the windows hear "changed" several times a second. A button must stay the same one through
    /// that, or a click between press and release is lost; and "Delete it?" must not forget that it was asked.
    /// </summary>
    public static async Task<(bool Ok, string Note)> ClicksSurviveProgress(string outDir)
    {
        var wrong = new List<string>();
        var welcome = new PretendWelcome { Speech = new(false, true, 0.1, "Downloading"), Claude = new(BrainState.NotInstalled) };
        var window = new WelcomeWindow(welcome);
        window.Show();
        Button Named(System.Windows.Window w, string name) => Inside<Button>(w).First(b => b.Content as string == name || System.Windows.Automation.AutomationProperties.GetName(b) == name);
        async Task Same(System.Windows.Window w, string where, Action change, params string[] names)
        {
            await Task.Delay(150);
            var were = names.Select(n => Named(w, n)).ToList();
            change();
            await Task.Delay(150);
            for (var i = 0; i < names.Length; i++) if (Inside<Button>(w).All(b => b != were[i])) wrong.Add($"{names[i]} on {where} was replaced");
        }
        await Same(window, "the first page", welcome.Tell, "Copy", "Check again", "Skip for now");
        window.Go(2);
        await Same(window, "the speech page", () => { foreach (var f in new[] { 0.2, 0.3, 0.4 }) { welcome.Speech = new(false, true, f, "Downloading"); welcome.Tell(); } }, "Stop", "Next", "Back");
        if (!Inside<TextBlock>(window).Any(t => t.Text == "Downloading, 40%")) wrong.Add("the progress does not move");
        welcome.Speech = new(true);
        welcome.Tell();
        await Task.Delay(150);
        if (Inside<Button>(window).All(b => b.Content as string != "Next")) wrong.Add("the page does not see that the download is done");
        window.Close();
        await Task.Delay(100);
        if (welcome.Finished != false) wrong.Add("closing the welcome window early counted as done");

        var model = new PretendSettings();
        var settings = new SettingsWindow(model);
        settings.Show();
        settings.Go(4);
        await Task.Delay(300);
        var delete = Inside<Button>(settings).First(b => b.Content as string == "Delete");
        delete.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Same(settings, "the scenes page", model.Tell, "Open Thesis", "Rename Thesis");
        if (delete.Content as string != "Delete it?" || Inside<Button>(settings).All(b => b != delete)) wrong.Add("a question before deleting was forgotten");
        settings.Close();
        return (wrong.Count == 0, wrong.Count == 0 ? "the same buttons stand there after the model changed, and the texts moved on" : string.Join("; ", wrong));
    }

    /// <summary>What one second of the stage costs as it is now: how often the dots are drawn, and the time of all processors.</summary>
    private static async Task<string> Cost(Stage stage, string what)
    {
        using var me = Process.GetCurrentProcess();
        var (busy, bytes, drawn) = (me.TotalProcessorTime, GC.GetTotalAllocatedBytes(), stage.View.Pictures);
        await Task.Delay(1000);
        me.Refresh();
        return $"{what}: {stage.View.Pictures - drawn} pictures, {(me.TotalProcessorTime - busy).TotalMilliseconds:0} ms of processor, {(GC.GetTotalAllocatedBytes() - bytes) / 1024} KB";
    }

    /// <summary>How even the frames are while the panel grows and shrinks for a second.</summary>
    private static async Task<string> Smoothness(Stage stage)
    {
        var gaps = new List<double>();
        var last = TimeSpan.Zero;
        void Count(object? s, EventArgs e)
        {
            var at = ((RenderingEventArgs)e).RenderingTime;
            if (at != last && last != TimeSpan.Zero) gaps.Add((at - last).TotalMilliseconds);
            last = at;
        }
        CompositionTarget.Rendering += Count;
        for (var i = 0; i < 4; i++) { stage.Render(new() { Mode = Mode.Listening, Heard = i % 2 == 0 ? LongWords : "what is the weather in" }); await Task.Delay(250); }
        CompositionTarget.Rendering -= Count;
        gaps.Sort();
        return $"{gaps.Count} frames in a second of movement, the slowest 5% took {(gaps.Count == 0 ? 0 : gaps[(int)(gaps.Count * 0.95)]):0} ms";
    }

    /// <summary>
    /// Twelve drops as the owner sees them, frame by frame. How even the frames are is up to the machine too, and is told for
    /// comparing. What must hold everywhere: on its way down nothing is drawn anew and the screen is not read, only moved.
    /// </summary>
    public static async Task<(bool Ok, string Note)> TheDropIsCheap(string outDir)
    {
        Stage.HideFromCapture = true;
        try
        {
            using var stage = new Stage(Dispatcher.CurrentDispatcher, () => new Settings { Sounds = false });
            await Task.Delay(1500);
            using var talk = new Timer(_ => stage.Level(0.25 + 0.5 * Math.Abs(Math.Sin(Environment.TickCount64 / 130.0))), null, 0, 33);
            using var me = Process.GetCurrentProcess();
            List<double> gaps = [], longest = [], cost = [];
            List<int> drawn = [], reads = [], frames = [];
            TimeSpan last = default;
            var clock = Stopwatch.StartNew();
            void Count(object? s, EventArgs e)
            {
                var at = ((RenderingEventArgs)e).RenderingTime;
                if (at == last) return;
                if (last != default) gaps.Add((at - last).TotalMilliseconds);
                last = at;
            }
            var all = new List<double>();
            for (var i = 0; i < 12; i++)
            {
                gaps.Clear();
                last = default;
                me.Refresh();
                var busy = me.TotalProcessorTime;
                stage.Render(new() { Mode = Mode.Listening });
                // The first tenth of a second is for putting it there; what the eye follows comes after.
                await Task.Delay(100);
                var (d, r) = (Glass.Drawn, Frost.Reads);
                CompositionTarget.Rendering += Count;
                await Task.Delay(350);
                CompositionTarget.Rendering -= Count;
                (d, r) = (Glass.Drawn - d, Frost.Reads - r);
                me.Refresh();
                cost.Add((me.TotalProcessorTime - busy).TotalMilliseconds);
                drawn.Add(d); reads.Add(r); frames.Add(gaps.Count);
                if (gaps.Count > 0) longest.Add(gaps.Max());
                all.AddRange(gaps);
                stage.Render(new());
                await Task.Delay(550);
            }
            all.Sort();
            double At(List<double> of, double part) => of.Count == 0 ? 0 : of.Order().ElementAt((int)((of.Count - 1) * part));
            var usual = At(all, 0.5);
            var late = all.Count(g => g > usual * 1.5);
            var dpi = VisualTreeHelper.GetDpi(stage.View).DpiScaleX;
            var cheap = drawn.Order().ElementAt(6) <= 6 && reads.Order().ElementAt(6) <= 2;
            return (cheap, $"in 350 ms on the way: {frames.Average():0.0} frames, {usual:0.0} ms apart, {late} of {all.Count} late, the longest of a drop {At(longest, 0.5):0} ms (worst {longest.DefaultIfEmpty(0).Max():0}); glass drawn {drawn.Average():0.0} times, screen read {reads.Average():0.0} times; {cost.Average():0} ms of processor a drop; scale {dpi:0.00}, tier {RenderCapability.Tier >> 16}");
        }
        finally { Stage.HideFromCapture = false; }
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

        stage.Render(new() { Mode = Mode.Asking, Line = "Empty the recycle bin?", YesNo = true });     // shown by the conductor first
        await Task.Delay(200);
        var act = Acting(stage);
        var no = stage.ConfirmAsync("Empty the recycle bin?", null, default);
        await Task.Delay(300);
        if (Acting(stage) != act) wrong.Add("the same question was built twice");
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

        // The owner holds the talk key while a question is up: it must look like listening, and the question must wait.
        stage.Render(new() { Mode = Mode.Asking, Line = "Send it?", Detail = Message, YesNo = true });
        var spoken = stage.ConfirmAsync("Send it?", Message, default);
        await Task.Delay(300);
        string Note() => string.Join(" / ", Inside<TextBlock>(stage.View).Select(t => t.Text));
        if (stage.View.Look is not OrbLook.Waiting || !Note().Contains("Or say it", StringComparison.Ordinal)) wrong.Add("the question does not say that it can be answered by voice");
        stage.Render(new() { Mode = Mode.Listening, Line = "Send it?" });
        await Task.Delay(200);
        if (stage.View.Look is not OrbLook.Listening || !Note().Contains("Listening", StringComparison.Ordinal)) wrong.Add("nothing shows that the answer is listened to");
        stage.Render(new() { Mode = Mode.Listening, Heard = "yes please", Line = "Send it?" });
        await Task.Delay(200);
        if (!Note().Contains("yes please", StringComparison.Ordinal)) wrong.Add("the spoken answer is not shown");
        Screen(System.IO.Path.Combine(outDir, "live-asking-voice.png"));
        if (spoken.IsCompleted) wrong.Add("listening ended the question");
        stage.Render(new() { Mode = Mode.Asking, Line = "Send it?", Detail = Message, YesNo = true });         // nothing was said after all
        await Task.Delay(200);
        if (stage.View.Look is not OrbLook.Waiting || Note().Contains("yes please", StringComparison.Ordinal)) wrong.Add("after listening the question does not come back");
        Press(stage, "No");
        if (await spoken.WaitAsync(TimeSpan.FromSeconds(2))) wrong.Add("No after listening said yes");

        var words = stage.AskAsync("Which Sam do you mean?", default);
        await Task.Delay(500);
        Screen(System.IO.Path.Combine(outDir, "live-asking-words.png"));
        Type(stage, "Sam Ortiz");
        if (await words.WaitAsync(TimeSpan.FromSeconds(2)) != "Sam Ortiz") wrong.Add("the typed answer did not arrive");

        // Enter and Esc as the keyboard hook sees them. (Keys sent by a program are ignored on purpose, so SendInput cannot test this.)
        const int down = UiNative.WM_KEYDOWN, up = UiNative.WM_KEYUP;
        const uint enter = 0x0D, esc = 0x1B, letter = 0x41;
        async Task Keyboard(string what, bool? expected, bool keepsLast, params (int Message, uint Key, uint Flags, int WaitMs)[] presses)
        {
            bool? said = null;
            var kept = false;
            using var k = new AnswerKeys(yes => said = yes);
            foreach (var p in presses) { await Task.Delay(p.WaitMs); kept = k.Handle(p.Message, new() { vkCode = p.Key, flags = p.Flags }); }
            if (said != expected || kept != keepsLast) wrong.Add($"{what}: answer {said?.ToString() ?? "none"}, kept from the app {kept}");
        }
        await Keyboard("Enter after a moment", true, true, (down, enter, 0, 1300), (up, enter, 0, 0));
        await Keyboard("Enter at once", null, false, (down, enter, 0, 50));
        await Keyboard("Enter sent by a program", null, false, (down, enter, UiNative.LLKHF_INJECTED, 1300));
        await Keyboard("Enter while typing", null, false, (down, letter, 0, 1300), (up, letter, 0, 0), (down, enter, 0, 200));
        await Keyboard("Esc at once", false, true, (down, esc, 0, 20), (up, esc, 0, 0));
        await Keyboard("a letter", null, false, (down, letter, 0, 1300));
        stage.Render(new());
        await Task.Delay(300);
        return (wrong.Count == 0, wrong.Count == 0 ? "yes, no, stopped, waiting, hidden, spoken and typed all end right; Enter and Esc count only when they are meant" : string.Join("; ", wrong));
    }

    /// <summary>
    /// The overlay never takes the focus, lets clicks through while Cue acts, takes them on a card only while the pointer is
    /// on it, and an answer waits as long as the pointer is there.
    /// </summary>
    public static async Task<(bool Ok, string Note)> FocusAndPointer(string outDir)
    {
        var other = new Window { Width = 500, Height = 300, Left = 100, Top = 100, Title = "The app below", Content = new TextBox() };
        other.Show();
        other.Activate();
        await Task.Delay(400);
        using var stage = new Stage(Dispatcher.CurrentDispatcher, () => new Settings { Sounds = false });
        await Task.Delay(1200);
        var wrong = new List<string>();
        var left = 0;
        stage.Left += () => left++;
        var hwnd = stage.Handle;
        long Style() => UiNative.GetWindowLongPtr(hwnd, UiNative.GWL_EXSTYLE);
        bool Through() => (Style() & UiNative.WS_EX_TRANSPARENT) != 0;
        void Point(double x, double y) => System.Windows.Forms.Cursor.Position = new((int)x, (int)y);
        (double X, double Y) Middle()
        {
            UiNative.GetWindowRect(hwnd, out var r);
            var scale = VisualTreeHelper.GetDpi(stage.View).DpiScaleX;
            var p = stage.View.Panel;
            return (r.Left + (p.Left + p.Width / 2) * scale, r.Top + (p.Top + p.Height / 2) * scale);
        }
        Point(5, 5);

        foreach (var show in new Show[] { new() { Mode = Mode.Listening }, new() { Mode = Mode.Acting, Line = "Opening Spotify" }, new() { Mode = Mode.Answer, Line = "Eight fluid ounces." } })
        {
            stage.Render(show);
            await Task.Delay(300);
            if (!other.IsActive) { wrong.Add($"{show.Mode} took the focus"); other.Activate(); }
            if (!Through()) wrong.Add($"{show.Mode} catches the pointer although it is elsewhere");
        }
        if ((Style() & UiNative.WS_EX_NOACTIVATE) == 0 || (Style() & UiNative.WS_EX_TOOLWINDOW) == 0) wrong.Add("the overlay can be activated or shows in Alt+Tab");

        stage.Render(new() { Mode = Mode.Acting, Line = "Pressing play" });
        await Task.Delay(300);
        var (x, y) = Middle();
        Point(x, y);
        await Task.Delay(200);
        if (!Through()) wrong.Add("a click of Cue's own would hit the overlay");

        stage.Render(new() { Mode = Mode.Answer, Line = "Eight." });           // this one leaves after 4 seconds
        await Task.Delay(600);
        if (!Through()) wrong.Add("a pointer that only rested there catches clicks meant for the app below");
        (x, y) = Middle();
        Point(x + 10, y);
        await Task.Delay(200);
        if (Through()) wrong.Add("the pointer goes through the card it is on");
        // Between the words there is only glass. A click there is on the card all the same, and one beside it is on the app below.
        bool Mine(double left, double top)
        {
            UiNative.GetWindowRect(hwnd, out var r);
            var scale = VisualTreeHelper.GetDpi(stage.View).DpiScaleX;
            return Cue.App.Screen.ScreenNative.WindowFromPoint(new() { X = (int)(r.Left + left * scale), Y = (int)(r.Top + top * scale) }) == hwnd;
        }
        void Edges(string what)
        {
            var p = stage.View.Panel;
            foreach (var (dx, dy) in new[] { (12.0, p.Height / 2), (p.Width - 12, p.Height / 2), (p.Width / 2, 3.0), (p.Width / 2, p.Height - 3) })
                if (!Mine(p.Left + dx, p.Top + dy)) wrong.Add($"a click on the glass of {what} at {dx:0},{dy:0} goes to the app below");
            // Where Cue draws the glass itself, its shadow is in the same window, and Windows finds it there. That window lets everything through as soon as the pointer is off the glass.
            if (stage.Lens is null) return;
            foreach (var (dx, dy) in new[] { (-14.0, p.Height / 2), (p.Width + 14, p.Height / 2), (p.Width / 2, p.Height + 14) })
                if (Mine(p.Left + dx, p.Top + dy)) wrong.Add($"a click beside {what} at {dx:0},{dy:0} is caught");
        }
        Edges("an answer");
        await Task.Delay(5500);
        if (!stage.Visible) wrong.Add("the answer left while the pointer was on it");
        Point(5, 5);
        await Task.Delay(5500);
        if (stage.Visible || left != 1) wrong.Add($"the answer did not leave by itself (Left came {left} times)");

        // The words before a long card stay until the request is done, and have their whole time then.
        stage.Render(new() { Mode = Mode.Answer, Line = "Eight.", More = true });
        await Task.Delay(5500);
        if (!stage.Visible || left != 1) wrong.Add("an answer went away while its request still ran");
        stage.Render(new() { Mode = Mode.Answer, Line = "Eight." });
        await Task.Delay(5500);
        if (stage.Visible || left != 2) wrong.Add("the answer did not leave after its request was done");
        stage.OpenTypeBox();
        await Task.Delay(700);
        Edges("the typing box");
        stage.ToggleTypeBox();
        await Task.Delay(400);
        if (stage.Visible) wrong.Add("an old answer came back with the typed box");
        other.Activate();

        // The conductor has a time of its own for an answer, and says Hidden when it is over.
        async Task Rest()
        {
            Point(5, 5);
            stage.Render(new() { Mode = Mode.Answer, Line = "Eight." });
            await Task.Delay(500);
            (x, y) = Middle();
            Point(x, y);
            await Task.Delay(200);
            stage.Render(new());
            await Task.Delay(400);
        }
        await Rest();
        if (!stage.Visible) wrong.Add("the answer was taken away from under the pointer");
        stage.Dismiss();
        await Task.Delay(400);
        if (stage.Visible) wrong.Add("Esc did not take the answer away");
        await Rest();
        Point(5, 5);
        await Task.Delay(5000);
        if (stage.Visible) wrong.Add("the kept answer did not leave after the pointer did");
        // A pointer that lay there before the answer came does not hold it.
        Point(x, y);
        await Task.Delay(150);
        stage.Render(new() { Mode = Mode.Answer, Line = "Eight." });
        await Task.Delay(600);
        stage.Render(new());
        await Task.Delay(400);
        if (stage.Visible) wrong.Add("a pointer that only rested there kept the answer");
        await Task.Delay(300);
        if (!stage.Asleep) wrong.Add("frames or timers go on while the stage is dark");
        other.Close();
        return (wrong.Count == 0, wrong.Count == 0 ? "no focus taken, clicks go through, a card waits for the pointer and then leaves, nothing runs in the dark" : string.Join("; ", wrong));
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
        // As the conductor does.
        stage.Submitted += t => { sent.Add(t); frontWhenSent = other.IsActive; stage.Lines.Sent(t); stage.Lines.Began(t, spoken: false, sent.Count); };
        // A request that runs holds still from "opened" to "put away" or the line that was sent.
        var typing = new List<bool>();
        stage.Typing += typing.Add;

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
        if (Acting(stage) is not PillAct) wrong.Add("the stage does not think about the typed line");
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
        if (!typing.SequenceEqual([true, false, true, true, false])) wrong.Add($"the box told {string.Join(", ", typing)}");

        // What was heard is in it, and it lies over a question that waits and is not answered by it.
        stage.Lines.Began("email pam the report", spoken: true, 7);
        stage.Render(new() { Mode = Mode.Asking, Heard = "email pam the report", Line = "Send it?", YesNo = true });
        using var stop = new CancellationTokenSource();
        var asked = stage.ConfirmAsync("Send it?", null, stop.Token);
        await Task.Delay(400);
        stage.ToggleTypeBox();
        await Task.Delay(400);
        if ((Acting(stage) as TypeAct)?.Box is not { Text: "email pam the report", CaretIndex: 20, SelectionLength: 0, IsKeyboardFocused: true }) wrong.Add("the heard words are not ready to be put right");
        Screen(System.IO.Path.Combine(outDir, "live-correcting.png"));
        stage.ToggleTypeBox();
        await Task.Delay(400);
        if (Acting(stage) is not ConfirmAct || asked.IsCompleted) wrong.Add("the question did not come back");
        stage.ToggleTypeBox();
        await Task.Delay(400);
        if (Acting(stage) is TypeAct) Type(stage, "email sam the report"); else wrong.Add("the box did not open over the question again");
        await Task.Delay(400);
        if (sent is not [_, "email sam the report"] || asked.IsCompleted) wrong.Add("the corrected words did not arrive, or answered the question");
        stop.Cancel();
        if (await asked.WaitAsync(TimeSpan.FromSeconds(2))) wrong.Add("the corrected words said yes");
        await Task.Delay(300);
        if (stage.Asking || Acting(stage) is not PillAct) wrong.Add("the old question is still there");
        // A question for words has a box itself. What was typed there so far is kept, and is no request.
        stage.Lines.Began("text sam i am late", spoken: true, 8);
        var which = stage.AskAsync("Which Sam?", default);
        await Task.Delay(400);
        if (Acting(stage) is TypeAct answer) answer.Box.Text = "Sam Or";
        stage.ToggleTypeBox();
        await Task.Delay(400);
        if ((Acting(stage) as TypeAct)?.Box.Text != "text sam i am late") wrong.Add("the heard words did not take the place of the answer");
        stage.ToggleTypeBox();
        await Task.Delay(400);
        if (Acting(stage) is not TypeAct { Question: "Which Sam?", Box.Text: "Sam Or" }) wrong.Add("the half answer was lost");
        else Type(stage, "Sam Ortiz");
        if (await which.WaitAsync(TimeSpan.FromSeconds(3)) != "Sam Ortiz") wrong.Add("the answer did not arrive");
        if (sent.Count != 2) wrong.Add("the answer was sent as a request");
        stage.Render(new());
        await Task.Delay(300);
        if (!focus) wrong.Add("the box had no focus");
        if (!frontWhenSent) wrong.Add("the app below was not in front again when the line was sent");
        other.Close();
        return (wrong.Count == 0, wrong.Count == 0 ? "opens focused, keeps, sends, recalls, closes, gives the focus back, holds what was heard, and lies over a question without answering it" : string.Join("; ", wrong));
    }

    /// <summary>Windows goes dark at sunset while something is up: it changes its colours and nothing else. What was typed stays, and a question can still be answered.</summary>
    public static async Task<(bool Ok, string Note)> ColoursChangeWhileItIsUp(string outDir)
    {
        Directory.CreateDirectory(outDir);
        Stage.HideFromCapture = false;
        var wrong = new List<string>();
        using var stage = new Stage(Dispatcher.CurrentDispatcher, () => new Settings { Sounds = false });
        await Task.Delay(1200);
        try
        {
            Theme.Force(Palette.Light);
            var yes = stage.ConfirmAsync("Send this message to Mara?", Message, default);
            await Task.Delay(600);
            Theme.Force(Palette.Night);
            await Task.Delay(400);
            Screen(System.IO.Path.Combine(outDir, "live-dark-question.png"));
            if (yes.IsCompleted) wrong.Add("the question ended");
            if (Inside<TextBlock>(stage.View).FirstOrDefault(t => t.Text.StartsWith("Send this", StringComparison.Ordinal))?.Foreground != Palette.Night.Ink) wrong.Add("the question kept its old colours");
            Press(stage, "Yes");
            if (!await yes.WaitAsync(TimeSpan.FromSeconds(2))) wrong.Add("Yes did not count after the change");

            stage.Render(new());
            await Task.Delay(600);
            stage.OpenTypeBox();
            await Task.Delay(500);
            var box = ((TypeAct)Acting(stage)!).Box;
            box.Text = "half a thought";
            box.CaretIndex = 4;
            Theme.Force(Palette.Light);
            await Task.Delay(400);
            var now = (Acting(stage) as TypeAct)?.Box;
            if (now is null || now == box || now.Text != "half a thought" || now.CaretIndex != 4) wrong.Add($"the typed line is now \"{now?.Text}\" with the cursor at {now?.CaretIndex}");
            var sent = "";
            stage.Submitted += t => sent = t;
            Type(stage, "volume 40");
            await Task.Delay(500);
            if (sent != "volume 40") wrong.Add("the box does not send after the change");

            stage.Render(new() { Mode = Mode.Answer, Line = "Dry except Thursday, when it rains from noon.", Card = Weather });
            stage.Toast("Pasta", "Your 10 minute timer is done.");
            await Task.Delay(500);
            Theme.Force(Palette.Night);
            await Task.Delay(400);
            if (Acting(stage) is not AnswerAct || !stage.View.NoteUp || !Inside<TextBlock>(stage.View).Any(t => t.Text == "Pasta" && t.Foreground == Palette.Night.Ink)) wrong.Add("the answer or the message did not come through the change");
            stage.Render(new());
        }
        finally { Theme.Force(null); }
        return (wrong.Count == 0, wrong.Count == 0 ? "a question, a half typed line, an answer and a message all come through it" : string.Join("; ", wrong));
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
        if (Program.NoShot) return;
        var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        using var image = new System.Drawing.Bitmap(b.Width, b.Height);
        using (var g = System.Drawing.Graphics.FromImage(image)) g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size);
        image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    private static StageView Fresh(double width, double height) => new() { Width = width, Height = height };

    /// <summary>
    /// The orb by itself: every look, calm ones too, the ring, trouble, and how the dots go from one look to the next, on a light and a
    /// dark ground at three sizes, and in high contrast. And what a picture does not show: each pixel is the one that was
    /// painted wherever the orb stands, on the real screen too, reduced motion comes to rest, and a frame costs next to nothing.
    /// </summary>
    public static async Task<(bool Ok, string Note)> OrbPictures(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var wrong = new List<string>();
        var looks = Enum.GetValues<OrbLook>();
        static Orb Still(OrbLook look, double scale, double? ring = null, bool trouble = false, bool calm = false)
        {
            var orb = new Orb { Look = look, Level = 0.6, Ring = ring, Trouble = trouble, Calm = calm, Sharpness = scale };
            orb.Settle(1.35);
            return orb;
        }
        // The orb at moments after its look became another one.
        static IEnumerable<Orb> Way(OrbLook from, OrbLook to, double scale) => new[] { 0, 6, 12, 18, 24, 30, 36, 62 }.Select(frames =>
        {
            var orb = Still(from, scale);
            orb.Look = to;
            for (var n = 0; n < frames; n++) orb.Step(1 / 60.0);
            return orb;
        });
        try
        {
            foreach (var (name, palette, ground) in new[] { ("light", Palette.Light, Brushes.White), ("dark", Palette.Night, Brushes.Black), ("contrast", Palette.Contrast(Colors.Black, Colors.White, Colors.Cyan, Colors.Black, Colors.Yellow), Brushes.Black) })
                foreach (var scale in new[] { 1, 1.5, 3 })
                {
                    if (palette.HighContrast && scale != 1) continue;
                    Theme.Forced = palette;
                    var rows = new List<IEnumerable<Orb>>
                    {
                        looks.Select(l => Still(l, scale)),
                        looks.Select(l => Still(l, scale, calm: true)),
                        new double?[] { 0, 0.02, 0.25, 0.5, 0.75, 0.98, 1 }.Select(r => Still(OrbLook.Waiting, scale, r)).Concat([Still(OrbLook.Slow, scale, trouble: true), Still(OrbLook.Slow, scale, 0.4, true)]),
                        Way(OrbLook.Searching, OrbLook.Clicking, scale), Way(OrbLook.Clicking, OrbLook.Typing, scale), Way(OrbLook.Typing, OrbLook.Waiting, scale),
                    };
                    var sheet = new StackPanel { Background = ground };
                    foreach (var row in rows)
                    {
                        var line = new StackPanel { Orientation = Orientation.Horizontal };
                        foreach (var orb in row) line.Children.Add(orb);
                        sheet.Children.Add(line);
                    }
                    Draw(System.IO.Path.Combine(outDir, $"orb-{name}-{scale * 100:0}.png"), sheet, 76 * looks.Length, 76 * rows.Count, scale);
                }

            // Every pixel of it, against the painter, at the scales Windows has and at places between the pixels.
            Theme.Forced = Palette.Light;
            // The largest difference of a colour, when the middle of the picture lies at one of the four corners of pixels around this place.
            static int Miss(byte[] seen, int across, double middleX, double middleY, byte[] want, int wide, int ground, double within)
            {
                int From(int left, int top)
                {
                    var most = 0;
                    for (var y = 0; y < wide; y++)
                        for (var x = 0; x < wide; x++)
                        {
                            if (Math.Pow(x + 0.5 - wide / 2.0, 2) + Math.Pow(y + 0.5 - wide / 2.0, 2) > within * within) continue;
                            if (x + left < 0 || y + top < 0 || x + left >= across || y + top >= across) return 255;
                            int a = ((y + top) * across + x + left) * 4, b = (y * wide + x) * 4;
                            for (var c = 0; c < 3; c++) most = Math.Max(most, Math.Abs(seen[a + c] - (want[b + c] + ground * (255 - want[b + 3]) / 255)));
                        }
                    return most;
                }
                return new[] { Math.Floor(middleX), Math.Ceiling(middleX) }.SelectMany(x => new[] { Math.Floor(middleY), Math.Ceiling(middleY) }.Select(y => From((int)x - wide / 2, (int)y - wide / 2))).Min();
            }
            foreach (var scale in new[] { 1, 1.25, 1.5, 1.75, 2 })
                foreach (var off in new[] { 0, 3.3, 14.6 })
                {
                    var twin = new Bead { Look = OrbLook.Reading, Level = 0.6 };
                    twin.Settle(1.35);
                    var want = twin.Paint(scale, Palette.Light.Bead, Palette.Light.BeadTrouble);
                    var orb = Still(OrbLook.Reading, scale);
                    (orb.HorizontalAlignment, orb.VerticalAlignment, orb.Margin) = (HorizontalAlignment.Left, VerticalAlignment.Top, new(off + 30, off / 2 + 30, 0, 0));
                    var all = (int)(180 * scale);
                    var seen = new byte[all * all * 4];
                    Shot(new Grid { Children = { orb } }, 180, 180, scale).CopyPixels(seen, all * 4, 0);
                    var miss = Miss(seen, all, (off + 68) * scale, (off / 2 + 68) * scale, want, twin.Wide, 0, 58 * scale);
                    if (miss > 1) wrong.Add($"at {scale * 100}% and {off} the orb is up to {miss} of 255 off");
                }

            // On the real screen: frames only change the sheet, and WPF has to show that by itself.
            var shown = new Orb();
            var window = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.White, Topmost = true, ShowActivated = false, ShowInTaskbar = false, Left = 200, Top = 200, Width = 130, Height = 130, Content = shown };
            window.Show();
            await Task.Delay(300);
            var same = new Bead();
            foreach (var look in new[] { OrbLook.Searching, OrbLook.Typing })
            {
                shown.Look = look; same.Look = look;
                for (var n = 0; n < 50; n++) { shown.Step(0.016); same.Step(0.016); if (n % 10 == 0) await Task.Delay(20); }
            }
            var dpi = VisualTreeHelper.GetDpi(shown).DpiScaleX;
            var painted = same.Paint(dpi, Palette.Light.Bead, Palette.Light.BeadTrouble);
            var corner = window.PointToScreen(new(0, 0));
            var onScreen = 255;
            for (var tries = 0; tries < 20 && onScreen > 2; tries++)
            {
                await Task.Delay(100);
                var across = (int)Math.Ceiling(130 * dpi);
                using var photo = new System.Drawing.Bitmap(across, across, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var g = System.Drawing.Graphics.FromImage(photo)) g.CopyFromScreen((int)corner.X, (int)corner.Y, 0, 0, photo.Size);
                var bits = photo.LockBits(new(0, 0, across, across), System.Drawing.Imaging.ImageLockMode.ReadOnly, photo.PixelFormat);
                var seen = new byte[across * across * 4];
                System.Runtime.InteropServices.Marshal.Copy(bits.Scan0, seen, 0, seen.Length);
                photo.UnlockBits(bits);
                onScreen = Miss(seen, across, 65 * dpi, 65 * dpi, painted, same.Wide, 255, 58 * dpi);
            }
            window.Close();
            if (onScreen > 2) wrong.Add($"on the screen the orb is up to {onScreen} of 255 off");

            // Reduced motion: there at once, then rest.
            var calm = new Orb { Calm = true, Sharpness = 1 };
            calm.Measure(new(76, 76)); calm.Arrange(new(0, 0, 76, 76));
            calm.Look = OrbLook.Typing; calm.Ring = 0.5;
            if (!calm.Step(0.016) || calm.Step(0.016) || calm.Collared != 1) wrong.Add("reduced motion does not come to rest");
            calm.Look = OrbLook.Listening; calm.Step(0.016);
            var many = calm.Pictures;
            calm.Level = 0.7;
            if (calm.Pictures != many + 1 || !calm.Step(0.016) || calm.Step(0.016)) wrong.Add("reduced motion does not show the voice, or does not stop");

            // The ring comes in 0.22 s, glides to a new share, and goes.
            var live = new Orb { Sharpness = 1.5 };
            live.Measure(new(76, 76)); live.Arrange(new(0, 0, 76, 76));
            live.Ring = double.NaN; live.Step(0.1);
            var half = live.Collared;
            live.Step(0.1); live.Step(0.1);
            if (half is < 0.2 or > 0.7 || live.Collared != 1 || live.Ring != 0) wrong.Add($"the ring comes wrongly: {half:0.00}, then {live.Collared:0.00}");
            live.Ring = null;
            for (var i = 0; i < 20; i++) live.Step(1 / 60.0);
            if (live.Collared != 0) wrong.Add("the ring stays");
            if (System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(live) is not null) wrong.Add("a screen reader meets the orb");

            OrbField.Warm();
            many = live.Pictures;
            var clock = Stopwatch.StartNew();
            for (var i = 0; i < 1200; i++) { if (i % 40 == 0) live.Look = looks[i / 40 % looks.Length]; live.Step(1 / 60.0); }
            var frame = clock.Elapsed.TotalMilliseconds / 1200;
            if (live.Pictures != many + 1200) wrong.Add($"{live.Pictures - many} pictures in 1200 frames");
            // Other colours show with the next drawing.
            many = live.Pictures;
            Theme.Forced = Palette.Contrast(Colors.Black, Colors.White, Colors.Cyan, Colors.Black, Colors.Yellow);
            live.InvalidateVisual(); live.UpdateLayout();
            if (live.Pictures != many + 1) wrong.Add("the dots keep the old colour");
            return (wrong.Count == 0, (wrong.Count == 0 ? "" : string.Join("; ", wrong) + "; ") + $"7 sheets; a frame of the orb at 150% takes {frame:0.00} ms");
        }
        finally { Theme.Forced = null; }
    }

    // ---- the windows ----

    /// <summary>Every page of the settings window, light and dark, at the size it opens with and at 150%, in the smallest window, and what is unfolded or empty.</summary>
    public static async Task<(bool Ok, string Note)> SettingsPictures(string outDir)
    {
        Directory.CreateDirectory(outDir);
        System.Windows.Forms.Cursor.Position = new(5, 5);           // nothing is under the pointer
        var n = 0;
        var left = 0;
        try
        {
            foreach (var palette in new[] { Palette.Light, Palette.Night })
            {
                Theme.Forced = palette;
                var tone = palette.Dark ? "dark" : "light";
                string File(string name) { n++; return System.IO.Path.Combine(outDir, $"settings-{tone}-{name}.png"); }
                var model = new PretendSettings();
                var window = new SettingsWindow(model);
                window.Show();
                window.Activate();
                for (var i = 0; i < window.Pages.Count; i++)
                {
                    window.Go(i);
                    await Task.Delay(300);                       // lists load, the meter starts
                    var name = $"{i + 1}-{window.Pages[i].ToLowerInvariant().Replace(' ', '-')}";
                    Window(File(name), window, 1);
                    Long(File(name + "-whole"), window, i == 0 ? 1.5 : 1);
                }
                foreach (var level in Enum.GetValues<Level>())
                {
                    model.Change(c => c with { Asks = level.Asks() ?? Kinds.Pay | Kinds.Delete });
                    window.Go(0); window.Go(2);
                    await Task.Delay(150);
                    Long(File("3-permission-" + level.ToString().ToLowerInvariant()), window, 1);
                    if (level == Level.Custom) Window(File("3-permission-custom-as-it-opens"), window, 1);
                }
                model.Change(c => c with { Asks = Levels.Careful });
                // With an API key: how the page about this PC and the ones that speak of the plan look then.
                window.Go(6);
                await Task.Delay(100);
                Segment(window, "An API key").IsChecked = true;
                await KeyShot("7-key-none", ApiKeyFrom.Nowhere, new(BrainState.SignedOut, "Cue has no API key yet. Paste one in Settings, This PC."));
                Inside<PasswordBox>(window).First().Password = "sk-ant-this-is-no-key-at-all-0123456789";
                Inside<PasswordBox>(window).First().Focus();
                await KeyShot("7-key-pasted", ApiKeyFrom.Nowhere, model.Claude);
                model.Refuses = "The API key was refused. Check it in Settings, This PC.";
                Click(window, "Check");
                await KeyShot("7-key-refused", ApiKeyFrom.Nowhere, model.Claude);
                model.Refuses = null;
                Click(window, "Check");
                await KeyShot("7-key-works", ApiKeyFrom.Here, new(BrainState.Ready));
                await KeyShot("7-key-no-credit", ApiKeyFrom.Here, new(BrainState.Broken, "Your API account cannot pay for this. Add credit at platform.claude.com, and try again."));
                await KeyShot("7-key-from-the-environment", ApiKeyFrom.Environment, new(BrainState.Starting));
                window.Go(3);
                await Task.Delay(200);
                Long(File("4-power-key"), window, 1);
                window.Go(2);
                await Task.Delay(150);
                Long(File("3-permission-key"), window, 1);
                window.Width = 560; window.Height = 480;
                window.Go(6);
                await KeyShot("small-7-key", ApiKeyFrom.Here, new(BrainState.Ready));
                window.Width = 940; window.Height = 680;
                Segment(window, "Claude Code").IsChecked = true;
                if (model.Settings.Brain != "claude-code" || !Inside<TextBlock>(window).Any(t => t.IsVisible && t.Text == "Claude Code is ready.")) return (false, "the way back to Claude Code does not show it");
                async Task KeyShot(string name, ApiKeyFrom from, BrainHealth health)
                {
                    (model.ApiKey, model.Claude) = (from, health);
                    model.Tell();
                    await Task.Delay(200);
                    Long(File(name), window, 1);
                }
                window.Go(0);
                await Task.Delay(200);
                model.Press(true);
                await Task.Delay(100);
                Window(File("1-key-down"), window, 1);
                model.Press(false);
                // The wake word: off is on every other picture of this page.
                foreach (var (name, state) in new[] { ("getting", "Cue is getting what it needs for this (5 MB). Until then use the talk key."), ("on", ""),
                    ("headset", Cue.App.Voice.Ears.Headset), ("failed", "Cue could not get what it needs for this. Check the internet connection. Cue tries again by itself. Until then use the talk key.") })
                {
                    model.Change(c => c with { WakeWord = true, OnlyMyVoice = name == "on" });
                    model.WakeWord = state;
                    window.Go(1); window.Go(0);
                    await Task.Delay(150);
                    Long(File("1-wake-" + name), window, 1);
                }
                model.Change(c => c with { WakeWord = false, OnlyMyVoice = false });
                window.Go(1); window.Go(0);
                await Task.Delay(150);
                foreach (var (button, name) in new[] { ("Add a key", "1-new-talk-key"), ("Change", "1-new-typing-key") })
                {
                    Click(window, button);
                    await Task.Delay(100);
                    Window(File(name), window, 1);
                    Click(window, "Cancel");
                    await Task.Delay(50);
                }
                var pick = Inside<ComboBox>(window).First();
                pick.IsDropDownOpen = true;
                await Task.Delay(300);
                Screen(File("1-microphones"));
                pick.IsDropDownOpen = false;
                window.Width = 560; window.Height = 480;
                for (var i = 0; i < window.Pages.Count; i++) { window.Go(i); await Task.Delay(150); Long(File($"small-{i + 1}"), window, 1); }
                window.Go(0);
                await Task.Delay(200);
                Window(File("small"), window, 1);
                model.Empty = true;
                window.Width = 940; window.Height = 680;
                foreach (var i in new[] { 3, 4, 5 }) { window.Go(0); window.Go(i); await Task.Delay(200); Window(File($"{i + 1}-empty"), window, 1); }
                window.Close();
                await Task.Delay(100);
                left += model.Metering ? 1 : 0;
            }
        }
        finally { Theme.Forced = null; }
        return (left == 0, $"{n} pictures{(left > 0 ? "; the microphone was not let go" : "")}");
    }

    /// <summary>The page Permission: a level sets the switches, a switch moves the level, and both always say what the settings hold.</summary>
    public static async Task<(bool Ok, string Note)> SettingsLevelsAndSwitchesAgree(string outDir)
    {
        var wrong = new List<string>();
        var model = new PretendSettings();
        var window = new SettingsWindow(model);
        window.Show();
        window.Go(2);
        await Task.Delay(300);
        static string Name(DependencyObject o) => System.Windows.Automation.AutomationProperties.GetName(o);
        List<RadioButton> cards = [.. Inside<RadioButton>(window).Where(c => c.GroupName.StartsWith("permission", StringComparison.Ordinal))];
        List<CheckBox> switches = [.. Inside<CheckBox>(window).Where(c => Name(c).StartsWith("Ask before: ", StringComparison.Ordinal))];
        Level[] levels = Enum.GetValues<Level>();
        Kinds[] kinds = [Kinds.Pay, Kinds.Send, Kinds.Delete, Kinds.Run, Kinds.Secure, Kinds.Rest];
        if (cards.Count != 5 || switches.Count != 6) { window.Close(); return (false, $"{cards.Count} cards and {switches.Count} switches"); }
        void Fits(string after, Kinds want)
        {
            if (model.Settings.Asks != want) wrong.Add($"{after}: the settings hold {model.Settings.Asks}");
            for (var i = 0; i < 6; i++) if (switches[i].IsChecked != want.HasFlag(kinds[i])) wrong.Add($"{after}: the switch for {kinds[i]} is wrong");
            var level = Levels.Of(want);
            for (var i = 0; i < 5; i++) if (cards[i].IsChecked != (levels[i] == level)) wrong.Add($"{after}: the card {levels[i]} is wrong");
            if (cards[4].IsVisible != (level == Level.Custom)) wrong.Add($"{after}: Custom is {(cards[4].IsVisible ? "" : "not ")}there");
        }
        Fits("at first", Levels.Careful);
        foreach (var i in new[] { 0, 3, 1, 2 }) { cards[i].IsChecked = true; window.UpdateLayout(); Fits("the card " + levels[i], levels[i].Asks()!.Value); }
        // One switch after the other off and on again, from every level.
        foreach (var level in levels.SkipLast(1))
            for (var i = 0; i < 6; i++)
            {
                cards[(int)level].IsChecked = true;
                var asks = level.Asks()!.Value;
                switches[i].IsChecked = switches[i].IsChecked != true; window.UpdateLayout();
                Fits($"{level}, {kinds[i]} switched", asks ^ kinds[i]);
                switches[i].IsChecked = switches[i].IsChecked != true; window.UpdateLayout();
                Fits($"{level}, {kinds[i]} switched back", asks);
            }
        // "Custom" comes in above the switches, and they stay where the hand is.
        cards[2].IsChecked = true; window.UpdateLayout();
        double At() { window.UpdateLayout(); return switches[1].TranslatePoint(new(), window).Y; }
        var from = At();
        switches[1].IsChecked = false;
        if (Math.Abs(At() - from) > 1) wrong.Add($"the switches jump by {At() - from:0} when Custom comes");
        switches[1].IsChecked = true;
        if (Math.Abs(At() - from) > 1) wrong.Add($"the switches jump by {At() - from:0} when Custom goes");
        // Changed elsewhere, such as by an older file that is read late.
        model.Change(s => s with { Asks = Kinds.Pay }); model.Tell();
        await Task.Delay(100);
        window.UpdateLayout();
        Fits("changed elsewhere", Kinds.Pay);
        // A screen reader says what each is and means; the arrow keys stay among the cards, and Tab goes on to the switches.
        foreach (var c in cards.Cast<FrameworkElement>().Concat(switches)) if (Name(c).Length == 0 || System.Windows.Automation.AutomationProperties.GetHelpText(c).Length < 10) wrong.Add("no words for a screen reader");
        window.Activate();
        cards[4].Focus();
        if (cards[4].PredictFocus(System.Windows.Input.FocusNavigationDirection.Up) != cards[3]) wrong.Add("the arrow keys do not go through the cards");
        cards[4].MoveFocus(new(System.Windows.Input.FocusNavigationDirection.Next));
        if (System.Windows.Input.FocusManager.GetFocusedElement(window) != switches[0]) wrong.Add("Tab does not go from the cards to the switches");
        window.Close();
        return (wrong.Count == 0, wrong.Count == 0 ? "4 levels, 6 switches" : string.Join("; ", wrong.Distinct().Take(12)));
    }

    /// <summary>
    /// The settings as they are on the screen: Windows' glass behind the title bar and the list of pages, over a landscape. And without it, where
    /// nothing may be see-through or Windows refuses: then the list has its solid colour.
    /// </summary>
    public static async Task<(bool Ok, string Note)> TheWindowsAreGlass(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var wrong = new List<string>();
        var glassy = false;
        var read = new List<string>();
        var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        var behind = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Left = 0, Top = 0, Title = "A landscape" };
        behind.SourceInitialized += (_, _) => UiNative.SetWindowPos(new System.Windows.Interop.WindowInteropHelper(behind).Handle, 0, b.Left, b.Top, b.Width, b.Height, UiNative.SWP_NOZORDER);
        behind.Show();
        behind.Activate();
        await Task.Delay(400);
        try
        {
            foreach (var (name, palette, clear, refused, ground) in new[]
                     {
                         ("light", Palette.Light, true, false, "photo"), ("dark", Palette.Night, true, false, "photo"), ("light-over-black", Palette.Light, true, false, "black"), ("light-over-white", Palette.Light, true, false, "white"),
                         ("dark-over-black", Palette.Night, true, false, "black"), ("dark-over-white", Palette.Night, true, false, "white"), ("light-solid", Palette.Light, false, false, "photo"), ("dark-refused", Palette.Night, true, true, "photo"),
                     })
            {
                behind.Content = Desktop(behind.ActualWidth, behind.ActualHeight, ground);
                (Theme.Forced, Theme.Clear, Parts.NoGlass) = (palette, clear, refused);
                var window = new SettingsWindow(new PretendSettings());
                window.Bring();
                window.Go(1);
                await Task.Delay(900);
                UiNative.GetWindowRect(new System.Windows.Interop.WindowInteropHelper(window).Handle, out var r);
                using var shot = new System.Drawing.Bitmap(r.Width - 16, r.Height - 8);
                using (var g = System.Drawing.Graphics.FromImage(shot)) g.CopyFromScreen(r.Left + 8, r.Top, 0, 0, shot.Size);
                shot.Save(System.IO.Path.Combine(outDir, $"live-settings-{name}.png"), System.Drawing.Imaging.ImageFormat.Png);
                var glass = Parts.Glassy(window);
                glassy |= glass;
                if (glass && (!clear || refused)) wrong.Add($"glass although there may be none ({name})");
                // In the list, below its pages.
                var dpi = VisualTreeHelper.GetDpi(window).DpiScaleX;
                var here = shot.GetPixel((int)(60 * dpi), (int)(shot.Height - 90 * dpi));
                var solid = palette.Side.Color;
                var off = Math.Abs(here.R - solid.R) + Math.Abs(here.G - solid.G) + Math.Abs(here.B - solid.B);
                if (!glass && off > 6) wrong.Add($"without glass the list is {here}, not {solid} ({name})");
                // The words of the list on whatever Windows makes of what is behind it: from under its pages down to the version.
                var worst = 99.0;
                for (var y = 0.5; y < 0.93; y += 0.02)
                {
                    var at = shot.GetPixel((int)(150 * dpi), (int)(shot.Height * y));
                    worst = Math.Min(worst, GlassTone.Contrast((palette.Soft.Color.R / 255.0, palette.Soft.Color.G / 255.0, palette.Soft.Color.B / 255.0), (at.R / 255.0, at.G / 255.0, at.B / 255.0)));
                }
                read.Add($"{name} {worst:0.0}");
                if (worst < 4.5) wrong.Add($"the list can hardly be read: {worst:0.0} to 1 ({name})");
                window.Close();
                await Task.Delay(150);
            }
        }
        finally { (Theme.Forced, Theme.Clear, Parts.NoGlass) = (null, null, false); behind.Close(); }
        return (wrong.Count == 0, (wrong.Count == 0 ? glassy ? "Windows' glass where it may be, a solid list where not" : "no glass in this Windows: a solid list" : string.Join("; ", wrong)) + ". The quietest words of the list: " + string.Join(", ", read));
    }

    /// <summary>
    /// The window that finds the best sound of the microphone, from the button in the settings to the one that uses it, with a
    /// pretend microphone; light and dark, then with trouble, and closed in the middle.
    /// </summary>
    public static async Task<(bool Ok, string Note)> TheBestSoundIsFound(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var wrong = new List<string>();
        try
        {
            foreach (var palette in new[] { Palette.Light, Palette.Night })
            {
                Theme.Forced = palette;
                string File(string name) => System.IO.Path.Combine(outDir, $"sound-check-{(palette.Dark ? "dark" : "light")}-{name}.png");
                var model = new PretendSettings();
                var settings = new SettingsWindow(model);
                settings.Show();
                await Task.Delay(300);
                async Task<SoundCheckWindow> Open() { Click(settings, "Find the best sound"); await Task.Delay(300); return settings.OwnedWindows.OfType<SoundCheckWindow>().Single(); }
                async Task<bool> Until(Window w, Func<string, bool> button)
                {
                    for (var i = 0; i < 300; i++) { if (Inside<Button>(w).Any(b => b.Content is string s && button(s))) return true; await Task.Delay(50); }
                    return false;
                }

                var window = await Open();
                Window(File("1-begin"), window, 1);
                Click(window, "Start");
                await Task.Delay(500);
                Window(File("2-reading"), window, 1);
                if (!model.KeysPaused) wrong.Add("the talk key still works while the owner reads");
                if (!await Until(window, s => s.StartsWith("Use ", StringComparison.Ordinal))) wrong.Add("no button to use the best sound");
                else
                {
                    Window(File("3-result"), window, 1);
                    if (model.KeysPaused || model.Sounds.Open) wrong.Add("the keys or the microphone stayed as they were for the reading");
                    if (model.Settings.MicMode != "default") wrong.Add("the sound changed before the owner said so");
                    Click(window, "Use Speech");
                    await Task.Delay(300);
                    if (model.Settings.MicMode != "speech") wrong.Add("the sound was not changed");
                    if (Inside<ComboBox>(settings).All(c => (c.SelectedItem as ComboBoxItem)?.Content as string != "Windows setting for speech")) wrong.Add("the settings show the old sound");
                }

                model.Sounds = new() { Trouble = "No microphone was found." };
                window = await Open();
                Click(window, "Start");
                if (!await Until(window, s => s == "Try again")) wrong.Add("trouble is not told");
                Window(File("4-trouble"), window, 1);
                window.Close();

                model.Sounds = new();
                window = await Open();
                Click(window, "Start");
                await Task.Delay(400);
                window.Close();
                await Task.Delay(400);
                if (model.KeysPaused || model.Sounds.Open) wrong.Add("closed in the middle, it held on to the keys or the microphone");
                settings.Close();
            }
        }
        finally { Theme.Forced = null; }
        return (wrong.Count == 0, wrong.Count == 0 ? "8 pictures" : string.Join("; ", wrong.Distinct()));
    }

    /// <summary>Every step of the welcome window in each of its states, light and dark.</summary>
    public static async Task<(bool Ok, string Note)> WelcomePictures(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var n = 0;
        var wrong = "";
        try
        {
            foreach (var palette in new[] { Palette.Light, Palette.Night })
            {
                Theme.Forced = palette;
                var model = new PretendWelcome();
                var window = new WelcomeWindow(model);
                window.Show();
                async Task Shot(string name, int step, Action set, double scale = 1)
                {
                    set();
                    model.Tell();
                    window.Go(step);
                    await Task.Delay(300);
                    Window(System.IO.Path.Combine(outDir, $"welcome-{(palette.Dark ? "dark" : "light")}-{name}.png"), window, scale); n++;
                }
                await Shot("1-claude-missing", 0, () => model.Claude = new(BrainState.NotInstalled, "Claude Code is not installed. Open PowerShell, run \"irm https://claude.ai/install.ps1 | iex\", sign in, and try again."));
                await Shot("1-claude-signed-out", 0, () => model.Claude = new(BrainState.SignedOut, "Claude Code is signed out. Open a terminal, run \"claude auth login\", and try again."), 1.5);
                await Shot("1-claude-ready", 0, () => model.Claude = new(BrainState.Ready));
                model.ThinkThroughApi(true);
                await Shot("1-key-none", 0, () => model.Claude = new(BrainState.SignedOut, "Cue has no API key yet. Paste one in Settings, This PC."));
                await Shot("1-key-refused", 0, () => { model.ApiKey = ApiKeyFrom.Here; model.Claude = new(BrainState.SignedOut, "The API key was refused. Check it in Settings, This PC."); });
                await Shot("1-key-ready", 0, () => model.Claude = new(BrainState.Ready));
                if (!Inside<Button>(window).Any(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("Step 1, Claude, done", StringComparison.Ordinal))) wrong = "; a key that works did not count as done";
                model.ThinkThroughApi(false);
                await Shot("2-microphone", 1, () => { }, 1.5);
                await Shot("2-microphone-blocked", 1, () => model.Trouble = "Windows does not let desktop apps use the microphone. Switch that on in Windows' microphone settings.");
                await Shot("3-speech", 2, () => { });
                await Shot("3-speech-starting", 2, () => model.Speech = new(false, true, null, "Unpacking"));
                await Shot("3-speech-loading", 2, () => model.Speech = new(false, true, 0.43, "Downloading"));
                await Shot("3-speech-failed", 2, () => model.Speech = new(false, Problem: "The download stopped because the PC went offline. Try again; it goes on where it was."));
                await Shot("3-speech-ready", 2, () => model.Speech = new(true));
                await Shot("4-try", 3, () => { });
                await Shot("4-heard", 3, () => model.Say("what time is it in Tokyo"));
                window.Width = 560; window.Height = 480;
                await Shot("small-4", 3, () => { });
                await Shot("small-3", 2, () => model.Speech = new(false, true, 0.43, "Downloading"));
                await Shot("small-2", 1, () => { });
                model.Speech = new(true);
                window.Close();
                await Task.Delay(100);
                if (model.Metering) wrong = "; the microphone was not let go";
                if (model.Finished != true) wrong += "; closed after a request that worked, it did not count as done";
            }
        }
        finally { Theme.Forced = null; }
        return (wrong.Length == 0, $"{n} pictures{wrong}");
    }

    /// <summary>
    /// Windows goes from light to dark while a window is open and in use. The window follows, stays on its page, keeps what
    /// is being typed, and has the microphone once: not twice, and not still when it is closed.
    /// </summary>
    public static async Task<(bool Ok, string Note)> WindowsFollowTheTheme(string outDir)
    {
        const string where = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", what = "AppsUseLightTheme";
        Directory.CreateDirectory(outDir);
        var wrong = new List<string>();
        var before = Microsoft.Win32.Registry.GetValue(where, what, null);
        var changes = 0;
        void Count() => changes++;
        Theme.Changed += Count;
        async Task Turn(bool dark) { Microsoft.Win32.Registry.SetValue(where, what, dark ? 0 : 1); Theme.Recheck(); await Task.Delay(250); }
        var model = new PretendSettings();
        var settings = new SettingsWindow(model);
        var welcome = new PretendWelcome { Claude = new(BrainState.NotInstalled) };
        WelcomeWindow? first = null;
        try
        {
            await Turn(false);
            settings.Show();
            settings.Activate();
            await Task.Delay(300);
            var started = model.Starts;
            var asked = changes;
            await Turn(true);
            if (changes != asked + 1) wrong.Add($"the change was told {changes - asked} times");
            if (!Theme.Now.Dark || !Is(settings, Palette.Night)) wrong.Add("the settings stayed light");
            if (model.Starts != started + 1 || !model.Metering) wrong.Add($"the microphone was started {model.Starts - started} times and is {(model.Metering ? "on" : "off")} after the change");

            // The owner is in Windows' settings when it changes: Cue takes the colours, and leaves the microphone alone.
            var elsewhere = new Window { Width = 300, Height = 200, Title = "Somewhere else", ShowActivated = true };
            elsewhere.Show();
            elsewhere.Activate();
            await Task.Delay(300);
            if (model.Metering) wrong.Add("the microphone stays on while the owner is somewhere else");
            started = model.Starts;
            await Turn(false);
            if (model.Metering || model.Starts != started) wrong.Add("a change of colours in the background opened the microphone");
            elsewhere.Close();
            settings.Activate();
            await Task.Delay(300);
            if (!model.Metering) wrong.Add("back in the settings, the microphone does not listen");
            await Turn(true);

            // A microphone that is slow to say that nothing comes, and the owner picks another one meanwhile.
            model.Slow = new();
            var pick = Inside<ComboBox>(settings).First();
            pick.SelectedIndex = 1;
            await Task.Delay(100);
            var late = model.Slow;
            model.Slow = null;
            pick.SelectedIndex = 2;
            await Task.Delay(100);
            late.SetResult("No sound comes from this microphone.");
            await Task.Delay(150);
            if (Inside<Orb>(settings).Any(o => o.Trouble) || Inside<TextBlock>(settings).Any(t => t.Text.StartsWith("No sound", StringComparison.Ordinal))) wrong.Add("the trouble of the last microphone is shown at the new one");

            settings.Go(5);
            await Task.Delay(200);
            if (model.Metering) wrong.Add("the microphone is still on, on another page");
            var name = Inside<TextBox>(settings).First();
            name.Focus();
            name.Text = "Alexandra ";
            name.CaretIndex = 4;
            await Turn(false);
            var again = Inside<TextBox>(settings).First();
            if (again == name) wrong.Add("the page was not built anew");
            if (again.Text != "Alexandra " || again.CaretIndex != 4 || !again.IsKeyboardFocused) wrong.Add($"the name that was being typed became \"{again.Text}\", cursor {again.CaretIndex}, focus {again.IsKeyboardFocused}");
            if (model.Settings.OwnerName != "Alexandra") wrong.Add($"the typed name was not saved but \"{model.Settings.OwnerName}\"");

            settings.Go(0);
            await Task.Delay(200);
            Inside<Slider>(settings).First().Value = 2.2;            // not applied yet: the hand still rests on it
            await Turn(true);
            if (Math.Abs(Inside<Slider>(settings).First().Value - 2.2) > 0.01 || model.Settings.SilenceMs != 2200) wrong.Add($"a slider that was just moved went back to {Inside<Slider>(settings).First().Value:0.0}");

            settings.Go(4);
            await Task.Delay(200);
            Click(settings, "Rename Thesis");
            await Task.Delay(100);
            var box = Inside<TextBox>(settings).First();
            box.Text = "Thesis, second";
            box.CaretIndex = 6;
            await Turn(false);
            var next = Inside<TextBox>(settings).FirstOrDefault();
            if (model.Renamed.Count > 0) wrong.Add("half a name was given to a scene");
            if (next is null || next == box || next.Text != "Thesis, second" || next.CaretIndex != 6 || !next.IsKeyboardFocused) wrong.Add($"the new name of a scene was lost: {next?.Text ?? "no box"}, cursor {next?.CaretIndex}, focus {next?.IsKeyboardFocused}");
            else
            {
                Screen(System.IO.Path.Combine(outDir, "theme-rename.png"));
                next.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(next)!, 0, System.Windows.Input.Key.Enter) { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
                await Task.Delay(150);
                if (!model.Renamed.SequenceEqual(["Thesis > Thesis, second"])) wrong.Add($"after Enter the scene was renamed {model.Renamed.Count} times");
                if (Inside<TextBox>(settings).Any()) wrong.Add("the box for the name stays");
            }
            Click(settings, "Delete");
            await Task.Delay(50);
            Window(System.IO.Path.Combine(outDir, "theme-delete.png"), settings, 1);
            await Turn(true);
            if (model.Deleted > 0 || Inside<Button>(settings).Any(b => b.Content as string == "Delete it?")) wrong.Add("a question before deleting did not end with its page");
            Window(System.IO.Path.Combine(outDir, "theme-settings.png"), settings, 1);
            settings.Close();
            await Task.Delay(100);
            if (model.Metering) wrong.Add("the closed settings keep the microphone");

            first = new(welcome);
            first.Show();
            first.Activate();
            first.Go(1);
            await Task.Delay(300);
            started = welcome.Starts;
            Inside<Button>(first).First(b => b.Content as string == "Back").Focus();
            await Turn(false);
            if (!Is(first, Palette.Light) || Inside<TextBlock>(first).All(t => t.Text != "Can Cue hear you?")) wrong.Add("the welcome window did not stay on its step");
            if (welcome.Starts != started + 1 || !welcome.Metering) wrong.Add($"the welcome window started the microphone {welcome.Starts - started} times and has it {(welcome.Metering ? "on" : "off")}");
            if (System.Windows.Input.Keyboard.FocusedElement is not Button { Content: "Back" }) wrong.Add("the focus in the welcome window was lost");
            welcome.Speech = new(false, true, 0.2, "Downloading");
            first.Go(2);
            await Turn(true);
            welcome.Speech = new(false, true, 0.4, "Downloading");
            welcome.Tell();
            await Task.Delay(150);
            if (Inside<TextBlock>(first).All(t => t.Text != "Downloading, 40%")) wrong.Add("the download does not go on after the change");
            Window(System.IO.Path.Combine(outDir, "theme-welcome.png"), first, 1);
            first.Close();
            first = null;
            await Task.Delay(100);
            if (welcome.Metering) wrong.Add("the closed welcome window keeps the microphone");
        }
        finally
        {
            first?.Close();
            settings.Close();
            if (before is null) { using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(where[(where.IndexOf('\\') + 1)..], true); key?.DeleteValue(what, false); }
            else Microsoft.Win32.Registry.SetValue(where, what, before);
            Theme.Recheck();
            Theme.Changed -= Count;
        }
        return (wrong.Count == 0, wrong.Count == 0 ? "same page, same words, same focus, one microphone" : string.Join("; ", wrong));
    }

    /// <summary>The settings without a mouse: the arrows go round in a group, Tab leaves it, Space chooses, and Esc closes first what is unfolded and then the window.</summary>
    public static async Task<(bool Ok, string Note)> SettingsWithTheKeyboard(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var wrong = new List<string>();
        var model = new PretendSettings();
        var window = new SettingsWindow(model);
        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.Show();
        window.Activate();
        await Task.Delay(300);
        async Task Press(System.Windows.Input.Key key)
        {
            var from = System.Windows.Input.Keyboard.FocusedElement as Visual ?? window;
            foreach (var what in new[] { System.Windows.Input.Keyboard.PreviewKeyDownEvent, System.Windows.Input.Keyboard.PreviewKeyUpEvent })      // WPF makes the other two from them
                if (PresentationSource.FromVisual(from) is { } source)
                    System.Windows.Input.InputManager.Current.ProcessInput(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = what });
            await Task.Delay(80);
        }
        string At() => System.Windows.Input.Keyboard.FocusedElement is FrameworkElement e ? System.Windows.Automation.AutomationProperties.GetName(e) is { Length: > 0 } n ? n : (e as ContentControl)?.Content as string ?? e.GetType().Name : "nothing";
        void Expect(string name, string after) { if (At() != name) wrong.Add($"after {after} the focus is on {At()}, not on {name}"); }

        Inside<RadioButton>(window).First().Focus();
        await Press(System.Windows.Input.Key.Down);
        Expect("Voice", "the arrow down");
        await Press(System.Windows.Input.Key.Up);
        await Press(System.Windows.Input.Key.Up);
        Expect("This PC", "the arrow up from the first page");
        await Press(System.Windows.Input.Key.Down);
        await Press(System.Windows.Input.Key.Down);
        await Press(System.Windows.Input.Key.Space);
        if (Inside<TextBlock>(window).All(t => t.Text != "Speak answers")) wrong.Add("Space did not open the page");
        Screen(System.IO.Path.Combine(outDir, "keyboard-1-page.png"));
        await Press(System.Windows.Input.Key.Tab);
        if (At() is not ("Always" or "After a tap" or "Never")) wrong.Add($"Tab went to {At()}");
        Inside<RadioButton>(window).First(r => r.Content as string == "Always").Focus();
        await Press(System.Windows.Input.Key.Right);
        Expect("After a tap", "the arrow right");
        await Press(System.Windows.Input.Key.Space);
        if (model.Settings.Speak != "tapped") wrong.Add("Space did not choose");
        Screen(System.IO.Path.Combine(outDir, "keyboard-2-choice.png"));
        await Press(System.Windows.Input.Key.Tab);
        Expect("Voice", "Tab");
        Screen(System.IO.Path.Combine(outDir, "keyboard-3-list.png"));
        var list = Inside<ComboBox>(window).First();
        list.IsDropDownOpen = true;
        await Task.Delay(200);
        await Press(System.Windows.Input.Key.Escape);
        if (closed) wrong.Add("Esc closed the window with a list unfolded in it");
        else if (list.IsDropDownOpen) wrong.Add("Esc did not fold the list");
        await Press(System.Windows.Input.Key.Tab);
        Expect("Speed", "another Tab");
        if (!closed) await Press(System.Windows.Input.Key.Escape);
        if (!closed) { wrong.Add("Esc did not close the window"); window.Close(); }
        return (wrong.Count == 0, wrong.Count == 0 ? "arrows, Tab, Space and Esc do what they should" : string.Join("; ", wrong));
    }

    private static RadioButton Segment(Window w, string name) => Inside<RadioButton>(w).First(b => b.Content as string == name);
    private static void Click(Window w, string name) => Inside<Button>(w).First(b => b.Content as string == name || System.Windows.Automation.AutomationProperties.GetName(b) == name).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    /// <summary>The tray icon in the sizes Windows asks for, on a light and a dark taskbar, large enough to judge; and the real icon and menu, light and dark.</summary>
    public static async Task<(bool Ok, string Note)> TrayPictures(string outDir)
    {
        Directory.CreateDirectory(outDir);
        (int Size, bool Paused, bool Trouble)[] icons = [(16, false, false), (20, false, false), (24, false, false), (28, false, false), (32, false, false), (40, false, false), (48, false, false), (16, true, false), (24, true, false), (16, false, true), (20, false, true), (32, false, true)];
        using (var sheet = new System.Drawing.Bitmap(20 + 162 * icons.Length, 500))
        {
            using (var g = System.Drawing.Graphics.FromImage(sheet))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                foreach (var light in new[] { false, true })
                {
                    var top = light ? 250 : 0;
                    using var ground = new System.Drawing.SolidBrush(light ? System.Drawing.Color.FromArgb(0xEE, 0xF2, 0xF7) : System.Drawing.Color.FromArgb(0x1C, 0x1F, 0x26));
                    g.FillRectangle(ground, 0, top, sheet.Width, 250);
                    var x = 20;
                    foreach (var (size, paused, trouble) in icons)
                    {
                        using var file = new MemoryStream(Tray.Ico(Tray.Draw(size, light, paused, trouble)));
                        using var made = new System.Drawing.Icon(file);
                        using var icon = made.ToBitmap();
                        g.DrawImage(icon, new System.Drawing.Rectangle(x, top + 20, size, size));
                        var large = size * (144 / size);
                        g.DrawImage(icon, new System.Drawing.Rectangle(x, top + 90, large, large));
                        x += 162;
                    }
                }
            }
            sheet.Save(System.IO.Path.Combine(outDir, "tray-icon.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        try
        {
            using var tray = new Tray(Dispatcher.CurrentDispatcher);
            foreach (var palette in new[] { Palette.Light, Palette.Night })
            {
                Theme.Forced = palette;
                tray.Update(new(["Thesis", "Laptop shopping", "Monday & mail"], "34 requests today, $0.21 at API prices", Problem: "Claude Code is signed out. Open settings to fix it.", OpenNow: "Thesis"));
                await Task.Delay(300);
                tray.Menu.Show(new System.Drawing.Point(300, 300));
                await Task.Delay(200);
                var scenes = tray.Menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().First(i => i.Text == "Scenes");
                scenes.Select();
                scenes.ShowDropDown();
                await Task.Delay(400);
                Screen(System.IO.Path.Combine(outDir, $"tray-menu-{(palette.Dark ? "dark" : "light")}.png"));
                tray.Menu.Close();
            }
            tray.Update(new([], "", Paused: true));
            await Task.Delay(200);
        }
        finally { Theme.Forced = null; }
        return (true, "icon sheet and the real menu, light and dark");
    }

    /// <summary>Pressing keys into the recorder gives the names the settings use, and refuses keys that must stay free.</summary>
    public static Task<(bool Ok, string Note)> KeyRecording(string outDir)
    {
        const uint shift = 0xA0, leftCtrl = 0xA2, rightCtrl = 0xA3, alt = 0xA4, win = 0x5B;
        var wrong = new List<string>();
        void Try(bool talk, string? expected, params uint[] keys)
        {
            string? got = null, why = null;
            using var r = new KeyRecorder(talk, k => got = k, t => why = t, () => got = "cancelled");
            foreach (var k in keys) r.Handle(k, true);
            foreach (var k in keys.Reverse()) r.Handle(k, false);
            if (got != expected) wrong.Add($"{string.Join("+", keys.Select(k => k.ToString("X2")))} gave {got ?? "nothing"}, not {expected ?? "nothing"}");
            if (expected is null && why is null) wrong.Add($"{string.Join("+", keys.Select(k => k.ToString("X2")))} was refused without a reason");
        }
        Try(true, "rightctrl", rightCtrl);
        Try(true, null, leftCtrl);
        Try(true, "ctrl+win", leftCtrl, win);
        Try(true, "copilot", win, shift, 0x86);
        Try(true, "capslock", 0x14);
        Try(true, "f13", 0x7C);
        Try(true, null, 0x41);
        Try(true, "ctrl+alt+space", leftCtrl, alt, 0x20);
        Try(true, null, leftCtrl, 0x43);
        Try(false, "ctrl+alt+space", leftCtrl, alt, 0x20);
        Try(false, "ctrl+shift+k", leftCtrl, shift, 0x4B);
        Try(false, null, rightCtrl);
        Try(false, null, 0x7C);
        Try(true, "cancelled", 0x1B);
        return Task.FromResult((wrong.Count == 0, wrong.Count == 0 ? "14 key presses named right" : string.Join("; ", wrong)));
    }

    /// <summary>The Markdown reader on what models really write, and what must not get through.</summary>
    public static Task<(bool Ok, string Note)> MarkdownReading(string outDir)
    {
        var wrong = new List<string>();
        void Is(string text, string html)
        {
            var got = Markdown.Html(Markdown.Read(text));
            if (got != html) wrong.Add($"[{text.Replace('\n', '|')}] gave {got}");
        }
        Is("a **b** *c* `d`", "<p>a <b>b</b> <i>c</i> <code>d</code></p>");
        Is("***both*** and snake_case_name, 3*4*5", "<p><b><i>both</i></b> and snake_case_name, 3*4*5</p>");
        Is("- one\n- two\n  - deeper\n\nafter", "<ul><li>one</li><li>two<ul><li>deeper</li></ul></li></ul><p>after</p>");
        Is("1. a\n2. b", "<ol><li>a</li><li>b</li></ol>");
        Is("In\n2025. was good", "<p>In<br>2025. was good</p>");
        Is("|a|b|\n|-|-:|\n|`x|y`|2|", "<table border=\"1\" cellspacing=\"0\" cellpadding=\"4\"><tr><th>a</th><th>b</th></tr><tr><td><code>x|y</code></td><td align=\"right\">2</td></tr></table>");
        Is("[x](javascript:alert(1)) [y](https://a.b/c_(d))", "<p>x <a href=\"https://a.b/c_(d)\">y</a></p>");
        Is("see https://a.b/c.", "<p>see <a href=\"https://a.b/c\">a.b/c</a>.</p>");
        Is("<script>alert(1)</script>", "<p>&lt;script&gt;alert(1)&lt;/script&gt;</p>");
        Is("```\n<b>\n```", "<pre><code>&lt;b&gt;</code></pre>");
        Is("```py\nnever closed", "<pre><code>never closed</code></pre>");
        foreach (var bad in new[] { "file:///C:/x.exe", "javascript:alert(1)", "ms-settings:bluetooth", @"\\server\share\a.exe", @"C:\Windows\notepad.exe", "/etc/passwd" })
            if (Links.Safe(bad) is not null) wrong.Add(bad + " may be opened");
        var clock = Stopwatch.StartNew();
        foreach (var nasty in new[] { new string('*', 60000), string.Concat(Enumerable.Repeat("**a ", 15000)), new string('[', 60000), new string('>', 60000), new string('`', 59999), string.Concat(Enumerable.Repeat("|a", 30000)), string.Concat(Enumerable.Repeat("- a\n  ", 9000)), string.Concat(Enumerable.Range(0, 200).Select(i => new string(' ', i * 2) + "- a\n")) })
        {
            Markdown.Read(nasty);
            if (clock.ElapsedMilliseconds > 1500) { wrong.Add($"{nasty[..6]}... takes {clock.ElapsedMilliseconds} ms"); break; }
            clock.Restart();
        }
        return Task.FromResult((wrong.Count == 0, wrong.Count == 0 ? "all right" : string.Join("\n  ", wrong)));
    }

    /// <summary>Reading times, hidden characters, and the clipboard's own HTML format.</summary>
    public static Task<(bool Ok, string Note)> SmallRules(string outDir)
    {
        var wrong = new List<string>();
        if (Stage.Time(new() { Mode = Mode.Answer, Line = "Done." }) is not (>= 3 and <= 5)) wrong.Add("a one-word answer stays too long or too short");
        if (Stage.Time(new() { Mode = Mode.Answer, Line = "x", Card = Essay }) is not (>= 30 and <= 75)) wrong.Add("a long card leaves too soon or never");
        if (Stage.Time(new() { Mode = Mode.Acting, Line = "x" }) != 0) wrong.Add("acting leaves by itself");
        if (KeyWords.Either(["rightctrl", "copilot", "ctrl+win"]) != "Right Ctrl or the Copilot key" || KeyWords.Either(["f13"]) != "F13") wrong.Add("the talk keys are not said right");
        // Two lines, and neither is a single word that was left over.
        const string two = "Chrome is using most of the processor right now, mainly one tab with a call.";
        var even = new Even { Child = new TextBlock { Text = two, FontSize = 20, LineHeight = 26, FontFamily = Theme.Display, TextWrapping = TextWrapping.Wrap } };
        double Tall(double width) { even.Measure(new(width, double.PositiveInfinity)); return even.DesiredSize.Height; }
        var flat = Tall(5000);
        even.Measure(new(5000, double.PositiveInfinity));
        var whole = even.DesiredSize.Width;
        var lines = Tall(whole * 0.92) / flat;
        if (lines is < 1.9 or > 2.1 || even.DesiredSize.Width > whole * 0.7) wrong.Add($"lines are not even: {lines:0.0} lines, {even.DesiredSize.Width / whole:0.00} of the text wide");
        if (ConfirmAct.Visible("a\u202Eb\u200Bc\u00A0d\r\ne") != "a[U+202E]b[U+200B]c\u00A0d\ne") wrong.Add("hidden characters are not shown");
        if (ConfirmAct.Visible("\U0001F468\u200D\U0001F469 ok") != "\U0001F468\u200D\U0001F469 ok") wrong.Add("an emoji was taken apart");
        var clip = ClipboardText.ForClipboard("<b>\u00E9</b>");
        var bytes = System.Text.Encoding.UTF8.GetBytes(clip);
        int At(string key) => int.Parse(clip.Substring(clip.IndexOf(key, StringComparison.Ordinal) + key.Length, 8), System.Globalization.CultureInfo.InvariantCulture);
        if (System.Text.Encoding.UTF8.GetString(bytes[At("StartFragment:")..At("EndFragment:")]) != "<b>\u00E9</b>" || At("EndHTML:") != bytes.Length) wrong.Add("the clipboard offsets are wrong");
        foreach (var name in new[] { "inter-regular", "inter-medium", "inter-semibold", "inter-display-semibold", "inter-regular-ext", "icon", "listen", "done", "ask" }) if (Assets.Bytes(name) is not { Length: > 1000 }) wrong.Add($"{name} is missing from the app");
        if (!Theme.Text.Source.Contains("Cue Inter") || !Theme.Display.Source.Contains("Cue Inter Display")) wrong.Add("the fonts did not load: " + Theme.Text.Source);
        return Task.FromResult((wrong.Count == 0, wrong.Count == 0 ? "all right" : string.Join("; ", wrong)));
    }

    private class PretendMicrophone : IMicrophoneModel
    {
        private Timer? timer;
        public string? Trouble { get; set; }
        public bool Metering { get; private set; }
        /// <summary>How often the microphone was opened.</summary>
        public int Starts { get; private set; }
        public event Action<double>? Level;
        /// <summary>A microphone that takes its time.</summary>
        public TaskCompletionSource<string?>? Slow { get; set; }
        public Task<IReadOnlyList<Choice>> MicrophonesAsync() => Task.FromResult<IReadOnlyList<Choice>>([new("a", "Microphone Array (Intel Smart Sound Technology)"), new("b", "Headset (WH-1000XM5)")]);
        public Task<string?> StartMeterAsync(string? microphone)
        {
            Metering = true;
            Starts++;
            if (Slow is { } wait) return wait.Task;
            timer ??= new(_ => Level?.Invoke(Trouble is null ? 0.15 + 0.6 * Math.Abs(Math.Sin(Environment.TickCount64 / 140.0)) : 0), null, 0, 33);
            return Task.FromResult(Trouble);
        }
        public void StopMeter() { Metering = false; timer?.Dispose(); timer = null; }
    }

    private sealed class PretendSettings : PretendMicrophone, ISettingsModel
    {
        private readonly DateOnly today = DateOnly.FromDateTime(DateTime.Now);
        public bool Empty { get; set; }
        public Settings Settings { get; private set; } = new() { OwnerName = "Alex", HomePlace = "Boston" };
        public void Change(Func<Settings, Settings> change) => Settings = change(Settings);
        public event Action? Changed;
        public void Tell() => Changed?.Invoke();
        public event Action<bool>? TalkKey;
        public void Press(bool down) => TalkKey?.Invoke(down);
        public string? KeyProblem => null;
        public string WakeWord { get; set; } = "";
        public string OwnVoice => "Cue knows your voice.";
        public bool KeysPaused { get; set; }
        public PretendCheckMicrophone Sounds { get; set; } = new() { Best = "speech" };
        public Task<(Cue.Core.Voice.SoundCheck? Check, string? Problem)> SoundCheckAsync() => Task.FromResult<(Cue.Core.Voice.SoundCheck?, string?)>((Sounds.Check(Settings.MicMode), null));
        public int KeptTakes { get; private set; } = 7;
        public void OpenTakes() { }
        public Task<string?> DeleteTakesAsync() { KeptTakes = 0; return Task.FromResult<string?>(null); }
        public Task<IReadOnlyList<Choice>> VoicesAsync() => Task.FromResult<IReadOnlyList<Choice>>([new("ava", "Ava (natural)"), new("david", "David")]);
        public void Preview(string voice, double speed, string text) { }
        public Task<IReadOnlyList<DayUse>> UsageAsync() => Task.FromResult<IReadOnlyList<DayUse>>(Empty ? [] :
        [
            new(today.AddDays(-6), 21, 0.09), new(today.AddDays(-5), 64, 0.62), new(today.AddDays(-4), 0, 0), new(today.AddDays(-3), 12, 0.03), new(today.AddDays(-2), 118, 1.34), new(today.AddDays(-1), 40, 0.35), new(today, 34, 0.21, Settings.ThroughApi ? 0.14 : 0),
        ]);
        public Task<IReadOnlyList<SceneRow>> ScenesAsync() => Task.FromResult<IReadOnlyList<SceneRow>>(Empty ? [] :
        [
            new("Thesis", "5 things, opened 12 times, last on Friday"), new("Laptop shopping", "3 things, opened twice, last today", "#7FB7FF", "Sets the volume to 25%. That goes back when you leave the scene.", Open: true), new("Quarterly planning with the Berlin and Boston teams", "9 things, opened once", "#0B3D2E"),
        ]);
        public void OpenScene(string name) { }
        public List<string> Renamed { get; } = [];
        public int Deleted { get; private set; }
        public Task<string?> RenameSceneAsync(string from, string to) { Renamed.Add($"{from} > {to}"); return Task.FromResult<string?>(null); }
        public Task<string?> DeleteSceneAsync(string name) { Deleted++; return Task.FromResult<string?>(null); }
        public Task<IReadOnlyList<FactRow>> FactsAsync() => Task.FromResult<IReadOnlyList<FactRow>>(Empty ? [] : [new("1", "My sister's name is Jenny, and she lives in Portland."), new("2", "I write my thesis in Word, in the folder Documents\\Thesis, and Professor Hall wants chapter 3 before the end of January.")]);
        public Task<string?> ForgetAsync(string id) => Task.FromResult<string?>(null);
        public IReadOnlyList<NameRow> Names => Empty ? [] : [new("1", "via", "Dia", true), new("2", "theater", "Dia", false)];
        public Task ForgetNameAsync(string id) => Task.CompletedTask;

        public Task<IReadOnlyList<Cue.Core.Notes.Vault>> VaultsAsync() => Task.FromResult<IReadOnlyList<Cue.Core.Notes.Vault>>(Empty ? [] : [new(@"C:\Users\alex\Brain", "Brain"), new(@"C:\Users\alex\Work", "Work")]);

        public Task<IReadOnlyList<RoutineRow>> RoutinesAsync() => Task.FromResult<IReadOnlyList<RoutineRow>>(Empty ? [] : [new("Focus time", "1. open my thesis scene\n2. volume 20\n3. turn on do not disturb"), new("Good night", "1. pause the music\n2. lock the PC")]);
        public int RoutinesDeleted { get; private set; }
        public Task<string?> DeleteRoutineAsync(string name) { RoutinesDeleted++; return Task.FromResult<string?>(null); }
        public Task<IReadOnlyList<ScheduleRow>> SchedulesAsync() => Task.FromResult<IReadOnlyList<ScheduleRow>>(Empty ? [] : [new(1, "Focus time", "Every weekday at 9:00 AM, but not tomorrow"), new(2, "Pause the music", "Tomorrow at 10:30 PM"), new(3, "Open my quarterly planning scene for Berlin and Boston", "On the last day of every month at 9:00 AM")]);
        public Task<string?> StartWithWindowsAsync(bool on) => Task.FromResult<string?>(null);
        public BrainHealth Claude { get; set; } = new(BrainState.Ready);
        public Task CheckClaudeAsync() => Task.CompletedTask;
        public bool ThroughApi => Settings.ThroughApi;
        public void ThinkThroughApi(bool on) { Change(s => s with { Brain = on ? "api" : "claude-code" }); if (!on) Claude = new(BrainState.Ready); }
        public ApiKeyFrom ApiKey { get; set; }
        public string? Refuses { get; set; }
        public Task<string?> UseApiKeyAsync(string key) => Task.FromResult(Refuses);
        public void OpenLogs() { }
        public string Version => "0.1.0";
    }

    private sealed class PretendWelcome : PretendMicrophone, IWelcomeModel
    {
        public event Action? Changed;
        public event Action<string>? Heard;
        public BrainHealth Claude { get; set; } = new(BrainState.NotInstalled);
        public bool ThroughApi { get; private set; }
        public void ThinkThroughApi(bool on) => ThroughApi = on;
        public ApiKeyFrom ApiKey { get; set; }
        public SpeechSetup Speech { get; set; } = new(false);
        public bool? Finished { get; private set; }
        public void Tell() => Changed?.Invoke();
        public void Say(string words) => Heard?.Invoke(words);
        public Task CheckClaudeAsync() => Task.CompletedTask;
        public string InstallCommand => "irm https://claude.ai/install.ps1 | iex";
        public Task<string?> OpenSignInAsync() => Task.FromResult<string?>(null);
        public string? Microphone { get; set; }
        public void OpenMicrophonePrivacy() { }
        public string SpeechSize => "482 MB";
        public void SetUpSpeech() { }
        public void CancelSpeech() { }
        public string TalkKeyName => "Right Ctrl";
        public string TypeKeyName => "Ctrl+Alt+Space";
        public string MoreTalkKeys => "The Copilot key and Ctrl+Windows work too.";
        public void BeginTryOut() { }
        public void Finish(bool completed) => Finished = completed;
    }

    /// <summary>Whether a window has these colours now.</summary>
    private static bool Is(Window w, Palette palette) => w.Foreground == palette.Ink;

    /// <summary>What a window shows, drawn at any scale.</summary>
    private static void Window(string path, Window window, double scale)
    {
        foreach (var orb in Inside<Orb>(window)) orb.Sharpness = scale;
        window.UpdateLayout();
        var content = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth * scale), (int)Math.Ceiling(content.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        // Where Windows lays its glass behind the window there is nothing in this picture, so the ground of the list stands in for it.
        var ground = new DrawingVisual();
        using (var dc = ground.RenderOpen()) dc.DrawRectangle(Theme.Now.Side, null, new(0, 0, content.ActualWidth, content.ActualHeight));
        bitmap.Render(ground);
        bitmap.Render(content);
        Save(path, bitmap);
    }

    /// <summary>The whole page behind the scroll bar.</summary>
    private static void Long(string path, Window window, double scale)
    {
        foreach (var orb in Inside<Orb>(window)) orb.Sharpness = scale;
        window.UpdateLayout();
        var page = (FrameworkElement)Inside<ScrollViewer>(window).First(s => s.Content is Grid).Content;
        var ground = new DrawingVisual();
        double w = page.ActualWidth + page.Margin.Left + page.Margin.Right, h = page.ActualHeight + page.Margin.Top + page.Margin.Bottom;
        using (var dc = ground.RenderOpen())
        {
            dc.DrawRectangle(Theme.Now.Page, null, new(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(page) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new(0, 0, w, h) }, null, new(0, 0, w, h));
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(ground);
        Save(path, bitmap);
    }

    // ---- drawing ----

    /// <summary>The same thing over a document, a code editor and a photo, next to each other. Glass shows them blurred, as on the screen.</summary>
    private static void Pair(string path, double width, double height, double scale, Func<(FrameworkElement What, Action Ready)> make)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var ready = new List<Action>();
        foreach (var ground in new[] { "paper", "code", "photo" })
        {
            var (what, then) = make();
            ready.Add(then);
            var cell = new Grid { Width = width, Height = height, ClipToBounds = true };
            cell.Children.Add(Desktop(width, height, ground));
            cell.Children.Add(what);
            row.Children.Add(cell);
            if (!Theme.Now.HighContrast && what is StageView or RingView)
            {
                var behind = Frost.Of(Shot(Desktop(width, height, ground), width, height, scale), scale);
                if (what is StageView stage) stage.Show(behind, new(0, 0, width, height)); else ((RingView)what).Show(behind, new(0, 0, width, height));
            }
        }
        Draw(path, row, width * 3, height, scale, () => ready.ForEach(r => r()));
    }

    private static RenderTargetBitmap Shot(FrameworkElement what, double width, double height, double scale)
    {
        what.Measure(new(width, height)); what.Arrange(new(0, 0, width, height)); what.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(what);
        bitmap.Freeze();
        return bitmap;
    }

    private static void Draw(string path, FrameworkElement what, double width, double height, double scale, Action? ready = null)
    {
        void Lay() { what.Measure(new(width, height)); what.Arrange(new(0, 0, width, height)); what.UpdateLayout(); }
        Lay();
        ready?.Invoke();
        Lay();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(what);
        Save(path, bitmap);
    }

    private static void Save(string path, BitmapSource picture)
    {
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(path);
        png.Save(file);
    }

    /// <summary>Something to stand behind: a document, a code editor, a photo, or one colour.</summary>
    private static FrameworkElement Desktop(double width, double height, string kind)
    {
        if (kind is "white" or "black") return new Border { Width = width, Height = height, Background = kind == "black" ? Brushes.Black : Brushes.White };
        if (kind.StartsWith('#')) return new Border { Width = width, Height = height, Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(kind)) };
        if (kind is "photo") return Landscape(width, height);
        const string words = "The committee met in the reading room at nine and went through the whole of the second chapter, line by line, until every figure had been checked against the ledger. ";
        var code = kind is "code";
        return new Border
        {
            Width = width, Height = height, ClipToBounds = true, Background = code ? new SolidColorBrush(Color.FromRgb(24, 26, 31)) : Brushes.White,
            Child = new TextBlock { Text = string.Concat(Enumerable.Repeat(words, 60)), FontFamily = new(code ? "Consolas" : "Georgia"), FontSize = 15, LineHeight = 22, TextWrapping = TextWrapping.Wrap, Margin = new(28, 10, 28, 0), Foreground = code ? new SolidColorBrush(Color.FromRgb(210, 215, 225)) : Brushes.Black },
        };
    }

    /// <summary>Made up, always the same: a sky, a sun, hills and trees. Strong colours, and light beside dark.</summary>
    private static Canvas Landscape(double width, double height)
    {
        var all = new Canvas { Width = width, Height = height, ClipToBounds = true };
        var chance = new Random(7);
        var sky = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
        foreach (var (at, colour) in new[] { (0, "#1B5FB8"), (0.3, "#5FA8E8"), (0.5, "#BFE0F5"), (0.7, "#FBE3B8") }) sky.GradientStops.Add(new((Color)ColorConverter.ConvertFromString(colour), at));
        all.Children.Add(new Rectangle { Width = width, Height = height, Fill = sky });
        void Oval(double x, double y, double w, double h, Color c) { var e = new Ellipse { Width = w, Height = h, Fill = new SolidColorBrush(c) }; Canvas.SetLeft(e, x - w / 2); Canvas.SetTop(e, y - h / 2); all.Children.Add(e); }
        for (var i = 0; i < 40; i++) Oval(chance.NextDouble() * width, chance.NextDouble() * 140, 90 + chance.NextDouble() * 120, 26 + chance.NextDouble() * 26, Color.FromArgb(70, 255, 255, 255));
        Oval(width * 0.66, 60, 90, 90, Color.FromRgb(255, 250, 225));
        foreach (var (level, colour) in new[] { (0.24, "#7FA7B8"), (0.42, "#4E8463"), (0.62, "#2A5230") })
            all.Children.Add(new Polygon { Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colour)), Points = [new(0, height), .. Enumerable.Range(0, (int)(width / 6) + 2).Select(i => new Point(i * 6, height * level + 26 * Math.Sin(i / (9 + 14 * level) + 9 * level) + 5 * Math.Sin(i / 3.7))), new(width + 12, height)] });
        for (var i = 0; i < 260; i++) { var y = height * (0.6 + 0.4 * chance.NextDouble()); Oval(chance.NextDouble() * width, y, 8 + 10 * y / height, 16 + 24 * y / height, Color.FromRgb((byte)chance.Next(90), (byte)chance.Next(30, 140), (byte)chance.Next(70))); }
        return all;
    }
}
