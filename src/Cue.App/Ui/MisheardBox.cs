using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Cue.App.Ui;

/// <summary>App names Cue mishears and has been put right about, each one a chip that can be taken away. Not there while there is none.</summary>
internal sealed class MisheardBox
{
    private readonly ISettingsModel model;
    private readonly WrapPanel chips = new() { Margin = new(0, 12, 0, -8) };         // each chip has 8 below it, for a second line
    private IReadOnlyList<NameRow>? listed;

    public MisheardBox(ISettingsModel model)
    {
        this.model = model;
        Row = Parts.Tall("Names Cue mishears", Parts.Note("Apps you said yes to when Cue asked “Did you mean …?”. After the second yes it no longer asks. Remove one and it asks again."), chips);
        Fill();
    }

    public Border Row { get; }

    public void Fill()
    {
        var now = model.Names;
        if (listed is not null && now.SequenceEqual(listed)) return;
        listed = now;
        chips.Children.Clear();
        foreach (var name in now)
        {
            var words = $"{name.Heard} is {name.Meant}" + (name.Sure ? "" : ", still asks");
            var x = new Button { Style = Theme.Style("Cue.Quiet"), Content = Signs.Draw(Signs.Close, 13, Theme.Now.Soft), Padding = new(0), MinHeight = 0, Width = 22, Height = 22, ToolTip = "Remove", VerticalAlignment = VerticalAlignment.Center };
            x.Resources["Cue.Radius"] = new CornerRadius(6);
            AutomationProperties.SetName(x, "Remove " + words);
            x.Click += (_, _) => Parts.Run(async () => { await model.ForgetNameAsync(name.Id); Fill(); });
            var chip = Parts.Chip(words, x);
            chip.Margin = new(0, 0, 8, 8);
            chips.Children.Add(chip);
        }
        Row.Visibility = now.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
