using System.Diagnostics;
using Cue.App.Screen;
using Cue.Core;
using Cue.Core.Language;
using Interop.UIAutomationClient;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Input;

/// <summary>
/// "Put it back". Right before Cue writes over something it notes what stands there, and later writes that back if the field still holds
/// Cue's own words. Which text is kept, and for how long, is decided in Core (OldText). Nothing here is logged but that it happened.
/// </summary>
public sealed partial class Hands
{
    private const int MostOld = 20_000;

    /// <summary>What is about to be written over, and where.</summary>
    private sealed record Under(Node Field, string Old, bool Part) { public override string ToString() => "Under"; }
    /// <param name="After">What the field made of Cue's text.</param>
    private sealed record Place(Node Field, string? After) { public override string ToString() => "Place"; }

    /// <summary>Null: nothing is replaced, or it cannot be written back for sure.</summary>
    /// <param name="whole">All of the field is selected now.</param>
    private Under? WrittenOver(Node? field, AppWindow front, bool whole)
    {
        if (field is null || field.Password || Terminals.Contains(front.Exe)) return null;
        // Pages that draw their text themselves take the keys in a field that holds nothing.
        if (field.Box.W < 40 || field.Box.H < 12 || eyes.PageIn(front) is { } page && AppNames.IsDrawn(page)) return null;
        if (whole && !field.Values) Log.Info("hands", $"the old text is not kept: what has the keyboard (type {field.Type}) tells no value");
        if (whole) return field.Values && field.Value.Length is > 0 and <= MostOld ? new(field, field.Value, false) : null;
        if (Chosen(field) is not { Length: > 0 } old) return null;
        if (field.Values && field.Value.Length > 0 && FieldText.Same(field.Value, old)) return new(field, field.Value, false);
        return new(field, old, true);
    }

    /// <summary>The selected words as they are. Null: none, too many, several parts, or a picture among them that words cannot bring back.</summary>
    private static string? Chosen(Node field)
    {
        if (!field.Texts || Uia.Pattern<IUIAutomationTextPattern>(field.Element, UIA_PatternIds.UIA_TextPatternId) is not { } text) return null;
        try
        {
            if (text.GetSelection() is not { Length: 1 } ranges) return null;
            var all = ranges.GetElement(0).GetText(MostOld + 1);
            return string.IsNullOrEmpty(all) || all.Length > MostOld || all.Contains('\uFFFC') ? null : all;
        }
        catch (Exception e) when (Uia.Known(e)) { return null; }
    }

    private StepResult Noted(StepResult did, Under? under, string wrote)
    {
        if (under is null) return did;
        var after = under.Part ? null : eyes.Uia.Again(under.Field) is { Values: true, Password: false, Value: var now } && !FieldText.Same(now, under.Old) ? now : null;
        return did with { Was = new Replaced(under.Old, wrote.TrimEnd('\n'), new Place(under.Field, after), under.Part) };
    }

    private StepResult PutBack(Step.PutBack step, ScreenState seen, CancellationToken ct)
    {
        const string changed = "You have changed that text since, so I left it as it is";
        if (step.What.Place is not Place place) throw new MissedException("I don't have the old text any more");
        var front = InFront(seen, ct);
        if (front.Hwnd != (nint)seen.Handle) throw new MissedException("Another window came up over it. Close that one, then say it again");
        using var loan = Borrow(front, ct);
        var uia = eyes.Uia;
        // The page may have built its field anew. Another field of that name is no danger: what it holds has to be the same.
        if ((uia.Again(place.Field) ?? uia.Find(front.Hwnd, place.Field)) is not { } node) throw new MissedException("That field is not there any more, so I could not put the old text back");
        if (node.Password) throw new MissedException("That is a password field now, so I left it alone");
        if (!node.Enabled) throw new MissedException("That field is greyed out now, so I could not put the old text back");
        // An Enter at the end would send a message off.
        var old = step.What.Old.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');

        if (step.What.Part)
        {
            Into(node, ct);
            Again(node, step.What.Wrote, ct);
            eyes.BeforeActing();
            Enter(old, node, front, WritePasteFrom, ct, write: true);
            return StepResult.Did("put the old text back");
        }

        if (Holding(node) is not { } holds) throw new MissedException(changed);
        node = holds;
        var field = uia.Focus() is { } f && uia.Same(f.Element, node.Element) ? node : IntoField(node, new Control(0, "field", node.Name, node.Box), front, ct);
        // The click may have opened a list, or the real field somewhere else.
        if (Holding(uia.Again(field) ?? field) is not { Password: false } ready) throw new MissedException(changed);
        eyes.BeforeActing();
        SelectAll(ready, front, ct);
        Enter(old, ready, front, PasteFrom, ct, write: true, old: ready.Value);
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 700; Pause(40, ct))
            if (uia.Again(ready) is not { Values: true, Value: var now } || FieldText.Same(now, old)) return StepResult.Did("put the old text back");
        throw new MissedException("I wrote the old text, but the field shows something else. Please have a look");

