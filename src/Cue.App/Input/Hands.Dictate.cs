using System.Diagnostics;
using Cue.App.Screen;
using Cue.Core;
using Cue.Core.Language;
using Cue.Core.Voice;
using Interop.UIAutomationClient;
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

    // ---- "scratch that" ----

    /// <param name="Old">What was selected there and gave way to the piece.</param>
    private sealed record Stood(Node Field, nint Window, string? Old) { public override string ToString() => "Stood"; }

    /// <summary>What was written, for "scratch that". Null where nobody could see later that it still stands there.</summary>
    private Written? Left(string text, Node? field, AppWindow front, Under? under, bool selected)
    {
        if (field is not { Password: false, Texts: true } || text.Length > MostOld || Terminals.Contains(front.Exe)) return null;
        if (field.Box.W < 40 || field.Box.H < 12 || eyes.PageIn(front) is { } page && AppNames.IsDrawn(page)) return null;
        // Without the old text only half of it could be taken back. Ctrl+Z does better.
        if (selected && under is null) return null;
        return new(text, new Stood(field, front.Hwnd, under?.Old));
    }

    /// <summary>
    /// Selects the piece, looks whether really that is selected, and presses Backspace once. Not one Backspace for each letter: a program that
    /// closes brackets or corrects words by itself has another number of them, and the rest would come out of the owner's own text.
    /// </summary>
    private StepResult TakeBack(Step.TakeBack step, ScreenState seen, CancellationToken ct)
    {
        const string other = "something else is before the cursor now";
        if (step.What.Place is not Stood spot) throw new MissedException("I don't know where that is any more");
        MayDictate();
        var front = InFront(seen, ct);
        if (front.Hwnd != spot.Window) throw new MissedException("another window is in front now");
        using var loan = Borrow(front, ct);
        // It refuses a password field by itself.
        if (Cursor(front, ct) is not { } field) throw new MissedException("the app does not say where the cursor is");
        // A page may have built its field anew. As long as the old one is there, the cursor has to be in it.
        if (!eyes.Uia.Same(field.Element, spot.Field.Element) && eyes.Uia.Again(spot.Field) is not null) throw new MissedException("the cursor is in another field now");
        if (Uia.Pattern<IUIAutomationTextPattern>(field.Element, UIA_PatternIds.UIA_TextPatternId) is not { } pattern) throw new MissedException("the app does not show its text");
        IUIAutomationTextRange cursor, piece;
        try
        {
            if (pattern.GetSelection() is not { Length: 1 } ranges) throw new MissedException(other);
            cursor = ranges.GetElement(0).Clone();
            if (cursor.CompareEndpoints(TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, cursor, TextPatternRangeEndpoint.TextPatternRangeEndpoint_End) != 0) throw new MissedException("some text is selected now");
            if (FieldText.Reach(step.What.Text, count => { ct.ThrowIfCancellationRequested(); return Back(count).GetText(2 * step.What.Text.Length + 100); }) is not { } reach) throw new MissedException(other);
            piece = Back(reach);
            eyes.BeforeActing();
            piece.Select();
        }
        catch (Exception e) when (Uia.Known(e)) { throw new MissedException("the app does not show its text"); }
        for (var clock = Stopwatch.StartNew(); !Is(Chosen(field)); Pause(30, ct))
        {
            if (clock.ElapsedMilliseconds < 500) continue;
            // Nothing was deleted, so the cursor goes back to where the owner had it.
            try { cursor.Select(); } catch (Exception e) when (Uia.Known(e)) { }
            throw new MissedException("the app did not let me select it");
        }
        if (spot.Old is { } old) Enter(old.Replace("\r\n", "\n").Replace('\r', '\n'), field, front, WritePasteFrom, ct, write: true, breaks: true);
        else Chord(front, 0x08);
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 700; Pause(40, ct))
            if (!Is(Chosen(field)) && !Is(PageText.BeforeCursor(field, step.What.Text.Length))) return StepResult.Did("took the dictated text back");
        throw new MissedException("the text is still there") { Moved = true };

        IUIAutomationTextRange Back(int count)
        {
            var range = cursor.Clone();
            range.MoveEndpointByUnit(TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, TextUnit.TextUnit_Character, -count);
            return range;
        }
        bool Is(string? text) => text is not null && FieldText.Reach(step.What.Text, _ => text) is not null;
    }
}
