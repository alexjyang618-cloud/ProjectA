using System.Text.RegularExpressions;
using Cue.Core.Language;

namespace Cue.Core.Session;

/// <summary>
/// The text that Cue wrote over last, for a few minutes, so that "put it back" brings it back. It lives here and nowhere else: not on the
/// disk, not in the log, not in the history that Claude reads.
///
/// "Undo that" said with nothing more means the last thing Cue did. So it is only answered from here when that request replaced one text and
/// did nothing after it. "The old text" can only mean a text, and is answered as long as one is kept.
/// </summary>
public sealed partial class OldText(TimeProvider time)
{
    public static readonly TimeSpan Kept = TimeSpan.FromMinutes(5);
    /// <summary>After this a bare "undo" is Ctrl+Z again: the owner has gone on by themselves.</summary>
    private static readonly TimeSpan Undoing = TimeSpan.FromSeconds(60);
    private const int Most = 40_000;

    /// <summary>The words for it, as the router matches them. Anything with a second part ("put it back in the drawer") is for Claude.</summary>
    internal const string Asked = "(please )?(undo|undo (that|it|this)|(put|change|set|turn) (it|that|this) back( to (how|what|the way) it was)?|bring (it|that) back|"
        + "(no )?((put|bring|give me|i want|use|restore|get|write)( me)? )?(back )?(the|my) (old|previous|original|earlier) (text|words|wording|version|value|sentence|one)( back)?( in)?( again)?)( please)?";
    [GeneratedRegex(@"\b(?:old|previous|original|earlier) (?:text|words|wording|value|sentence)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SaysText();

    private sealed record Entry(Replaced What, long Window, long At, bool Alone) { public override string ToString() => "Entry"; }

    private readonly Lock gate = new();
    private Entry? entry;
    private ITimer? gone;
    private int request = int.MinValue;
    /// <summary>What this request has changed so far, and whether something came after the text that is kept.</summary>
    private bool changed, over;

    /// <summary>The runner says after each step what it was and what came of it.</summary>
    internal void After(int run, Step step, Control? target, Effect effect, ScreenState on, StepResult result)
    {
        lock (gate)
        {
            if (run != request) (request, changed) = (run, false);
            if (step is Step.Scroll or Step.Hover || effect == Effect.None) return;
            if (step is Step.PutBack) { if (result.Ok) Forget(); else over = true; return; }
            var wrote = step is Step.Type or Step.Write;
            // A click into the field and Ctrl+A only prepare it. A button may do anything, and so may Enter.
            var does = wrote || effect == Effect.Large || step is Step.Pick or Step.Check or Step.Drag || step is Step.Key { Keys: ["backspace"] or ["delete"] };
            var field = target ?? on.Controls.FirstOrDefault(c => c.Focused);
            if (wrote && result is { Ok: true, Was: { } was } && was.Old.Length is > 0 and <= Most && was.Wrote.Length <= Most && was.Old != was.Wrote && !(field is not null && (Surface.Password(field) || Surface.Sensitive(field))) && !Surface.Vault(on))
            {
                Forget();
                // Text that ended with Enter may have been sent off.
                entry = new(was, on.Handle, time.GetTimestamp(), Alone: !changed);
                over = effect == Effect.Large;
                gone = time.CreateTimer(_ => { lock (gate) Forget(); }, null, Kept, Timeout.InfiniteTimeSpan);
            }
            else if (does) over = true;
            // What came before the text counts only when it was another entry: opening the page it stands on is no part of the change.
            changed |= wrote || step is Step.Pick or Step.Check or Step.Drag or Step.Run;
        }
    }

    /// <summary>How long ago the text was replaced. Null: none is kept.</summary>
    internal TimeSpan? Age { get { lock (gate) return entry is { } e ? time.GetElapsedTime(e.At) : null; } }
    /// <summary>The words can only mean a text: "the old wording".</summary>
    internal static bool Named(string words) => SaysText().IsMatch(words);

    /// <summary>The step for these words, or null when they are about something else, or another window is in front.</summary>
    internal Step? For(string words, ScreenState? screen)
    {
        lock (gate)
        {
            if (entry is not { } e || screen is null || screen.Handle != e.Window) return null;
            var age = time.GetElapsedTime(e.At);
            if (age > Kept) { Forget(); return null; }
            var named = SaysText().IsMatch(words);
            if (!named && (over || !e.Alone || age > Undoing && words.Contains("undo", StringComparison.Ordinal))) return null;
            return new Step.PutBack(e.What);
        }
    }

    private void Forget() { entry = null; gone?.Dispose(); gone = null; }
}
