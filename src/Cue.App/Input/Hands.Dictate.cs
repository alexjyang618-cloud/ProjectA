using Cue.App.Screen;
using Cue.Core.Voice;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Input;

/// <summary>What is different when the owner dictates: no screen was read before, and the text is fitted to the place.</summary>
public sealed partial class Hands
{
    /// <summary>One of Cue's own windows has the keyboard. The hands would go to the app behind it, and the owner means this one.</summary>
    private static void MayDictate()
    {
        var front = GetForegroundWindow();
        if (front != 0 && AppWindow.Own(front)) throw new MissedException("a window of Cue is in front");
    }

    /// <summary>The words as they belong at the cursor. Where nobody knows what stands before it, they stay as they are.</summary>
    private string ForPlace(string text, Node? field, AppWindow front)
    {
        // Icons and rows take letters too, and look for something with them.
        if (front.IsDesktop || field is { Editable: false, Type: Kind.ListItem or Kind.TreeItem }) throw new MissedException(string.Format(NoCursor, front.App));
        // At a prompt a line break runs the command. One in the middle was asked for, one at the end may be a slip.
        if (Terminals.Contains(front.Exe)) return text.TrimEnd('\n') is { Length: > 0 } line ? line : throw new MissedException("a line break alone would run the command");
        // Google Docs and the like take the keys in a tiny field that never holds the page's text.
        if (field is null || field.Box.W < 40 || field.Box.H < 12 || eyes.PageIn(front) is { } page && AppNames.IsDrawn(page)) return text;
        return DictatedText.Fit(PageText.BeforeCursor(field, DictatedText.Before), text);
    }
}
