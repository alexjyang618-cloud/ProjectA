using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Cue.Core.Look;

namespace Cue.App.Ui;

/// <summary>The microphone as the orb that swells with the voice, beside the list of microphones, with a sentence that says whether Cue hears anything.</summary>
internal sealed class Meter : Grid
{
    private const string Quiet = "Say something. The orb follows your voice.";
    /// <summary>
    /// The meter that has the microphone. A window that is built anew has two for a moment, and the one that goes must not
    /// take the microphone from the one that came.
    /// </summary>
    private static Meter? holder;

    private readonly IMicrophoneModel model;
    private readonly Func<string?> which;
    private readonly bool calm;
    private readonly Orb orb = new() { Look = OrbLook.Listening, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock words = Parts.Note(Quiet);
    private double level, loud;
    private TimeSpan last;
    private bool on;

    /// <summary>The microphone could not be used, or can be again.</summary>
    public event Action<string?>? Problem;
    /// <summary>A voice was heard since the meter started.</summary>
    public bool Heard { get; private set; }
    public event Action? FirstHeard;

    /// <param name="picker">The list of microphones, which stands beside the orb.</param>
    public Meter(IMicrophoneModel model, Func<string?> which, bool calm, FrameworkElement picker)
    {
        (this.model, this.which, this.calm) = (model, which, calm);
        orb.Calm = calm;
        orb.Settle(0);
        words.Margin = new(0, 7, 0, 0);
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        ColumnDefinitions.Add(new());
        var right = new StackPanel { Margin = new(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { picker, words } };
        SetColumn(right, 1);
        Children.Add(orb);
        Children.Add(right);
        Loaded += (_, _) =>
        {
            if (Window.GetWindow(this) is { } w && w != home) { home = w; w.StateChanged += OnState; w.Deactivated += OnAway; w.Activated += OnBack; }
            // Built anew for other colours while the owner is somewhere else: then the microphone stays shut until they come back.
            if (Here) Start();
        };
        Unloaded += (_, _) =>
        {
            if (home is { } w) { w.StateChanged -= OnState; w.Deactivated -= OnAway; w.Activated -= OnBack; }
            home = null;
            Stop();
        };
    }

    private Window? home;
    private int turn;
    private bool Here => home is null or { IsActive: true, WindowState: not WindowState.Minimized };
    /// <summary>A minimized window does not listen.</summary>
    private void OnState(object? sender, EventArgs e) { if (home?.WindowState == WindowState.Minimized) Stop(); else if (!on && Here) Start(); }

    /// <summary>The microphone is let go while the owner is somewhere else. Back from Windows' settings, it is tried again.</summary>
    private void OnAway(object? sender, EventArgs e)
    {
        if (!on) return;
        Stop();
        orb.Level = 0;
        orb.Settle(0);
    }

    private void OnBack(object? sender, EventArgs e) { if (!on) Start(); }

    /// <summary>Starts, or starts again with another microphone.</summary>
    public void Start()
    {
        if (!on)
        {
            on = true;
            Volatile.Write(ref level, 0);
            model.Level += OnLevel;
            CompositionTarget.Rendering += OnFrame;
        }
        holder = this;
        var mine = ++turn;
        Parts.Run(async () =>
        {
            var problem = await model.StartMeterAsync(which());
            if (!on) { LetGo(); return; }     // the page went away while the microphone was opening
            if (mine != turn) return;         // another microphone was picked meanwhile: what became of this one says nothing about that
            var said = words.Text;
            words.Text = problem ?? (Heard ? "Cue hears you." : Quiet);
            if (words.Text != said) Parts.Announce(words);
            words.Foreground = problem is null ? Theme.Now.Soft : Theme.Now.Trouble;
            orb.Trouble = problem is not null;
            Problem?.Invoke(problem);
        });
    }

    private void Stop()
    {
        if (!on) return;
        on = false;
        model.Level -= OnLevel;
        CompositionTarget.Rendering -= OnFrame;
        LetGo();
    }

    private void LetGo()
    {
        if (holder is { } other && other != this && other.on && other.model == model) return;
        if (holder == this) holder = null;
        Parts.Safely(model.StopMeter);
    }

    private void OnLevel(double l) => Volatile.Write(ref level, l);

    private void OnFrame(object? sender, EventArgs e)
    {
        var at = ((RenderingEventArgs)e).RenderingTime;
        if ((at - last).TotalSeconds is >= 0 and < 0.012) return;     // 60 times a second is enough, also on a faster screen
        var dt = Math.Clamp((at - last).TotalSeconds, 0, 0.05);
        last = at;
        orb.Level = orb.Trouble ? 0 : Volatile.Read(ref level);
        orb.Step(dt);
        // A voice, not a click: loud enough for a quarter of a second in all.
        if (Heard || orb.Trouble) return;
        if (orb.Level > 0.12) loud += dt;
        if (loud < 0.25) return;
        Heard = true;
        words.Text = "Cue hears you.";
        Parts.Announce(words);
        FirstHeard?.Invoke();
    }
}

/// <summary>
/// Moves an orb that stands in a window: 30 frames a second as long as its picture changes, and none when it has come to
/// rest, is not there or its window is minimized. Whoever changes the orb calls <see cref="Wake"/>.
/// </summary>
internal sealed class OrbFrames
{
    private readonly Orb orb;
    private TimeSpan last;
    private bool on;

    public OrbFrames(Orb orb)
    {
        this.orb = orb;
        orb.Loaded += (_, _) => Wake();
        orb.Unloaded += (_, _) => Sleep();
    }

    public void Wake()
    {
        if (on || !orb.IsLoaded) return;
        on = true;
        last = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void Sleep()
    {
        if (!on) return;
        on = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var at = ((RenderingEventArgs)e).RenderingTime;
        if (last != TimeSpan.Zero && (at - last).TotalSeconds is >= 0 and < 0.03) return;
        var dt = last == TimeSpan.Zero ? 0.033 : Math.Clamp((at - last).TotalSeconds, 0, 0.1);
        last = at;
        if (!orb.Step(dt) || Window.GetWindow(orb)?.WindowState == WindowState.Minimized) Sleep();
    }
}
