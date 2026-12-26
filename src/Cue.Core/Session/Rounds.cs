using System.Security.Cryptography;
using System.Text;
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
    /// <summary>The most that one walk shows, and how long it may take with everything the owner does in it.</summary>
    public const int Shows = 30;
    public static readonly TimeSpan Walk = TimeSpan.FromMinutes(20);

    /// <summary>
    /// Tokens of one conversation: when Claude is told to write down what is left, when a new one starts after a round, and when it
    /// starts anyway. All of it is sent again on every turn, so a long one is slow and dear.
    /// </summary>
    public const int Tell = 50_000, Turn = 60_000, Must = 80_000;
    /// <summary>A request that has entered nothing is mostly reading, and forgets what it read. So it changes only before Claude's own limit.</summary>
    public const int Reading = 70_000;
    /// <summary>A conversation has at least so many turns, whatever its size: starting over has a price too.</summary>
    public const int Shortest = 3;

    /// <summary>From so many items on a request is a job with many items. One form or one message is an ordinary request.</summary>
    public const int Job = 2;
    /// <summary>How long a form gets to empty itself after Save, and how often it is looked at meanwhile.</summary>
    public static readonly TimeSpan Reset = TimeSpan.FromSeconds(2), Peek = TimeSpan.FromMilliseconds(250);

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
/// How far a job with many items has got, judged from the steps that worked and from the screen after them, never from what Claude
/// says. An input is a text typed into a field or something picked. An item is what was put in between two clicks on something like
/// Save, and it is confirmed when the form is empty again or gone. A round is an item that was not entered before on this page: the
/// same record tried again is no progress, however often it is tried.
///
/// What was entered is kept in words, so that a new conversation does not enter it twice. Those words never go into the log.
/// </summary>
internal sealed partial class Rounds
{
    /// <summary>A sheet has no Save button: so many cells without one count like an item.</summary>
    internal const int Batch = 8;
    internal const int MostLines = 150, MostLine = 100;
    private const int MostValue = 40, MostPending = 24;
    /// <summary>So many items in a row that were only another text in the same field, on a screen that did not change, are a circle.</summary>
    internal const int SameField = 5;

    private enum Kind { Text, Pick, Box, Row }

    /// <summary>One thing that was put in.</summary>
    /// <param name="Value">What the control should show. Empty: it must not be kept.</param>
    /// <param name="Before">What the control showed before.</param>
    /// <param name="Already">It was right before.</param>
    /// <param name="Old">It is from a Save that the form did not take, and was not entered again since.</param>
    private sealed record Put(Kind Kind, string Field, string Key, string Shown, string Role, string Label, string Value, string Before, bool Already, bool Old = false);

    /// <summary>Waiting: nobody has looked yet. Idle: that click saved nothing. Held: the form still shows it. Unsure: nobody can tell.</summary>
    private enum State { Waiting, Idle, Held, Unsure, Confirmed }

    /// <summary>One line of the ledger. Raw: it comes from the record of an earlier job as it is.</summary>
    private sealed record Entry(int No) { public string Text = "", End = "", Name = ""; public State State; public bool Raw; }

    /// <summary>What was in the form when a button was clicked.</summary>
    private sealed record Item(IReadOnlyList<Put> Puts, string End, bool Link, ScreenState On)
    {
        /// <summary>The button is one that saves, by its name or because it did so before.</summary>
        public bool Saves;
        public State State; public Entry? Line; public bool? Repeats; public string? Group;
        /// <summary>Cue itself went to another window or page since, so that the form is gone says nothing.</summary>
        public bool Away;
        /// <summary>
        /// Something else was clicked, typed or opened since. What the form shows from then on may come from that: a saved item that is
        /// opened again to check it fills the form, and "New" empties it.
        /// </summary>
        public bool Later;
        /// <summary>It is confirmed because the form was gone. That may come back with an error.</summary>
        public bool Gone;
    }

    private readonly Lock gate = new();
    /// <summary>Hashes of every state a form was in while it was filled in, and of every item.</summary>
    private readonly HashSet<string> parts = [], sets = [];
    private readonly List<Entry> lines = [];
    /// <summary>How the items of one kind of form ended, and which fields it has.</summary>
    private sealed record Sum(int Sure, int Unsure, int Typed, IReadOnlyList<string> Ends, IReadOnlyList<string> Fields);
    private readonly Dictionary<string, Sum> sums = [];
    private int numbered, dropped, saved, batches, values, repeats;

    // For later requests: what each field got, and what was clicked how often.
    internal const int MostFields = 12, FirstValues = 5, LastValues = 25, MostClicks = 20;
    private const int LongValue = 60, OnlyValue = 600;
    internal const string Kept = "(filled in)";
    private sealed record Field(string Name, int Count, List<string> First, List<string> Last);
    private readonly List<Field> fields = [];
    private readonly List<Clicked> clicks = [];

    // The item that is being filled in, the last one that was sent off, and one that the form did not take.
    private List<Put> pending = [];
    private ScreenState page = ScreenState.None;
    private Item? item, held;
    /// <summary>The last item of the run before this one, which had stopped before anybody knew whether it was saved.</summary>
    private Item? stopped;
    /// <summary>The newest items that the form still showed after Save. Whether it had refused them comes out when it takes another one.</summary>
    private List<Item> tries = [];
    /// <summary>How many of them in a row were followed by another item, and nothing ever emptied the form.</summary>
    private int kept;
    private const int KeepsAfter = 3, MostTries = 10;
    /// <summary>One item at least is counted by what is likely and not by what was seen: its form had kept something, or was not looked at.</summary>
    private bool doubt;
    /// <summary>First fields of the items that were taken: a name that is there twice is a list with several items for one person.</summary>
    private readonly HashSet<string> names = [];
    /// <summary>Where the last item was entered.</summary>
    private ScreenState last = ScreenState.None;
    /// <summary>What is pending was typed by the run before, which stopped then.</summary>
    private bool carried;
    /// <summary>What was in the first item.</summary>
    private IReadOnlyList<Put>? first;
    private int cells, cellLooks, batchLooks;
    // Items of one and the same field in a row, with nothing else changing.
    private string alone = "";
    private int aloneLooks;
    /// <summary>The window of the last step is a sheet.</summary>
    private bool sheet;
    /// <summary>The drop-down that was opened last: what is picked next belongs to it.</summary>
    private string popup = "";

