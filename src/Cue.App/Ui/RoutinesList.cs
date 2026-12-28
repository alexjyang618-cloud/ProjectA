using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows;

namespace Cue.App.Ui;

/// <summary>The owner's routines in the settings: each name with its steps, and the way to be rid of it. They are made and renamed by voice.</summary>
internal static class RoutinesList
{
    /// <returns>What stands on the page, and what reads it again when something changed.</returns>
    public static (StackPanel Rows, Action Load) Make(ISettingsModel model)
    {
        var list = new StackPanel();
        var trouble = Parts.Note("");
        (trouble.Foreground, trouble.Visibility) = (Theme.Now.Trouble, Visibility.Collapsed);
        IReadOnlyList<RoutineRow>? listed = null;
        void Load() => Parts.Run(async () =>
        {
            var routines = await model.RoutinesAsync();
            // The model says "something changed" often. A list that is built anew each time loses the "Delete it?" that is under way in it.
            if (listed is not null && routines.SequenceEqual(listed)) return;
            listed = [.. routines];
            list.Children.Clear();
            if (routines.Count == 0)
                list.Children.Add(Parts.Ruled(new StackPanel { Children = { Parts.Label("No routines yet."), Parts.Note("Say \u201Cwhen I say focus time, open Spotify and set the volume to 20\u201D. Later, \u201Cfocus time\u201D does both.") } }));
            foreach (var r in routines) list.Children.Add(One(r));
        });
        Border One(RoutineRow r)
        {
            var words = new StackPanel { Children = { Parts.Label(r.Name), Parts.Note(r.Steps) } };
            var delete = Parts.Sure("Delete", "Delete it?", () => Parts.Run(async () =>
            {
                var problem = await model.DeleteRoutineAsync(r.Name);
                (trouble.Text, trouble.Visibility) = (problem ?? "", problem is null ? Visibility.Collapsed : Visibility.Visible);
                if (problem is not null) Parts.Announce(trouble);
                Load();
            }));
            delete.Margin = new(-10, 0, -10, 0);
            AutomationProperties.SetName(delete, "Delete the routine " + r.Name);
            return Parts.Ruled(new Beside(words, delete), 11, 12);
        }
        Load();
        trouble.Margin = new(Parts.Inset, 0, Parts.Inset, 12);
        var rows = Parts.Rows();
        foreach (var e in new UIElement[] { Parts.Ruled(Parts.Note("One name for several requests. Cue does them one after another, and asks before anything risky as always."), 13, 14), trouble, list }) rows.Children.Add(e);
        return (rows, Load);
    }
}
