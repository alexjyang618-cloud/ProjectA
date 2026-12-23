using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using Cue.Core;

namespace Cue.App.Ui;

/// <summary>A card's Markdown as text blocks and grids. Built once per card on the UI thread; nothing in it takes focus.</summary>
internal static class MarkdownView
{
    private const double Body = 14, Cell = 13.5, Lead = 1.57;

    public static StackPanel Build(IReadOnlyList<Block> blocks, double width)
    {
        var panel = new StackPanel();
        Fill(panel, blocks, width, false);
        return panel;
    }

    private static void Fill(Panel into, IReadOnlyList<Block> blocks, double width, bool tight)
    {
        for (var i = 0; i < blocks.Count; i++)
        {
            var e = One(blocks[i], width);
            double above = i == 0 ? 0 : blocks[i] switch
            {
                Block.Heading h => h.Level <= 2 ? 20 : 16,
                Block.Rule => 14,
                Block.List when tight => 4,
                Block.List when blocks[i - 1] is Block.Paragraph or Block.Heading => 6,
                _ => blocks[i - 1] is Block.Heading ? 6 : tight ? 4 : 10,
            };
            e.Margin = new(e.Margin.Left, above, e.Margin.Right, e.Margin.Bottom);
            into.Children.Add(e);
        }
    }

    private static FrameworkElement One(Block block, double width) => block switch
    {
        Block.Heading h => Heading(h),
        Block.Paragraph p => Words(p.Words, Body, Theme.Now.Ink),
        Block.List l => List(l, width),
        Block.Code c => Code(c),
        Block.Quote q => Quote(q, width),
        Block.Table t => Table(t, width),
        _ => new Rectangle { Height = 1, Fill = Theme.Now.Line },
    };

    private static TextBlock Heading(Block.Heading h)
    {
        var t = Words(h.Words, h.Level switch { 1 => 17, 2 => 16, 3 => 15, _ => Body }, Theme.Now.Ink);
        t.FontWeight = FontWeights.SemiBold;
        t.LineHeight = Math.Round(t.FontSize * 1.4);
        AutomationProperties.SetHeadingLevel(t, (AutomationHeadingLevel)Math.Clamp(h.Level, 1, 6));
        return t;
    }

    public static TextBlock Words(IReadOnlyList<Span> spans, double size, Brush ink)
    {
        var t = new TextBlock
        {
            FontFamily = Theme.Text, FontSize = size, LineHeight = Math.Round(size * Lead), Foreground = ink, TextWrapping = TextWrapping.Wrap,
        };
        Add(t.Inlines, spans);
        return t;
    }

    private static void Add(InlineCollection into, IReadOnlyList<Span> spans)
    {
        foreach (var s in spans)
        {
            switch (s)
            {
                case Span.Text t: into.Add(new Run(t.Value)); break;
                case Span.Break: into.Add(new LineBreak()); break;
                case Span.Code c: into.Add(new Run(c.Value) { FontFamily = Theme.Mono, FontSize = 12.5, Background = Theme.Now.Field }); break;
                case Span.Bold b: var bold = new Bold { FontWeight = FontWeights.SemiBold }; Add(bold.Inlines, b.Inside); into.Add(bold); break;
                case Span.Italic i: var italic = new Italic(); Add(italic.Inlines, i.Inside); into.Add(italic); break;
                case Span.Struck k:
                    var struck = new System.Windows.Documents.Span { TextDecorations = TextDecorations.Strikethrough, Foreground = Theme.Now.Soft };
                    Add(struck.Inlines, k.Inside); into.Add(struck); break;
                case Span.Link l: into.Add(Link(l)); break;
            }
        }
    }

    private static Inline Link(Span.Link l)
    {
        if (Links.Safe(l.Url) is not { } url)
        {
            // Not a web address: the words stay, and nothing opens.
            var plain = new System.Windows.Documents.Span();
            Add(plain.Inlines, l.Inside);
            return plain;
        }
        var link = new Hyperlink { Foreground = Theme.Now.Link, Focusable = false, Cursor = System.Windows.Input.Cursors.Hand, TextDecorations = Theme.Now.HighContrast ? TextDecorations.Underline : null, ToolTip = new ToolTip { Content = new TextBlock { Text = url, TextWrapping = TextWrapping.Wrap } } };
        Add(link.Inlines, l.Inside);
        link.MouseEnter += (_, _) => link.TextDecorations = TextDecorations.Underline;
        link.MouseLeave += (_, _) => link.TextDecorations = Theme.Now.HighContrast ? TextDecorations.Underline : null;
        link.Click += (_, _) => Open(url);
        AutomationProperties.SetName(link, Markdown.Words(l.Inside));
        return link;
    }

