using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Cue.Core;
using Cue.Core.Session;

namespace Cue.App.Ui;

// What can stand on the glass under the orb, one class per layout. An act lays itself out once per change; GlassBox moves and
// fades it. The pill, which most requests never leave, is in PillAct.cs.

internal abstract class Act : DockPanel
{
    protected Act() => LastChildFill = false;

    /// <summary>How wide the glass may get, with <see cref="Pad"/>.</summary>
    public virtual double Most => 400;
    /// <summary>Between the edge of the glass and the act.</summary>
    public virtual Thickness Pad => new(18);
    /// <summary>The corners of the glass.</summary>
    public virtual double Corner => 22;
    /// <summary>The act is as wide as the glass is at this moment, while that finds its width. Others have their last width from the start.</summary>
    public virtual bool Follows => false;
    /// <summary>The pointer may do something here.</summary>
    public virtual bool Live => false;
    /// <summary>True when this act can show the new state itself, without a change of scene.</summary>
    public virtual bool Takes(Show show) => false;
    public virtual void Update(Show show) { }
    /// <summary>The pointer came or went.</summary>
    public virtual void Near(bool near) { }
    /// <summary>The owner answers a question by voice: the words so far, or null when they stopped without an answer.</summary>
    public virtual void Hear(string? words) { }
    /// <summary>One frame of whatever moves inside. True while something does.</summary>
    public virtual bool Step(double dt, bool calm) => false;
    /// <summary>The button that stops Cue, or null when nothing runs. The keyboard and mouse hook watches its place.</summary>
    public virtual FrameworkElement? StopSign => null;
    /// <summary>The act changed its size by itself.</summary>
    public event Action? Resized;
    protected void Resize() => Resized?.Invoke();
    /// <summary>It looks different, but needs no other size.</summary>
    public event Action? Touched;
    protected void Touch() => Touched?.Invoke();

    /// <summary>The size it wants when it may be this wide.</summary>
    public virtual Size Want(double room)
    {
        Width = room;
        Measure(new(room, double.PositiveInfinity));
        return new(room, DesiredSize.Height);
    }

    /// <summary>The width that was just measured. Sizes come back rounded to whole pixels: without the one more, the longest line may not fit.</summary>
    protected double Snug(double room) => Math.Min(room, Math.Ceiling(DesiredSize.Width) + 1);

    protected static Palette Now => Theme.Now.OnGlass;

    protected void Down(UIElement e) { SetDock(e, Dock.Top); Children.Add(e); }

    protected static TextBlock Words(string text, double size, double line, FontWeight weight, Brush? ink = null) => new()
    {
        Text = text, FontFamily = Theme.Text, FontSize = size, LineHeight = line, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, FontWeight = weight, Foreground = ink ?? Now.Ink, TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>A question, or the head of a card.</summary>
    protected static TextBlock Head(string text) => text.Length > 160 ? Words(text, 15, 21, FontWeights.Medium) : Words(text, 16, 22, FontWeights.SemiBold);

    /// <summary>Under an answer while the microphone is open after it. Not announced: the microphone would hear the screen reader say it.</summary>
    protected const string StillOpen = "Still listening";

    /// <summary>What is less important.</summary>
    protected static TextBlock Small(string text) => Words(text, 13, 18, FontWeights.Normal, Now.Soft);

    /// <summary>Has a screen reader say the text of this element, now and when it changes.</summary>
    protected static void Announce(TextBlock t) => Parts.Announce(t);

    /// <summary>A scroller whose last lines fade out while there is more below.</summary>
    protected static ScrollViewer Scroller(FrameworkElement content)
    {
        var s = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, PanningMode = PanningMode.VerticalOnly, Background = Brushes.Transparent };
        if (Now.HighContrast) return s;
        // Glass has no colour of its own to fade into, so the text itself fades.
        var fade = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new(0, 0) };
        fade.GradientStops.Add(new(Colors.Black, 0)); fade.GradientStops.Add(new(Colors.Black, 0)); fade.GradientStops.Add(new(Color.FromArgb(24, 0, 0, 0), 1));
        s.ScrollChanged += (_, _) =>
        {
            var tall = s.ActualHeight;
            if (s.ScrollableHeight - s.VerticalOffset <= 2 || tall < 60) { content.OpacityMask = null; return; }
            // The mask lies on the content, which moves under the window it is seen through.
            fade.StartPoint = new(0, s.VerticalOffset); fade.EndPoint = new(0, s.VerticalOffset + tall);
            fade.GradientStops[1].Offset = 1 - 34 / tall;
            content.OpacityMask = fade;
        };
        return s;
    }

    /// <summary>A round button with a drawn sign.</summary>
    protected static Button Sign(string data, string name, Action click, double size = 28)
    {
        var b = Circle(size, Signs.Draw(data, size * 0.56, Now.Ink, 1.5), Now.Field, name, click);
        b.ToolTip = name;
        return b;
    }

    /// <summary>The black circle with a white square.</summary>
    protected static Button StopButton(Action click) =>
        Circle(20, new Rectangle { Width = 7, Height = 7, RadiusX = 2, RadiusY = 2, Fill = Now.OnMain }, Now.Main, "Stop", click);

    protected static Button Circle(double size, UIElement sign, Brush ground, string name, Action click)
    {
        var b = new Button { Style = Theme.Style("Cue.Round"), Width = size, Height = size, Background = ground, Content = sign, Padding = new(0), BorderThickness = new(0), Focusable = false };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }
}