    public Rounds() { }

    /// <summary>For a request that goes on with the work of another one, which may still be letting go.</summary>
    public Rounds(Rounds before)
    {
        lock (before.gate)
        {
            parts = [.. before.parts]; sets = [.. before.sets]; sums = new(before.sums);
            lines = [.. before.lines.Select(l => l with { })];
            (numbered, dropped, saved, batches, values, repeats) = (before.numbered, before.dropped, before.saved, before.batches, before.values, before.repeats);
            fields = [.. before.fields.Select(f => f with { First = [.. f.First], Last = [.. f.Last] })]; clicks = [.. before.clicks];
            pending = [.. before.pending];
            (page, cells, cellLooks, batchLooks, popup) = (before.page, before.cells, before.cellLooks, before.batchLooks, before.popup);
            Item? Mine(Item? his) => his is null ? null : his with { Line = his.Line is { } line && before.lines.IndexOf(line) is >= 0 and var at ? lines[at] : null };
            item = Mine(before.item);
            held = ReferenceEquals(before.held, before.item) ? item : Mine(before.held);
            stopped = Mine(before.stopped);
            (kept, last, doubt) = (before.kept, before.last, before.doubt);
            tries = [.. before.tries.Select(x => Mine(x)!)];
            names = [.. before.names];
            // Nobody has looked what became of it, or it was still in the form. An empty form proves nothing any more either: whoever goes on
            // later may find it empty because the owner has loaded the page again. So it stays open, until the same one is entered again.
            var unseen = item is { State: State.Waiting };
            if (unseen) Judge(null);
            if (unseen && item is { State: State.Unsure, Line: { } line })
            {
                (stopped, line.State, doubt) = (item, State.Held, true);
                tries.Add(item);
            }
            if (held is not null) { stopped = held; GiveUp(false); pending = []; }
            item = null;
            carried = pending.Count > 0;
        }
    }

    /// <summary>For a job of which only the record is left.</summary>
    public Rounds(Work before)
    {
        lines = [.. before.Lines.Select((l, i) => new Entry(i + 1) { Text = l, Raw = true, State = State.Unsure })];
        numbered = lines.Count;
        saved = before.Lines.Count(l => l.Length > 0 && char.IsAsciiDigit(l[0]) && !l.EndsWith(')'));
        fields = [.. before.Put.Select(p => new Field(p.Into, p.Count, [.. p.Values.Take(FirstValues)], [.. p.Values.Skip(FirstValues)]))];
        clicks = [.. before.Clicked.Select(c => new Clicked(c.What, c.Count))];
    }

    /// <summary>The items so far: what was saved, and in a sheet every eight cells. A search is none, and neither is what the form did not take.</summary>
    public int Count { get { lock (gate) return saved + batches; } }

    /// <summary>A button was clicked, and nobody has looked yet what became of the item.</summary>
    public bool Waiting { get { lock (gate) return item is { State: State.Waiting }; } }
    /// <summary>The form still shows the item after a click on something like Save.</summary>
    public bool Held { get { lock (gate) return item is { State: State.Held }; } }
    /// <summary>The same after any click, also one that may only have opened something.</summary>
    public bool Holds { get { lock (gate) return item is { State: State.Held or State.Idle }; } }
    /// <summary>
    /// This form keeps what is in it, also when it has saved: a settings page, many programs. That it still shows an item says nothing
    /// then, so nobody waits for it to be emptied.
    /// </summary>
    public bool Keeps { get { lock (gate) return kept >= KeepsAfter; } }
    /// <summary>The job is over, and nobody will know more about the item that such a form still shows. It counts like those before it.</summary>
    public void Close() { lock (gate) if (kept >= KeepsAfter) { GiveUp(); pending = []; } }
    /// <summary>The last round ended with a button that is known to end one. A drop-down can be a button too.</summary>
    public bool Clean { get; private set; }
    /// <summary>So many items in a row were only another text in the same field, and the screen stayed as it was.</summary>
    public int Alone { get; private set; }

    /// <summary>
    /// "I entered 12", for the owner. Only items that are confirmed are counted that way. Otherwise it says what is true in any case: how
    /// often the button was clicked, or how many texts went into a sheet. Empty as long as it is no job of many items.
    /// </summary>
    public string Far
    {
        get
        {
            lock (gate)
            {
                if (Largest is { } most && most.Sure + most.Unsure is >= Limits.Job and var all)
                {
                    if (most.Unsure == 0) return (most.Typed * 2 > all ? $"I entered {all}" : $"I got {all} done") + (repeats > 0 ? " (some more than once)" : "");
                    if (most.Ends.Contains("")) return $"I filled in {all}";
                    if (most.Ends is ["Enter"]) return $"I entered {Math.Max(values, all)} values";
                    return most.Ends is [var one] && one != "Ctrl+S" ? $"I clicked “{Words.Cut(one, 30)}” {all} times" : $"I saved {all} times";
                }
                return batches >= Limits.Job ? $"I entered {values} values" : "";
            }
        }
    }

    /// <summary>
    /// The last line for the owner when Claude has said nothing. They know how many there were, and see at once when one is missing. Empty
    /// when it was no job of many items.
    /// </summary>
    public string End
    {
        get
        {
            lock (gate)
            {
                var far = Far;
                if (far.Length == 0) return "";
                // One name to look for is worth more than two numbers.
                if (Largest is { Sure: > 0, Unsure: 1 } near && repeats == 0 && lines.Where(l => l.State != State.Confirmed).ToList() is [{ Name: { Length: > 0 } name }] && name != Kept)
                    return $"Done. {near.Sure} entered. Check “{name}”: I could not see whether that one was saved.";
                if (Largest is { Sure: 0, Unsure: var some } && !far.EndsWith(" values", StringComparison.Ordinal) && !far.StartsWith("I filled in", StringComparison.Ordinal))
                    return $"Done. {far}, but I could not see that {(some == 2 ? "either" : "any")} of them was saved. Please check the list.";
                var sure = Largest is { Sure: > 0, Unsure: > 0 } most ? $"; {most.Sure} {(most.Sure == 1 ? "is" : "are")} confirmed" : "";
                return (Sure > 0 ? $"Done. {Sure} entered." : far.StartsWith("I got ", StringComparison.Ordinal) && repeats == 0 ? $"Done with {Largest!.Sure}." : $"Done. {far}{sure}.") + (Begun && batches == 0 ? " One more is begun and not saved." : "");
            }
        }
    }

