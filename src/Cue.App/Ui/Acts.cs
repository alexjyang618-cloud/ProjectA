using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Cue.Core;

namespace Cue.App.Ui;

// What stands on the stage, one class per layout. An act lays itself out once per change; StageView moves and fades it.

internal abstract class Act : DockPanel
{
    protected Act() => LastChildFill = false;

    /// <summary>Needs the wide stage.</summary>
    public virtual bool Wide => false;
    /// <summary>The pointer may do something here.</summary>
    public virtual bool Live => false;
    /// <summary>True when this act can show the new state itself, without a change of scene.</summary>
    public virtual bool Takes(Show show) => false;
    public virtual void Update(Show show) { }
    /// <summary>The pointer came or went.</summary>
    public virtual void Near(bool near) { }
    /// <summary>The owner answers a question by voice: the words so far, or null when they stopped without an answer.</summary>
    public virtual void Hear(string? words) { }
    /// <summary>It grows upwards, and its last line stays where it is.</summary>
    public virtual bool Grounded => false;
    /// <summary>One frame of whatever moves inside. True while something does.</summary>
    public virtual bool Step(double dt, bool calm) => false;

    protected static Palette Now => Theme.Now;

    protected void Down(UIElement e) { SetDock(e, Dock.Top); Children.Add(e); }

    protected static TextBlock Line(string text, double size = 20) => new()
    {
        Text = text, FontFamily = Theme.Display, FontSize = size, LineHeight = Math.Round(size * 1.3), Foreground = Now.Limelight, TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>The owner's own words, small, above what Cue makes of them.</summary>
    protected static TextBlock Heard(string words) => new()
    {
        Text = words.Length == 0 ? "" : "\u201C" + words.ReplaceLineEndings(" ") + "\u201D", FontFamily = Theme.Text, FontSize = 14, LineHeight = 19, Foreground = Now.Dust,
        TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, Margin = new(0, 0, 0, 5), Visibility = words.Length == 0 ? Visibility.Collapsed : Visibility.Visible,
    };

    /// <summary>A hint, or what is less important.</summary>
    protected static TextBlock Small(string text) => new() { Text = text, FontFamily = Theme.Text, FontSize = 13, LineHeight = 18, Foreground = Now.Dust, TextWrapping = TextWrapping.Wrap };

    /// <summary>Has a screen reader say the text of this element, now and when it changes.</summary>
    protected static void Announce(TextBlock t) => Parts.Announce(t);

    /// <summary>A scroller whose last lines fade out while there is more below.</summary>
    protected static Grid Scroller(FrameworkElement content, out ScrollViewer scroll, Color ground)
    {
        var s = scroll = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, PanningMode = PanningMode.VerticalOnly, Background = Brushes.Transparent };
        var fade = new Rectangle
        {
            Height = 34, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Visibility = Visibility.Collapsed, Margin = new(0, 0, 12, 0),
            Fill = Now.HighContrast ? null : new LinearGradientBrush(Color.FromArgb(0, ground.R, ground.G, ground.B), ground, 90),
        };
        s.ScrollChanged += (_, _) => fade.Visibility = s.ScrollableHeight - s.VerticalOffset > 2 ? Visibility.Visible : Visibility.Collapsed;
        return new() { Children = { s, fade } };
    }

    protected static Button Sign(string data, string name, Action click)
    {
        var b = new Button { Style = Theme.Style("Cue.Quiet"), Content = Signs.Draw(data, 16, Now.Dimmer), Padding = new(6), Focusable = false, ToolTip = name };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }
}

