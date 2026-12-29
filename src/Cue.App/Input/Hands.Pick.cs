using System.Diagnostics;
using System.Text;
using Cue.App.Screen;
using Cue.Core;
using Cue.Core.Language;
using Interop.UIAutomationClient;
using static Cue.App.Screen.ScreenNative;

namespace Cue.App.Input;

/// <summary>
/// Drop-downs, fields with suggestions, and boxes: the hands bring about the state that was asked for and look whether it is there,
/// instead of clicking and hoping. A list is never left open, whatever happens.
/// </summary>
public sealed partial class Hands
{
    /// <summary>How long a list may take to show its entries, and a control to show what was chosen.</summary>
    private const int ListMs = 1200, TakenMs = 400;

    /// <summary>What stands around the control: a choice that brings another page or a question makes the next step one for a new screen.</summary>
    private sealed record Around(nint Front, string Title, List<nint> Popups, object? Dialog);
    private Around Look(AppWindow front) => new(Front(front), Title(front.Hwnd), front.Popups(), eyes.Uia.DialogAround());
    /// <summary>Where the owner is meanwhile says nothing about this window.</summary>
    private static nint Front(AppWindow front) => Behind(front) ? 0 : GetForegroundWindow();
    private bool Moved(Around was, AppWindow front)
    {
        if (Front(front) != was.Front || Title(front.Hwnd) != was.Title || front.Popups().Except(was.Popups).Any()) return true;
        if (was.Front == 0) return false;
        return eyes.Uia.DialogAround() is { } dialog && !eyes.Uia.Same(dialog, was.Dialog);
    }

    private StepResult Pick(Step.Pick step, ScreenState seen, CancellationToken ct)
    {
        var control = Named(seen, step.N, step.Label);
        if (control.Role == "password") throw new MissedException("that is a password field. Only the owner types passwords");
        var front = InFront(seen, ct);
        var node = Live(seen, control, front, ct, patient: true);
        if (node.Password) throw new MissedException("that is a password field. Only the owner types passwords");
        ShowWork(node, front);
        // A field with suggestions is typed into. A list opens and closes without the keyboard.
        using var loan = control.IsField && !(node.Type == Kind.ComboBox && !node.Web) ? Borrow(front, ct) : null;
        try { return Tried(); }
        // Behind the owner's window some lists do not come up. With the front they get a second chance, but not when the name is not in there.
        catch (MissedException e) when (e is { There: null, Moved: false } && Behind(front))
        {
            Log.Info("hands", "a list did not work behind another window");
            using var once = Borrow(front, ct);
            node = eyes.Uia.Again(node) ?? node;
            return Tried();
        }

        StepResult Tried()
        {
            var was = Look(front);
            try
            {
                var result = Pick(step.Option, node, control, front, ct);
                return result with { Moved = result.Moved || Moved(was, front) };
            }
            catch (MissedException e) { e.Moved = Moved(was, front); throw; }
        }
    }

    private StepResult Pick(string wanted, Node node, Control control, AppWindow front, CancellationToken ct)
    {
        if (eyes.Uia.Classic(node) is not 0 and var combo && new ComboWindow(combo) is { Names: { } names } classic) return Classic(classic, names, wanted, control, node, Behind(front), ct);
        if (control.Role == "textarea") throw new MissedException($"{Quote(control)} takes text and has no list. Use type");
        // The field of a page asks for text and then offers something. One of a Windows program has its list behind an arrow.
        if (control.IsField && !(node.Type == Kind.ComboBox && !node.Web)) return Suggested(wanted, node, control, front, ct);
        if (node.Type != Kind.ComboBox && !node.Expands) throw new MissedException($"{Quote(control)} is no drop-down. Click it, then look");

        if (Shows(node) is var shown && OptionNames.Same(shown, wanted)) return StepResult.Did($"{Quote(control)} is already {Quote(shown)}") with { Took = shown };
        var list = new OpenList(this, eyes.Uia, node, front, ct);
        try
        {
            list.Remember();
            eyes.BeforeActing();
            list.Open();
            var found = list.Search(wanted, ListMs, unopened: 400);
            if (found.All.Count == 0 && !list.Expanded && ClickOn(node, front, ct))
            {
                found = list.Search(wanted, ListMs);
                // On a busy PC a long list came up only when it had been clicked as well, and that click closed it again.
                if (found.All.Count == 0 && !list.Expanded && list.Expands) { list.Open(); found = list.Search(wanted, ListMs); }
            }
            if (found.Hit is null && found.All.Count > 0) found = list.Stored(wanted, found);
            if (found.All.Count == 0) throw new MissedException(list.Busy ? $"{front.App} is too busy to show the list of {Quote(control)}. Try once more" : $"no list came up at {Quote(control)}. Click it, then look");
            return Take(list, Meant(found, wanted, control, ""), node, control, front, ct);
        }
        finally { list.Close(); }
    }

