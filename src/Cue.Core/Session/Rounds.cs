using System.Globalization;
using System.Text.RegularExpressions;
using Cue.Core.Language;

namespace Cue.Core.Session;

/// <summary>How much one request may take. A request that gets nowhere ends at the first number of a pair, one that keeps getting on at the second.</summary>
internal static class Limits
{
    public const int Turns = 40, AllTurns = 800;
    /// <summary>Steps since the last progress. The turns bound the whole request.</summary>
    public const int Steps = 250;
    public static readonly TimeSpan Time = TimeSpan.FromMinutes(6), AllTime = TimeSpan.FromMinutes(60);
    /// <summary>The refusal that ends the request: counted since the last round, and in all.</summary>
    public const int Refusals = 2, AllRefusals = 5;
    /// <summary>One picture more for each round.</summary>
    public const int Pictures = 8, AllPictures = 60;

    /// <summary>
    /// Tokens of one conversation: when Claude is told to write down what is left, when a new one starts after a round, and when it
    /// starts anyway. All of it is sent again on every turn, so a long one is slow and dear.
    /// </summary>
    public const int Tell = 50_000, Turn = 60_000, Must = 80_000;
    /// <summary>A request that has entered nothing is mostly reading, and forgets what it read. So it changes only before Claude's own limit.</summary>
    public const int Reading = 70_000;

    /// <summary>How long to wait before each new try when Claude does not answer in the middle of a job.</summary>
    public static readonly TimeSpan[] Again = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(45)];
}

internal enum Progress { None, Input, Round }

/// <summary>What one field was given: how often, and the first five and the last 25 values in order.</summary>
/// <param name="Field">The field's or the drop-down's name. Empty: text typed at the cursor, where no field was known.</param>
internal sealed record Filled(string Field, int Count, IReadOnlyList<string> Values);

/// <summary>How often a button, a link or a row of a list was clicked.</summary>
internal sealed record Clicked(string Label, int Count);

/// <summary>What a job entered and clicked, in the order in which each field and each control first came. Lines are the ledger, one for each item.</summary>
internal sealed record Entered(IReadOnlyList<Filled> Fields, IReadOnlyList<Clicked> Clicks, IReadOnlyList<string> Lines);

/// <summary>
/// How far a job with many items has got, judged from the steps that worked and never from what Claude says about them. An input is
/// a text typed into a field or something picked from a list. A round is an input that was new and then a click on something like
/// Save. The same record tried again is no progress, however often it is tried.
///
/// What was entered is kept in words, so that a new conversation does not enter it twice. Those words never go into the log.
/// </summary>
internal sealed partial class Rounds
{
    /// <summary>A sheet has no Save button: so many new inputs without one are a round too.</summary>
    internal const int Batch = 8;
    internal const int MostLines = 150, MostLine = 100;
    private const int MostValue = 40;

    private readonly Lock gate = new();
    /// <summary>Every input of this job, and every set of inputs that made a round.</summary>
    private readonly HashSet<string> inputs = [], sets = [];
    private readonly List<string> lines = [];
    /// <summary>How many rounds ended with a click on each name, and how many of them had typed text.</summary>
    private readonly Dictionary<string, (int All, int Typed)> ends = [];
    private int count, dropped, values, batches;

    // For later requests: what each field got, and what was clicked how often.
    internal const int MostFields = 12, FirstValues = 5, LastValues = 25, MostClicks = 20;
    private const int LongValue = 60, OnlyValue = 600;
    internal const string Kept = "(filled in)";
    private sealed record Field(string Name, int Count, List<string> First, List<string> Last);
    private readonly List<Field> fields = [];
    private readonly List<Clicked> clicks = [];

    // Since the last round.
    private readonly List<(string Key, string Shown)> pending = [];
    private int fresh;
    private bool typed, searched, sheet;
    /// <summary>The last line is a full batch that nothing was clicked for yet.</summary>
    private bool open;
    /// <summary>The drop-down that was opened last: what is picked next belongs to it.</summary>
    private string popup = "";

    public Rounds() { }

    /// <summary>For a request that goes on with the work of another one, which may still be letting go.</summary>
    public Rounds(Rounds before)
    {
        lock (before.gate)
        {
            inputs = [.. before.inputs]; sets = [.. before.sets]; lines = [.. before.lines]; ends = new(before.ends);
            (count, dropped, values, batches) = (before.count, before.dropped, before.values, before.batches);
            fields = [.. before.fields.Select(f => f with { First = [.. f.First], Last = [.. f.Last] })]; clicks = [.. before.clicks];
            pending = [.. before.pending];
            (fresh, typed, searched, open, popup) = (before.fresh, before.typed, before.searched, before.open, before.popup);
        }
    }

    /// <summary>For a job of which only the record is left.</summary>
    public Rounds(Work before)
    {
        lines = [.. before.Lines];
        count = lines.Count;
        fields = [.. before.Put.Select(p => new Field(p.Into, p.Count, [.. p.Values.Take(FirstValues)], [.. p.Values.Skip(FirstValues)]))];
        clicks = [.. before.Clicked.Select(c => new Clicked(c.What, c.Count))];
    }