/// <summary>A child that may be taller than its room keeps its end in sight: live words push the oldest lines out at the top.</summary>
internal sealed class Tail(double most) : Decorator
{
    protected override Size MeasureOverride(Size room)
    {
        if (Child is null) return default;
        Child.Measure(new(room.Width, double.PositiveInfinity));
        return new(Math.Min(room.Width, Child.DesiredSize.Width), Math.Min(most, Child.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        if (Child is { } c) c.Arrange(new(0, size.Height - c.DesiredSize.Height, size.Width, c.DesiredSize.Height));
        return size;
    }

    protected override Geometry? GetLayoutClip(Size slot) => new RectangleGeometry(new(0, 0, ActualWidth, ActualHeight));
}

/// <summary>
/// Breaks a few lines of text so that they are about equally long: no single word is left alone on the last one. For text
/// that is complete; live words would jump about.
/// </summary>
internal sealed class Even : Decorator
{
    private double wide;

    protected override Size MeasureOverride(Size room)
    {
        if (Child is not TextBlock text) return default;
        wide = room.Width;
        text.Measure(new(room.Width, double.PositiveInfinity));
        var size = text.DesiredSize;
        if (size.Height > room.Height) { text.Measure(room); return text.DesiredSize; }     // too long: it fills the room and ends in dots
        if (double.IsInfinity(room.Width) || size.Height < text.LineHeight * 1.5 || size.Height > text.LineHeight * 5.5) return size;
        // The narrowest width that needs no line more.
        double low = room.Width * 0.6, high = room.Width;
        while (high - low > 6)
        {
            var half = (low + high) / 2;
            text.Measure(new(half, double.PositiveInfinity));
            if (text.DesiredSize.Height > size.Height + 1) low = half; else high = half;
        }
        wide = Math.Min(room.Width, Math.Ceiling(high));
        text.Measure(new(wide, double.PositiveInfinity));
        return new(text.HorizontalAlignment == HorizontalAlignment.Center ? wide : text.DesiredSize.Width, size.Height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        Child?.Arrange(new(0, 0, Math.Min(wide, Math.Max(size.Width, Child.DesiredSize.Width)), size.Height));
        return size;
    }
}

/// <summary>Listening, and thinking about what was heard: the words stay where they are and only the light changes.</summary>
internal sealed class WordsAct : Act
{
    private readonly string hint;
    private readonly TextBlock words = Line("");
    private readonly TextBlock more = Small("");

    public WordsAct(Show show, string hint = "")
    {
        this.hint = hint;
        more.Margin = new(0, 5, 0, 0);
        words.TextWrapping = TextWrapping.Wrap;
        Down(new Tail(words.LineHeight * 4) { Child = words });
        Down(more);
        Update(show);
        if (show.Mode is Mode.Listening) { words.SetValue(AutomationProperties.NameProperty, "Cue is listening"); Announce(words); }
    }

    public override bool Takes(Show show) => show.Mode is Mode.Listening || (show.Mode is Mode.Thinking && show.Line.Length == 0 && show.Trail.Count == 0);

    public override void Update(Show show)
    {
        var listening = show.Mode is Mode.Listening;
        words.Text = show.Heard.Length > 0 ? show.Heard : listening ? "Listening" : "One moment";
        words.Foreground = show.Heard.Length > 0 && listening ? Now.Limelight : Now.Dimmer;
        more.Text = listening ? hint : show.Tier switch { Tier.Smart => "The stronger model is on it. This takes a little longer.", Tier.Deep => "The strongest model is on it. This takes longer.", _ => "" };
        more.Visibility = more.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(words, listening && show.Heard.Length == 0 ? "Cue is listening" : words.Text);
    }
}

/// <summary>
/// Doing things: the last few steps, and under them, next to the lamps, what is happening now. The line keeps its place;
/// what is done rolls up and away from it, as credits do.
/// </summary>
internal sealed class DoingAct : Act
{
    private const int Shown = 3;
    private const double Row = 21;
    private readonly string heard;
    private readonly TextBlock now = Line("");
    private readonly StackPanel trail = new() { Margin = new(0, 0, 0, 6), Visibility = Visibility.Collapsed };
    private readonly TranslateTransform roll = new();
    private Glide rolling = new(0, 0.085);
    private UIElement? newest;
    private IReadOnlyList<string> steps = [];

    public override bool Grounded => true;

    public DoingAct(Show show)
    {
        heard = show.Heard;
        var words = Heard(show.Heard);
        words.RenderTransform = roll;
        Down(words);
        Down(trail);
        Down(now);
        Update(show);
        // What was there from the start does not roll in.
        Settle();
    }

    public override bool Takes(Show show) => (show.Mode is Mode.Acting or Mode.Thinking || (show.Mode is Mode.Asking && !show.YesNo)) && (show.Heard == heard || show.Heard.Length == 0);

    public override void Update(Show show)
    {
        // Between two rounds the last line stays, a little dimmer, so the stage does not flicker back and forth.
        var line = show.Line.Length > 0 ? show.Line : now.Text.Length > 0 ? now.Text : show.Mode is Mode.Thinking ? "One moment" : "Working on it";
        now.Foreground = show.Line.Length > 0 ? Now.Limelight : Now.Dimmer;
        if (now.Text != line) { now.Text = line; Announce(now); }
        // The step under way is the line itself; the trail holds what came before it.
        IReadOnlyList<string> past = [.. (show.Trail.Count > 0 && show.Trail[^1] == line ? show.Trail.SkipLast(1) : show.Trail).TakeLast(Shown)];
        if (past.SequenceEqual(steps)) return;
        steps = past;
        trail.Children.Clear();
        for (var i = 0; i < past.Count; i++) trail.Children.Add(Done(past[i], i == past.Count - 1));
        trail.Visibility = past.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (past.Count == 0) { Settle(); return; }
        newest = trail.Children[^1];
        newest.Opacity = 0;
        rolling.Jump(0);
        rolling.Value = Row;
        roll.Y = Row;
    }

    private void Settle()
    {
        rolling.Jump(0);
        roll.Y = 0;
        if (newest is not null) newest.Opacity = 1;
    }

    public override bool Step(double dt, bool calm)
    {
        if (!rolling.Moving) return false;
        if (calm) { Settle(); return true; }
        rolling.Step(dt);
        roll.Y = rolling.Value;
        newest!.Opacity = Ease.Clamp(2.2 * (1 - rolling.Value / Row) - 1.2);     // once the one before has made room
        return true;
    }

    private DockPanel Done(string text, bool last)
    {
        var lamp = new Ellipse { Width = 5, Height = 5, Fill = Now.Amber, Opacity = last ? 1 : 0.55, Margin = new(1, 1, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        SetDock(lamp, Dock.Left);
        var row = new DockPanel { Height = Row, Children = { lamp, new TextBlock { Text = text, FontFamily = Theme.Text, FontSize = 14, LineHeight = Row, Foreground = last ? Now.Dimmer : Now.Dust, TextTrimming = TextTrimming.CharacterEllipsis } } };
        if (!last) row.RenderTransform = roll;
        return row;
    }
}

/// <summary>The answer: a large line, and a card when there is more to read.</summary>
internal sealed class AnswerAct : Act
{
    public const int LongLine = 420;
    private readonly Show show;
    private readonly StackPanel tools;
    private readonly bool card;

    public override bool Wide => card;
    public override bool Live => true;

    public AnswerAct(Show show, double width, Action close, Action<Show> copy)
    {
        this.show = show;
        var text = show.Card.Trim();
        var line = show.Line.Trim();
        // A very long spoken line reads better as a card than as a wall of large type.
        if (text.Length == 0 && line.Length > LongLine) (text, line) = (line, "");
        card = text.Length > 0;
        if (!card && line.Length == 0) line = "Done.";

        Button? copier = null;
        copier = Sign(Signs.Copy, "Copy the answer", () => { copy(show); Copied(copier!); });
        tools = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Children = { copier, Sign(Signs.Close, "Close", close) }, Margin = new(8, -7, -8, 0) };
        if (!card) tools.Opacity = 0;

        var words = new StackPanel();
        words.Children.Add(Heard(show.Heard));
        if (line.Length > 0)
        {
            var say = Line(line, line.Length switch { <= 60 => 24, <= 180 => 20, _ => 17 });
            words.Children.Add(new Even { Child = say });
            Loaded += (_, _) => Announce(say);
        }
        var top = new DockPanel();
        SetDock(tools, Dock.Right);
        top.Children.Add(tools);
        top.Children.Add(words);
        Down(top);
        if (!card) return;

        LastChildFill = true;
        // The scroll bar stands in the margin of the panel, so text, tables and lamps all end on one line.
        const double bar = 18;
        var body = MarkdownView.Build(Markdown.Read(text), width);
        body.Margin = new(0, 0, bar, 6);
        var scroller = Scroller(body, out _, Now.Blackout.Color);
        scroller.Margin = new(0, line.Length > 0 ? 14 : 2, -bar, 0);
        AutomationProperties.SetName(scroller, "Answer");
        Children.Add(scroller);
    }

    public override bool Takes(Show s) => s.Mode is Mode.Answer && s.Line == show.Line && s.Card == show.Card && s.Heard == show.Heard;
    public override void Near(bool near) { if (!card) tools.Opacity = near ? 1 : 0; }

    private static async void Copied(Button b)
    {
        var before = b.Content;
        b.Content = Signs.Draw(Signs.Check, 16, Now.Amber, 1.8);
        AutomationProperties.SetName(b, "Copied");
        await Task.Delay(1300);
        b.Content = before;
        AutomationProperties.SetName(b, "Copy the answer");
    }
}

/// <summary>Yes or no, with the exact thing to be approved.</summary>
internal sealed class ConfirmAct : Act
{
    private readonly string what, detail;
    public override bool Wide => detail.Length > 60;
    public override bool Live => true;

    public ConfirmAct(Show show, Action<bool> answer)
    {
        (what, detail) = (show.Line, show.Detail);
        LastChildFill = true;
        Down(Heard(show.Heard));
        var question = Line(what.Length > 0 ? what : "Go ahead?", what.Length > 160 ? 17 : 20);
        // Whoever hears the question instead of seeing it needs the exact thing too, and the keys.
        if (detail.Length > 0) AutomationProperties.SetName(question, $"{question.Text} {(detail.Length > 600 ? detail[..600] + "..." : detail)} Enter means yes, Escape means no.");
        Loaded += (_, _) => Announce(question);
        Down(new Even { Child = question });

        var row = new DockPanel { Margin = new(0, 16, 0, 2) };
        var yes = Choice("Yes", "Enter", true, () => answer(true));
        var no = Choice("No", "Esc", false, () => answer(false));
        no.Margin = new(10, 0, 0, 0);
        note.VerticalAlignment = VerticalAlignment.Center;
        note.TextAlignment = TextAlignment.Right;
        note.Margin = new(20, 0, 0, 0);
        AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Polite);
        SetDock(yes, Dock.Left); SetDock(no, Dock.Left);
        row.Children.Add(yes); row.Children.Add(no); row.Children.Add(note);
        SetDock(row, Dock.Bottom);
        Children.Add(row);

        if (detail.Length > 0) Children.Add(Exact(detail));
        else LastChildFill = false;
    }

    private const string How = "Or hold the talk key and say yes or no.\nNo answer means no.";
    private readonly TextBlock note = Small(How);

    public override void Hear(string? words)
    {
        note.Text = words switch { null => How, "" => "Listening", _ => "\u201C" + words.ReplaceLineEndings(" ") + "\u201D" };
        note.Foreground = words is null ? Now.Dust : Now.Limelight;
        note.FontSize = words is null ? 13 : 16;
    }

    public override bool Takes(Show s) => s.Mode is Mode.Asking && s.YesNo && s.Line == what && s.Detail == detail;

    private static Button Choice(string word, string key, bool main, Action click)
    {
        var ink = main ? Now.OnAmber : Now.Limelight;
        var cap = new Border
        {
            BorderBrush = main ? Now.OnAmber : Now.Edge, BorderThickness = new(1), CornerRadius = new(4), Padding = new(5, 0, 5, 1), Margin = new(10, 1, 0, 0), Opacity = main ? 0.72 : 1,
            Child = new TextBlock { Text = key, FontFamily = Theme.Text, FontSize = 11.5, FontWeight = FontWeights.Normal, Foreground = main ? ink : Now.Dimmer },
        };
        var b = new Button
        {
            Focusable = false, FontFamily = Theme.Text, FontSize = 14.5,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = word, Foreground = ink }, cap } },
        };
        if (main && Theme.Style("Cue.Main") is { } style) b.Style = style;
        b.Padding = new(16, 8, 12, 9);
        AutomationProperties.SetName(b, word);
        AutomationProperties.SetAcceleratorKey(b, key);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>The exact text in a box of its own. Commands and addresses in the mono face, a message as it will read.</summary>
    private static FrameworkElement Exact(string detail)
    {
        var shown = Visible(detail);
        var prose = !shown.Any(c => c is '\\' or '|' or '$' or '{' or '}' or ';' or '=' or '<' or '>') && !shown.Contains("://") && shown.Count(c => c == ' ') >= 4 && !shown.Contains(" -");
        var text = new TextBlock
        {
            Text = shown, FontFamily = prose ? Theme.Text : Theme.Mono, FontSize = prose ? 14.5 : 13, LineHeight = 20.5, Foreground = Now.Limelight, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 14, 0),
        };
        AutomationProperties.SetName(text, "Exactly this: " + shown);
        var scroller = Scroller(text, out var scroll, Now.Wings.Color);
        var box = new Border { Background = Now.Wings, BorderBrush = Now.Edge, BorderThickness = new(prose ? 3 : 1, prose ? 0 : 1, prose ? 0 : 1, prose ? 0 : 1), CornerRadius = new(prose ? 0 : 8), Padding = new(14, 11, 6, 12), Child = scroller };
        var more = Small("Scroll to read all of it.");
        more.Margin = new(0, 6, 0, 0);
        more.Visibility = Visibility.Collapsed;
        scroll.ScrollChanged += (_, _) => more.Visibility = scroll.ScrollableHeight > 2 ? Visibility.Visible : Visibility.Collapsed;
        scroll.MaxHeight = 360;         // less where the screen is lower
        SetDock(more, Dock.Bottom);
        return new DockPanel { Margin = new(0, 12, 0, 0), Children = { more, box } };
    }

