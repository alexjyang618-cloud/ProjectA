using System.Diagnostics;
using Cue.App.Screen;
using Cue.Core;
using Cue.Core.Language;
using Interop.UIAutomationClient;

namespace Cue.App.Input;

/// <summary>
/// The date and time fields of web pages. They hold no text: month, day and year are number fields of their own, a value given to the
/// whole is ignored without a word, and a click in the middle lands on the year. What works is what a person does: go to each part and
/// type its number. The value of the whole field can be an old one, so the parts say whether it worked.
/// </summary>
public sealed partial class Hands
{
    /// <summary>Null: this is not such a field.</summary>
    private StepResult? When(Node node, Control control, string text, AppWindow front, CancellationToken ct)
    {
        // An ordinary text field of a page has a text interface. This one has none.
        if (!node.Web || node.Texts || node.Type is not (Kind.Edit or Kind.Group)) return null;
        var found = eyes.Uia.Spinners(node);
        if (found.Count < 2) return null;
        if (WhenText.Kinds([.. found.Select(p => (p.Node.Name, p.Most))]) is not { } kinds)
            return node.Type == Kind.Group ? null : throw new MissedException($"{Quote(control)} is made of parts that I do not know. Click the part you mean, then type its number");
        var parts = found.Select(p => p.Node).ToList();
        ShowWork(node, front);
        eyes.BeforeActing();

        var body = text.TrimEnd('\n').Trim();
        if (body.Length == 0)
        {
            foreach (var part in parts) { Into(part, control, front, ct); Sender.Chord(0x08); Pause(20, ct); }
            return StepResult.Did($"emptied {Quote(control)}");
        }
        var dated = kinds.Contains(WhenText.Part.Year);
        var timed = kinds.Contains(WhenText.Part.Hour);
        if (WhenText.Read(body, WhenText.MonthFirst(kinds)) is not { } when || dated && when.Date is null || timed && when.Time is null)
            throw new MissedException($"{Quote(control)} takes {(dated && timed ? "a date and a time" : dated ? "a date" : "a time")}, and {Quote(body)} is not clear: {WhenText.HowTo}");
        if (timed && when.Time is { Second: > 0 } && !kinds.Contains(WhenText.Part.Second)) throw new MissedException($"{Quote(control)} takes hours and minutes and no seconds: {WhenText.HowTo}");
        var halves = kinds.Contains(WhenText.Part.HalfDay);
        var keys = kinds.Select(k => WhenText.Keys(k, when.Date ?? default, when.Time ?? default, halves)).ToList();

        for (var round = 0; round < 2; round++)
        {
            for (var i = 0; i < parts.Count; i++)
            {
                if (round > 0 && Holds(i)) continue;
                Into(parts[i], control, front, ct);
                // What it got the first time would stay in front of the new digits.
                if (round > 0) { Sender.Chord(0x08); Pause(20, ct); }
                Sender.Characters(keys[i]);
                Pause(25, ct);
            }
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 800; Pause(30, ct))
            {
                if (!Enumerable.Range(0, parts.Count).All(Holds)) continue;
                for (int n = 0, enters = Math.Min(text.Length - text.TrimEnd('\n').Length, 3); n < enters; n++) { Pause(40, ct); Sender.Chord(KeyCodes.Enter); }
                var said = string.Join(' ', ((string?[])[dated ? $"{when.Date:yyyy-MM-dd}" : null, timed ? kinds.Contains(WhenText.Part.Second) ? $"{when.Time:HH:mm:ss}" : $"{when.Time:HH:mm}" : null]).OfType<string>());
                return StepResult.Did($"typed {said} into {Quote(control)}{(text.EndsWith('\n') ? ", then Enter" : "")}");
            }
        }
        throw new MissedException($"{Quote(control)} did not take the {(dated ? "date" : "time")}", "it shows: " + WhenText.Shown([.. parts.Select(p => (p.Name, eyes.Uia.Again(p)?.Value ?? ""))]));

        bool Holds(int i) => eyes.Uia.Again(parts[i]) is { } now && WhenText.Holds(now.Value, keys[i]);
    }

    /// <summary>Puts the keyboard on one part. Without that the number would go into the part that had it last.</summary>
    private void Into(Node part, Control control, AppWindow front, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try { ((IUIAutomationElement)part.Element!).SetFocus(); } catch (Exception e) when (Uia.Known(e)) { }
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 300; Pause(15, ct))
            {
                if (eyes.Uia.Focus() is not { } focus || !eyes.Uia.Same(focus.Element, part.Element)) continue;
                if (!StillThere(front)) throw new MissedException("another window came to the front while I was typing, so I stopped");
                return;
            }
        }
        throw new MissedException($"the cursor did not go into {Quote(control)}");
    }
}
