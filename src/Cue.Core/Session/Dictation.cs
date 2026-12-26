using Cue.Core.Voice;

namespace Cue.Core.Session;

/// <summary>What became of dictated words.</summary>
/// <param name="Line">For the owner.</param>
/// <param name="Text">The words themselves, when they could go nowhere else than on the stage.</param>
internal sealed record Dictated(bool Ok, string Line, string Text = "");

/// <summary>
/// Writes dictated words where the cursor is, with the step that Claude has for it. When there is no place for them they go on the
/// clipboard: nobody should have to say a paragraph twice.
/// </summary>
internal sealed class Dictation(IHands hands, IShell shell, TimeProvider time)
{
    internal const string Hint = "Cue types what you say at the cursor.";
    internal const string Done = "Typed.";
    internal const string DoneAndStopped = "Typed. I stopped what I was doing.";
    internal const string AnswerFirst = "Answer my question first, then dictate.";
    internal const string BoxFirst = "Cue's own box is open. Type there, or press Esc and dictate again.";
    internal const string Password = "The cursor is in a password field, so I wrote nothing. Type passwords yourself.";
    internal const string NoCursor = "There is no text cursor, so your words are on the clipboard. Click where they go and press Ctrl+V.";
    internal const string NotWritten = "I could not write that there, so your words are on the clipboard. Click where they go and press Ctrl+V.";
    internal const string NoBreak = "A line break alone does not go in there.";
    internal const string Asking = "I asked you something meanwhile, so your words are on the clipboard. Press Ctrl+V where they go.";
    internal const string Nowhere = "I could not write that, and another app is holding the clipboard. These are your words:";

    /// <summary>Longer than the hands and the clipboard give themselves, so this only ends what hangs.</summary>
    private static readonly TimeSpan CopyLimit = TimeSpan.FromSeconds(6);
    private static TimeSpan Limit(string text) => TimeSpan.FromSeconds(16 + text.Length / 40.0);

    /// <summary>Null when it was called off. Never throws.</summary>
    public async Task<Dictated?> WriteAsync(string text, CancellationToken ct)
    {
        StepResult did;
        // No screen was read, so there is no window to hold it to: it goes where the owner's own keys would go now.
        try { did = await hands.DoAsync(new Step.Write(text) { Dictated = true }, ScreenState.None, null, ct).WaitAsync(Limit(text), time, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return null; }
        catch (Exception e) { Log.Error("dictate", e); did = StepResult.Miss(""); }
        if (did.Ok) return new(true, Done);
        // What was said there may be a password, and the clipboard has a history.
        if (did.Fact.Contains("password field", StringComparison.Ordinal)) return new(false, Password);
        if (string.IsNullOrWhiteSpace(text)) return new(false, NoBreak);
        return await KeepAsync(text, did.Fact.Contains("no text cursor", StringComparison.Ordinal) ? NoCursor : NotWritten, ct).ConfigureAwait(false);
    }

    /// <summary>Puts the words on the clipboard, for the owner to paste.</summary>
    public async Task<Dictated?> KeepAsync(string text, string line, CancellationToken ct)
    {
        try
        {
            if ((await shell.DoAsync(new Step.Copy(text), ScreenState.None, ct).WaitAsync(CopyLimit, time, ct).ConfigureAwait(false)).Ok) return new(false, line);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return null; }
        catch (Exception e) { Log.Error("dictate", e); }
        return new(false, Nowhere, text);
    }
}