    /// <summary>The first form was sent off with a button that stores it, and still shows everything.</summary>
    public bool Storing { get { lock (gate) return saved == 0 && item is { State: State.Held, Puts.Count: > 1 } it && Stores().IsMatch(RiskyWords.Fold(it.End)); } }

    /// <summary>
    /// One form that was filled in and saved, for the owner: "“Zoe Park” is saved." Null for everything else that ends with a click, such as
    /// a message, a search or a mail that was put away, and when it is not certain.
    /// </summary>
    public string? Single
    {
        get
        {
            lock (gate)
            {
                if (saved != 1 || batches > 0 || pending.Count > 0 || lines is not [{ State: State.Confirmed, Raw: false } line] || !Stores().IsMatch(RiskyWords.Fold(line.End))) return null;
                if (first is not { Count: > 1 }) return null;
                return first.FirstOrDefault(p => p.Kind == Kind.Text) is { Value.Length: > 0, Role: not "textarea" } name && Names(name.Field) ? $"Done. “{name.Shown}” is saved." : "Done. Saved.";
            }
        }
    }

    /// <summary>How many items were typed in, when that is certain: every one was confirmed. Otherwise 0.</summary>
    public int Sure
    {
        get { lock (gate) return dropped == 0 && batches == 0 && Largest is { Unsure: 0 } most && most.Typed == most.Sure && most.Sure >= Limits.Job && repeats == 0 && !Begun && lines.All(l => l.State == State.Confirmed) ? most.Sure : 0; }
    }

    /// <summary>The count is a fact: every item was seen gone from its form after its own Save, and no line was ever put together from two.</summary>
    public bool Certain { get { lock (gate) return !doubt && Sure > 0; } }

    private static bool Names(string field) => Naming().IsMatch(field) && !NoName().IsMatch(field);

    /// <summary>
    /// The items as the owner would count them. A form with several pages has several kinds, so "Next" is left out when there is something
    /// better, and of kinds with the same button only the largest counts. Two forms with buttons of their own are two lists.
    /// </summary>
    private Sum? Largest
    {
        get
        {
            if (sums.Count == 0) return null;
            List<Sum> whole = [.. sums.Values.Where(s => s.Sure + s.Unsure > 0 && !s.Ends.All(e => Onward().IsMatch(RiskyWords.Fold(e))))];
            if (whole.Count < 2 || whole.SelectMany(s => s.Ends).Distinct().Count() < whole.Sum(s => s.Ends.Count)) return (whole.Count > 0 ? whole : [.. sums.Values]).MaxBy(s => s.Sure + s.Unsure);
            return new(whole.Sum(s => s.Sure), whole.Sum(s => s.Unsure), whole.Sum(s => s.Typed), [.. whole.SelectMany(s => s.Ends)], []);
        }
    }

    /// <summary>The next item of the list is in the form. A text in some other field of the page is not.</summary>
    private bool Begun => Same(page, last) && pending.FirstOrDefault(p => p.Kind != Kind.Row) is { } p0 && sums.Values.Any(s => s.Fields.Contains(p0.Field)) && pending.Any(p => !p.Old && !p.Already && p.Kind != Kind.Row);

    /// <summary>A copy that does not change any more.</summary>
    public Entered Entered
    {
        get { lock (gate) return Waiting ? new Rounds(this).Entered : new([.. fields.Select(f => new Filled(f.Name, f.Count, [.. f.First, .. f.Last]))], [.. clicks], Ledger); }
    }

    /// <summary>One line for each item, the oldest first, and at the end what was entered without a Save so far.</summary>
    public IReadOnlyList<string> Ledger
    {
        get
        {
            lock (gate)
            {
                // Asked in the middle of a step: the item was sent off, and that is all that is known.
                if (Waiting) return new Rounds(this).Ledger;
                if (lines.Count == 0 && pending.Count < Batch) return [];
                List<string> all = [.. lines.Select(Render)];
                if (dropped > 0) all.Insert(0, $"({dropped} earlier ones are not listed)");
                // What the form did not take stands in its own line already.
                if (held is null || pending.Any(p => !p.Old))
                    foreach (var part in pending.Chunk(Batch)) all.Add("begun, not saved yet: " + Words.Cut(Shown(part), MostLine));
                return all;
            }
        }
    }

    /// <summary>The marks are short: a later request gets these lines too.</summary>
    private static string Render(Entry line)
    {
        if (line.Raw) return line.Text;
        var end = line.State == State.Idle ? " (not saved yet)" : $" -> {Words.Cut(line.End.ReplaceLineEndings(" "), 16)}{(line.State == State.Held ? " (not confirmed)" : "")}";
        if (line.End.Length == 0 && line.State == State.Held) end = " (not confirmed)";
        return Words.Cut($"{line.No}. {line.Text}", MostLine - end.Length) + end;
    }

    // ---- what was done ---------------------------------------------------------------------------------------------

    /// <summary>A step that worked. What a click on Save has done is only known when the screen is looked at again: <see cref="Look"/>.</summary>
    /// <param name="target">The control it went to, when it named one.</param>
    /// <param name="on">The screen it was done on.</param>
    /// <param name="already">The box or the list was right before, so nothing changed.</param>
    public Progress Did(Step step, Control? target, Effect effect, ScreenState on, bool already = false)
    {
        lock (gate)
        {
            sheet = Surface.Sheet(on);
            var was = item;
            var got = Take(step, target, effect, on, already);
            if (was is { State: not State.Waiting } && ReferenceEquals(was, item) && step is not (Step.Focus or Step.Scroll) && effect != Effect.None) was.Later = true;
            return got;
        }
    }

