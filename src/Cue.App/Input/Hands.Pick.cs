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

    private StepResult Pick(Step.Pick step, ScreenState seen, CancellationToken ct)
    {
        var control = Named(seen, step.N, step.Label);
        if (control.Role == "password") throw new MissedException("that is a password field. Only the owner types passwords");
        var front = InFront(seen, ct);
        var node = Live(seen, control, front, ct, patient: true);
        if (node.Password) throw new MissedException("that is a password field. Only the owner types passwords");
        if (eyes.Uia.Classic(node) is not 0 and var combo && new ComboWindow(combo) is { Names: { } names } classic) return Classic(classic, names, step.Option, control, node, ct);
        if (control.Role == "textarea") throw new MissedException($"{Quote(control)} takes text and has no list. Use type");
        // The field of a page asks for text and then offers something. One of a Windows program has its list behind an arrow.
        if (control.IsField && !(node.Type == Kind.ComboBox && !node.Web)) return Suggested(step.Option, node, control, front, ct);
        if (node.Type != Kind.ComboBox && !node.Expands) throw new MissedException($"{Quote(control)} is no drop-down. Click it, then look");

        if (Shows(node) is var shown && OptionNames.Same(shown, step.Option)) return StepResult.Did($"{Quote(control)} is already {Quote(shown)}");
        var list = new OpenList(this, eyes.Uia, node, front, ct);
        try
        {
            list.Remember();
            eyes.BeforeActing();
            list.Open();
            var found = list.Search(step.Option, ListMs, unopened: 400);
            if (found.All.Count == 0 && !list.Expanded && ClickOn(node, front, ct)) found = list.Search(step.Option, ListMs);
            if (found.Hit is null && found.All.Count > 0) found = list.Stored(step.Option, found);
            if (found.All.Count == 0) throw new MissedException(list.Busy ? $"{front.App} is too busy to show the list of {Quote(control)}. Try once more" : $"no list came up at {Quote(control)}. Click it, then look");
            var entry = Meant(found, step.Option, control, "");
            return Take(list, entry, step.Option, node, control, front, ct);
        }
        finally { list.Close(); }
    }

    /// <summary>The entry that was found, or a miss that tells the names that are there.</summary>
    private static Node Meant(Found found, string wanted, Control control, string but)
    {
        var names = OptionNames.List([.. found.All.Where(e => e.Enabled).Select(OpenList.Name)], wanted);
        if (found.Hit is not { } entry) throw new MissedException((found.Several ? $"more than one entry of {Quote(control)} fits {Quote(wanted)}" : $"{Quote(wanted)} is not in {Quote(control)}") + but, names);
        return entry.Enabled ? entry : throw new MissedException($"{Quote(wanted)} is greyed out in {Quote(control)}" + but, names);
    }

    private StepResult Take(OpenList list, Node entry, string wanted, Node node, Control control, AppWindow front, CancellationToken ct)
    {
        var name = OpenList.Name(entry);
        var before = (Value: Shows(node), node.Name);
        // The quick way fires the page's own events and needs no pointer. Some lists listen to the mouse only and stay as they are.
        if (Use(entry, ct) && Taken()) return Chose();
        if (!list.Has(entry))
        {
            list.Open();
            entry = list.Search(wanted, ListMs).Hit ?? entry;
        }
        if (ClickEntry(entry, front, ct) && Taken()) return Chose();
        // A closed list of the browser itself goes to the entry whose name is typed. "Ch" was seen to choose "Choose...", so what it shows has to be the name.
        if (node is { Web: true, Type: Kind.ComboBox } && list.Own)
        {
            list.Close();
            try { ((IUIAutomationElement)node.Element!).SetFocus(); } catch (Exception e) when (Uia.Known(e)) { }
            Pause(60, ct);
            if (StillThere(front) && eyes.Uia.Focus() is { } focus && eyes.Uia.Same(focus.Element, node.Element))
            {
                Sender.Characters(name);
                for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < TakenMs; Pause(30, ct)) if (OptionNames.Same(Shows(eyes.Uia.Again(node) ?? node), name)) return Chose();
            }
        }
        var left = Shows(eyes.Uia.Again(node) ?? node);
        throw new MissedException($"{Quote(control)} did not take {Quote(name)}{(left.Length > 0 ? $" and shows {Quote(left)}" : "")}");

        bool Taken()
        {
            for (var clock = Stopwatch.StartNew(); ; Pause(25, ct))
            {
                // Gone: the choice brought another page or view.
                if (eyes.Uia.Again(node) is not { } now) return true;
                var shows = Shows(now);
                if (shows.Length > 0 && (OptionNames.Same(shows, name) || shows != before.Value)) return true;
                if (now.Name != before.Name && OptionNames.Within(now.Name, name)) return true;
                // A menu, or a control that tells nothing: that the list went away has to do.
                if (shows.Length == 0 && !list.Expanded && !list.Has(entry)) return true;
                if (clock.ElapsedMilliseconds > TakenMs) return false;
            }
        }

        StepResult Chose()
        {
            var shows = Shows(eyes.Uia.Again(node) ?? node);
            var other = shows.Length > 0 && !OptionNames.Same(shows, name) && !OptionNames.Within(shows, name) ? $", and it shows {Quote(shows)}" : "";
            return StepResult.Did($"chose {Quote(name)} in {Quote(control)}{other}");
        }
    }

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
            if (field.Value.Length > 0 || field.Type != Kind.Edit && node.Value.Length > 0) { Sender.Chord(KeyCodes.Ctrl, 'A'); Pause(25, ct); }
            eyes.BeforeActing();
            Enter(wanted, field, front, PasteFrom, ct);
            var found = list.Search(wanted, ListMs);
            if (found.All.Count == 0) return StepResult.Did($"typed {Quote(wanted)} into {Quote(control)}; no suggestions came up");
            var entry = Meant(found, wanted, control, ". The text is typed, but nothing is chosen");
            var name = OpenList.Name(entry);
            if (Use(entry, ct) && Taken() || list.Has(entry) && ClickEntry(entry, front, ct) && Taken() || OptionNames.Same((eyes.Uia.Again(field) ?? field).Value, name)) return StepResult.Did($"chose {Quote(name)} in {Quote(control)}");
            throw new MissedException($"{Quote(control)} did not take the suggestion {Quote(name)}. Look, then click it");

            bool Taken()
            {
                for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < TakenMs; Pause(25, ct)) if (!list.Has(entry)) return true;
                return false;
            }
        }
        finally { list.Close(); }
    }

    /// <summary>What a drop-down shows now. A button that opens a list says it in its name, if at all.</summary>
    private string Shows(Node node) => node.Type != Kind.ComboBox ? "" : node.Value.Length > 0 ? node.Value : eyes.Uia.Chosen(node);

    /// <summary>A real click on an entry, scrolled into view first.</summary>
    private bool ClickEntry(Node entry, AppWindow front, CancellationToken ct)
    {
        var now = IntoView(entry, ct) ?? eyes.Uia.Again(entry);
        if (now is null) return false;
        if (OnOpenList(now, front) is { } at) { ClickAt(at.X, at.Y, ClickKind.Single, front, ct); return true; }
        return ClickOn(now, front, ct);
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
    private StepResult Classic(ComboWindow combo, List<string> names, string wanted, Control control, Node node, CancellationToken ct)
    {
        var fit = OptionNames.Find(names, wanted);
        Log.Info("hands", $"a drop-down of Windows with {names.Count} entries, {(fit.At >= 0 ? "found" : fit.Several ? "several" : "none")}");
        if (fit.At < 0) throw new MissedException(fit.Several ? $"more than one entry of {Quote(control)} fits {Quote(wanted)}" : $"{Quote(wanted)} is not in {Quote(control)}", OptionNames.List(names, wanted));
        var name = names[fit.At];
        if (combo.Current == fit.At) return StepResult.Did($"{Quote(control)} is already {Quote(name)}");
        ct.ThrowIfCancellationRequested();
        eyes.BeforeActing();
        // Programs check a control when the keyboard leaves it.
        try { ((IUIAutomationElement)node.Element!).SetFocus(); } catch (Exception e) when (Uia.Known(e)) { }
        try { combo.Choose(fit.At); } finally { combo.Close(); }
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < TakenMs; Pause(20, ct)) if (combo.Current == fit.At) return StepResult.Did($"chose {Quote(name)} in {Quote(control)}");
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

        public static string Name(Node entry) => Choose.Label(entry, "listitem");

        private IUIAutomationExpandCollapsePattern? Pattern => Uia.Pattern<IUIAutomationExpandCollapsePattern>(node.Element, UIA_PatternIds.UIA_ExpandCollapsePatternId);
        public bool Expanded { get { try { return Pattern?.CurrentExpandCollapseState == ExpandCollapseState.ExpandCollapseState_Expanded; } catch (Exception e) when (Uia.Known(e)) { return false; } } }

        /// <summary>What is there before. One that is open already is closed first, or its own entries would count as others.</summary>
        public void Remember()
        {
            if (Expanded) { Close(); Pause(80, ct); }
            before = root is null ? null : uia.EntryIds(root);
            popups = front.Popups();
        }

        public void Open()
        {
            if (Expanded) return;
            // It fires real mouse events on a page, also for lists that listen to only one of them.
            try { if (Pattern is { } p) { p.Expand(); return; } } catch (Exception e) when (Uia.Known(e)) { if (Uia.TimedOut(e)) return; }
            hands.ClickOn(node, front, ct);
        }

        /// <summary>Whatever happens, also when the owner said stop: this waits for nothing long.</summary>
        public void Close()
        {
            if (!Expanded) return;
            // A list that is just closing by itself says no.
            try { Pattern?.Collapse(); } catch (Exception e) when (Uia.Known(e)) { }
            if (uia.Classic(node) is not 0 and var combo) SendMessageTimeoutW(combo, InputNative.CB_SHOWDROPDOWN, 0, 0, SMTO_ABORTIFHUNG, 300, out _);
            for (var n = 0; n < 6; n++) { if (!Expanded) return; Thread.Sleep(15); }
            if (ct.IsCancellationRequested || !StillThere(front)) return;
            if (uia.Focus() is { } focus && uia.Within(focus, node)) try { Sender.Chord(KeyCodes.Escape); } catch (InputRefusedException) { }
        }

        /// <summary>The entry can still be seen.</summary>
        public bool Has(Node entry) => uia.Again(entry) is { Box: { W: > 1, H: > 1 } };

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

        /// <summary>
        /// Looks until the entry is there. An exact name counts at once. Any other only when the list has stopped changing: "Canada East"
        /// may come before "Canada".
        /// </summary>
        /// <param name="unopened">Shorter, for as long as the control does not even say that it is open.</param>
        public Found Search(string wanted, int most, int unopened = int.MaxValue)
        {
            var clock = Stopwatch.StartNew();
            var (last, since, rounds) = ("", 0L, 0);
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                rounds++;
                var all = Entries(wanted);
                var fit = OptionNames.Find([.. all.Select(Name)], wanted);
                // One that is greyed out needs the others, to be named instead.
                if (fit is { Exact: true, At: >= 0 } && all[fit.At].Enabled) return Said(new(all[fit.At], all, false));
                all = Entries();
                var names = all.Select(Name).ToList();
                fit = OptionNames.Find(names, wanted);
                var found = new Found(fit.At < 0 ? null : all[fit.At], all, fit.Several);
                if (fit is { Exact: true, At: >= 0 }) return Said(found);
                var now = string.Join('\n', names);
                if (now != last) (last, since) = (now, clock.ElapsedMilliseconds);
                var still = all.Count > 0 ? clock.ElapsedMilliseconds - since : 0;
                // The browser and Windows programs have the whole list at once. A page may still be fetching it, and a list with next to nothing
                // in it ("Choose...", "Loading") waits for what was chosen before.
                if (found.Hit is not null && still > 200 || Own && all.Count > 2 && still > (node.Web ? 300 : 120)) return Said(found);
                // Opening its first long list can keep a browser busy for longer than one question waits.
                if (clock.ElapsedMilliseconds > (Busy ? most + 1500 : most) || all.Count == 0 && !Busy && clock.ElapsedMilliseconds > unopened && !Expanded) return Said(found);
                Pause(20, ct);
            }

            Found Said(Found found)
            {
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

        if (node.Toggles)
        {
            // A box can have three states, so the first change may not be the one that is wanted.
            for (var n = 0; n < 2; n++)
            {
                var was = node.Toggle;
                try { Uia.Pattern<IUIAutomationTogglePattern>(node.Element, UIA_PatternIds.UIA_TogglePatternId)?.Toggle(); }
                // It asks something, and answers nobody until that is settled.
                catch (Exception e) when (Uia.Known(e)) { if (Uia.TimedOut(e)) return StepResult.Did($"pressed {Quote(control)}, and something came up. Look"); }
                if (Becomes(900, was)) return Set();
                Log.Info("hands", $"a box went from {was} to {node.Toggle}");
                if (node.Toggle == was) break;
            }
            // It did not move at all. Some pages listen to the mouse only.
            if (ClickOn(node, front, ct) && Becomes(900)) return Set();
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
            if (Becomes(TakenMs)) return Set();
            if (node.Type == Kind.Radio && ClickOn(node, front, ct) && Becomes(TakenMs)) return Set();
        }
        throw new MissedException($"{Quote(control)} is still {(step.On ? "off" : "on")}");

        StepResult Set() => StepResult.Did($"{(step.On ? "ticked" : "cleared")} {Quote(control)}");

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
