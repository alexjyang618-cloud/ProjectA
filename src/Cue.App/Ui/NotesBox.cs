using System.Windows.Controls;
using Cue.Core;
using Cue.Core.Notes;

namespace Cue.App.Ui;

/// <summary>Where quick notes go, in the settings: a vault that was found, any folder, or off.</summary>
internal static class NotesBox
{
    private const string Other = "?";

    /// <returns>The row, and what to call when the settings may have changed somewhere else.</returns>
    public static (Border Row, Action Update) Make(Func<Settings> now, Action<Func<Settings, Settings>> change, Func<Task<IReadOnlyList<Vault>>> vaults)
    {
        var room = new Border();
        string? shown = null;
        void Fill()
        {
            var current = shown = now().NotesFolder;
            var first = NoteBook.Choices(current, [])[0];
            room.Child = Parts.Pick("Notes go to", new Choice(first.Id, first.Name), current,
                async () => [.. NoteBook.Choices(current, await vaults()).Skip(1).Select(c => new Choice(c.Id, c.Name)), new Choice(Other, "Another folder\u2026")],
                picked =>
                {
                    if (picked.Id != Other) { Set(picked.Id); return; }
                    // The list has to close first, and the box shows the old choice again when none is made.
                    room.Dispatcher.BeginInvoke(() => Parts.Safely(() =>
                    {
                        var ask = new Microsoft.Win32.OpenFolderDialog { Title = "Where should notes go?" };
                        if (ask.ShowDialog(System.Windows.Window.GetWindow(room)) == true) Set(ask.FolderName);
                        Fill();
                    }));
                });
        }
        void Set(string folder) { shown = folder; change(s => s with { NotesFolder = folder }); }
        Fill();
        var row = Parts.Tall("Quick notes", Parts.Note("Say \u201Cnote: call the bank\u201D, and it is added to today\u2019s note at once. In an Obsidian vault that is your daily note. Off: Claude decides what to do with such words."), room);
        return (row, () => { if (now().NotesFolder != shown) Fill(); });
    }
}