    private Progress Take(Step step, Control? target, Effect effect, ScreenState on, bool already)
    {
        switch (step)
        {
            case Step.Type t:
                var into = target ?? on.Controls.FirstOrDefault(c => c.Focused);
                var got = Enter(into, t.Text, on);
                // Typing ends with Enter then. In a chat that sends the message, in a document it is only a new line.
                if (effect == Effect.Large && t.Text.EndsWith('\n') && (into?.Role != "textarea" || Surface.Chat(on))) CountClick("Enter key");
                // In a text area the line break at the end is a part of the text.
                if (effect == Effect.Large && t.Text.EndsWith('\n') && into?.Role != "textarea") Commit("Enter", true, false, on);
                return got;
            case Step.Pick p: popup = ""; return Add(Kind.Pick, target, target?.Label ?? p.Label ?? "", p.Option, p.Option, on, already);
            case Step.Check c: popup = ""; return Box(target, target?.Label ?? c.Label ?? "", c.On, on, already);
            case Step.Write w: return Enter(on.Controls.FirstOrDefault(c => c.Focused), w.Text, on);
            // In an open drop-down it picks what is marked there, and in a text it may only start a new line.
            case Step.Key { Keys: [.., "enter"] } when popup.Length > 0: popup = ""; return Progress.None;
            case Step.Key { Keys: ["enter"] or ["ctrl", "enter"] }:
                // It may be what sent a message: without it "typed into Message Sam" sounds as if that was never sent.
                CountClick("Enter key");
                Commit("Enter", true, false, on);
                return Progress.None;
            case Step.Key { Keys: ["ctrl", "s"] }: CountClick("Ctrl+S key"); Commit("Ctrl+S", true, false, on); return Progress.None;
            case Step.Click { Kind: not ClickKind.Right } when target is not null: return Click(target, effect, on);
            case Step.Focus or Step.Go or Step.Web or Step.Open or Step.Close or Step.Minimize or Step.Scene or Step.System or Step.Key { Keys.Count: > 1 }: Leave(); return Progress.None;
            default: return Progress.None;
        }
    }

    private void Leave() { if (item is not null) item.Away = true; }

    private Progress Click(Control at, Effect effect, ScreenState on)
    {
        if (at.Label.Trim().Length == 0) return Progress.None;
        var (of, name) = (popup, at.Label.Trim());
        popup = at.Role == "popup" ? at.Label : "";
        if (at.Role is "button" or "link" or "tab" || at.Role is "menuitem" or "row" or "listitem" or "treeitem" && of.Length == 0) CountClick(name);
        switch (at.Role)
        {
            // The entries of some drop-downs call themselves menu items.
            case "row" or "listitem" or "treeitem" or "radio" or "menuitem" when of.Length > 0:
                return Add(Kind.Pick, on.Controls.FirstOrDefault(c => c.Role == "popup" && c.Label == of), of, name, name, on);
            case "row" or "listitem" or "treeitem" or "radio": return Add(Kind.Row, at, "", name, name, on);
            case "checkbox" or "switch": return Box(at, at.Label, at.On != true, on);
            case "button" or "link" or "menuitem" when effect == Effect.Large:
                var folded = RiskyWords.Fold(name);
                if (Drops().IsMatch(folded)) Throw();
                else if (!Leaves().IsMatch(folded)) Commit(name, Saves().IsMatch(folded) || Ended(name), at.Role != "button", on);
                return Progress.None;
            case "tab": Leave(); return Progress.None;
            default: return Progress.None;
        }
    }

    /// <summary>A button with this name has ended an item before, and the form was empty after it.</summary>
    private bool Ended(string name) => sums.Values.Any(s => s.Sure > 0 && s.Ends.Contains(name));

    /// <summary>Cancel: what is in the form is not saved, and neither is what it did not take before.</summary>
    private void Throw()
    {
        // Only when it is the same form. "Cancel" on another one that was opened since says nothing about this item.
        if (item is null or { Later: true }) GiveUp();
        else if (held?.Line is { } line) lines.Remove(line);
        (pending, item, held, cells) = ([], null, null, 0);
    }

    private Progress Box(Control? at, string name, bool on, ScreenState screen, bool already = false) => Add(Kind.Box, at, name, on ? "on" : "off", name + (on ? "" : " off"), screen, already);

    private Progress Enter(Control? into, string text, ScreenState on)
    {
        popup = "";
        if (text.Trim().Length == 0) return Progress.None;
        var secret = into is not null && (Surface.Password(into) || Surface.Sensitive(into)) || AddressRules.SecretLike(text);
        // Looking something up is a part of the work, but nothing that was entered.
        if (into is not null && (into.Role == "search" || Surface.Bar(into) || into.IsField && Finds().IsMatch(RiskyWords.Fold(into.Label)))) { Fill(into.Label, secret ? Kept : text); return Progress.None; }
        return Add(Kind.Text, into, into?.Label ?? "", text, secret ? Kept : text, on, false, secret);
    }