    /// <summary>
    /// What is really in the text: characters that show nothing or turn the reading direction around come out as their
    /// code, so an approval can never look different from what will run.
    /// </summary>
    internal static string Visible(string s)
    {
        var sb = new StringBuilder(s.Length);
        s = s.ReplaceLineEndings("\n").Replace("\t", "    ");
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            var kind = char.GetUnicodeCategory(c);
            var joinsEmoji = c == '\u200D' && i > 0 && i + 1 < s.Length && char.IsSurrogate(s[i + 1]);
            var hidden = c != '\n' && !joinsEmoji && (kind is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                || (kind is UnicodeCategory.SpaceSeparator && c is not (' ' or '\u00A0')) || c is '\u3164' or '\u115F' or '\u1160' or '\uFFA0');
            if (hidden) sb.Append(CultureInfo.InvariantCulture, $"[U+{(int)c:X4}]");
            else sb.Append(c);
        }
        return sb.ToString();
    }
}

/// <summary>The typed box, and a question that needs words for an answer.</summary>
internal sealed class TypeAct : Act
{
    private readonly IReadOnlyList<string> past;
    private readonly TextBlock ghost;
    private int back = -1;
    private string draft = "";

    public TextBox Box { get; }
    public string Question { get; }
    public override bool Live => true;