    public int Count { get { lock (gate) return count; } }

    /// <summary>
    /// "I entered 12", for the owner: the rounds that ended with the same button, because a form with two pages has two rounds. In a
    /// sheet nothing marks the end of an item, so the texts are counted. Empty as long as it is no job of many items.
    /// </summary>
    public string Far
    {
        get
        {
            lock (gate)
            {
                var (all, entered) = ends.Count == 0 ? default : ends.Values.MaxBy(e => e.All);
                if (all >= 2) return entered * 2 > all ? $"I entered {all}" : $"I got {all} done";
                return batches >= 2 ? $"I entered {values} values" : "";
            }
        }
    }

    /// <summary>A copy that does not change any more.</summary>
    public Entered Entered
    {
        get { lock (gate) return new([.. fields.Select(f => new Filled(f.Name, f.Count, [.. f.First, .. f.Last]))], [.. clicks], Ledger); }
    }

    /// <summary>One line for each round, the oldest first, and at the end what was entered without a Save so far.</summary>
    public IReadOnlyList<string> Ledger
    {
        get
        {
            lock (gate)
            {
                if (count == 0) return [];
                List<string> all = dropped > 0 ? [$"({dropped} earlier ones are not listed)", .. lines] : [.. lines];
                if (pending.Count > 0) all.Add("begun, not saved yet: " + Words.Cut(Shown(), MostLine));
                return all;
            }
        }
    }

    /// <summary>A step that worked.</summary>
    /// <param name="target">The control it went to, when it named one.</param>
    /// <param name="on">The screen it was done on.</param>
    /// <param name="already">The box or the list was right before, so nothing changed.</param>
    public Progress Did(Step step, Control? target, Effect effect, ScreenState on, bool already = false)
    {
        lock (gate)
        {
            sheet = Surface.Sheet(on);
            switch (step)
            {
                case Step.Type t:
                    var into = target ?? on.Controls.FirstOrDefault(c => c.Focused);
                    var got = Enter(into, t.Text);
                    // Typing ends with Enter then. In a chat that sends the message, in a document it is only a new line.
                    if (effect == Effect.Large && t.Text.EndsWith('\n') && (into?.Role != "textarea" || Surface.Chat(on))) CountClick("Enter key");
                    // In a text area the line break at the end is a part of the text.
                    return effect == Effect.Large && t.Text.EndsWith('\n') && into?.Role != "textarea" ? Most(got, Commit("Enter")) : got;
                case Step.Pick p: popup = ""; return Input(target?.Label ?? p.Label ?? "", p.Option, p.Option, false, already);
                case Step.Check c: popup = ""; return Box(target?.Label ?? c.Label ?? "", c.On, already);
                case Step.Write w: return Enter(on.Controls.FirstOrDefault(c => c.Focused), w.Text);
                // In an open drop-down it picks what is marked there, and in a text it may only start a new line.
                case Step.Key { Keys: [.., "enter"] } when popup.Length > 0: popup = ""; return Progress.None;
                case Step.Key { Keys: ["enter"] or ["ctrl", "enter"] }:
                    // It may be what sent a message: without it "typed into Message Sam" sounds as if that was never sent.
                    CountClick("Enter key");
                    return Commit("Enter");
                case Step.Key { Keys: ["ctrl", "s"] }: CountClick("Ctrl+S key"); return Commit("Ctrl+S");
                case Step.Click { Kind: not ClickKind.Right } when target is not null: return Click(target, effect);
                default: return Progress.None;
            }
        }
    }

    private Progress Click(Control at, Effect effect)
    {
        if (at.Label.Trim().Length == 0) return Progress.None;
        var of = popup;
        popup = at.Role == "popup" ? at.Label : "";
        if (at.Role is "button" or "link" or "tab" || at.Role is "menuitem" or "row" or "listitem" or "treeitem" && of.Length == 0) CountClick(at.Label);
        switch (at.Role)
        {
            case "row" or "listitem" or "treeitem" or "radio": return Input(of, at.Label, at.Label, false);
            // The entries of some drop-downs call themselves menu items.
            case "menuitem" when of.Length > 0: return Input(of, at.Label, at.Label, false);
            case "checkbox" or "switch":
                return Box(at.Label, at.On != true);
            case "button" or "link" or "menuitem" when effect == Effect.Large: return Commit(at.Label);
            default: return Progress.None;
        }
    }

    private Progress Box(string name, bool on, bool already = false) => Input(name, on ? "on" : "off", name + (on ? "" : " off"), false, already);

    private Progress Enter(Control? into, string text)
    {
        popup = "";
        if (text.Trim().Length == 0) return Progress.None;
        var secret = into is not null && (Surface.Password(into) || Surface.Sensitive(into)) || AddressRules.SecretLike(text);
        // Looking something up is a part of the work, but not an item that was entered.
        if (into?.Role == "search") searched = true; else typed = true;
        return secret ? Input(into?.Label ?? "", $"{Kept} {text.GetHashCode()}", Kept, true) : Input(into?.Label ?? "", text, text, true);
    }