    private Progress Add(Kind kind, Control? at, string field, string value, string shown, ScreenState on, bool already = false, bool secret = false)
    {
        var got = item is { State: State.Waiting } ? Judge(null) : Progress.None;
        // The name of a box says more in the ledger than "on", and less beside its own name.
        if (field.Length > 0 || kind == Kind.Text) Fill(field, kind == Kind.Box ? value : shown);
        // On another page this is another item.
        if (pending.Count > 0 && !Same(page, on)) { got = Most(got, held is null ? Left(on) : GiveUp()); pending = []; cells = 0; }
        (page, item) = (on, null);

        var name = Fold(field);
        if (carried)
        {
            carried = false;
            // The run before was stopped with this in the form, perhaps in the middle of the click on Save. The form is empty now and somebody
            // else goes into it, so whoever goes on took that one for saved. Nobody else knows.
            if (kind != Kind.Row && pending.FirstOrDefault(p => p.Kind == kind && p.Field == name) is { Value.Length: > 0 } was && Fold(was.Value) != Fold(value) && (at?.Value ?? "") == was.Before)
            {
                got = Most(got, Left(on));
                pending = [];
            }
        }
        var put = new Put(kind, name, Hash(name + "=" + Fold(value)), Words.Cut(shown.ReplaceLineEndings(" ").Trim(), MostValue), at?.Role ?? "", at?.Label ?? "", secret ? "" : value, at?.Value ?? "", already);
        // The same field once more: the newer one is what stands there, and that is no getting on. The cursor has no name to go by.
        // It takes the same place: the first field is the one that names the item.
        var place = pending.FindIndex(p => kind == Kind.Row ? p.Key == put.Key : name.Length > 0 && p.Field == name && p.Kind == kind);
        var again = place >= 0;
        if (again) pending[place] = put; else pending.Add(put);
        var isNew = parts.Add(Set(pending, on)) && !again && !already;
        if (kind == Kind.Text && !again)
        {
            values++;
            if (name.Length == 0 || Cell().IsMatch(field)) return Most(got, InSheet(on));
        }
        if (Alone >= SameField && pending.Count == 1 && name == alone) return got;
        // Before the first item an ordinary request may just as well be typing. A long form is not that.
        return isNew && (saved + batches > 0 || pending.Count >= Batch) ? Most(got, Progress.Input) : got;
    }

    /// <summary>
    /// A form that saves by itself: it was filled in, and then the same window went on to the next page. Nobody saw a Save, so the item
    /// counts, but not as confirmed.
    /// </summary>
    private Progress Left(ScreenState on)
    {
        if (page.Handle != on.Handle || page.Url is not { Length: > 0 } || !pending.Any(p => p.Kind != Kind.Row && !p.Already)) return Progress.None;
        var it = new Item([.. pending], "", false, page) { State = State.Unsure };
        Write(it);
        it.Line!.State = State.Held;
        doubt = true;
        Tally(it, 1);
        return Round(it, null);
    }

    /// <summary>One more cell. It counts when the sheet shows that something has come in since the last one, and every eighth like an item.</summary>
    private Progress InSheet(ScreenState on)
    {
        var looks = Aim.Looks(on);
        var moves = looks != cellLooks;
        cellLooks = looks;
        if (++cells % Batch != 0) return moves && batches > 0 ? Progress.Input : Progress.None;
        batches++;
        Clean = false;
        if (pending.Count > MostPending)
        {
            Append(new Entry(++numbered) { Text = Shown(pending.Take(Batch)), State = State.Idle });
            pending.RemoveRange(0, Batch);
        }
        if (looks == batchLooks) return Progress.None;
        batchLooks = looks;
        return Progress.Round;
    }

    private void Commit(string end, bool saves, bool link, ScreenState on)
    {
        popup = "";
        if (item is { State: State.Waiting }) Judge(null);
        // Boxes that were right before are no item, however often somebody looks after them.
        if (pending.All(p => p.Already)) { if (saves) pending = []; return; }
        item = new Item([.. pending], end, link, on) { Saves = saves };
        pending = [];
    }

    // ---- what became of it -----------------------------------------------------------------------------------------

    /// <summary>The screen was read. What does it say about the item that was sent off last?</summary>
    public Progress Look(ScreenState now)
    {
        // A read that hung says nothing.
        lock (gate)
        {
            if (now.Partial && now.Controls.Count == 0) return Progress.None;
            if (item is not null) return Judge(now);
            // The last record of forms that save by themselves: after it there is no other one that is typed.
            if (pending.Count == 0 || held is not null || now.Handle != page.Handle || Same(page, now) || !sums.Values.Any(s => s.Ends.Contains(""))) return Progress.None;
            var got = Left(now);
            pending = [];
            return got;
        }
    }

    private enum Form { Unknown, Holds, Empty, Part, Gone, Asks }

    private Progress Judge(ScreenState? now)
    {
        if (item is not { } it) return Progress.None;
        var form = now is null ? Form.Unknown : After(it, now);
        if (form == Form.Asks) return Progress.None;
        // The list is in front, or another program. That says nothing new about a form in another window.
        if (it is { Away: true, State: not State.Waiting } && now is not null && now.Handle != it.On.Handle) return Progress.None;
        var next = form switch
        {
            Form.Holds => it.Saves ? State.Held : State.Idle,
            Form.Empty => State.Confirmed,
            Form.Part => State.Idle,
            Form.Gone when it.Away || !it.Saves => it.Link && !it.Saves ? State.Idle : State.Unsure,
            Form.Gone => State.Confirmed,
            _ => it.Saves ? State.Unsure : State.Idle,
        };
        var got = Progress.None;
        if (it is { Later: true })
        {
            // It is not there any more, but not because it was saved: nobody will know.
            if (it.State == State.Held && form is Form.Empty or Form.Gone) { got = GiveUp(); (item, pending) = (null, []); }
            return got;
        }
        if (it.State != State.Waiting)
        {
            // The next read only corrects the first one: a slow page empties its form late, or comes back with an error.
            if (it.State == State.Held && form == Form.Gone && next == State.Unsure) { got = GiveUp(); (item, pending) = (null, []); return got; }
            if (!(next == State.Confirmed && it.State != State.Confirmed || next == State.Held && (it.State == State.Unsure || it is { State: State.Confirmed, Gone: true }))) return got;
            if (it.State is State.Unsure or State.Confirmed) Tally(it, -1);
        }
        (it.State, it.Gone) = (next, form == Form.Gone);
        if (next == State.Idle && form == Form.Gone && sums.Values.Any(s => s.Ends.Contains("")))
        {
            // On to the next one of the forms that save by themselves.
            (page, pending, item) = (it.On, [.. it.Puts], null);
            got = Left(now!);
            pending = [];
            return got;
        }
        if (next == State.Idle) { pending = [.. it.Puts, .. pending]; return got; }
        got = Write(it);
        if (next == State.Held)
        {
            held = it;
            pending = [.. it.Puts.Select(p => p with { Old = true })];
            return got;
        }
        (pending, held) = ([], null);
        doubt |= next == State.Unsure || form == Form.Empty && it.Puts.Any(p => p is { Kind: Kind.Text or Kind.Pick, Already: false, Value.Length: > 0 } && now!.Controls.Any(c => c.Role == p.Role && c.Label == p.Label && c.Value is { } v && Shows(v, p.Value)));
        if (next == State.Confirmed) Taken(it);
        // One big form is one item. A sheet that is saved now and then stays the sheet it was.
        if (cells < 2 * Batch) (cells, batches) = (0, 0);
        Tally(it, 1);
        first ??= [.. it.Puts.Where(p => p.Kind != Kind.Row)];
        foreach (var open in lines.Where(l => l.State == State.Idle)) (open.State, open.End) = (next, it.End);
        return Most(got, Round(it, now));
    }