        // A busy browser tells what a field holds a good while after it shows it. On a slow server the page had the new text for 0.7 s and the field did
        // not say so yet, and the owner heard that they had changed it. So only a field that goes on saying something else has been changed.
        Node? Holding(Node now)
        {
            for (var clock = Stopwatch.StartNew(); ; Pause(40, ct))
            {
                if (FieldText.Holds(now.Value, step.What.Wrote, place.After)) return now;
                if (clock.ElapsedMilliseconds > 1000) return null;
                now = uia.Again(now) ?? now;
            }
        }
    }

    /// <summary>The keyboard goes to this document, without a click: that could hit a link in it.</summary>
    private void Into(Node node, CancellationToken ct)
    {
        for (var tries = 0; tries < 2; tries++)
        {
            if (eyes.Uia.Focus() is { Password: false } f && (eyes.Uia.Same(f.Element, node.Element) || eyes.Uia.Within(f, node, 6))) return;
            try { ((IUIAutomationElement)node.Element!).SetFocus(); } catch (Exception e) when (Uia.Known(e)) { }
            Pause(120, ct);
        }
        throw new MissedException("I could not get back into that text. Click into it, then say it again");
    }

    /// <summary>
    /// Selects what Cue wrote inside a longer text. It has to stand there exactly once, letter by letter, and to be selected for real before
    /// anything is written over it.
    /// </summary>
    private static void Again(Node node, string wrote, CancellationToken ct)
    {
        const string lost = "I can't find what I wrote there any more, so I left it as it is. Ctrl+Z may bring the old text back";
        var (first, last) = FieldText.Ends(wrote);
        if (first.Length == 0 || Uia.Pattern<IUIAutomationTextPattern>(node.Element, UIA_PatternIds.UIA_TextPatternId) is not { } pattern) throw new MissedException(lost);
        try
        {
            IUIAutomationTextRange? found = null;
            var rest = pattern.DocumentRange;
            for (var n = 0; n < 20 && rest.FindText(first, 0, 0) is { } start; n++)
            {
                ct.ThrowIfCancellationRequested();
                // The end is looked for from the beginning of the first piece on: in a short text both are the same words.
                var tail = pattern.DocumentRange;
                tail.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, start, TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start);
                for (var m = 0; m < 20 && tail.FindText(last, 0, 0) is { } end; m++)
                {
                    var all = start.Clone();
                    all.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, end, TextPatternRangeEndpoint.TextPatternRangeEndpoint_End);
                    var says = all.GetText(wrote.Length * 2 + 100);
                    if (FieldText.Same(says, wrote))
                    {
                        if (found is not null) throw new MissedException("Those words stand there more than once, so I left them. Ctrl+Z may bring the old text back");
                        found = all;
                        break;
                    }
                    if (says.Length > wrote.Length + wrote.Count(c => c == '\n') + 20) break;
                    tail.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, end, TextPatternRangeEndpoint.TextPatternRangeEndpoint_End);
                }
                rest.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, start, TextPatternRangeEndpoint.TextPatternRangeEndpoint_End);
            }
            if (found is null) throw new MissedException(lost);
            found.Select();
        }
        catch (Exception e) when (Uia.Known(e)) { throw new MissedException(lost); }
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 500; Pause(40, ct)) if (Chosen(node) is { } now && FieldText.Same(now, wrote)) return;
        throw new MissedException(lost);
    }
}