    private Progress Input(string field, string value, string shown, bool text, bool already = false)
    {
        // The name of a box says more in the ledger than "on", and less beside its own name.
        if (field.Length > 0 || text) Fill(field, field.Length > 0 && !text && shown.StartsWith(field, StringComparison.Ordinal) ? value : shown);
        var key = Fold(field) + "=" + Fold(value);
        // What was right before belongs to the item, but looking after boxes that are right is no getting on.
        var isNew = !already && inputs.Add(key);
        // The same field once more: the newer text is what stands there.
        pending.RemoveAll(p => p.Key == key || text && field.Length > 0 && p.Key.StartsWith(Fold(field) + "=", StringComparison.Ordinal));
        pending.Add((key, Words.Cut(shown.ReplaceLineEndings(" ").Trim(), MostValue)));
        if (!isNew) return Progress.None;
        open = false;
        if (text) values++;
        if (++fresh < Batch) return Progress.Input;
        return Close("") ? Progress.Round : Progress.Input;
    }

    private void Fill(string name, string value)
    {
        value = value.Trim();
        // In a sheet every cell is a field of its own. What counts there is the column and the order.
        if (sheet && Cell().Match(name) is { Success: true } cell) (name, value) = ("column " + cell.Groups[1].Value, $"{name}: {value}");
        var i = fields.FindIndex(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (i < 0)
        {
            if (fields.Count < MostFields) fields.Add(new(name, 1, [Words.Cut(value, OnlyValue)], []));
            return;
        }
        var field = fields[i];
        // A letter is written once. A field that is filled again and again belongs to a list, and there the start is enough.
        if (field.Count == 1) field.First[0] = Words.Cut(field.First[0], LongValue);
        (field.First.Count < FirstValues ? field.First : field.Last).Add(Words.Cut(value, LongValue));
        if (field.Last.Count > LastValues) field.Last.RemoveAt(0);
        fields[i] = field with { Count = field.Count + 1 };
    }

    private void CountClick(string label)
    {
        label = Words.Cut(label.ReplaceLineEndings(" ").Trim(), LongValue);
        var i = clicks.FindIndex(c => c.Label == label);
        if (i >= 0) { clicks[i] = clicks[i] with { Count = clicks[i].Count + 1 }; return; }
        // The buttons of a job are clicked for every item, its rows once.
        if (clicks.Count == MostClicks && clicks.FindIndex(c => c.Count == 1) is >= 0 and var once) clicks.RemoveAt(once);
        if (clicks.Count < MostClicks) clicks.Add(new(label, 1));
    }

    private Progress Commit(string label)
    {
        popup = "";
        // Exactly one batch of fields and then Save: the round is counted, and only now has a name.
        if (open && fresh == 0)
        {
            End(label, true);
            lines[^1] = Line(lines[^1] + string.Concat(pending.Select(p => ", " + p.Shown)), label);
            open = false;
            pending.Clear();
            return Progress.None;
        }
        var round = fresh > 0 && Close(label);
        // Also after a try that was none: its fields must not stand in the line of the next one.
        pending.Clear(); fresh = 0; typed = searched = false;
        return round ? Progress.Round : Progress.None;
    }

    private bool Close(string label)
    {
        var isNew = sets.Add(string.Join('\n', pending.Select(p => p.Key).Order(StringComparer.Ordinal)));
        if (isNew)
        {
            count++;
            var line = $"{count.ToString(CultureInfo.InvariantCulture)}. {Shown()}";
            lines.Add(label.Length > 0 ? Line(line, label) : Words.Cut(line, MostLine));
            if (lines.Count > MostLines) { lines.RemoveAt(0); dropped++; }
            if (label.Length == 0) batches++; else if (typed || !searched) End(label, typed);
            open = label.Length == 0;
        }
        pending.Clear(); fresh = 0; typed = searched = false;
        return isNew;
    }

    private void End(string label, bool text)
    {
        var key = Fold(label);
        var was = ends.GetValueOrDefault(key);
        ends[key] = (was.All + 1, was.Typed + (text ? 1 : 0));
    }

    private static string Line(string entered, string label)
    {
        var end = " -> " + Words.Cut(label.ReplaceLineEndings(" "), 16);
        return Words.Cut(entered, MostLine - end.Length) + end;
    }

    private string Shown() => string.Join(", ", pending.Select(p => p.Shown));

    private static Progress Most(Progress a, Progress b) => a > b ? a : b;

    /// <summary>Case, accents and marks make no difference. A text of nothing but marks is taken as it is.</summary>
    private static string Fold(string s) => RiskyWords.Fold(s) is { Length: > 0 } folded ? folded : s.Trim();

    [GeneratedRegex(@"^([A-Z]{1,3})\d{1,7}$")] private static partial Regex Cell();
}