/// <summary>A child that may be taller than its room keeps its end in sight: live words push the oldest lines out at the top.</summary>
internal sealed class Tail(double most) : Decorator
{
    public double Most { get => most; set { if (most == value) return; most = value; InvalidateMeasure(); } }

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

/// <summary>An answer that needs more than the pill: a few lines, or a card to read.</summary>
internal sealed class AnswerAct : Act
{
    public const int LongLine = 420;
    private readonly Show show;
    private readonly StackPanel tools;
    private readonly TextBlock open = Small(StillOpen);
    private readonly bool card;

    public override double Most => card ? 480 : 400;
    public override Thickness Pad => card ? new(22, 18, 18, 20) : new(18, 14, 18, 15);
    public override bool Live => true;

    public AnswerAct(Show show, double room, Action close, Action<Show> copy)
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
        var shut = Sign(Signs.Close, "Close", close);
        shut.Margin = new(8, 0, 0, 0);
        tools = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Children = { copier, shut } };

        open.Margin = new(0, card ? 12 : 6, 0, 0);
        open.Visibility = show.Open ? Visibility.Visible : Visibility.Collapsed;
        if (!card)
        {
            var say = Words(line, 15, 23, FontWeights.Normal);
            Loaded += (_, _) => Announce(say);
            Down(new Even { Child = say });
            Down(open);
            // They open when the pointer comes. Without one there is Esc, and "copy that".
            tools.Margin = new(0, 12, 0, 0);
            tools.Visibility = Visibility.Collapsed;
            Down(tools);
            return;
        }

        var top = new DockPanel { Margin = new(0, 0, 0, line.Length > 0 ? 14 : 4) };
        SetDock(tools, Dock.Right);
        tools.Margin = new(12, 0, 0, 0);
        top.Children.Add(tools);
        var head = line.Length > 90 ? Words(line, 16, 23, FontWeights.SemiBold) : Words(line, 18, 25, FontWeights.SemiBold);
        head.Margin = new(0, 1, 0, 0);
        Loaded += (_, _) => { if (line.Length > 0) Announce(head); };
        top.Children.Add(new Even { Child = head });
        Down(top);

        SetDock(open, Dock.Bottom);
        Children.Add(open);
        LastChildFill = true;
        // The scroll bar stands in the margin of the card, so text and tables end where the buttons do.
        const double bar = 14;
        var body = MarkdownView.Build(Markdown.Read(text), room - Pad.Left - Pad.Right);
        body.Margin = new(0, 0, bar, 2);
        var scroller = Scroller(body);
        scroller.Margin = new(0, 0, -bar, 0);
        AutomationProperties.SetName(scroller, "Answer");
        Children.Add(scroller);
    }

    /// <summary>A card has its width. A few lines are as wide as they are when no word is left alone on the last one.</summary>
    public override Size Want(double room)
    {
        if (card) return base.Want(room);
        Width = double.NaN;
        Measure(new(room, double.PositiveInfinity));
        return base.Want(Math.Max(Math.Min(room, 240), Snug(room)));
    }

    /// <summary>One line, short enough for the pill.</summary>
    public static bool Fits(Show show) => show.Card.Trim().Length == 0 && PillAct.Fits(show.Line.Trim());

    public override bool Takes(Show s) => s.Mode is Mode.Answer && s.Line == show.Line && s.Card == show.Card && !Fits(s);

    /// <summary>The line about the microphone comes and goes. Its room stays: what somebody is reading must not move twice.</summary>
    public override void Update(Show show)
    {
        if (show.Open == (open.Visibility == Visibility.Visible)) return;
        open.Visibility = show.Open ? Visibility.Visible : Visibility.Hidden;
    }

    public override void Near(bool near)
    {
        if (card || tools.Visibility == Visibility.Visible == near) return;
        tools.Visibility = near ? Visibility.Visible : Visibility.Collapsed;
        Resize();
    }

    internal static async void Copied(Button b)
    {
        if (b.Tag is "copied") return;      // clicked twice: the tick must not become the sign to go back to
        b.Tag = "copied";
        var before = b.Content;
        b.Content = Signs.Draw(Signs.Check, 16, Now.Accent, 1.8);
        AutomationProperties.SetName(b, "Copied");
        await Task.Delay(1300);
        (b.Content, b.Tag) = (before, null);
        AutomationProperties.SetName(b, "Copy the answer");
    }
}