    /// <summary>The entry that was found, or a miss that tells the names that are there.</summary>
    private static Node Meant(Found found, string wanted, Control control, string but)
    {
        if (found.Hit is { Enabled: true } entry) return entry;
        var names = OptionNames.List([.. found.All.Where(e => e.Enabled).Select(OpenList.Name)], wanted);
        if (found.All.Count >= Uia.MostEntries) but += $". The list goes on after the {Uia.MostEntries} entries that were read";
        throw new MissedException((found.Hit is not null ? $"{Quote(wanted)} is greyed out in {Quote(control)}" : found.Several ? $"more than one entry of {Quote(control)} is called {Quote(wanted)}, written differently" : $"{Quote(wanted)} is not in {Quote(control)}") + but, names);
    }

    /// <summary>
    /// Chooses the entry and proves it: the control has to show that very name, or the entry has to say that it is chosen. That
    /// something changed is no proof, because lists load and pages move for reasons of their own.
    /// </summary>
    private StepResult Take(OpenList list, Node entry, Node node, Control control, AppWindow front, CancellationToken ct)
    {
        var name = OpenList.Name(entry);
        // An entry of a menu does something, and one that goes on and off is off again after a second press. Both get one press only.
        var acts = entry.Type == Kind.MenuItem || Toggling(entry);
        // The quick way fires the page's own events and needs no pointer. Some lists listen to the mouse only and stay as they are.
        ShowPress(entry, front);
        var used = Use(entry, ct);
        if (used && Took() is { } done) return done;
        if (used && acts) return entry.Type == Kind.MenuItem ? Pressed() : throw new MissedException($"{Quote(name)} in {Quote(control)} was pressed once and does not say that it is chosen. Look");
        // Pressed without an error, and then it went away. A second press could do it twice, so the control has the last word: when that says
        // nothing, the press is all there is to tell.
        if (used && list.Gone(entry)) return eyes.Uia.Again(node) is { } still && Shows(still).Length > 0 ? throw new MissedException(NotTaken()) : Pressed();
        if (used && !list.Has(entry)) throw new MissedException($"{front.App} did not answer after {Quote(name)} in {Quote(control)} was pressed. Look whether it was taken");
        // Here it can still be seen, or it could not be pressed at all.
        if (!list.Has(entry))
        {
            list.Open();
            // The list may be another one by now, so everything about the entry is asked again.
            if (list.Search(name, ListMs).Hit is not { Enabled: true } again || !OptionNames.Same(OpenList.Name(again), name)) throw new MissedException(NotTaken());
            entry = again;
        }
        if (ClickEntry(entry, name, front, ct) && Took() is { } clicked) return clicked;
        // A closed list of the browser itself goes to the entry whose name is typed. "Ch" was seen to choose "Choose...", so what it shows has to be the name.
        if (node is { Web: true, Type: Kind.ComboBox } && list.Own && !acts && !Behind(front))
        {
            list.Close();
            try { ((IUIAutomationElement)node.Element!).SetFocus(); } catch (Exception e) when (Uia.Known(e)) { }
            Pause(60, ct);
            if (StillThere(front) && eyes.Uia.Focus() is { } focus && eyes.Uia.Same(focus.Element, node.Element))
            {
                Characters(front, name);
                for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < TakenMs; Pause(30, ct)) if (eyes.Uia.Again(node) is { } now && OptionNames.Same(Shows(now), name)) return Chose();
            }
        }
        throw new MissedException(NotTaken());

