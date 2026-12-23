using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Cue.App.Ui;

/// <summary>
/// Seven days of use, a bar for each. One measure, one colour: today has the accent, the days before a softer tone of it.
/// The value of today and of the busiest day stand at their bars, the rest on hover.
/// </summary>
internal sealed class WeekChart : Grid
{
    private const double High = 104, Thick = 20;

    public WeekChart(IReadOnlyList<DayUse> days, DateOnly today)
    {
        Height = High + 52;
        MaxWidth = 640;
        AutomationProperties.SetName(this, "Use in the last 7 days");
        var byDay = days.GroupBy(d => d.Day).ToDictionary(g => g.Key, g => new DayUse(g.Key, g.Sum(x => x.Requests), g.Sum(x => x.Dollars)));
        var week = Enumerable.Range(0, 7).Select(i => today.AddDays(i - 6)).Select(d => byDay.GetValueOrDefault(d) ?? new(d, 0, 0)).ToList();
        var most = Math.Max(week.Max(d => d.Dollars), 0.0001);
        var busiest = week.FindLastIndex(d => d.Dollars == most);
        var now = Theme.Now;
        var past = now.HighContrast ? now.Accent : Palette.Solid(Parts.Blend(now.Ground.Color, now.Accent.Color, now.Dark ? 0.55 : 0.66));
        for (var i = 0; i < 7; i++)
        {
            ColumnDefinitions.Add(new());
            var d = week[i];
            var isToday = i == 6;
            var height = d.Dollars <= 0 ? 0 : Math.Max(4, High * d.Dollars / most);
            var column = new Grid { Background = Brushes.Transparent, RowDefinitions = { new(), new() { Height = GridLength.Auto }, new() { Height = GridLength.Auto } } };
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            if (d.Dollars > 0 && (isToday || i == busiest))
                stack.Children.Add(new TextBlock { Text = Money(d.Dollars), FontFamily = Theme.Text, FontWeight = isToday ? FontWeights.SemiBold : FontWeights.Normal, FontSize = 12.5, Foreground = isToday ? now.Ink : now.Soft, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(-20, 0, -20, 5) });
            var bar = new Border { Width = Thick, Height = height, CornerRadius = new(4, 4, 0, 0), Background = isToday ? now.Accent : past, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(bar);
            column.Children.Add(stack);
            var foot = new Rectangle { Height = 1, Fill = now.Line };
            SetRow(foot, 1);
            column.Children.Add(foot);
            var name = new TextBlock
            {
                Text = isToday ? "Today" : d.Day.ToString("ddd", CultureInfo.InvariantCulture), FontFamily = Theme.Text, FontWeight = isToday ? FontWeights.SemiBold : FontWeights.Normal, FontSize = 12.5,
                Foreground = isToday ? now.Ink : now.Soft, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 7, 0, 0),
            };
            SetRow(name, 2);
            column.Children.Add(name);
            var words = $"{(isToday ? "Today" : d.Day.ToString("dddd", CultureInfo.InvariantCulture))}: {Count(d.Requests)}, {Money(d.Dollars)}";
            column.ToolTip = words;
            ToolTipService.SetInitialShowDelay(column, 80);
            column.MouseEnter += (_, _) => bar.Background = now.AccentHot;
            column.MouseLeave += (_, _) => bar.Background = isToday ? now.Accent : past;
            AutomationProperties.SetName(name, words);          // a screen reader reads the week as seven sentences
            SetColumn(column, i);
            Children.Add(column);
        }
    }

    public static string Money(double d) => d <= 0 ? "$0" : d < 0.01 ? "under $0.01" : d.ToString("$0.00", CultureInfo.InvariantCulture);
    public static string Count(int n) => n == 1 ? "1 request" : $"{n.ToString("N0", CultureInfo.InvariantCulture)} requests";
}