    /// <summary>The form will not take it, and the next step would write over it: from now on the click before it counts as a try to save.</summary>
    public void Refused()
    {
        lock (gate)
        {
            if (item is not { State: State.Idle } it) return;
            it.Saves = true; it.State = State.Held;
            Write(it);
            held = it;
            pending = [.. it.Puts.Select(p => p with { Old = true })];
        }
    }

    /// <summary>A new line, or that of the try before when only a part of it was entered again.</summary>
    private Progress Write(Item it)
    {
        var got = Progress.None;
        // The item that the form did not take is the same one still, also when it had seemed to be in.
        // Entered again by the run that goes on, because the first try was not in: one item, and one line.
        if (it.Line is null && stopped is { State: State.Unsure or State.Confirmed, Line: { } old } first && !ReferenceEquals(first, it) && Set(first.Puts, first.On) == Set(it.Puts, it.On))
        {
            Tally(first, -1);
            sets.Remove(Set(it.Puts, it.On));
            (it.Line, it.Repeats, stopped) = (old, false, null);
        }
        it.Repeats ??= sets.Contains(Set(it.Puts, it.On)) && !(held is { Repeats: not true } h && Set(h.Puts, h.On) == Set(it.Puts, it.On));
        if (it.Line is null)
        {
            // Save once more, perhaps with a field that was still missing: the same line. Everything else gets one of its own, because a form that keeps its values looks
            // exactly like one that has refused them, and an item without a line is entered twice later on.
            if (held?.Line is { } line && (Set(held.Puts, held.On) == Set(it.Puts, it.On) || held.Puts.All(h => it.Puts.Any(p => p.Old && p.Key == h.Key)))) it.Line = line;
            // The name that is still in the form is no new item, whatever else is typed: a form that takes nothing would go on for ever.
            else { var same = held is not null && Name(held) == Name(it); got = GiveUp(!same || tries.Count >= 2); if (same) got = Progress.None; Append(it.Line = new Entry(++numbered)); stopped = null; }
        }
        it.Line.Text = (it.Repeats == true ? "same as before: " : "") + Shown(it.Puts);
        (it.Line.End, it.Line.State, it.Line.Name) = (it.End, it.State, (it.Puts.FirstOrDefault(p => p.Kind == Kind.Text && Names(p.Field)) ?? it.Puts.FirstOrDefault(p => p.Kind != Kind.Row))?.Shown ?? "");
        return got;
    }

    /// <summary>
    /// The work goes on without an answer to what became of the item that the form still showed. A settings page looks like that after
    /// every Save, so it counts, but not as confirmed, and its line keeps the mark.
    /// </summary>
    /// <param name="next">The next item came after it, and not another try with the same one.</param>
    private Progress GiveUp(bool next = true)
    {
        if (held is not { } it) return Progress.None;
        held = null;
        doubt = true;
        if (next) kept++;
        tries.Add(it);
        if (tries.Count > MostTries) tries.RemoveAt(0);
        it.State = State.Unsure;
        Tally(it, 1);
        return Round(it, null);
    }

    /// <summary>
    /// The form was emptied. So the same button, which had left everything standing before, had refused that: earlier tries with the same
    /// name are this item, and it takes over their line. One with another name was never saved, and its line goes on saying so.
    /// </summary>
    private void Taken(Item it)
    {
        // Only when the name was left alone and the rest was put right, and when no other item of this list has that name. "Ann, day 2" and
        // "Ann, day 3" are two shifts, and a line too many is checked once, while one too few is entered twice.
        var other = !names.Add(Name(it)) || it.Puts.FirstOrDefault(p => p.Kind != Kind.Row) is not { Old: true };
        List<Item> refused = other ? [] : [.. tries.Where(x => x.End == it.End && Same(x.On, it.On) && x.Puts.Count > 1 && Name(x) == Name(it) && x.Line is not null && !ReferenceEquals(x.Line, it.Line))];
        (tries, kept) = ([], 0);
        if (refused.Count == 0 || it.Line is not { } mine) return;
        doubt = true;
        foreach (var x in refused) { Tally(x, -1); sets.Remove(Set(x.Puts, x.On)); }
        var at = lines.IndexOf(refused[0].Line!);
        lines.RemoveAll(l => ReferenceEquals(l, mine) || refused.Any(x => ReferenceEquals(x.Line, l)));
        it.Line = new Entry(refused[0].Line!.No) { Text = mine.Text, End = mine.End, State = mine.State, Name = mine.Name };
        lines.Insert(Math.Clamp(at, 0, lines.Count), it.Line);
        numbered = Math.Max(it.Line.No, lines.Max(l => l.No));
    }

    /// <summary>What names an item: its first field, with what is in it.</summary>
    private static string Name(Item? it) => it?.Puts.FirstOrDefault(p => p.Kind != Kind.Row)?.Key ?? "";