    /// <param name="question">Empty for a request of the owner's own.</param>
    /// <param name="past">Earlier lines, newest first, for the up arrow.</param>
    public TypeAct(string question, string start, IReadOnlyList<string> past, Action<string> send, Action close)
    {
        Question = question;
        this.past = past;
        if (question.Length > 0)
        {
            var ask = Line(question, question.Length > 160 ? 17 : 20);
            Loaded += (_, _) => Announce(ask);
            Down(new Even { Child = ask, Margin = new(0, 0, 0, 12) });
        }
        Box = new()
        {
            Style = Theme.Style("Cue.Bare"), FontFamily = Theme.Display, FontSize = 20, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MaxLength = 4000, MaxLines = 6,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Text = start, Margin = new(-3, 0, -3, 0),   // a text box keeps 3 units to itself
        };
        if (Box.Style is null) { Box.Background = Brushes.Transparent; Box.Foreground = Now.Limelight; Box.CaretBrush = Now.Amber; Box.BorderThickness = new(0); }
        AutomationProperties.SetName(Box, question.Length > 0 ? question : "Type a request for Cue");
        ghost = Line(Empty);
        ghost.Foreground = Now.Dust;
        ghost.IsHitTestVisible = false;
        Down(new Grid { Children = { ghost, Box } });
        var keys = Small(question.Length > 0 ? "Enter sends it. Esc skips the question. Or hold the talk key and say it."
            : past.Count > 0 ? "Enter sends it. The up arrow brings back the last one. Esc closes." : "Enter sends it. Esc closes. You can also hold the talk key and say it.");
        keys.Margin = new(0, 8, 0, 0);
        Down(keys);
        Box.TextChanged += (_, _) => Ghost();
        Ghost();
        Box.PreviewKeyDown += (_, e) =>
        {
            var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            switch (e.Key)
            {
                case Key.Enter when !shift:
                    e.Handled = true;
                    if (Box.Text.Trim() is { Length: > 0 } text) send(text);
                    break;
                case Key.Escape: e.Handled = true; close(); break;
                case Key.Up when Box.GetLineIndexFromCharacterIndex(Box.CaretIndex) <= 0: e.Handled = Recall(1); break;
                case Key.Down when back >= 0 && Box.GetLineIndexFromCharacterIndex(Box.CaretIndex) >= Box.LineCount - 1: e.Handled = Recall(-1); break;
            }
        };
        Box.CaretIndex = start.Length;
    }

