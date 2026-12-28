using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Cue.Core;

namespace Cue.App.Ui;

/// <summary>
/// The pill: one line of text that stays the same thing from the first word to the end. While the owner talks it holds their
/// words, then the step that Cue is at, then the answer when that is short. More words than fit make it a small box.
/// Under the pointer it opens: to the steps so far while Cue works, to its buttons when it holds an answer.
/// </summary>
internal sealed class PillAct : Act
{
    private const double Size = 14, Line = 20, Rise = 9, Edge = 8, Open = 320;
    private const int Steps = 5, Lines = 4;
    private const double In = 0.26, Out = 0.07;

    private readonly TextBlock words = Fresh(), before = Fresh();
    private readonly TextBlock more = Small("");
    private readonly StackPanel steps = new() { Visibility = Visibility.Collapsed };
    private readonly Button stop;
    private readonly StackPanel tools;
    private Show show;
    private readonly Tail lines = new(Lines * Line) { VerticalAlignment = VerticalAlignment.Top };
    private double risen = 1, gone = 1;
    private string step = "";       // the last thing that was done, for the time in which Cue only thinks
    private bool near, over;        // the pointer is here; the line is about something that is over

    /// <summary>How the key works, under "Listening" the first times.</summary>
    public string Hint { get; set; } = "";

    public override Thickness Pad => new(16, Edge, Edge, Edge);
    public override double Corner => 18;
    public override bool Follows => true;
    public override bool Live => show.Mode is Mode.Answer;
    public override FrameworkElement? StopSign => stop.Visibility == Visibility.Visible ? stop : null;

    public PillAct(Show show, string hint, Action stopped, Action close, Action<Show> copy)
    {
        this.show = show;
        Hint = hint;
        LastChildFill = true;
        stop = StopButton(stopped);
        Button copier = null!;
        copier = Sign(Signs.Copy, "Copy the answer", () => { copy(this.show); AnswerAct.Copied(copier); }, 24);
        var shut = Sign(Signs.Close, "Close", close, 24);
        shut.Margin = new(6, 0, -2, 0);
        tools = new() { Orientation = Orientation.Horizontal, Children = { copier, shut }, Margin = new(0, -2, 0, -2), Visibility = Visibility.Collapsed };
        foreach (FrameworkElement e in new FrameworkElement[] { stop, tools }) { e.VerticalAlignment = VerticalAlignment.Top; SetDock(e, Dock.Right); Children.Add(e); }
        more.Margin = new(0, 2, 0, 0);
        foreach (var e in new FrameworkElement[] { more, steps, words, before }) e.HorizontalAlignment = HorizontalAlignment.Left;
        before.Opacity = 0;
        lines.Child = words;
        // The old text lies on a canvas: it may be higher than the new one, and must not hold the pill open.
        var room = new Grid { Children = { new Canvas { Children = { new Tail(Lines * Line) { Child = before } } }, lines } };
        Children.Add(new StackPanel { Children = { room, more, steps } });
        Fill(show, false);
        // A screen reader hears of a text only once it is on the screen.
        Loaded += (_, _) => Announce(words);
    }

    private static TextBlock Fresh() => new()
    {
        FontFamily = Theme.Text, FontSize = Size, FontWeight = FontWeights.Medium, LineHeight = Line, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, RenderTransform = new TranslateTransform(),
    };

    /// <summary>Whether a line fits into the pill as one line. On the UI thread.</summary>
    public static bool Fits(string line)
    {
        if (line.Length > 80 || line.Contains('\n')) return false;
        var t = Fresh();
        t.Text = line;
        t.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        return t.DesiredSize.Width < 400 - 2 * 16 - 1;
    }

    public override bool Takes(Show s) => s.Mode switch
    {
        Mode.Listening or Mode.Thinking or Mode.Acting => true,
        // Without someone waiting for a typed answer (Stage.AskAsync brings the box) the question is only shown.
        Mode.Asking => !s.YesNo,
        Mode.Answer => AnswerAct.Fits(s),
        _ => false,
    };

    public override void Update(Show show) => Fill(show, true);