    private Progress Round(Item it, ScreenState? now)
    {
        Clean = it.Saves;
        var isNew = it.Repeats != true && sets.Add(Set(it.Puts, it.On));
        var one = it.Puts.Where(p => !p.Already && !p.Old).Select(p => p.Field).Distinct().ToList();
        // In a form with more fields, another name is another item. Another phone number again and again is not.
        if (one.Count == 1 && it.Puts.Count(p => !p.Already) > 1 && one[0] == it.Puts[0].Field) one = [];
        var looks = now is null ? HashCode.Combine(it.On.Handle, Address(it.On)) : Frame(now);
        // "ref 1", Save, "ref 2", Save, and nothing on the screen ever changes.
        Alone = it.State != State.Confirmed && one.Count == 1 && one[0] == alone && looks == aloneLooks ? Alone + 1 : 0;
        (alone, aloneLooks) = (one.Count == 1 ? one[0] : "", looks);
        return isNew ? Progress.Round : Progress.None;
    }

    private void Append(Entry line)
    {
        lines.Add(line);
        if (lines.Count > MostLines) { lines.RemoveAt(0); dropped++; }
    }

    private void Tally(Item it, int by)
    {
        saved += by;
        if (by > 0) last = it.On;
        // The same record once more is no other item, and the owner should hear of it.
        if (it.Repeats == true) { repeats += by; return; }
        // Items of one form have fields in common, whether they end with "Save and add another" or, the last one, with "Save", and also when
        // the date is only typed for the first one.
        var mine = it.Puts.Where(p => p.Kind != Kind.Row && p.Field.Length > 0).Select(p => p.Field).ToList();
        var group = it.Group ??= mine.Count == 0 ? "-> " + it.End : sums.FirstOrDefault(s => s.Value.Fields.Intersect(mine).Any()).Key ?? mine[0];
        var was = sums.GetValueOrDefault(group) ?? new(0, 0, 0, [], []);
        var (sure, unsure) = it.State == State.Confirmed ? (by, 0) : (0, by);
        sums[group] = new(was.Sure + sure, was.Unsure + unsure, was.Typed + (it.Puts.Any(p => p.Kind != Kind.Row) ? by : 0), was.Ends.Contains(it.End) ? was.Ends : [.. was.Ends, it.End], [.. was.Fields.Union(mine)]);
    }

    /// <summary>What the form shows after the click.</summary>
    private static Form After(Item it, ScreenState now)
    {
        if (!Same(it.On, now))
            // A small box with a button or two: "Not a valid number", or "Really?". What is behind it is seen when it is gone.
            return now.Handle != it.On.Handle && now.Exe == it.On.Exe && now.Controls.Count is > 0 and <= 6 && !now.Controls.Any(c => c.IsField) && now.Controls.Any(c => c.Role == "button") ? Form.Asks : Form.Gone;
        // A text area gets more text, and many programs keep it after saving. A sheet keeps everything.
        // One that shows nothing, not even that it is empty, says nothing either, unless it was seen with its text a moment ago.
        List<Put> puts = [.. it.Puts.Where(p => p is { Kind: Kind.Text, Role: not "textarea", Label.Length: > 0, Value.Length: > 0 } && !Cell().IsMatch(p.Label) && (it.State == State.Held || !Has(now, p) || now.Controls.Any(c => c.Role == p.Role && c.Label == p.Label && c.Value is not null)))];
        if (puts.Count == 0) puts = [.. it.Puts.Where(p => p is { Kind: Kind.Pick, Role.Length: > 0, Already: false })];
        if (puts.Count == 0) return it.Puts.Where(p => p.Kind == Kind.Row).ToList() is { Count: > 0 } rows && rows.All(r => !now.Controls.Any(c => c.Role == r.Role && c.Label.Trim() == r.Value)) ? Form.Empty : Form.Unknown;
        // Fields that were scrolled away before the click are not gone because of it.
        puts.RemoveAll(p => !Has(it.On, p) && !Has(now, p));
        if (puts.Count == 0) return Form.Unknown;
        var (holds, empty, gone, first) = (0, 0, 0, false);
        foreach (var p in puts)
        {
            if (now.Controls.FirstOrDefault(c => c.Role == p.Role && c.Label == p.Label) is not { } c) { gone++; continue; }
            if ((c.Value ?? (it.State == State.Held ? "" : null)) is not { } value) continue;
            if (Shows(value, p.Value)) holds++;
            else if (value.Trim().Length == 0 || value == p.Before) { empty++; first |= p == puts[0]; }
        }
        // A name or a tag that Enter turns into a small box of its own. The form around it is still being filled in.
        if (empty > 0 && holds == 0 && it.End == "Enter" && puts.Count == 1 && now.Controls.Any(c => c.IsField && c.Role != "search" && !Surface.Bar(c) && !(c.Role == puts[0].Role && c.Label == puts[0].Label))) return Form.Part;
        // The same with the name before it.
        if (it.End == "Enter" && empty == 1 && holds > 0 && now.Controls.FirstOrDefault(c => c.Role == puts[^1].Role && c.Label == puts[^1].Label) is { } tag && !Shows(tag.Value ?? "", puts[^1].Value)) return Form.Part;
        // Some forms keep a day or a department for the next item, and others empty only what is wrong. When most of it is empty, it is the
        // first. When only the name is, it can be either.
        return empty > 0 && (holds == 0 || empty > holds) ? Form.Empty : first ? Form.Unknown : holds > 0 ? Form.Holds : gone == puts.Count ? Form.Gone : Form.Unknown;
    }

    private static bool Has(ScreenState s, Put p) => s.Controls.Any(c => c.Role == p.Role && c.Label == p.Label);

    /// <summary>"(555) 01" for 55501, and the beginning of a long text.</summary>
    private static bool Shows(string value, string typed)
    {
        var (a, b) = (Fold(value).Replace(" ", ""), Fold(typed).Replace(" ", ""));
        return a.Length > 0 && (a == b || a.Length >= 30 && b.StartsWith(a.TrimEnd('…'), StringComparison.Ordinal));
    }