    private string Empty => Question.Length > 0 ? "Your answer" : "What should happen?";

    public override void Hear(string? words) => ghost.Text = words switch { null => Empty, "" => "Listening", _ => words };

    private void Ghost() => ghost.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;

    private bool Recall(int by)
    {
        var to = Math.Clamp(back + by, -1, past.Count - 1);
        if (to == back) return past.Count > 0;
        if (back < 0) draft = Box.Text;
        back = to;
        Box.Text = back < 0 ? draft : past[back];
        Box.CaretIndex = Box.Text.Length;
        return true;
    }

    public override bool Takes(Show s) => false;
}

/// <summary>Something went wrong: one sentence that says what to do.</summary>
internal sealed class ErrorAct : Act
{
    private readonly string line;
    public override bool Live => true;

    public ErrorAct(Show show, Action close)
    {
        line = show.Line;
        Down(Heard(show.Heard));
        var tools = new StackPanel { Children = { Sign(Signs.Close, "Close", close) }, VerticalAlignment = VerticalAlignment.Top, Margin = new(8, -4, -8, 0) };
        var text = Line(line.Length > 0 ? line : "That did not work. Try again.", line.Length > 120 ? 17 : 20);
        Loaded += (_, _) => Announce(text);
        var row = new DockPanel();
        SetDock(tools, Dock.Right);
        row.Children.Add(tools);
        row.Children.Add(new Even { Child = text });
        Down(row);
        if (show.Card.Trim().Length > 0)
            Down(new TextBlock { Text = show.Card.Trim(), FontFamily = Theme.Text, FontSize = 13.5, LineHeight = 20, Foreground = Now.Dimmer, TextWrapping = TextWrapping.Wrap, Margin = new(0, 6, 0, 0), MaxHeight = 200 });
    }

    public override bool Takes(Show s) => s.Mode is Mode.Error && s.Line == line;
}
