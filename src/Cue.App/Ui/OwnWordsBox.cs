using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Cue.Core;
using Cue.Core.Voice;

namespace Cue.App.Ui;

/// <summary>The owner's own words in the settings: each one a chip that can be taken away, and a box for the next.</summary>
internal static class OwnWordsBox
{
    /// <param name="refresh">Shows the list as it is now. Cue adds to it by itself, when a word is corrected in the typing box.</param>
    public static Border Make(Func<Settings> now, Action<Func<Settings, Settings>> change, out Action refresh)
    {
        var chips = new WrapPanel { Margin = new(0, 12, 0, -8) };         // each chip has 8 below it, for a second line
        var trouble = Parts.Note("");
        (trouble.Foreground, trouble.Visibility, trouble.Margin) = (Theme.Now.Trouble, Visibility.Collapsed, new(0, 8, 0, 0));
        var box = new TextBox { Width = 260, FontFamily = Theme.Text, MaxLength = 200, ToolTip = "Several at once: put commas between them." };
        AutomationProperties.SetName(box, "New word or name");
        AutomationProperties.SetHelpText(box, "Several at once: put commas between them.");

        IReadOnlyList<string>? listed = null;
        void Fill()
        {
            var words = now().Words;
            // The same chips stay, and with them the keyboard's place among them.
            if (listed is not null && words.SequenceEqual(listed)) return;
            listed = words;
            chips.Children.Clear();
            foreach (var word in words)
            {
                var x = new Button { Style = Theme.Style("Cue.Quiet"), Content = Signs.Draw(Signs.Close, 13, Theme.Now.Soft), Padding = new(0), MinHeight = 0, Width = 22, Height = 22, ToolTip = "Remove", VerticalAlignment = VerticalAlignment.Center };
                x.Resources["Cue.Radius"] = new CornerRadius(6);
                AutomationProperties.SetName(x, "Remove " + word);
                x.Click += (_, _) => Parts.Safely(() =>
                {
                    var hand = x.IsKeyboardFocused;
                    change(s => s with { Words = [.. s.Words.Where(w => w != word)] });
                    Say(null);
                    Fill();
                    if (hand) box.Focus();
                });
                var chip = Parts.Chip(word, x);
                chip.Margin = new(0, 0, 8, 8);
                chips.Children.Add(chip);
            }
            chips.Visibility = chips.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        void Say(string? problem)
        {
            trouble.Text = problem ?? "";
            trouble.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
            if (problem is not null) Parts.Announce(trouble);
        }
        void Add()
        {
            var (words, problem) = OwnWords.Add(now().Words, box.Text);
            if (!ReferenceEquals(words, now().Words)) change(s => s with { Words = words });
            if (problem is null) box.Clear();           // what could not be added stays, to be put right
            Say(problem);
            Fill();
            box.Focus();
        }

        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Parts.Safely(Add); } };
        var add = Parts.Button("Add", Add);
        AutomationProperties.SetName(add, "Add the word");
        add.Margin = new(8, 0, 0, 0);
        Fill();
        refresh = Fill;
        return Parts.Tall("Your words", Parts.Note("Names and words Cue gets wrong, spelled the way you write them. Cue puts them right when it hears something that sounds the same."),
            new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 12, 0, 0), Children = { box, add } }, trouble, chips);
    }
}