    private void Fill(Show next, bool move)
    {
        var was = show;
        show = next;
        var working = next.Mode is Mode.Thinking or Mode.Acting;
        // Between two rounds Cue thinks again: the last step stays, a little softer, so the text does not flicker back and forth.
        over = next.Mode is Mode.Thinking && next.Doing is Doing.Nothing && next.Trail.Count > 0;
        if (next.Doing is not (Doing.Nothing or Doing.Slow) && next.Line.Length > 0) step = next.Line;
        var (text, soft) = next.Mode switch
        {
            Mode.Listening => next.Heard.Length > 0 ? (next.Heard, false) : ("Listening", true),
            Mode.Answer or Mode.Asking => (next.Line.Trim().Length > 0 ? next.Line.Trim() : "Done.", false),
            _ when next.Line.Length > 0 => (next.Line, over),
            _ when next.Trail.Count > 0 => (step.Length > 0 ? step : next.Trail[^1], true),
            Mode.Thinking when next.Trail.Count == 0 && next.Heard.Length > 0 => (next.Heard, true),
            Mode.Thinking => ("One moment", true),
            _ => ("Working on it", true),
        };
        text = next.Mode is Mode.Listening ? text.ReplaceLineEndings(" ") : text;
        var ink = soft ? Now.Soft : Now.Ink;
        if (text != words.Text)
        {
            // Words that are being said just grow. Anything else is a new line: it rises into place while the old one goes.
            var live = next.Mode is Mode.Listening && was.Mode is Mode.Listening && was.Heard.Length > 0;
            if (move && !live)
            {
                (before.Text, before.Foreground, before.TextWrapping, before.Width) = (words.Text, words.Foreground, words.TextWrapping, words.Width);
                (gone, risen) = (1 - words.Opacity, 0);
                words.Opacity = 0;
            }
            words.Text = text;
            if (next.Mode is not Mode.Listening) Announce(words);
        }
        words.Foreground = ink;
        // Live words push the oldest lines out. Anything else is to be read, so it gets more room.
        lines.Most = Line * (next.Mode is Mode.Listening ? Lines : 2 * Lines);
        AutomationProperties.SetName(words, next.Mode is Mode.Listening && next.Heard.Length == 0 ? "Cue is listening" : text);
        if (next.Mode is Mode.Listening && (!move || was.Mode is not Mode.Listening)) Announce(words);

        // Cue asked something in its answer and listens for the reply: the question stays in sight.
        // The microphone has closed again and the answer stays: so does the room of the small line, or the pill would twitch.
        var room = move && was.Mode is Mode.Answer && next is { Mode: Mode.Answer, Open: false } && was.Line == next.Line && more.Visibility != Visibility.Collapsed;
        if (!room) more.Text = next is { Mode: Mode.Answer, Open: true } ? StillOpen : next.Mode is Mode.Listening ? next.Heard.Length == 0 && next.Line.Length > 0 ? next.Line : Hint : next.Mode is Mode.Thinking && next.Line.Length == 0 && next.Trail.Count == 0
            ? next.Tier switch { Tier.Smart => "The stronger model is on it. This takes a little longer.", Tier.Deep => "The strongest model is on it. This takes longer.", _ => "" } : "";
        more.Visibility = room ? Visibility.Hidden : more.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        stop.Visibility = working ? Visibility.Visible : Visibility.Collapsed;
        if (was.Mode != next.Mode && next.Mode is not (Mode.Thinking or Mode.Acting)) near = false;
        Unfold();
    }

    public override void Near(bool near)
    {
        if (near == this.near) return;
        this.near = near;
        Unfold();
        Resize();
    }

    private void Unfold()
    {
        tools.Visibility = near && show.Mode is Mode.Answer ? Visibility.Visible : Visibility.Collapsed;
        // The step under way is the line itself; the trail holds what came before it.
        IReadOnlyList<string> past = near && show.Mode is Mode.Thinking or Mode.Acting ? [.. (over || show.Trail.Count > 0 && show.Trail[^1] == show.Line ? show.Trail.SkipLast(1) : show.Trail).TakeLast(Steps).Reverse()] : [];
        if (!near) past = [];
        steps.Visibility = past.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (steps.Tag is IReadOnlyList<string> shown && shown.SequenceEqual(past)) return;
        steps.Tag = past;
        steps.Children.Clear();
        steps.Margin = new(0, past.Count > 0 ? 7 : 0, 0, past.Count > 0 ? 5 : 0);
        foreach (var step in past)
        {
            var tick = Signs.Draw(Signs.Check, 14, Now.Accent, 1.7);
            tick.Margin = new(0, 0, 9, 0);
            SetDock(tick, Dock.Left);
            var line = Words(step, 13.5, 20, FontWeights.Normal, Now.Soft);
            (line.TextWrapping, line.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
            steps.Children.Add(new DockPanel { Height = 24, Children = { tick, line } });
        }
    }

    public override Size Want(double room)
    {
        // What stands right of the text, with the space before it. Without anything the text ends as far from the edge as it began.
        var side = stop.Visibility == Visibility.Visible ? 20 + 9 : tools.Visibility == Visibility.Visible ? 24 + 6 + 24 - 2 + 10 : 16 - Edge;
        var most = room - side;
        (words.TextWrapping, words.Width) = (TextWrapping.NoWrap, double.NaN);
        words.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        var wide = Math.Ceiling(words.DesiredSize.Width) + 1;          // sizes come back rounded
        if (wide > most || words.Text.Contains('\n')) { wide = most; (words.TextWrapping, words.Width) = (TextWrapping.Wrap, most); }
        if (more.Visibility != Visibility.Collapsed)
        {
            more.Width = double.NaN;
            more.Measure(new(most, double.PositiveInfinity));
            wide = Math.Min(most, Math.Max(wide, Math.Ceiling(more.DesiredSize.Width) + 1));
            more.Width = wide;
        }
        if (steps.Visibility == Visibility.Visible) wide = Math.Max(wide, Math.Min(most, Open - Pad.Left - Pad.Right - side));
        var last = Width;
        Width = wide + side;
        Measure(new(Width, double.PositiveInfinity));
        var size = new Size(Width, DesiredSize.Height);
        Width = last;
        return size;
    }

    public override bool Step(double dt, bool calm)
    {
        if (risen >= 1 && gone >= 1) return false;
        gone = calm ? 1 : Math.Min(1, gone + dt / Out);
        // First the old line goes, then the new one comes: two texts on top of each other cannot be read.
        if (gone > 0.55) risen = calm ? 1 : Math.Min(1, risen + dt / In);
        before.Opacity = 1 - gone;
        if (gone >= 1) before.Text = "";
        words.Opacity = Ease.Out(risen);
        ((TranslateTransform)words.RenderTransform).Y = Rise * (1 - Ease.Out(risen));
        return true;
    }
}
