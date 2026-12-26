using System.Collections.Specialized;
using System.Runtime.InteropServices;
using Cue.Core;
using Cue.Core.Pc;
using Board = System.Windows.Forms.Clipboard;
using Formats = System.Windows.Forms.DataFormats;

namespace Cue.App.Pc;

/// <summary>The clipboard. Other programs hold it for moments at a time, so everything is tried several times.</summary>
internal static class Clip
{
    /// <summary>All of a long list. What Claude is shown of it, and that it was cut, is decided in Prompt.</summary>
    private const int MaxText = 120_000;

    public static async Task<StepResult> CopyAsync(string text, CancellationToken ct)
    {
        if (text.Length == 0) return StepResult.Miss("there was no text to copy");
        // A paste of Cue may still be on its way to a busy app. When that takes too long the owner's wish goes first.
        using var turn = await Input.Paster.FreeAsync(2000, ct);
        try
        {
            // 'true' leaves the text there after this thread ends.
            await Sta.Run("copy", () => { Board.SetDataObject(text.Replace("\r\n", "\n").Replace("\n", "\r\n"), true, 25, 60); return true; }).WaitAsync(TimeSpan.FromSeconds(2.5), ct);
            return StepResult.Did("copied the text to the clipboard");
        }
        catch (Exception e) when (e is ExternalException or TimeoutException) { Log.Error("copy", e); return StepResult.Miss("another app is holding the clipboard, so nothing was copied"); }
    }

    public static async Task<StepResult> ReadAsync(CancellationToken ct)
    {
        using var turn = await Input.Paster.FreeAsync(3000, ct);
        if (turn is null) return StepResult.Miss("the app has not taken the last text I pasted yet, and until then the clipboard is not the owner's. Wait a moment, then read it again");
        try { return await Sta.Run("clipboard", Read).WaitAsync(TimeSpan.FromSeconds(2.5), ct); }
        catch (Exception e) when (e is ExternalException or TimeoutException) { Log.Error("clipboard", e); return StepResult.Miss("another app is holding the clipboard, so it could not be read"); }
    }

    private static StepResult Read()
    {
        for (int tries = 0; ; tries++)
            try
            {
                var data = Board.GetDataObject();
                if (data is null) return StepResult.Did("looked at the clipboard: it is empty");
                // Password managers mark what they copy. Such text never leaves the PC.
                if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || data.GetDataPresent("Clipboard Viewer Ignore"))
                    return StepResult.Miss("a password manager marked the clipboard as private, so Cue does not read it");
                if (data.GetDataPresent(Formats.UnicodeText) && Board.GetText() is { Length: > 0 } text)
                {
                    text = text.Replace("\r\n", "\n");
                    return StepResult.Did("read the clipboard", text.Length <= MaxText ? text : text[..MaxText] + $"\n... {text.Length - MaxText} more characters");
                }
                if (data.GetDataPresent(Formats.FileDrop) && Board.GetFileDropList() is StringCollection { Count: > 0 } files)
                    return StepResult.Did("read the clipboard", "Copied files:\n" + string.Join('\n', files.Cast<string>().Take(20)) + (files.Count > 20 ? $"\nand {files.Count - 20} more" : ""));
                return data.GetDataPresent(Formats.Bitmap) ? StepResult.Did("looked at the clipboard: it holds a picture, no text") : StepResult.Did(data.GetFormats().Length == 0 ? "looked at the clipboard: it is empty" : "looked at the clipboard: it holds no text");
            }
            catch (ExternalException) when (tries < 20) { Thread.Sleep(50); }
    }
}