    /// <summary>Opens a web or mail address in the owner's app for it. Away from the UI thread: Windows may take its time.</summary>
    public static void Open(string url)
    {
        if (Links.Safe(url) is not { } safe) return;
        _ = Task.Run(() =>
        {
            try { using var _ = Process.Start(new ProcessStartInfo(safe) { UseShellExecute = true }); }
            catch (Exception e) { Log.Error("open link", e); }
        });
    }

    private static Grid List(Block.List l, double width)
    {
        var last = (l.Start ?? 0) + l.Items.Count - 1;
        double gutter = l.Start is null ? 20 : 14 + 8 * last.ToString().Length;
        var grid = new Grid { ColumnDefinitions = { new() { Width = new(gutter) }, new() } };
        for (var i = 0; i < l.Items.Count; i++)
        {
            var item = l.Items[i];
            grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            double above = i == 0 ? 0 : 5;
            FrameworkElement sign;
            if (item.Box is { } done) sign = Tick(done);
            else if (l.Start is { } start)
                sign = new TextBlock
                {
                    Text = $"{start + i}.", FontFamily = Theme.Text, FontSize = Body, LineHeight = Math.Round(Body * Lead), Foreground = Theme.Now.Soft,
                    HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 0, 8, 0),
                };
            else sign = new Ellipse { Width = 4.5, Height = 4.5, Fill = Theme.Now.Soft, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new(5, 9, 0, 0) };
            sign.Margin = new(sign.Margin.Left, sign.Margin.Top + above, sign.Margin.Right, 0);
            var body = new StackPanel { Margin = new(0, above, 0, 0) };
            Fill(body, item.Inside, width - gutter, true);
            Grid.SetRow(sign, i); Grid.SetRow(body, i); Grid.SetColumn(body, 1);
            grid.Children.Add(sign);
            grid.Children.Add(body);
        }
        return grid;
    }

    /// <summary>What is done has a tick, what is not an empty box.</summary>
    private static FrameworkElement Tick(bool done)
    {
        FrameworkElement sign = done ? Signs.Draw(Signs.Check, 15, Theme.Now.Accent, 1.8) : new Border { Width = 13, Height = 13, CornerRadius = new(4), BorderThickness = new(1.5), BorderBrush = Theme.Now.Edge };
        (sign.HorizontalAlignment, sign.VerticalAlignment, sign.Margin) = (HorizontalAlignment.Left, VerticalAlignment.Top, new(done ? 0 : 1, done ? 4 : 5, 0, 0));
        AutomationProperties.SetName(sign, done ? "Done" : "Not done");
        return sign;
    }

    private static Border Code(Block.Code c)
    {
        var text = new TextBlock { Text = c.Text, FontFamily = Theme.Mono, FontSize = 12.5, LineHeight = 19, Foreground = Theme.Now.Ink, TextWrapping = TextWrapping.Wrap };
        return new() { Background = Theme.Now.Field, CornerRadius = new(12), Padding = new(14, 11, 14, 12), Child = text, BorderThickness = new(Theme.Now.HighContrast ? 1 : 0), BorderBrush = Theme.Now.Line };
    }

    private static Border Quote(Block.Quote q, double width)
    {
        var inside = new StackPanel();
        Fill(inside, q.Inside, width - 17, false);
        foreach (var t in inside.Children.OfType<TextBlock>()) t.Foreground = Theme.Now.Soft;
        return new() { BorderBrush = Theme.Now.Edge, BorderThickness = new(3, 0, 0, 0), Padding = new(14, 1, 0, 1), Child = inside };
    }

    /// <summary>
    /// A table that fits the card: every column gets room by how much text it holds, and long cells wrap. Only a table with
    /// more columns than can be read scrolls sideways.
    /// </summary>
    private static FrameworkElement Table(Block.Table t, double width)
    {
        var columns = t.Sides.Count;
        var longest = new double[columns];      // the width of the longest cell
        var word = new double[columns];         // and of the longest single word
        const double pad = 24, most = 420, mostWord = 130;
        var ruler = new TextBlock { FontFamily = Theme.Text, FontSize = Cell };
        foreach (var (row, head) in t.Rows.Take(200).Select(r => (r, false)).Prepend((t.Head, true)))
            for (var i = 0; i < columns; i++)
            {
                var s = Markdown.Words(row[i]);
                ruler.FontWeight = head || row[i].Any(x => x is Span.Bold) ? FontWeights.SemiBold : FontWeights.Normal;
                double Wide(string text) { ruler.Text = text; ruler.Measure(new(double.PositiveInfinity, double.PositiveInfinity)); return Math.Ceiling(ruler.DesiredSize.Width); }
                longest[i] = Math.Max(longest[i], Math.Min(most, s.Length > 90 ? most : Wide(s)));
                foreach (var w in s.Split(' ').OrderByDescending(w => w.Length).Take(2)) word[i] = Math.Max(word[i], Math.Min(mostWord, w.Length > 40 ? mostWord : Wide(w)));
            }
        double least = 0, natural = 0;
        for (var i = 0; i < columns; i++)
        {
            word[i] += pad;
            longest[i] = Math.Max(word[i], longest[i] + pad);
            least += word[i]; natural += longest[i];
        }
        var room = width - 2;
        var grid = new Grid();
        for (var i = 0; i < columns; i++)
        {
            // Everyone gets their longest word; what is left is shared by how much more each could use.
            var w = natural <= room ? longest[i] * room / natural : least >= room ? word[i] : word[i] + (room - least) * (longest[i] - word[i]) / Math.Max(1, natural - least);
            grid.ColumnDefinitions.Add(new() { Width = new(Math.Floor(w)) });
        }
        void Row(IReadOnlyList<IReadOnlyList<Span>> cells, int r, bool head)
        {
            grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var ground = new Border { Background = head ? Theme.Now.Field : null, BorderBrush = Theme.Now.Line, BorderThickness = new(0, 0, 0, r == t.Rows.Count ? 0 : 1) };
            Grid.SetRow(ground, r); Grid.SetColumnSpan(ground, columns);
            grid.Children.Add(ground);
            for (var i = 0; i < columns; i++)
            {
                var cell = Words(cells[i], Cell, head ? Theme.Now.Soft : Theme.Now.Ink);
                cell.Margin = new(11, 7, 11, 8);
                if (head) cell.FontWeight = FontWeights.SemiBold;
                cell.TextAlignment = t.Sides[i] switch { Side.Right => TextAlignment.Right, Side.Middle => TextAlignment.Center, _ => TextAlignment.Left };
                Grid.SetRow(cell, r); Grid.SetColumn(cell, i);
                grid.Children.Add(cell);
            }
        }
        Row(t.Head, 0, true);
        for (var r = 0; r < t.Rows.Count; r++) Row(t.Rows[r], r + 1, false);
        var frame = new Border { BorderBrush = Theme.Now.Line, BorderThickness = new(1), CornerRadius = new(8), Child = grid, HorizontalAlignment = HorizontalAlignment.Left };
        if (least <= room) return frame;
        return new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = frame, Focusable = false };
    }
}

/// <summary>Small signs drawn as lines, on a 16 by 16 grid, so no icon font has to be there.</summary>
internal static class Signs
{
    public const string Copy = "M5.5,5.5 L5.5,3.5 Q5.5,2.5 6.5,2.5 L12.5,2.5 Q13.5,2.5 13.5,3.5 L13.5,9.5 Q13.5,10.5 12.5,10.5 L10.5,10.5 M3.5,5.5 L9.5,5.5 Q10.5,5.5 10.5,6.5 L10.5,12.5 Q10.5,13.5 9.5,13.5 L3.5,13.5 Q2.5,13.5 2.5,12.5 L2.5,6.5 Q2.5,5.5 3.5,5.5 Z";
    public const string Close = "M4,4 L12,12 M12,4 L4,12";
    public const string Check = "M3.4,8.4 L6.4,11.4 L12.6,4.8";
    public const string Up = "M8,12.6 L8,3.6 M4.2,7.2 L8,3.4 L11.8,7.2";

    public static FrameworkElement Draw(string data, double size, Brush ink, double thick = 1.4)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(data), Stroke = ink, StrokeThickness = thick, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = 16, Height = 16,
        };
        return new Viewbox { Width = size, Height = size, Child = path, IsHitTestVisible = false };
    }
}
