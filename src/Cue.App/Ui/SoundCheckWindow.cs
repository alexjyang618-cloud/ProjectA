using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Cue.Core;
using Cue.Core.Look;
using Cue.Core.Voice;

namespace Cue.App.Ui;

/// <summary>"Find the best sound": the owner reads a few sentences, and hears which of the three sounds Cue understood best.</summary>
internal sealed class SoundCheckWindow : Window
{
    private readonly ISettingsModel model;
    private readonly Action used;
    private readonly Border stand = new();
    private readonly CancellationTokenSource closed = new();
    private readonly Orb orb = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private Action page;
    private double level;
    private TimeSpan last;
    private bool running;

    /// <param name="used">Another sound was chosen here: the settings show it.</param>
    public SoundCheckWindow(ISettingsModel model, Action used)
    {
        (this.model, this.used) = (model, used);
        page = Intro;
        orb.Calm = model.Settings.ReducedMotion || !SystemParameters.ClientAreaAnimation;
        orb.Settle(0);
        Parts.Frame(this, "Find the best sound", 600, 500);
        Dress();
        stand.Padding = new(44, 28, 44, 32);
        Theme.Changed += OnTheme;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { e.Handled = true; Close(); } };
        Closed += (_, _) =>
        {
            Theme.Changed -= OnTheme;
            closed.Cancel();                // lets the microphone go, and the sound with it
            Watch(false);
        };
        Go(Intro);
    }

    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

    /// <summary>The page on the ground that all windows share. Only the title bar shows Windows' glass.</summary>
    private void Dress()
    {
        (scroll.Parent as Border)?.Child = null;
        scroll.Content = stand;
        Content = new Border { Background = Theme.Now.Page, Child = scroll };
    }

    private void OnTheme() => Parts.Safely(() => { Parts.Paint(this); Dress(); page(); });

    private void Go(Action to)
    {
        page = to;
        to();
    }

    private void Show(string title, FrameworkElement[] parts, params Button[] buttons)
    {
        // The orb stays the same one from sentence to sentence, so it has to leave its old place first.
        (orb.Parent as Panel)?.Children.Remove(orb);
        var row = new WrapPanel { Margin = new(0, 24, 0, 0) };
        foreach (var b in buttons) { b.Margin = new(0, 0, 8, 0); row.Children.Add(b); }
        var all = new StackPanel { Children = { Parts.Title(title) } };
        foreach (var p in Parts.Grouped(parts)) all.Children.Add(p);
        all.Children.Add(row);
        stand.Child = all;
    }

    /// <summary>For the keyboard. Later, because a page that was just put there cannot have the focus yet.</summary>
    private void Focus(Button b) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { if (b.IsVisible) b.Focus(); });

    // ---- pages ----

    private void Intro()
    {
        var start = Parts.Button("Start", Start, "Cue.Main");
        Show("Find the best sound",
            [
                Parts.Lead("Read a few short sentences aloud. Cue hears each one in up to three ways and tells you which it understood best."),
                Parts.Note("Sit as you usually do, and turn music off. The sound stays in this PC's memory and is thrown away after each sentence. Nothing changes unless you say so."),
            ],
            start, Parts.Button("Close", Close));
        Focus(start);
    }

    private void Step(CheckStep step)
    {
        var reading = step.Stage == CheckStage.Reading;
        orb.Look = reading ? OrbLook.Listening : OrbLook.Thinking;
        var head = Parts.Note(step.Of > 0 ? $"{step.At} of {step.Of}" : " ");
        head.Margin = new(0, 5, 0, 18);
        var sentence = new TextBlock
        {
            Text = reading || step.Stage == CheckStage.Working ? step.Sentence : " ", FontFamily = Theme.Text, FontWeight = FontWeights.SemiBold, FontSize = 18, LineHeight = 25,
            Foreground = reading ? Theme.Now.Ink : Theme.Now.Soft, TextWrapping = TextWrapping.Wrap, Margin = new(0, 14, 0, 6),
        };
        var note = Parts.Note(step.Stage switch
        {
            CheckStage.Opening => "Opening the microphone.",
            CheckStage.Working => "Looking at what Cue understood.",
            _ => step.Note ?? "Read it as you would say it to Cue, then stop talking.",
        });
        if (reading && step.Note is not null) note.Foreground = Theme.Now.Ink;
        // Not announced: a screen reader would talk into the microphone.
        Show(reading ? "Read this aloud" : "One moment", [head, orb, sentence, note], Parts.Button("Stop", Close));
    }

    private void Trouble(string problem)
    {
        var words = Parts.Marked(problem, false);
        words.Margin = new(0, 18, 0, 0);
        var again = Parts.Button("Try again", Start, "Cue.Main");
        Show("That did not work", [words], again, Parts.Button("Close", Close));
        if (words.Children[^1] is TextBlock t) Parts.Announce(t);
        Focus(again);
    }

    private void Result(SoundVerdict verdict, IReadOnlyList<string> missing)
    {
        var says = Parts.Body(verdict.Says, false);
        says.Margin = new(0, 6, 0, 20);
        var now = MicSounds.Known(model.Settings.MicMode);
        var parts = new List<FrameworkElement> { says };
        foreach (var s in verdict.Scores)
        {
            var count = Parts.Body($"{s.Right} of {s.Words} words right", false);
            if (s.Mode == verdict.Use) count.FontWeight = FontWeights.SemiBold;
            AutomationProperties.SetName(count, $"{MicSounds.Name(s.Mode)}: {count.Text}");
            parts.Add(Parts.Row(MicSounds.Name(s.Mode), Parts.Note(MicSounds.About(s.Mode) + (s.Mode == now ? ", in use now" : "")), count));
        }
        foreach (var m in missing) parts.Add(Parts.Row(MicSounds.Name(m), Parts.Note(MicSounds.About(m)), Parts.Note("Does not open on this microphone")));
        var close = Parts.Button("Close", Close);
        if (verdict.Use is not { } use)
        {
            Show("What Cue understood", [.. parts], close, Parts.Button("Check again", Start, "Cue.Quiet"));
            Focus(close);
        }
        else
        {
            var take = Parts.Button("Use " + MicSounds.Name(use), () =>
            {
                model.Change(s => s with { MicMode = use });
                Close();
                used();
            }, "Cue.Main");
            Show("What Cue understood", [.. parts], take, close);
            Focus(take);
        }
        Parts.Announce(says);
    }

    // ---- the check ----

    private void Start()
    {
        if (running) return;
        running = true;
        Go(() => Step(new(CheckStage.Opening)));
        Parts.Run(async () =>
        {
            CheckResult result;
            // The talk key would begin a request in the middle of a sentence, on the same microphone.
            model.KeysPaused = true;
            Watch(true);
            try
            {
                var (check, problem) = await model.SoundCheckAsync();
                if (check is null) result = new(Problem: problem ?? "The check could not begin. Try it again.");
                else
                    using (check)
                    {
                        check.Level += l => Volatile.Write(ref level, l);
                        check.Stepped += step => Dispatcher.BeginInvoke(() => { if (running && !closed.IsCancellationRequested) Parts.Safely(() => Go(() => Step(step))); });
                        result = await check.RunAsync(closed.Token);
                    }
            }
            catch (Exception e)
            {
                Log.Error("sound check", e);
                result = new(Problem: "The check could not be finished. Try it again.");
            }
            finally
            {
                running = false;
                Watch(false);
                model.KeysPaused = false;
            }
            if (closed.IsCancellationRequested) return;
            if (result.Verdict is { } verdict) Go(() => Result(verdict, result.Missing ?? []));
            else Go(() => Trouble(result.Problem ?? "The check was stopped."));
        });
    }

    private void Watch(bool on)
    {
        CompositionTarget.Rendering -= OnFrame;
        Volatile.Write(ref level, 0);
        if (on) CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var at = ((RenderingEventArgs)e).RenderingTime;
        if ((at - last).TotalSeconds is >= 0 and < 0.012) return;
        var dt = Math.Clamp((at - last).TotalSeconds, 0, 0.05);
        last = at;
        orb.Level = orb.Look == OrbLook.Listening ? Volatile.Read(ref level) : 0;
        orb.Step(dt);
    }
}