        // Null: not yet, and not in the time it may take.
        StepResult? Took()
        {
            for (var clock = Stopwatch.StartNew(); ; Pause(25, ct))
            {
                var now = eyes.Uia.Again(node, out var gone);
                // The control went with the page it was on. What came is for the next look.
                if (gone) return Pressed();
                if (now is not null)
                {
                    var shows = Shows(now);
                    if (OptionNames.Same(shows, name) || !OptionNames.EndsWith(node.Name, name) && OptionNames.EndsWith(now.Name, name)) return Chose();
                    if (list.Chosen(entry)) return Chose();
                    // It says nothing about what is chosen, here or anywhere. That its list went away is all there is to see.
                    if (shows.Length == 0 && list.Gone(entry)) return Pressed();
                }
                if (clock.ElapsedMilliseconds > TakenMs) return null;
            }
        }

        StepResult Chose() => StepResult.Did($"chose {Quote(name)} in {Quote(control)}") with { Took = name };
        StepResult Pressed() => StepResult.Did($"pressed {Quote(name)} in {Quote(control)}, which does not say what is chosen") with { Took = name, Moved = true };
        string NotTaken()
        {
            var left = eyes.Uia.Again(node) is { } now ? Shows(now) : "";
            return $"{Quote(control)} did not take {Quote(name)}{(left.Length > 0 ? $" and shows {Quote(left)}" : "")}";
        }
    }

    /// <summary>One of several that can be chosen together: a press on it changes its state, whatever that is.</summary>
    private bool Toggling(Node entry) => eyes.Uia.Again(entry) is { } now && (now.Toggles
        || now.Selects && Uia.Pattern<IUIAutomationSelectionItemPattern>(now.Element, UIA_PatternIds.UIA_SelectionItemPatternId) is { } item && Several(item));

    /// <summary>
    /// A text that the page wants chosen from its suggestions: many sites do not take it otherwise. Without suggestions the text stays,
    /// as if it had been typed.
    /// </summary>
    private StepResult Suggested(string wanted, Node node, Control control, AppWindow front, CancellationToken ct)
    {
        var list = new OpenList(this, eyes.Uia, node, front, ct);
        // Some show a first list as soon as the cursor is there, so this comes before the click.
        list.Remember();
        try
        {
            var field = eyes.Uia.Focus() is { } f && eyes.Uia.Same(f.Element, node.Element) ? node : IntoField(node, control, front, ct);
            list.Opened();
            if (field.Value.Length > 0 || field.Type != Kind.Edit && node.Value.Length > 0) SelectAll(field, front, ct);
            eyes.BeforeActing();
            Enter(wanted, field, front, PasteFrom, ct, old: field.Value);
            // The first list is often one of earlier searches, so a name that is not in it gets the whole time.
            var found = list.Search(wanted, ListMs, patient: true);
            if (found.All.Count == 0) return StepResult.Did($"typed {Quote(wanted)} into {Quote(control)}; no suggestions came up") with { Took = wanted };
            var entry = Meant(found, wanted, control, ". The text is typed, but nothing is chosen");
            var name = OpenList.Name(entry);
            var acts = entry.Type == Kind.MenuItem || Toggling(entry);
            ShowPress(entry, front);
            var used = Use(entry, ct);
            if (used && Gone() || !(used && acts) && ClickEntry(entry, name, front, ct) && Gone())
            {
                // Before the field is asked what it holds: sending the list away must not cost it the choice.
                var back = list.ComesBack(250);
                if (back) list.Close();
                var result = OptionNames.Same(eyes.Uia.Again(field)?.Value ?? "", name) ? StepResult.Did($"chose {Quote(name)} in {Quote(control)}") with { Took = name }
                    // Some make a small button of it and empty the field.
                    : StepResult.Did($"pressed {Quote(name)} in {Quote(control)}, and the field does not show it") with { Took = name, Moved = true };
                // It lies over the form and will not go: the next step has to know.
                return back && list.ComesBack(0) ? result with { Moved = true } : result;
            }
            throw new MissedException($"{Quote(control)} did not take the suggestion {Quote(name)}. Look, then click it");

            bool Gone()
            {
                for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < TakenMs; Pause(25, ct)) if (list.Gone(entry) || list.Chosen(entry)) return true;
                return false;
            }
        }
        finally { list.Close(); }
    }

    /// <summary>What a drop-down shows now. A button that opens a list says it in its name, if at all.</summary>
    private string Shows(Node node) => node.Type != Kind.ComboBox ? "" : node.Value.Length > 0 ? node.Value : eyes.Uia.Chosen(node);

    /// <summary>A real click on an entry, scrolled into view first. Lists use their rows again, so what it is called there is looked at right before the click.</summary>
    private bool ClickEntry(Node entry, string name, AppWindow front, CancellationToken ct)
    {
        var now = IntoView(entry, ct) ?? eyes.Uia.Again(entry);
        if (now is null) return false;
        var at = OnOpenList(now, front) ?? (Clickable(now, front, ct, out _) is { } place ? (place.X, place.Y) : null);
        if (at is not { } spot || eyes.Uia.Again(now) is not { } last || last.Box != now.Box || !OptionNames.Same(OpenList.Name(last), name)) return false;
        ClickAt(spot.X, spot.Y, ClickKind.Single, front, ct);
        return true;
    }

    private bool ClickOn(Node node, AppWindow front, CancellationToken ct)
    {
        if (Clickable(node, front, ct, out _) is not { } at) return false;
        ClickAt(at.X, at.Y, ClickKind.Single, front, ct);
        return true;
    }

    // ---- the drop-down of Windows' own kind ------------------------------------------------------------------------

    /// <summary>
    /// Old programs and Windows Forms: the control knows its entries without being opened, and takes a choice as a message. Through UI
    /// Automation its list only marked the entry, stayed open, and the program heard nothing.
    /// </summary>
    private StepResult Classic(ComboWindow combo, List<string> names, string wanted, Control control, Node node, bool behind, CancellationToken ct)
    {
        var fit = OptionNames.Find(names, wanted);
        Log.Info("hands", $"a drop-down of Windows with {names.Count} entries, {(fit.At >= 0 ? "found" : fit.Several ? "several" : "none")}");
        if (fit.At < 0) throw new MissedException(fit.Several ? $"more than one entry of {Quote(control)} is called {Quote(wanted)}, written differently" : $"{Quote(wanted)} is not in {Quote(control)}", OptionNames.List(names, wanted));
        var name = names[fit.At];
        if (combo.Current == fit.At) return StepResult.Did($"{Quote(control)} is already {Quote(name)}") with { Took = name };
        ct.ThrowIfCancellationRequested();
        eyes.BeforeActing();
        // Programs check a control when the keyboard leaves it. Behind the owner's window it would bring this one forward.
        if (!behind) try { ((IUIAutomationElement)node.Element!).SetFocus(); } catch (Exception e) when (Uia.Known(e)) { }
        try { combo.Choose(fit.At); } finally { combo.Close(); }
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < TakenMs; Pause(20, ct)) if (combo.Current == fit.At) return StepResult.Did($"chose {Quote(name)} in {Quote(control)}") with { Took = name };
        throw new MissedException($"{Quote(control)} did not take {Quote(name)}{(combo.Current is >= 0 and var at && at < names.Count ? $" and shows {Quote(names[at])}" : "")}");
    }

    /// <summary>A window of the class ComboBox in any program. Every question has a limit, so a hung program holds nothing up for long.</summary>
    private sealed class ComboWindow
    {
        private readonly nint hwnd;
        /// <summary>All entries in their order. Null: it does not say, or has none.</summary>
        public List<string>? Names { get; }

        public ComboWindow(nint hwnd)
        {
            this.hwnd = hwnd;
            var style = (long)InputNative.GetWindowLongPtr(hwnd, InputNative.GWL_STYLE);
            if ((style & InputNative.CBS_OWNERDRAW) != 0 && (style & InputNative.CBS_HASSTRINGS) == 0) return;
            if (Ask(InputNative.CB_GETCOUNT) is not (> 0 and var count)) return;
            var names = new List<string>();
            var clock = Stopwatch.StartNew();
            for (var i = 0; i < count; i++)
            {
                // Half a list would say that an entry is not there.
                if (clock.ElapsedMilliseconds > 900 || Ask(InputNative.CB_GETLBTEXTLEN, i) is not (>= 0 and < 4000 and var length)) return;
                var text = new StringBuilder((int)length + 2);
                if (InputNative.SendMessageTimeoutW(hwnd, InputNative.CB_GETLBTEXT, i, text, SMTO_ABORTIFHUNG, 300, out _) == 0) return;
                names.Add(text.ToString());
            }
            Names = names;
        }

        public int Current => (int)(Ask(InputNative.CB_GETCURSEL) ?? -1);

        /// <summary>The control does not tell its program of a choice that came as a message, so that is said as well, as it would after a click.</summary>
        public void Choose(int at)
        {
            Close();
            Ask(InputNative.CB_SETCURSEL, at);
            var (parent, id) = (InputNative.GetParent(hwnd), InputNative.GetDlgCtrlID(hwnd) & 0xFFFF);
            // What the program does then may bring up a question and not come back before that is answered.
            foreach (var what in (int[])[InputNative.CBN_SELENDOK, InputNative.CBN_SELCHANGE]) SendMessageTimeoutW(parent, InputNative.WM_COMMAND, id | what << 16, hwnd, SMTO_ABORTIFHUNG, 500, out _);
        }

        public void Close() { if (Ask(InputNative.CB_GETDROPPEDSTATE) is not (null or 0)) Ask(InputNative.CB_SHOWDROPDOWN); }

        private nint? Ask(uint what, nint which = 0) => SendMessageTimeoutW(hwnd, what, which, 0, SMTO_ABORTIFHUNG, 300, out var answer) == 0 ? null : answer;
    }

    // ---- every other list ------------------------------------------------------------------------------------------

    /// <summary>All: the entries that are there. Several: more than one fits the name.</summary>
    private sealed record Found(Node? Hit, List<Node> All, bool Several);

    /// <summary>The list that belongs to one control, open or not. Lists of the browser and of Windows programs hang below their control, those a page draws itself stand anywhere.</summary>
    private sealed class OpenList(Hands hands, Uia uia, Node node, AppWindow front, CancellationToken ct)
    {
        private readonly object? root = uia.Root(front.Hwnd);
        /// <summary>The entries that were there before the list was opened: other lists, and menus that are always there.</summary>
        private HashSet<string>? before;
        private List<nint> popups = [];

        /// <summary>The entries hang below the control itself.</summary>
        public bool Own { get; private set; }

        /// <summary>All of it: a name that was cut could stand for two entries.</summary>
        public static string Name(Node entry) => Choose.Label(entry, "listitem", 4_000);

        private IUIAutomationExpandCollapsePattern? Pattern => Uia.Pattern<IUIAutomationExpandCollapsePattern>(node.Element, UIA_PatternIds.UIA_ExpandCollapsePatternId);
        public bool Expanded { get { try { return Pattern?.CurrentExpandCollapseState == ExpandCollapseState.ExpandCollapseState_Expanded; } catch (Exception e) when (Uia.Known(e)) { return false; } } }

        /// <summary>It can be told to open. Asked twice it stays open, unlike with a click.</summary>
        public bool Expands => Pattern is not null;

        /// <summary>What is there before. One that is open already is closed first, or its own entries would count as others.</summary>
        public void Remember()
        {
            if (Expanded) { Close(); Pause(80, ct); }
            before = root is null ? null : uia.EntryIds(root);
            popups = front.Popups();
        }

        /// <summary>The hands have done something that brings the list up, so they send it away again, whatever the control says about itself.</summary>
        public void Opened() => opened = true;
        private bool opened;
        /// <summary>An entry that was seen last. While it can be seen the list is open.</summary>
        private Node? shown;

        public void Open()
        {
            if (Expanded) return;
            opened = true;
            // It fires real mouse events on a page, also for lists that listen to only one of them.
            try { if (Pattern is { } p) { p.Expand(); return; } } catch (Exception e) when (Uia.Known(e)) { if (Uia.TimedOut(e)) return; }
            hands.ClickOn(node, front, ct);
        }

        /// <summary>Whatever happens, also when the owner said stop: this waits for nothing long.</summary>
        public void Close()
        {
            if (!opened && !Expanded) return;
            // A list that is just closing by itself says no.
            if (Expanded) try { Pattern?.Collapse(); } catch (Exception e) when (Uia.Known(e)) { }
            if (uia.Classic(node) is not 0 and var combo) SendMessageTimeoutW(combo, InputNative.CB_SHOWDROPDOWN, 0, 0, SMTO_ABORTIFHUNG, 300, out _);
            for (var n = 0; n < 6; n++) { if (!Still()) return; Thread.Sleep(15); }
            // Escape empties a search box, and there the next look shows the list anyway.
            if (ct.IsCancellationRequested || !StillThere(front) || node.Aria == "searchbox") return;
            // It goes to the control and nowhere else: a dialog around it would close.
            if (uia.Focus() is not { } focus || !uia.Within(focus, node))
            {
                try { ((IUIAutomationElement)node.Element!).SetFocus(); } catch (Exception e) when (Uia.Known(e)) { return; }
                if (uia.Focus() is not { } now || !uia.Within(now, node) || !Still()) return;
            }
            // Once: a second Escape would go to whatever is around the control.
            opened = false;
            try { Chord(front, KeyCodes.Escape); } catch (Exception e) when (e is InputRefusedException or MissedException) { }
            Log.Info("hands", "a list was sent away with Escape");
        }

        /// <summary>
        /// The list is open. A control that says so is believed, and one that keeps its entries itself has them whether it is open or not.
        /// Otherwise what counts is whether an entry can still be seen.
        /// </summary>
        private bool Still() => Expanded || !Own && shown is { } entry && Has(entry);

        /// <summary>
        /// A page asks its server at every few letters, and an answer that comes after the choice draws the list once more: 23 ms after it
        /// was seen. These are other entries than the one that was pressed, so all are asked for.
        /// </summary>
        public bool ComesBack(int ms)
        {
            for (var clock = Stopwatch.StartNew(); ; Pause(30, ct))
            {
                if (Entries().FirstOrDefault(e => e.Box is { W: > 1, H: > 1 }) is { } entry)
                {
                    shown = entry;
                    Log.Info("hands", $"the list is there again after {clock.ElapsedMilliseconds} ms");
                    return true;
                }
                if (clock.ElapsedMilliseconds >= ms) return false;
            }
        }

        /// <summary>The entry can still be seen.</summary>
        public bool Has(Node entry) => uia.Again(entry) is { Box: { W: > 1, H: > 1 } };

        /// <summary>The entry cannot be seen any more. An app that does not answer in time has not said so.</summary>
        public bool Gone(Node entry) => uia.Again(entry, out var gone) is { } now ? now.Box is { W: <= 1 } or { H: <= 1 } || Own && !Expanded : gone || Entries().Count == 0 && !Busy;

        /// <summary>The entry says of itself that it is the chosen one.</summary>
        public bool Chosen(Node entry) => uia.Again(entry) is { Selects: true, Selected: true };

        /// <summary>The program did not answer the last time it was asked for its entries. That is no empty list.</summary>
        public bool Busy { get; private set; }

        private List<Node> Entries(string? name = null)
        {
            Busy = false;
            List<(Node Node, string Id)> In(object part, bool web, bool popup) { if (uia.Entries(part, web, popup, name) is { } found) return found; Busy = true; return []; }
            var all = In(node.Element!, node.Web, false);
            Own = all.Count > 0;
            if (!Own && name is null)
            {
                foreach (var part in uia.Controlled(node)) all.AddRange(In(part, node.Web, false));
                // The browser's own list is drawn in a window as well, so a window only counts when the control has no entries itself.
                if (all.Count == 0) foreach (var popup in front.Popups()) if (!popups.Contains(popup) && uia.Root(popup) is { } window) all.AddRange(In(window, node.Web, true));
                if (all.Count == 0 && before is not null && root is not null) all.AddRange(In(root, node.Web, false).Where(e => !before.Contains(e.Id)));
            }
            // A menu is no list of a drop-down. The one of the window itself was seen to come up here.
            return [.. all.DistinctBy(e => e.Id).Select(e => e.Node).Where(e => Name(e).Length > 0 && (node.Type != Kind.ComboBox || e.Type != Kind.MenuItem))];
        }

        /// <summary>Looks until an entry of just this name is there.</summary>
        /// <param name="unopened">Shorter, for as long as the control does not even say that it is open.</param>
        /// <param name="patient">The list may be a first one that others follow: it gets the whole time.</param>
        public Found Search(string wanted, int most, int unopened = int.MaxValue, bool patient = false)
        {
            var clock = Stopwatch.StartNew();
            var (last, since, rounds) = ("", 0L, 0);
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                rounds++;
                var all = Entries(wanted);
                // One that is greyed out needs the others, to be named instead.
                if (OptionNames.Find([.. all.Select(Name)], wanted) is { At: >= 0 and var quick } && all[quick].Enabled) return Said(new(all[quick], all, false));
                all = Entries();
                shown = all.FirstOrDefault(e => e.Box is { W: > 1, H: > 1 }) ?? shown;
                var names = all.Select(Name).ToList();
                var fit = OptionNames.Find(names, wanted);
                var found = new Found(fit.At < 0 ? null : all[fit.At], all, fit.Several);
                if (found.Hit is not null) return Said(found);
                var now = string.Join('\n', names);
                if (now != last) (last, since) = (now, clock.ElapsedMilliseconds);
                var still = all.Count > 0 ? clock.ElapsedMilliseconds - since : 0;
                // The browser and Windows programs have the whole list at once. A page may still be fetching it, and a list with next to nothing
                // in it ("Choose...", "Loading") waits for what was chosen before.
                if (!patient && Own && all.Count > 2 && still > (node.Web ? 300 : 120)) return Said(found);
                // Opening its first long list can keep a browser busy for longer than one question waits.
                if (clock.ElapsedMilliseconds > (Busy ? most + 1500 : most) || !patient && all.Count == 0 && !Busy && clock.ElapsedMilliseconds > unopened && !Expanded) return Said(found);
                Pause(20, ct);
            }

            Found Said(Found found)
            {
                shown = found.Hit ?? shown;
                Log.Info("hands", $"list: {(Expanded ? "open" : "not open")}, {found.All.Count} entries{(Own ? " of its own" : "")}, {(found.Hit is not null ? "found" : "not found")}{(Busy ? ", busy" : "")}, {rounds} looks, {clock.ElapsedMilliseconds} ms");
                return found;
            }
        }

        /// <summary>A long list of a WPF program only has the entries that show. The rest is asked for by name, then all their names.</summary>
        public Found Stored(string wanted, Found found)
        {
            if (node.Web) return found;
            // It tells capitals apart.
            var title = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(wanted.ToLowerInvariant());
            foreach (var name in new[] { wanted, title, wanted.ToLowerInvariant(), wanted.ToUpperInvariant() }.Distinct())
                if (uia.Stored(node, name) is { } exact) return found with { Hit = exact };
            var clock = Stopwatch.StartNew();
            var names = uia.AllStored(node, 1000, () => ct.IsCancellationRequested || clock.ElapsedMilliseconds > 700);
            Log.Info("hands", $"{names.Count} names of a long list in {clock.ElapsedMilliseconds} ms");
            ct.ThrowIfCancellationRequested();
            if (names.Count <= found.All.Count) return found;
            var fit = OptionNames.Find(names, wanted);
            // The others only serve to be named.
            return new(fit.At < 0 ? null : uia.Stored(node, names[fit.At]), [.. names.Select(n => new Node { Type = Kind.ListItem, Name = n })], fit.Several);
        }
    }

    // ---- boxes -----------------------------------------------------------------------------------------------------

    /// <summary>Sets a box, a switch, a radio button or an entry of a list. The list Claude saw may be old, so what counts is the state now.</summary>
    private StepResult Check(Step.Check step, ScreenState seen, CancellationToken ct)
    {
        var control = Named(seen, step.N, step.Label);
        var front = InFront(seen, ct);
        var node = Live(seen, control, front, ct, patient: true);
        var entry = !node.Toggles && node.Selects && node.Type is Kind.Radio or Kind.ListItem or Kind.DataItem or Kind.TreeItem;
        if (!node.Toggles && !entry) throw new MissedException($"{Quote(control)} is no box or switch, so it cannot be {(step.On ? "ticked" : "cleared")}. Click it instead");
        if (Is(node) == step.On) return StepResult.Did($"{Quote(control)} is already {(step.On ? "on" : "off")}");
        if (node.Type == Kind.Radio && !node.Toggles && !step.On) throw new MissedException($"{Quote(control)} goes off when another one of its group is chosen. Check that one");
        eyes.BeforeActing();
        ct.ThrowIfCancellationRequested();
        ShowPress(node, front);
        var around = Look(front);
        try
        {
            var result = Set(step, control, node, front, ct);
            return result with { Moved = result.Moved || Moved(around, front) };
        }
        catch (MissedException e) { e.Moved = Moved(around, front); throw; }
    }

    private StepResult Set(Step.Check step, Control control, Node node, AppWindow front, CancellationToken ct)
    {
        if (node.Toggles)
        {
            var pressed = false;
            // A box can have three states, so the first change may not be the one that is wanted.
            for (var n = 0; n < 2; n++)
            {
                var was = node.Toggle;
                try { if (Uia.Pattern<IUIAutomationTogglePattern>(node.Element, UIA_PatternIds.UIA_TogglePatternId) is { } toggle) { toggle.Toggle(); pressed = true; } }
                // It asks something, and answers nobody until that is settled.
                catch (Exception e) when (Uia.Known(e)) { if (Uia.TimedOut(e)) return StepResult.Did($"pressed {Quote(control)}, and something came up. Look") with { Moved = true }; }
                if (!pressed) break;
                if (Becomes(900, was)) return Done();
                Log.Info("hands", $"a box went from {was} to {node.Toggle}");
                // One that waits for its server would be off again after a second press, and nobody would know.
                if (node.Toggle == was) throw new MissedException($"{Quote(control)} was pressed and has not changed yet. Look, and do not press it again before you have seen it");
            }
            if (!pressed && ClickOn(node, front, ct) && Becomes(900)) return Done();
        }
        else
        {
            if (Uia.Pattern<IUIAutomationSelectionItemPattern>(node.Element, UIA_PatternIds.UIA_SelectionItemPatternId) is { } item)
                try
                {
                    if (!step.On) item.RemoveFromSelection();
                    // Choosing it alone would drop the others that are chosen.
                    else if (node.Type != Kind.Radio && Several(item)) item.AddToSelection();
                    else item.Select();
                }
                catch (Exception e) when (Uia.Known(e)) { }
            if (Becomes(TakenMs)) return Done();
            if (node.Type == Kind.Radio && ClickOn(node, front, ct) && Becomes(TakenMs)) return Done();
        }
        throw new MissedException($"{Quote(control)} is still {(step.On ? "off" : "on")}");

        StepResult Done() => StepResult.Did($"{(step.On ? "ticked" : "cleared")} {Quote(control)}");

        bool Becomes(int ms, int was = 2)
        {
            for (var clock = Stopwatch.StartNew(); ; Pause(25, ct))
            {
                // Some pages build the box anew when it changes.
                if ((eyes.Uia.Again(node) ?? eyes.Uia.Find(front.Hwnd, node)) is { } now) { node = now; if (Is(now) == step.On) return true; }
                // The third state is on the way to the wanted one, and does not change by itself.
                if (node.Toggles && was != 2 && node.Toggle == 2) return false;
                if (clock.ElapsedMilliseconds > ms) return false;
            }
        }
    }

    private static bool? Is(Node node) => node.Toggles ? node.Toggle switch { 0 => false, 1 => true, _ => null } : node.Selected;

    private static bool Several(IUIAutomationSelectionItemPattern item)
    {
        try { return Uia.Pattern<IUIAutomationSelectionPattern>(item.CurrentSelectionContainer, UIA_PatternIds.UIA_SelectionPatternId)?.CurrentCanSelectMultiple is 1; }
        catch (Exception e) when (Uia.Known(e)) { return false; }
    }
}