    /// <summary>
    /// The form still shows the last item, and this step would write the next one over it. A field that the item did not fill, such as the
    /// search box of the page, is free.
    /// </summary>
    public bool Overwrites(Step step, ScreenState on)
    {
        if (step is not (Step.Type or Step.Pick or Step.Check or Step.Write)) return false;
        lock (gate)
        {
            if (kept >= KeepsAfter || item is not { State: State.Held or State.Idle } it || !Same(it.On, on)) return false;
            var n = step switch { Step.Type t => t.N, Step.Pick p => p.N, Step.Check c => c.N, _ => null };
            var at = n is { } number ? on.Find(number) : on.Controls.FirstOrDefault(c => c.Focused);
            if (at?.Role == "textarea") return false;
            // Also with the same value: the next person may have the same day, and a form that is emptied a moment later takes it away again.
            if (it.State == State.Held && at is not null) return it.Puts.Any(p => p.Kind != Kind.Row && p.Label.Length > 0 && p.Role == at.Role && p.Label == at.Label);
            // Text at a cursor that nobody can see may go anywhere.
            if (at is null) return it.State == State.Held && Ended(it.End);
            var to = step switch { Step.Type t => t.Text, Step.Pick p => p.Option, Step.Check c => c.On ? "on" : "off", Step.Write w => w.Text, _ => "" };
            return to.Length > 0 && it.Puts.Any(p => p.Role == at.Role && p.Label == at.Label && p.Value.Length > 0 && Fold(p.Value) != Fold(to)
                && (p.Kind == Kind.Box ? at.On == (p.Value == "on") : at.Value is { } still && Shows(still, p.Value)));
        }
    }

    // ---- small things ----------------------------------------------------------------------------------------------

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

    private static string Shown(IEnumerable<Put> puts) => string.Join(", ", puts.Select(p => p.Shown));

    private static Progress Most(Progress a, Progress b) => a > b ? a : b;

    /// <summary>One window and one address. What a page calls itself changes with every new message.</summary>
    private static bool Same(ScreenState a, ScreenState b) => a.Handle == b.Handle && Address(a) == Address(b);
    private static string Address(ScreenState s) => (s.Url ?? "").Split('#')[0].TrimEnd('/');

    /// <summary>"Present" for the next person is another item when the page is another one. Numbers in a title are left out: "(3) Inbox".</summary>
    private static string Set(IEnumerable<Put> puts, ScreenState on) =>
        Hash(on.Handle + " " + Address(on) + " " + Digits().Replace(on.Title, "") + "\n" + string.Join('\n', puts.Select(p => p.Key).Order(StringComparer.Ordinal)));

    /// <summary>How the screen looks without what stands in its fields.</summary>
    private static int Frame(ScreenState s)
    {
        var h = new HashCode();
        h.Add(s.Handle); h.Add(Address(s));
        foreach (var c in s.Controls) { h.Add(c.Role); h.Add(c.Label); if (!c.IsField) { h.Add(c.Value); h.Add(c.On); } }
        return h.ToHashCode();
    }

    /// <summary>These are only compared, so they are not kept in clear.</summary>
    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)), 0, 12);

    /// <summary>Case, accents and marks make no difference. A text of nothing but marks is taken as it is.</summary>
    private static string Fold(string s) => RiskyWords.Fold(s) is { Length: > 0 } folded ? folded : s.Trim();

    [GeneratedRegex(@"^([A-Z]{1,3})\d{1,7}$")] private static partial Regex Cell();
    [GeneratedRegex(@"\d+")] private static partial Regex Digits();
    // These are held against folded names.
    [GeneratedRegex(@"^(?:save|submit|add|create|send|finish|done|ok|okay|confirm|apply|update|post|publish|register|book|insert|record|enter|complete|order|pay|archive|move|mark|reply|approve|accept|invite|assign|delete|remove|store|speichern|sichern|hinzufugen|senden|absenden|anlegen|enregistrer|envoyer|ajouter|valider|guardar|enviar|anadir|agregar|crear|salvar|adicionar|salva|invia|aggiungi|opslaan|verzenden|toevoegen|spara|lagre|gem|tallenna|zapisz|ulozit|mentes|kaydet|сохранить)\b|^(?:next|continue|weiter|suivant|siguiente|avanti|volgende)(?: (?:step|page|one|item|person|record))?$|\b(?:save|submit|speichern)\b")] private static partial Regex Saves();
    /// <summary>What is sent to somebody or put into a cart is not among them: that ends as it always did.</summary>
    [GeneratedRegex(@"^(?:save|create|record|speichern|sichern|anlegen|enregistrer|guardar|crear|salvar|salva|opslaan|spara)\b|^(?:add|insert|hinzufugen|ajouter|anadir|agregar|aggiungi|toevoegen)$")] private static partial Regex Stores();
    /// <summary>Fields that say what an item is called. A date, an amount or a login does not.</summary>
    [GeneratedRegex(@"\b(?:name|full ?name|title|subject|titel|betreff|nom|titre|objet|nombre|titulo|asunto|nome|titolo|oggetto|naam|onderwerp|namn|navn|nazwa|tytul)\b")] private static partial Regex Naming();
    [GeneratedRegex(@"\b(?:user|login|account|file|domain|host|screen|nick)\b")] private static partial Regex NoName();
    /// <summary>It leads to the next page of the same form.</summary>
    [GeneratedRegex(@"\b(?:next|continue|weiter|suivant|siguiente|avanti|volgende)\b")] private static partial Regex Onward();
    /// <summary>What is in the form is thrown away.</summary>
    [GeneratedRegex(@"^(?:cancel|discard|abort|clear|reset|abbrechen|verwerfen|zurucksetzen|annuler|cancelar|descartar|annulla|annuleren|avbryt|anuluj)(?: (?:all|form|changes|everything|fields|entry))?$")] private static partial Regex Drops();
    /// <summary>It leads away from the form or closes something in front of it. Nothing is saved by that.</summary>
    [GeneratedRegex(@"^(?:back|go back|previous|close|dismiss|undo|not now|no|zuruck|schliessen|retour|fermer|atras|volver|cerrar|voltar|fechar|indietro|chiudi|terug|sluiten)(?: .{0,12})?$")] private static partial Regex Leaves();
    [GeneratedRegex(@"^(?:search|find|filter|look up|suche|suchen|rechercher|recherche|buscar|pesquisar|cerca|zoek|zoeken|sok|sog|haku|szukaj|hledat)\b")] private static partial Regex Finds();
}