/// <summary>Yes or no, with the exact thing to be approved.</summary>
internal sealed class ConfirmAct : Act
{
    private readonly string what, detail;
    private readonly bool prose;
    private readonly TextBlock scrolls = Small("Scroll to read all of it.");
    private ScrollViewer? exact;
    public override double Most => detail.Length > 600 ? 520 : detail.Length > 0 && !prose ? 440 : 400;
    public override bool Live => true;

    public ConfirmAct(Show show, Action<bool> answer)
    {
        (what, detail) = (show.Line, show.Detail);
        var shown = Visible(detail);
        prose = !shown.Any(c => c is '\\' or '|' or '$' or '{' or '}' or ';' or '=' or '<' or '>') && !shown.Contains("://") && shown.Count(c => c == ' ') >= 4 && !shown.Contains(" -");
        LastChildFill = true;
        var question = Head(what.Length > 0 ? what : "Go ahead?");
        // Whoever hears the question instead of seeing it needs the exact thing too, and the keys.
        var spoken = detail.Length == 0 ? "" : " " + (detail.Length > 600 ? detail[..600] + "..." : detail);
        AutomationProperties.SetName(question, $"{question.Text}{spoken} {(show.Alone ? "" : "Enter means yes, ")}Escape means no, and so does no answer.");
        Loaded += (_, _) => Announce(question);
        Down(new Even { Child = question, Margin = new(2, 0, 2, 0) });

        var row = new DockPanel { Margin = new(0, 14, 0, 0) };
        var yes = Choice("Yes", show.Alone ? "" : "Enter", true, () => answer(true));
        var no = Choice("No", "Esc", false, () => answer(false));
        no.Margin = new(8, 0, 0, 0);
        note.VerticalAlignment = VerticalAlignment.Center;
        note.TextAlignment = TextAlignment.Right;
        note.Margin = new(16, 0, 0, 0);
        note.TextTrimming = TextTrimming.CharacterEllipsis;
        note.MaxHeight = 40;
        AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Polite);
        SetDock(yes, Dock.Left); SetDock(no, Dock.Left);
        row.Children.Add(yes); row.Children.Add(no); row.Children.Add(note);
        SetDock(row, Dock.Bottom);
        Children.Add(row);

