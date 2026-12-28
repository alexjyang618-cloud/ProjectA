using System.Diagnostics;
using Cue.App.Screen;
using Cue.Core;
using Interop.UIAutomationClient;

namespace Cue.App.Input;

/// <summary>
/// Filling in a field of a page while the owner types in another window: without the keyboard, which is theirs. The browser takes a new value from
/// outside as input, and the page hears of it as it does of typing. In the fields of other programs a text counts only once the keyboard has been
/// there and left again, so those are typed into, with the front borrowed.
/// </summary>
public sealed partial class Hands
{
    /// <summary>
    /// A window in which a field was typed into and nothing was clicked since. Many programs take over the text when the keyboard goes to something
    /// else, so what is pressed next there gets a real click and not only word that it was pressed.
    /// </summary>
    private nint typed;

    /// <summary>Null: this field needs the keyboard, and nothing was done that typing would not do again.</summary>
    private StepResult? Quietly(Node node, Control control, string text, AppWindow front, CancellationToken ct)
    {
        // A page's own text field has a text interface; a date is made of parts. A longer text keeps what stands in it.
        if (!node.Web || !node.Texts || !node.Values || node.ReadOnly || node.Type != Kind.Edit || control.Role == "textarea" || node.Box.W < 40 || node.Box.H < 12) return null;
        if (eyes.PageIn(front) is { } page && AppNames.IsDrawn(page)) return null;
        var body = text.TrimEnd('\n');
        if (body.Any(char.IsControl) || Uia.Pattern<IUIAutomationValuePattern>(node.Element, UIA_PatternIds.UIA_ValuePatternId) is not { } value) return null;
        var enters = Math.Min(text.Length - body.Length, 3);
        Posted.To? keys = null;
        if (enters > 0)
        {
            // Enter goes to whatever has the cursor in that window, so the cursor comes first, and the field has to say that it has it.
            if (Clickable(node, front, ct, out _) is not { Sure: true } at || Posted.At(at.X, at.Y, front) is not { Browser: true } to) return null;
            ClickAt(at.X, at.Y, ClickKind.Single, front, ct);
            for (var clock = Stopwatch.StartNew(); eyes.Uia.Again(node) is not { Focused: true }; Pause(25, ct)) if (clock.ElapsedMilliseconds > 400) return null;
            keys = to;
        }
        else ShowWork(node, front);

        var was = node.Value;
        eyes.BeforeActing();
        var under = WrittenOver(node, front, whole: was.Length > 0);
        try { value.SetValue(body); } catch (Exception e) when (Uia.Known(e)) { return null; }
        // Some pages put it into a form of their own, such as a telephone number. One that shows the old text has not taken it.
        for (var clock = Stopwatch.StartNew(); ; Pause(25, ct))
        {
            if (eyes.Uia.Again(node) is not { } now || now.Value == body || now.Value != was && clock.ElapsedMilliseconds > 250) break;
            if (clock.ElapsedMilliseconds > 900) { Log.Info("hands", "a field did not take its text without the keyboard"); return null; }
        }
        for (var n = 0; n < enters; n++)
        {
            Pause(n == 0 ? 60 : 30, ct);
            if (eyes.Uia.Again(node) is { Focused: false }) throw new MissedException("the cursor went somewhere else before I could press Enter") { Moved = true };
            // With Shift it would be a line break.
            Lifted(front, ct);
            Posted.Key(keys!.Value, KeyCodes.Enter);
        }
        var count = new System.Globalization.StringInfo(body).LengthInTextElements;
        var did = body.Length == 0 ? $"emptied {Quote(control)}" : $"typed {count} character{(count == 1 ? "" : "s")} into {Quote(control)}{(was.Length > 0 ? ", replacing what was there" : "")}";
        return Noted(StepResult.Did(did + (enters > 0 ? ", then Enter" : "")), under, text);
    }
}
