using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Cue.App.Ui;

/// <summary>What Cue does by itself, in the settings: what, when, and the way to be rid of it. It is set by voice.</summary>
internal static class SchedulesList
{
    /// <returns>What stands on the page, and what reads it again when something changed.</returns>
    public static (StackPanel Rows, Action Load) Make(ISettingsModel model)
    {
        var list = new StackPanel();
        IReadOnlyList<ScheduleRow>? listed = null;
        void Load() => Parts.Run(async () =>
        {
            var rows = await model.SchedulesAsync();
            // As in the list of routines: a list that is built anew loses the "Remove it?" that is under way in it.
            if (listed is not null && rows.SequenceEqual(listed)) return;
            listed = [.. rows];
            list.Children.Clear();
            if (rows.Count == 0)
                list.Children.Add(Parts.Ruled(new StackPanel { Children = { Parts.Label("Nothing is scheduled."), Parts.Note("Say \u201Cevery weekday at nine, run focus time\u201D or \u201Cin twenty minutes, pause the music\u201D.") } }));
            foreach (var r in rows) list.Children.Add(One(r));
        });
        Border One(ScheduleRow r)
        {
            var words = new StackPanel { Children = { Parts.Label(r.Name), Parts.Note(r.When) } };
            var remove = Parts.Sure("Remove", "Remove it?", () => Parts.Run(async () => { await model.RemoveScheduleAsync(r.Id); Load(); }));
            remove.Margin = new(-10, 0, -10, 0);
            AutomationProperties.SetName(remove, $"Remove {r.Name}, {r.When}");
            return Parts.Ruled(new Beside(words, remove), 11, 12);
        }
        Load();
        var all = Parts.Rows();
        foreach (var e in new UIElement[] { Parts.Ruled(Parts.Note("Cue does these by itself. You hear a chime a few seconds before, and \u201Cstop\u201D or Esc calls it off."), 13, 14), list }) all.Children.Add(e);
        return (all, Load);
    }
}