        if (detail.Length > 0) Children.Add(Exact(shown));
        else LastChildFill = false;
    }

    private const string How = "Or say it";
    private readonly TextBlock note = Small(How);

    public override void Hear(string? words)
    {
        note.Text = words switch { null => How, "" => "Listening", _ => "\u201C" + words.ReplaceLineEndings(" ") + "\u201D" };
        note.Foreground = words is null ? Now.Soft : Now.Ink;
        note.FontWeight = words is null ? FontWeights.Normal : FontWeights.Medium;
    }

    public override bool Takes(Show s) => s.Mode is Mode.Asking && s.YesNo && s.Line == what && s.Detail == detail;

    private static Button Choice(string word, string key, bool main, Action click)
    {
        var cap = new Border
        {
            CornerRadius = new(5), Padding = new(6, 1, 6, 2), Margin = new(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Background = main ? Palette.Solid(Color.FromArgb(40, Now.OnMain.Color.R, Now.OnMain.Color.G, Now.OnMain.Color.B)) : Now.Dark ? Now.Field : Brushes.White,
            Child = Words(key, 12, 16, FontWeights.Medium, main ? Now.OnMain : Now.Ink),
        };
        if (Now.HighContrast) cap.Background = null;
        if (key.Length == 0) cap = new Border { Width = 6 };
        var b = new Button
        {
            Style = Theme.Style("Cue.Capsule"), Height = 36, Padding = new(16, 0, 10, 0), Focusable = false, Background = main ? Now.Main : Now.Hover,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { Words(word, 14, 20, main ? FontWeights.SemiBold : FontWeights.Medium, main ? Now.OnMain : Now.Ink), cap } },
        };
        AutomationProperties.SetName(b, word);
        if (key.Length > 0) AutomationProperties.SetAcceleratorKey(b, key);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>The exact text in a field of its own. Commands and addresses in the mono face, a message as it will read.</summary>
    private DockPanel Exact(string shown)
    {
        var text = Words(shown, prose ? 14 : 12.5, prose ? 21 : 19, FontWeights.Normal);
        if (!prose) text.FontFamily = Theme.Mono;
        text.Margin = new(0, 0, 14, 0);
        AutomationProperties.SetName(text, "Exactly this: " + shown);
        exact = Scroller(text);
        var box = new Border { Background = Now.Field, BorderBrush = Now.Edge, BorderThickness = new(Now.HighContrast ? 1 : 0), CornerRadius = new(12), Padding = new(14, 12, 4, 12), Child = exact };
        scrolls.Margin = new(2, 6, 0, 0);
        scrolls.Visibility = Visibility.Collapsed;
        exact.MaxHeight = 360;          // less where the screen is lower
        SetDock(scrolls, Dock.Bottom);
        return new() { Margin = new(0, 14, 0, 0), Children = { scrolls, box } };
    }

    /// <summary>The hint to scroll takes room too, so whether it is needed is found out before the glass gets its size.</summary>
    public override Size Want(double room)
    {
        var size = base.Want(room);
        if (exact?.Content is not UIElement text) return size;
        var needed = text.DesiredSize.Height > exact.DesiredSize.Height + 2 ? Visibility.Visible : Visibility.Collapsed;
        if (needed == scrolls.Visibility) return size;
        scrolls.Visibility = needed;
        InvalidateMeasure();
        return base.Want(room);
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
    private readonly PastLines past;
    private readonly TextBlock ghost;

    public TextBox Box { get; }
    public string Question { get; }
    public override double Most => 440;
    public override Thickness Pad => new(0);
    public override bool Live => true;

    /// <param name="question">Empty for a request of the owner's own.</param>
    /// <param name="past">Earlier lines, for the up arrow.</param>
    public TypeAct(string question, string start, PastLines past, Action<string> send, Action close)
    {
        Question = question;
        this.past = past;
        if (question.Length > 0)
        {
            var ask = Head(question);
            Loaded += (_, _) => Announce(ask);
            Down(new Even { Child = ask, Margin = new(20, 16, 20, 4) });
        }
        Box = new()
        {
            Style = Theme.Style("Cue.Bare"), FontFamily = Theme.Text, FontSize = 15, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MaxLength = 4000, MaxLines = 6,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Text = start, Margin = new(-3, 5, -3, 5), VerticalAlignment = VerticalAlignment.Center,      // a text box keeps 3 units to itself
        };
        TextBlock.SetLineHeight(Box, 22);
        if (Box.Style is null) { Box.Background = Brushes.Transparent; Box.Foreground = Now.Ink; Box.CaretBrush = Now.Ink; Box.BorderThickness = new(0); }
        AutomationProperties.SetName(Box, question.Length > 0 ? question : "Type a request for Cue");
        AutomationProperties.SetHelpText(Box, (question.Length > 0 ? "Enter sends it, Escape skips the question." : "Enter sends it, Escape closes. The up arrow goes through your last requests.") + " You can also hold the talk key and say it.");
        ghost = Words(Empty, 15, 22, FontWeights.Normal, Now.Soft);
        ghost.IsHitTestVisible = false;
        ghost.Margin = new(0, 5, 0, 5);
        ghost.VerticalAlignment = VerticalAlignment.Center;
        ghost.TextWrapping = TextWrapping.NoWrap;
        ghost.TextTrimming = TextTrimming.CharacterEllipsis;
        void Send() { if (Box.Text.Trim() is { Length: > 0 } text) send(text); }
        var arrow = Circle(32, Signs.Draw(Signs.Up, 16, Now.OnMain, 1.7), Now.Main, "Send", Send);
        arrow.VerticalAlignment = VerticalAlignment.Bottom;
        arrow.Margin = new(10, 0, 0, 0);
        SetDock(arrow, Dock.Right);
        Down(new DockPanel { Margin = new(20, 6, 6, 6), Children = { arrow, new Grid { MinHeight = 32, Children = { ghost, Box } } } });
        Box.TextChanged += (_, _) => { Ghost(); arrow.Opacity = Box.Text.Trim().Length > 0 ? 1 : 0.35; Touch(); };
        arrow.Opacity = start.Trim().Length > 0 ? 1 : 0.35;
        Ghost();
        Box.SizeChanged += (_, e) => { if (e.HeightChanged) Resize(); };
        Box.PreviewKeyDown += (_, e) =>
        {
            var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            switch (e.Key)
            {
                case Key.Enter when !shift: e.Handled = true; Send(); break;
                case Key.Escape: e.Handled = true; close(); break;
                case Key.Up when Box.GetLineIndexFromCharacterIndex(Box.CaretIndex) <= 0: e.Handled = Recall(true); break;
                case Key.Down when past.Back && Box.GetLineIndexFromCharacterIndex(Box.CaretIndex) >= Box.LineCount - 1: e.Handled = Recall(false); break;
            }
        };
        Box.CaretIndex = start.Length;
        // Long words that were heard: the end is where the cursor is.
        Box.Loaded += (_, _) => Box.ScrollToEnd();
    }

    private string Empty => Question.Length > 0 ? "Your answer" : "What should happen?";

    public override void Hear(string? words) => ghost.Text = words switch { null => Empty, "" => "Listening", _ => words };

    private void Ghost() => ghost.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;

    private bool Recall(bool back)
    {
        if (past.Step(back, Box.Text) is not { } line) return past.Back;
        Box.Text = line;
        Box.CaretIndex = line.Length;
        return true;
    }
}

/// <summary>Something went wrong: one sentence that says what to do.</summary>
internal sealed class ErrorAct : Act
{
    private readonly string line;
    public override double Most => 380;
    public override Thickness Pad => new(18, 12, 12, 13);
    public override bool Live => true;

    public ErrorAct(Show show, Action close)
    {
        line = show.Line;
        var shut = Sign(Signs.Close, "Close", close);
        shut.VerticalAlignment = VerticalAlignment.Top;
        shut.Margin = new(12, 0, 0, 0);
        var text = Words(line.Length > 0 ? line : "That did not work. Try again.", 14, 21, FontWeights.Medium);
        text.Margin = new(0, 3, 0, 0);
        text.VerticalAlignment = VerticalAlignment.Center;
        Loaded += (_, _) => Announce(text);
        SetDock(shut, Dock.Right);
        Down(new DockPanel { Children = { shut, new Even { Child = text } } });
        if (show.Card.Trim().Length == 0) return;
        var more = Words(show.Card.Trim(), 13.5, 20, FontWeights.Normal, Now.Soft);
        more.Margin = new(0, 6, 6, 0);
        more.MaxHeight = 200;
        Down(more);
    }

    public override bool Takes(Show s) => s.Mode is Mode.Error && s.Line == line;
}

/// <summary>A message that is not part of a request: a timer rang, an update, a problem.</summary>
internal sealed class NoteAct : Act
{
    public override Thickness Pad => new(18, 9, 9, 10);
    public override bool Live => true;

    /// <param name="buttons">What can be done about it, for something that rings.</param>
    public NoteAct(string title, string text, Action close, IReadOnlyList<(string Word, bool Main, Action Click)>? buttons = null)
    {
        var head = Words(title, 14, 20, FontWeights.SemiBold);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { head } };
        if (text.Length > 0)
        {
            var body = Words(text, 13, 18, FontWeights.Normal, Now.Soft);
            (body.MaxHeight, body.TextTrimming) = (6 * 18, TextTrimming.CharacterEllipsis);
            words.Children.Add(body);
        }
        var shut = Sign(Signs.Close, "Close", close);
        shut.VerticalAlignment = VerticalAlignment.Top;
        shut.Margin = new(16, 5, 0, 0);
        SetDock(shut, Dock.Right);
        if (buttons is { Count: > 0 })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 10, 0, 4) };
            foreach (var (word, main, click) in buttons)
            {
                var b = new Button
                {
                    Style = Theme.Style("Cue.Capsule"), Height = 32, Padding = new(16, 0, 16, 0), Margin = new(row.Children.Count > 0 ? 8 : 0, 0, 0, 0), Focusable = false, Background = main ? Now.Main : Now.Hover,
                    Content = Words(word, 13, 18, main ? FontWeights.SemiBold : FontWeights.Medium, main ? Now.OnMain : Now.Ink),
                };
                AutomationProperties.SetName(b, word);
                b.Click += (_, _) => click();
                row.Children.Add(b);
            }
            words.Children.Add(row);
        }
        Down(new DockPanel { Children = { shut, words } });
        AutomationProperties.SetName(head, title + ". " + text);
        AutomationProperties.SetLiveSetting(head, AutomationLiveSetting.Assertive);
        Loaded += (_, _) => Announce(head);
    }

    public override Size Want(double room)
    {
        Width = double.NaN;
        Measure(new(room, double.PositiveInfinity));
        return base.Want(Snug(room));
    }
}
