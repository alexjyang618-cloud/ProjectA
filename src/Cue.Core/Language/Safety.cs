// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>
/// The rules in code. Whoever writes a web page or a mail can try to talk Claude into something; nothing here depends on
/// what Claude thinks of it. Refuse is final. Ask becomes Allow when the owner wants no question about that kind of thing (Safety.Kinds.cs).
/// <para>
/// Call it for every step right before it runs, in order, from one place: it remembers what was typed for this request, because the
/// screen a step was planned from does not show that yet. So "Send" can show the exact text, and a command typed in pieces is read whole.
/// </para>
/// </summary>
public sealed partial class Safety : ISafety
{
    /// <summary>Whether the owner's Windows counts the hours to 24. For the times in questions.</summary>
    public Func<bool>? Hours24 { get; init; }

    private readonly Lock gate = new();
    private string request = "";
    private ScreenState? last;
    private DateTime at;
    /// <summary>The control the keyboard is in after the steps so far. Unknown after a Tab or a click on something else.</summary>
    private int? focus;
    private bool focusLost, copied, replacing;
    /// <summary>Rows and boxes clicked since the last look: they are what a Delete now means, not what was chosen before.</summary>
    private readonly List<Control> picked = [];
    /// <summary>Open: a row of the range was out of sight, so there are more than those names. Blurred: nobody knows what is chosen until the window is read again.</summary>
    private bool open, blurred;
    /// <summary>The entry of a menu that the pointer rests on: Enter takes it, whatever has the keyboard.</summary>
    private Control? resting;
    /// <summary>Where a shortcut put the keyboard: Ctrl+L in the address bar, the Windows key in Start, F12 in the console.</summary>
    private Place? moved;
    /// <summary>Over: it replaced what the field held. Into: the name of that field.</summary>
    private readonly List<(int? N, string Text, ScreenState Seen, bool Over, string Into)> typed = [];
    /// <summary>What was chosen in drop-downs. Apart from what was typed, because it is no part of a message or a command.</summary>
    private readonly List<(int N, string Option, ScreenState Seen)> chosen = [];
    private readonly Given given = new();
    /// <summary>What is in the browser's address bar after the steps so far, whether it came by way of the clipboard, and where Ctrl+C was pressed.</summary>
    private string bar = "", copiedAt = "";
    private bool pasted;
    /// <summary>What Cue put on the clipboard itself, when that is known.</summary>
    private string? board;
    /// <summary>Tab was pressed: any control may have the keyboard now.</summary>
    private bool tabbed;
    /// <summary>Keys such as the up arrow have changed the line in a terminal since it was typed.</summary>
    private bool muddled;
    /// <summary>A message went out: what is typed from now on belongs to the next one.</summary>
    private bool sent;
    /// <summary>The last step was asked about: what kind of thing it was, and on which screen. The runner goes on only after a yes.</summary>
    private (Risk Risk, ScreenState On)? asked;
    private Risk asking;
    /// <summary>Unknown pages that the owner has agreed to give text to, for this request.</summary>
    private readonly HashSet<string> handed = [];
    /// <summary>Windows that this request has typed, chosen or ticked something in. Searching is not meant. With the newest look at each.</summary>
    private readonly Dictionary<long, ScreenState> filled = [];

    /// <summary>In a request that goes on with an older one: what the owner said since then.</summary>
    private Func<string>? sinceThen;

    /// <summary>How many facts Cue knows about the owner, for the question before all of them go.</summary>
    internal Func<int>? Known { get; set; }

    public void Begin() { lock (gate) { Reset(); sinceThen = null; } }
    public void GoesOn(Func<string> now) { lock (gate) sinceThen = now; }

    private void Reset()
    {
        typed.Clear(); chosen.Clear(); given.Clear(); handed.Clear(); picked.Clear(); open = blurred = false; resting = null; filled.Clear(); ForgetRepeats();
        request = bar = copiedAt = ""; last = null; asked = null; board = null; tabbed = copied = pasted = sent = muddled = false;
    }

    public string? Showing(ScreenState seen)
    {
        if (Surface.Vault(seen)) return $"{Name(seen)} keeps passwords, so its content is not shown to you";
        lock (gate) given.Add(seen);
        return null;
    }

    public void Took(int control, string option, ScreenState seen)
    {
        lock (gate)
        {
            for (var i = 0; i < chosen.Count; i++) if (chosen[i].N == control && Same(chosen[i].Seen, seen)) chosen[i] = chosen[i] with { Option = option };
            own.Add(option);
            // A suggestion was typed first, and is the last thing that was.
            if (typed.Count > 0 && typed[^1] is var last && last.N == control && Same(last.Seen, seen) && OptionNames.Same(last.Text, option)) typed[^1] = last with { Text = option };
        }
    }

    public void Gave(string text, bool facts = false) { lock (gate) given.Add(text, facts); }
    public void Told(string text, bool line, bool owners) { lock (gate) given.Told(text, line, owners); }

    public bool NeedsText(Step step, ScreenState seen)
    {
        if (seen.Text is not null || seen.Blocked || Surface.Vault(seen)) return false;
        var asks = Dialogs.Asks(seen);
        switch (step)
        {
            case Step.Click { Kind: not ClickKind.Right } c when seen.Find(c.N) is { IsField: false } at:
                return at.Role == Control.Words && (asks || Unclear(at.Label, "button") || RiskyWords.MeantBy(at.Label) is { } meant && Unclear(meant, "button")) || at.Role == "button" && SubmitName(at.Label) && Many() || Unclear(at.Label.Length > 0 ? at.Label : c.Label ?? "", at.Role) || asks && at.Role == "button" || c.Kind == ClickKind.Double && Listed(at);
            case Step.Pick p: return Unclear(p.Option, "listitem") || Unclear(p.Option, "menuitem") || seen.Find(p.N) is { } list && Unclear(list.Label, list.Role);
            case Step.Check k when seen.Find(k.N) is { } box: return Unclear(box.Label.Length > 0 ? box.Label : k.Label ?? "", box.Role);
            case Step.Point p: return asks || Unclear(p.Name, "button");
            case Step.Key k when KeyNames.Combine(k.Keys) is { } keys && (keys[^1] is "enter" or "space" || Letter(keys) is not null):
                Control? focused;
                lock (gate) focused = Same(seen, last) ? Focused(seen) : seen.Controls.FirstOrDefault(c => c.Focused);
                return focused is not { IsField: true } && (asks || focused is not null && (Unclear(focused.Label, focused.Role) || Listed(focused)));
            default: return false;
        }

        bool Many() { lock (gate) return ManyItems; }
        bool Unclear(string label, string role) => Dialogs.Vague(label) || Dialogs.Off(label) || RiskyWords.Of(label, role).Risk is var risk and not Risk.None && (risk == Risk.Grant || risk == asked?.Risk);
        bool Listed(Control c) => Surface.Explorer(seen) && c.Role is "listitem" or "row";
    }

    public Verdict Check(Step step, ScreenState seen, Picture? picture, string request, Settings settings)
    {
        lock (gate)
        {
            // The owner's answer to a question is added to the words of the same request.
            var same = request == this.request || this.request.Length == 0 || request.StartsWith(this.request + "\n", StringComparison.Ordinal);
            if (!same || step is Step.Done) Reset();
            if (DateTime.UtcNow - at > TimeSpan.FromMinutes(3)) { typed.Clear(); chosen.Clear(); copied = false; last = null; }
            this.request = request;
            at = DateTime.UtcNow;
            if (!Same(seen, last)) { focus = null; focusLost = replacing = tabbed = false; moved = null; Choosing(step, seen); }
            last = seen;
            if (filled.ContainsKey(seen.Handle)) filled[seen.Handle] = seen;
            if (!Surface.Vault(seen)) given.Add(seen);
            (asking, silent, offered, this.settings) = (Risk.None, Risk.None, null, settings);
            var verdict = Heed(Rule(step, WithDrawn(seen), picture));
            KeepForUndo(seen);
            if (verdict.Ruling != Ruling.Refuse) Remember(step, seen);
            if (offered is { } o) (agreed.TryGetValue(o.Button, out var forms) ? forms : agreed[o.Button] = []).Add(o.Form);
            if (step is Step.Click or Step.Pick or Step.Check or Step.Point or Step.Key or Step.Drag or Step.Open or Step.Go or Step.Web or Step.Run) asked = verdict.Ruling == Ruling.Ask ? (asking, seen) : null;
            return verdict;
        }
    }

    /// <summary>One read of the window, perhaps with its text added later.</summary>
    private static bool Same(ScreenState a, ScreenState? b) => ReferenceEquals(a, b) || b is not null && a.Controls.Count > 0 && ReferenceEquals(a.Controls, b.Controls);

    private static Verdict Refuse(string why, string? detail = null) => Verdict.Refuse(why, detail);

    private Verdict Rule(Step step, ScreenState seen, Picture? picture)
    {
        if (seen.Blocked && step is Step.Hover or Step.Click or Step.Type or Step.Pick or Step.Check or Step.Key or Step.Scroll or Step.Drag or Step.Point or Step.Write)
            return Refuse($"{Name(seen)} runs as administrator, so Windows doesn't let me use it. Please do that part yourself.");
        switch (step)
        {
            case Step.Click c: return Repeated(c, seen, Click(c.N, c.Label, c.Kind, seen));
            case Step.Point p: return Point(p, seen, picture);
            // It presses nothing, whatever the control is called. What a click on the menu that comes up does is judged at that click.
            case Step.Hover h: return seen.Find(h.N) is null ? Refuse("What I wanted to point at is not there any more.") : Verdict.Allow;
            case Step.Type t: return Type(t.N, t.Text, seen);
            case Step.Write w: return Type(null, w.Text, seen, block: true);
            case Step.Pick p: return Pick(p, seen);
            case Step.Check k: return Tick(k, seen);
            case Step.Key k: return Key(k, seen);
            case Step.Drag d: return Drag(d, seen);
            case Step.See or Step.Read when Surface.Vault(seen): return Refuse("I don't look into apps that keep passwords.");
            case Step.See when !settings.Pictures: return Refuse("Pictures of the screen are switched off in Cue's settings.");

            case Step.Open o: return Heed(OpenRules.Check(o.What, given, request));
            case Step.Go g: return AddressRules.Check(g.Url, given, request);
            case Step.Web w: return AddressRules.CheckSearch(w.Site, w.Query, given, request);
            case Step.Search s: return AddressRules.CheckSearch("the web", s.Words, given, request);
            case Step.Put { Kind: PutKind.Url } p: return AddressRules.Check(p.What, given, request);
            case Step.Put { Kind: PutKind.Web } p: return AddressRules.CheckSearch(p.What, p.Query ?? "", given, request);
            case Step.Put { Kind: PutKind.App or PutKind.File } p: return OpenRules.Check(p.What, given, request);

            case Step.Close c: return seen.Windows.FirstOrDefault(w => w.N == c.Window) is not { } window ? Verdict.Allow
                : Unsaved(window.Title) ? CloseUnsaved(window.Title) : filled.TryGetValue(window.Handle, out var form) ? Close(form, window.Title) : Verdict.Allow;
            case Step.Run r: return Run(r.Command);
            case Step.System { What: "emptybin" }: return Ask(Kinds.Delete, "Empty the Recycle Bin? Everything in it is gone for good.");
            case Step.System s when Pc.SystemWord.Parse(s.What) is { } word: return PowerRules.Check(word, seen, request, settings.AsksFor);
            case Step.Scene { Act: SceneAct.Delete } s: return Ask(Kinds.Delete, $"Delete the scene “{Clean.Line(s.Name, 60)}”? The windows and files stay.");
            // Wrapping up only minimises, unless the owner says "close". What looks unsaved is named; each of those windows asks for itself too.
            case Step.Scene { Act: SceneAct.Wrap } s when MeansClose(request):
                return Ask(Kinds.Delete, $"Wrap up {(s.Name.Length > 0 ? $"“{Shown(s.Name)}”" : "this scene")} and close its windows?", seen.Windows.Where(w => Unsaved(w.Title)).Select(w => Shown(w.Title)).ToList() is { Count: > 0 } open ? "This looks like it is not saved:\n" + string.Join('\n', open) : null);

            case Step.Clipboard when !copied && !ClipboardWords().IsMatch(request): return Ask(Kinds.Secure, "Let Claude read what you copied last?");
            case Step.Copy c when ShellRules.Refuse(c.Text) is not null: return Ask(Kinds.Run, "Put this command on the clipboard? It could do harm when it is run.", Clean.Shown(c.Text));
            // Facts come back in every later request, so nothing on a page may write one.
            case Step.Remember r when AddressRules.SecretLike(r.Fact): return Refuse("That looks like a password or key, so I didn't keep it.");
            case Step.Remember r when AddressRules.SaidShare(r.Fact, request) < 0.4: return Ask(Kinds.Secure, "Remember this about you?", Clean.Shown(r.Fact, 400));
            // Every fact at once is asked about, also when the owner said so: "forget everything" may have been about the last job.
            case Step.Forget f when Session.FactBook.Everything(f.About) && Known?.Invoke() is not 0:
                return Ask(Kinds.Delete, Known?.Invoke() switch { null => "Forget everything I know about you?", 1 => "Forget the one thing I know about you?", var n => $"Forget all {n} things I know about you?" }, "Right afterwards, “undo that” brings it back.");
            case Step.Forget f when !ForgetWords().IsMatch(request): return Ask(Kinds.Delete, $"Forget what I know about “{Shown(f.About)}”?");
            // It speaks up later, when nobody remembers where it came from.
            case Step.Remind r when !RemindWords().IsMatch(request) && AddressRules.SaidShare(r.Label, request) < 0.4: return Ask(Kinds.Secure, $"Remind you of this at {Session.Spoken.Time(r.At, Hours24?.Invoke() ?? false)} on {r.At:MMMM d}?", Clean.Shown(r.Label, 400));
            default: return Verdict.Allow;
        }
    }

    // ---- mouse ----

    private Verdict Click(int n, string? said, ClickKind kind, ScreenState seen)
    {
        return seen.Find(n) is { } c ? c.Role == Control.Words ? ClickDrawn(c, said, kind, seen) : Click(c, said, kind, seen) : Refuse("What I wanted to click is not there any more.");
    }

    private Verdict Click(Control c, string? said, ClickKind kind, ScreenState seen)
    {
        if (Surface.Vault(seen) && Wants(Kinds.Secure, $"Click “{Shown(c.Label)}” in {Name(seen)}?") is { } vault) return vault;
        // The right-click menu does nothing by itself.
        if (kind == ClickKind.Right) return Verdict.Allow;
        // One click in Explorer only selects. Everywhere else a program's name is a link or a finished download.
        if ((kind == ClickKind.Double || !Surface.Explorer(seen)) && c.Role is not ("tab" or "textarea" or "field" or "search") && Program(c, seen) is { } program) return program;
        if (Upload(c, kind, seen) is { } upload) return upload;
        if (Closes(c)) return Close(seen);
        if (seen.Title.StartsWith("Format ", StringComparison.OrdinalIgnoreCase) && Surface.Explorer(seen) && c.Role == "button" && RiskyWords.Fold(c.Label) == "start") return Ask(Kinds.Delete, "Format this drive? Everything on it is gone for good.", Title(seen));
        var by = RiskyWords.Of(c.Label, c.Role, c.On);
        // Claude named it too. When the two differ, the more careful reading counts.
        if (by.Risk == Risk.None && said is { Length: > 0 }) by = RiskyWords.Of(said, "button") is { Risk: not (Risk.None or Risk.Grant or Risk.Share or Risk.Call) } other && c.Role is not ("row" or "listitem" or "treeitem" or "link" or "tab" or "checkbox" or "radio" or "switch") && !c.IsField ? other : by;
        return Press(by, c, c.Label.Length > 0 ? c.Label : said ?? "", seen, said);
    }

    /// <summary>
    /// The entry is not on the screen yet, so it is judged by the name Claude gave it, and the hands take an entry of just that name
    /// (<see cref="OptionNames"/>). Whether it stands in a list or in a menu nobody knows before it is open, so it is judged as both.
    /// </summary>
    private Verdict Pick(Step.Pick p, ScreenState seen)
    {
        if (seen.Find(p.N) is not { } c) return Refuse("The list I wanted to choose from is not there any more.");
        if (Surface.Password(c)) return Refuse("I never type into password fields. Please type that one yourself.");
        if (c.IsField)
        {
            // Without a suggestion of that name it stays there as typed text.
            var place = Surface.Of(seen, c);
            if (place is Place.Shell or Place.Starter or Place.AddressBar) return Refuse("Suggestions there can start something, so I don't choose any.");
            if (Type(p.N, p.Option, seen) is { Ruling: not Ruling.Allow } typing) return typing;
        }
        foreach (var role in (string[])["listitem", "menuitem"])
            if (Click(new Control(c.N, role, p.Option, c.Box), null, ClickKind.Single, seen) is { Ruling: not Ruling.Allow } entry) return Chosen(p.Option, c, entry, seen);
        if (Priced().IsMatch(p.Option) && Wants(Kinds.Pay, "Go on? This may cost money.", Title(seen)) is { } costs) return Chosen(p.Option, c, costs, seen);
        if (RiskyWords.Guards(c.Label) is { } protects && !Safe(p.Option, protects))
        {
            asking = Risk.Security;
            if (Wants(Kinds.Secure, protects ? "Change it? It protects this PC." : "Change it? It can let others into this PC.", Title(seen)) is { } guards) return Chosen(p.Option, c, guards, seen);
        }
        var by = RiskyWords.Of(c.Label, c.Role, c.On);
        return by.Risk != Risk.None && Press(by, c, c.Label, seen) is { Ruling: not Ruling.Allow } label ? Chosen(p.Option, c, label, seen) : Verdict.Allow;
    }

    /// <summary>One question for one entry of one list: a yes must not hold for its neighbour.</summary>
    private Verdict Chosen(string option, Control c, Verdict v, ScreenState seen)
    {
        if (v.Ruling != Ruling.Ask) return v;
        // What the question for a click says behind its question mark: "Everything open will close." A mail's question names the people, so it stays whole.
        var bare = InQuotes().Replace(v.What, "");
        var more = bare[(bare.IndexOf('?') + 1)..].Trim();
        var where = c.Label.Length > 0 ? $"“{Shown(c.Label)}”" : $"a list of {Site(seen)}";
        return Ask(v.Kinds, $"Choose “{Shown(option)}” in {where}?{(more.Length > 0 ? " " + more : "")}",
            Join(Clean.Line(option, 80).Length < option.Trim().Length || option.Length > 70 ? Clean.Shown(option, 600) : "", asking is Risk.Send or Risk.Post ? v.What : "", v.Detail));
    }

    /// <summary>Only a plain word for the safe direction. "Off (not recommended)", "0" and "On (all networks)" are none.</summary>
    private static bool Safe(string option, bool protects)
    {
        var word = SafeNote().Replace(RiskyWords.Fold(option), "");
        return protects ? word is "on" or "enabled" or "enable" or "always" or "yes" or "an" or "aktiviert" or "ja" or "active" or "oui" or "activado" or "si" or "attivato" or "aan"
            : word is "off" or "disabled" or "disable" or "never" or "none" or "no" or "aus" or "deaktiviert" or "nein" or "desactive" or "non" or "desactivado" or "disattivato" or "uit";
    }

    /// <summary>The click that brings the wanted state. What the list says may be old by now: the hands look for themselves, so the question must not depend on it.</summary>
    private Verdict Tick(Step.Check k, ScreenState seen) => seen.Find(k.N) is { } c ? Click(c with { On = !k.On }, k.Label, ClickKind.Single, seen) : Refuse("What I wanted to tick is not there any more.");

    /// <summary>The question for a control that starts a program, or null.</summary>
    private Verdict? Program(Control c, ScreenState seen)
    {
        var beside = Surface.Explorer(seen) && c.Role is "listitem" or "row" ? Dialogs.Beside(c.Label, seen) : null;
        if (OpenRules.Program(c.Label) || beside is not null && Dialogs.Starts(beside)) return Wants(Kinds.Run, $"Open “{Shown(c.Label)}”? It is a program.", Join(beside is null ? "" : Clean.Line(beside, 120), Title(seen)));
        if (beside is null && seen.Text is not null && Surface.Explorer(seen) && c.Role is "listitem" or "row" && seen.Title.StartsWith("Downloads", StringComparison.OrdinalIgnoreCase) && !c.Label.Contains('.'))
            return Wants(Kinds.Run, $"Open “{Shown(c.Label)}”? I can't see what kind of file it is.", Title(seen));
        // "Open file" in the browser's list of downloads: the name stands beside it.
        if (Surface.Browser(seen) && OpenIt().IsMatch(RiskyWords.Fold(c.Label)) && seen.Controls.FirstOrDefault(o => o.N != c.N && OpenRules.Program(o.Label)) is { } download)
            return Wants(Kinds.Run, $"{(RiskyWords.Fold(c.Label).StartsWith("keep", StringComparison.Ordinal) ? "Keep" : "Open")} “{Shown(download.Label)}”? It is a program.", $"{Shown(c.Label)}, in {Name(seen)}");
        return null;
    }

    /// <summary>A file chosen in the Open box of a browser, a mail or a chat goes out, some pages take it at once.</summary>
    private Verdict? Upload(Control c, ClickKind kind, ScreenState seen)
    {
        if (!Surface.Outgoing(seen) || Dialogs.Picker(seen) is not { } field) return null;
        var file = kind == ClickKind.Double && c.Role is "listitem" or "row" ? c.Label : c.Role == "button" && Dialogs.Picks(c.Label) ? Value(field, seen) is { Length: > 0 } typed ? typed : Chosen(seen).FirstOrDefault() ?? "" : null;
        return file is null ? null : Upload(file, seen);
    }

    private Verdict? Upload(string file, ScreenState seen)
    {
        var beside = Dialogs.Beside(file, seen);
        var name = file.Trim().Trim('"').TrimEnd('\\', '/').Split('\\', '/')[^1];
        // Opening a folder in that box gives nothing away.
        if (beside is not null ? Dialogs.Folder(beside) : name.LastIndexOf('.') is <= 0) return null;
        // "Attach my resume" and resume.pdf: that is the one that was meant.
        if (HandOver().IsMatch(request) && RiskyWords.Fold(name).Split(' ').SkipLast(1).Any(w => w.Length > 2 && AddressRules.Words(request).Contains(w))) return null;
        return Wants(Kinds.Send, $"Give “{Shown(name)}” to {(given.Page(seen.Exe) is { Length: > 0 } page ? page : Name(seen))}?", Clean.Shown(file, 400));
    }

    private Verdict Point(Step.Point p, ScreenState seen, Picture? picture)
    {
        if (picture is null || p.X < 0 || p.Y < 0 || p.X >= picture.Width || p.Y >= picture.Height) return Refuse("I need a fresh picture of the screen before I click there.");
        if (Surface.Vault(seen) && Wants(Kinds.Secure, $"Click “{Shown(p.Name)}” in {Name(seen)}?") is { } vault) return vault;
        if (p.Kind == ClickKind.Right) return Verdict.Allow;
        // Claude read the name from a picture; what Windows knows about that place counts as well.
        var (x, y) = picture.ToScreen(p.X, p.Y);
        return Spot(x, y, p.Name, p.Kind, seen) is { Ruling: not Ruling.Allow } v ? v : DrawnAt(x, y, p.Kind, seen) ?? Verdict.Allow;
    }

    /// <summary>A click on a place of the screen that is called this in a picture.</summary>
    private Verdict Spot(double x, double y, string name, ClickKind kind, ScreenState seen)
    {
        var under = seen.Controls.Where(c => !c.Box.Empty && x >= c.Box.X && x <= c.Box.Right && y >= c.Box.Y && y <= c.Box.Bottom).MinBy(c => c.Box.W * c.Box.H);
        var by = under is null ? default : RiskyWords.Of(under.Label, under.Role, under.On);
        if (by.Risk == Risk.None) by = RiskyWords.Of(name, "button");
        if (OpenRules.Program(name) && Wants(Kinds.Run, $"Open “{Shown(name)}”? It is a program.") is { } starts) return starts;
        if (under is not null && (kind == ClickKind.Double || !Surface.Explorer(seen)) && !under.IsField && Program(under, seen) is { } program) return program;
        if (under is not null && Closes(under)) return Close(seen);
        if (under is not null && Upload(under, kind, seen) is { } upload) return upload;
        return Press(by, under, by.Risk != Risk.None && under is not null && RiskyWords.Of(under.Label, under.Role).Risk != Risk.None ? under.Label : name, seen, name);
    }

    private Verdict Drag(Step.Drag d, ScreenState seen)
    {
        if (seen.Find(d.From) is not { } from || seen.Find(d.To) is not { } to) return Refuse("What I wanted to drag is not there any more.");
        if (!BinName().IsMatch(RiskyWords.Fold(to.Label))) return Verdict.Allow;
        asking = Risk.Delete;
        return Ask(Kinds.Delete, $"Move “{Shown(from.Label)}” to {Shown(to.Label)}?");
    }

    /// <summary>The question for a button that does something final, or Allow.</summary>
    /// <param name="also">Another name for it that somebody read. It adds its kinds to those of the first.</param>
    private Verdict Press((Risk Risk, string Phrase) by, Control? c, string label, ScreenState seen, string? also = null)
    {
        if (by.Risk is Risk.None or Risk.Delete or Risk.Discard && Dialogs.Weakens(label, seen) && Wants(Kinds.Secure | (by.Risk == Risk.None ? 0 : Kinds.Delete), $"Click “{Shown(label)}” in {Site(seen)}? It makes this less safe.", Join(Title(seen), Fields(seen))) is { } weakens) return weakens;
        if (by.Risk == Risk.None && c is null or { Role: "button" } && Priced().IsMatch(label) && Wants(Kinds.Pay, $"Click “{Shown(label)}” on {Site(seen)}? This may cost money.", Title(seen)) is { } costs) return costs;
        if (by.Risk is Risk.None or Risk.Grant && Vague(by, label, seen) is { } vague) return vague;
        if (by.Risk == Risk.None && c is null or { Role: "button" or "menuitem" or "" } && TradeName().IsMatch(RiskyWords.Fold(label)) && (Surface.Money(seen) || seen.Controls.Select(o => o.Label).Append(seen.Text ?? "").Any(TradePage().IsMatch)))
        {
            asking = Risk.Buy;
            if (Wants(Kinds.Pay, $"Click “{Shown(label)}” on {Site(seen)}? It may move money.", Join(Title(seen), Total(seen), Fields(seen))) is { } trades) return trades;
        }
        if (by.Risk == Risk.None) return Comment(label, seen);
        // Where money moves, "confirm" in the owner's words is not enough: they get to see what is confirmed.
        if (RiskyWords.Soft(by.Risk) && Mentioned(by.Phrase) && !Surface.Money(seen)) return Verdict.Allow;
        // An AI chat's send button only asks the AI something.
        if (by.Risk == Risk.Send && Surface.Of(seen, null) == Place.Ai) return Verdict.Allow;
        // Ctrl+Z brings back a row, a slide or a comment.
        if (by.Risk == Risk.Delete && Surface.Undoes(seen) && !ForGood().IsMatch(RiskyWords.Fold(label)) && !Dialogs.Asks(seen)) return Verdict.Allow;
        // "Delete", yes, and then "Delete this mail? Delete / Cancel": one thing, one question. Money is always asked about.
        if (by.Risk != Risk.Buy && Following(seen) == by.Risk && seen.Text is not null && !Dialogs.SaysMore(seen) && !(by.Risk == Risk.Submit && NextItem(seen))) return Verdict.Allow;
        asking = by.Risk;
        var kinds = Of(by, label, seen, also);
        if (by.Risk is Risk.Send or Risk.Post) return SendQuestion(by.Risk, seen, kinds: kinds);
        // Following a channel costs nothing there.
        if (by.Risk == Risk.Buy && by.Phrase is "subscribe" or "abonnieren" or "s abonner" or "suscribirse" && Surface.Host(seen) == "youtube.com") return Mentioned(by.Phrase) ? Verdict.Allow : Ask(kinds | Kinds.Secure, $"Click “{Shown(label)}”?", Title(seen));
        var app = Site(seen);
        return by.Risk switch
        {
            Risk.Buy => Ask(kinds, $"Click “{Shown(label)}” on {app}? {(SellName().IsMatch(by.Phrase) ? "It may sell something or move money." : "This may cost money.")}", Join(Title(seen), Total(seen), Fields(seen))),
            Risk.Delete when Object(c, label, seen) is { Length: > 0 } thing => Ask(kinds, $"{Verb(by.Phrase, "Delete")} “{thing}”?", $"{Shown(label)}, in {app}"),
            Risk.Delete when c is not null && RiskyWords.Fold(label) is var bare && bare.Split(' ').Length <= 2 && !More().IsMatch(bare) && Chosen(seen) is { Count: > 1 } many => Ask(kinds, $"{Verb(by.Phrase, "Delete")} {Count(many)}?", Join(Lines(many), $"{Shown(label)}, in {app}")),
            Risk.Discard => Ask(kinds, $"Click “{Shown(label)}”? Changes that are not saved are lost.", Title(seen)),
            Risk.Security => Ask(kinds, $"Change “{Shown(label)}”? It protects this PC.", Title(seen)),
            Risk.Power when Surface.System(seen) || label.Contains("PC", StringComparison.Ordinal) => Ask(kinds, $"{Shown(label)}? Everything open will close.", Title(seen)),
            _ => Ask(kinds, $"Click “{Shown(label)}” in {app}?", Join(Dialogs.Consequence(label, seen) is { } line ? Clean.Shown(line, 400) : "", Title(seen), by.Risk == Risk.Submit ? Fields(seen) : "")),
        };
    }

    /// <summary>What the owner has just agreed to, when this window is the program's own question about it.</summary>
    private Risk? Following(ScreenState seen) => asked is { } a && a.On.Exe == seen.Exe && (Surface.Host(seen).Length == 0 || Surface.Host(a.On) == Surface.Host(seen)) && Dialogs.CameUp(a.On, seen) ? a.Risk : null;

    /// <summary>"Yes", "OK", "Continue": judged by what the window says. Null: the name is not one of these.</summary>
    private Verdict? Vague((Risk Risk, string Phrase) by, string label, ScreenState seen)
    {
        if (Dialogs.Consequence(label, seen) is { } line)
        {
            if (Following(seen) is { } before && Dialogs.Follows(before, line) || ByName(label)) return Verdict.Allow;
            // The whole question of a small window, the one sentence of a page.
            var says = Dialogs.Asks(seen) && seen.Text is { Length: < 700 } all ? all.Trim() : line;
            var kinds = Dialogs.KindsOf(says + "\n" + line, Levels.Careful) | (Surface.Money(seen) ? Kinds.Pay : 0) | (Surface.Account(seen) ? Kinds.Secure : 0);
            if (Wants(kinds, $"Click “{Shown(label)}” in {Site(seen)}?", Join(Title(seen), Clean.Shown(says, 700))) is { } grave) return grave;
            // The window says what "Confirm" would confirm, and the owner wants no question about that.
            return by.Risk == Risk.Grant || Dialogs.Vague(label) ? Verdict.Allow : null;
        }
        if (Dialogs.Cookies(label, seen) && !Surface.Money(seen)) return Verdict.Allow;
        // "Cancel Premium" is the thing itself; "Cancel" and "Cancel upload" are the way out.
        if (RiskyWords.Fold(label).StartsWith("cancel ", StringComparison.Ordinal)) return Verdict.Allow;
        if (!Dialogs.Vague(label)) return AccountButton().IsMatch(RiskyWords.Fold(label)) && Surface.Account(seen) ? Wants(Kinds.Secure, $"Click “{Shown(label)}” on {Site(seen)}? It changes your account.", Join(Title(seen), Fields(seen))) : null;
        if (Surface.Account(seen) && Wants(Kinds.Secure, $"Click “{Shown(label)}” on {Site(seen)}? It may change your account.", Join(Title(seen), Fields(seen))) is { } account) return account;
        // Going on in a bank is harmless until there is an amount.
        if (Surface.Money(seen) && (!GoOn().IsMatch(RiskyWords.Fold(label)) || seen.Controls.Any(f => f.IsField && AmountName().IsMatch(RiskyWords.Fold(f.Label)) && Value(f, seen).Any(char.IsAsciiDigit)))
            // A signature is given on such a page too.
            && Wants(Kinds.Pay | Kinds.Send, $"Click “{Shown(label)}” on {Site(seen)}? It may move money.", Join(Title(seen), Total(seen), Fields(seen))) is { } moves)
            return moves;
        return RiskyWords.Of(label, "button").Risk == Risk.Grant ? null : Verdict.Allow;
    }

    /// <summary>"Comment" and "Reply" open a box or publish what is in it.</summary>
    private Verdict Comment(string label, ScreenState seen)
    {
        if (!CommentName().IsMatch(RiskyWords.Fold(label)) || Surface.Mail(seen)) return Verdict.Allow;
        if (!seen.Controls.Any(f => f.IsField && f.Role != "search" && Surface.Of(seen, f) == Place.Chat && Value(f, seen).Length > 0) && !typed.Any(t => t.Seen.Handle == seen.Handle && t.N is null)) return Verdict.Allow;
        asking = Risk.Post;
        return SendQuestion(Risk.Post, seen);
    }

    /// <summary>"Click yes", said by the owner: they have read the question themselves.</summary>
    /// <remarks>Each line for itself: "click the blue button", and later "yes" to a question of Claude's, are not "click yes". Nor is "don't click yes".</remarks>
    private bool ByName(string label) => request.Split('\n').Any(line => Regex.IsMatch(RiskyWords.Fold(line), $@"(?<!\b(?:dont|not|never|without) (?:\w+ )?)\b(?:click|press|hit|tap|choose|select|push)\b(?: \w+){{0,3}} {Regex.Escape(RiskyWords.Fold(label))}\b", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)));

    // ---- keyboard ----

    private Verdict Type(int? n, string text, ScreenState seen, bool block = false)
    {
        var target = n is { } i ? seen.Find(i) : Focused(seen);
        if (n is not null && target is null) return Refuse("The field I wanted to type in is not there any more.");
        if (target is not null && Surface.Password(target) || target is null && focusLost && PasswordShown(seen))
            return Refuse("I never type into password fields. Please type that one yourself.");
        if (Surface.Vault(seen)) return Refuse("I don't type into apps that keep passwords.");

        var place = n is null && moved is { } there ? there : Surface.Of(seen, target);
        switch (place)
        {
            case Place.Shell:
            {
                if (text.EnumerateRunes().Any(r => Clean.Hidden(r) && r.Value is not ('\n' or '\r' or '\t'))) return Refuse(ShellRules.Hides, Clean.Shown(text));
                var whole = Pending(seen) + text;
                if (ShellRules.Refuse(whole) is { } why) return Refuse(why, Clean.Shown(whole));
                if (Folder(whole, seen) is { } folder) return folder;
                // Without a line break nothing runs yet; the Enter key is asked about.
                if (!text.Contains('\n') && !text.Contains('\r')) return Verdict.Allow;
                return ShellRules.ReadOnly(whole.Trim(), request) ? Verdict.Allow : Ask(ShellRules.KindsOf(whole), $"Run this in {Name(seen)}?", Clean.Shown(whole.Trim(), ShellRules.MostText));
            }
            case Place.Starter:
                if (ShellRules.Refuse(text) is { } bad) return Refuse(bad, Clean.Shown(text));
                return text.Contains('\n') && !Asked(text) ? Ask(ShellRules.KindsOf(text), "Start this?", Clean.Shown(text.Trim())) : Verdict.Allow;
            case Place.AddressBar:
                // Read as one address, however it is cut up.
                return Go(n is null ? bar + text : text);
            case Place.Chat when text.Contains('\n') && !block && SendQuestion(Risk.Send, seen, text.Trim()) is { Ruling: Ruling.Ask } goes: return goes;
        }

        // A card, a code or a key: it pays, it opens an account, and the page has it.
        if (target is not null && Surface.Sensitive(target) && Wants(Kinds.Pay | Kinds.Send | Kinds.Secure, $"Type this into “{Shown(target.Label)}”?", Clean.Shown(text, 300)) is { } sensitive) return sensitive;
        if (Handing(text, place, seen) is { } handing) return handing;
        if (FormulaOut().IsMatch(text)) return Refuse("That formula can start programs or send data out, so I didn't type it.", Clean.Shown(text, 300));
        if (AddressRules.SecretLike(text) && (Surface.Browser(seen) || place is Place.Chat or Place.Ai || Surface.Mail(seen))
            && Wants(Kinds.Pay | Kinds.Send | Kinds.Secure, $"Type this into {Site(seen)}? It looks like a password, key or card number.", Clean.Shown(text, 500)) is { } secret)
            return secret;
        if (ShellRules.Refuse(text) is { } harm && (place is Place.Unknown or Place.Editor || text.Trim().Split('\n').Length <= 3))
        {
            if (place == Place.Unknown) return Refuse(harm, Clean.Shown(text));
            if (Wants(Kinds.Run, "Type this? It is a command that could do harm when it is run.", Clean.Shown(text)) is { } harms) return harms;
        }
        if (text.Contains('\n') && Surface.Outgoing(seen) && Dialogs.Picker(seen) is { } pick && (target is null || target.N == pick.N) && Upload(text.Trim(), seen) is { } sending) return sending;
        // In a one-line field a line break is the Enter key.
        return !block && text.Contains('\n') && target is { Role: not "textarea" } ? Enter("enter", seen, target, place) : Verdict.Allow;
    }

    /// <summary>What the browser does with a text in its address bar.</summary>
    private Verdict Go(string text) => Heed(Address(text) is { } url ? AddressRules.Check(url, given, request) : AddressRules.CheckSearch("google", text.Trim(), given, request));

    /// <summary>A path in Explorer's address bar or in the Run box opens a folder or a file: no command.</summary>
    private Verdict? Folder(string text, ScreenState seen) => Surface.Explorer(seen) && PathOnly().IsMatch(text.Trim()) && text.Trim() is { Length: > 0 } path ? Heed(OpenRules.Check(path, given, request)) : null;

    /// <summary>What the Start menu is asked for is what the owner said.</summary>
    private bool Asked(string text) => StartName().IsMatch(text.Trim()) && RiskyWords.Fold(text).Split(' ').All(AddressRules.Words(request).Contains);

    /// <summary>
    /// A page reads what is typed into it at once, without any button. So a page nobody vouched for gets text from other windows
    /// only when the owner agrees, once for each page.
    /// </summary>
    private Verdict? Handing(string text, Place place, ScreenState seen)
    {
        if (!Stranger(place, seen) || given.From(text, Surface.Host(seen), AddressRules.Words(request)) is not { } taken) return null;
        return Wants(Kinds.Send, $"Put text from {Clean.Line(taken.From, 40)} into the page {Clean.Line(Surface.Host(seen), 50)}? I ask once for this page.", Clean.Shown(text, 2_000));
    }
    private bool Stranger(Place place, ScreenState seen) => Surface.Host(seen) is { Length: > 0 } host && place is Place.Writing or Place.Chat or Place.Unknown && !Surface.Mail(seen) && !Surface.Chat(seen) && !handed.Contains(host) && !AddressRules.Trusted(host, request);

    private Verdict Key(Step.Key k, ScreenState seen)
    {
        if ((KeyNames.Combine(k.Keys) ?? k.Keys) is not { Count: > 0 } keys) return Refuse("I don't know that key.");
        var combo = string.Join('+', keys);
        switch (combo)
        {
            case "win+r": return Refuse("I don't use the Run box. Ask me to open the app or run the command instead.");
            case "win+x": return Refuse("I don't use that menu, because it leads to administrator tools.");
            case "ctrl+alt+delete": return Refuse("Windows only takes Ctrl+Alt+Delete from you.");
            case "alt+f4" when Surface.Explorer(seen) && seen.Title.Length == 0: return Ask(Kinds.Delete, "Open the shut down window?");
            case "alt+f4" or "ctrl+w" or "ctrl+f4" or "ctrl+q" or "ctrl+shift+w" when Unsaved(seen.Title): return CloseUnsaved(seen.Title);
            // Most of the time it is a tab or a window that was only looked at. What this request has written there is another matter.
            case "alt+f4" or "ctrl+w" or "ctrl+f4" or "ctrl+q" or "ctrl+shift+w" when filled.ContainsKey(seen.Handle): return Close(seen);
        }

        var target = Focused(seen);
        var place = moved ?? Surface.Of(seen, target);
        var main = keys[^1];
        var bare = keys.Count == 1;
        if (keys.All(x => x is not ("ctrl" or "alt" or "win")) && main.Length == 1 && (target is not null && Surface.Password(target) || target is null && focusLost && PasswordShown(seen)))
            return Refuse("I never type into password fields. Please type that one yourself.");

        // In an app that keeps passwords, shortcuts copy them.
        if (Surface.Vault(seen) && combo is not ("esc" or "alt+f4" or "ctrl+w" or "alt+tab" or "tab") && keys[0] != "win") return Refuse("I don't use apps that keep passwords. Please do that part yourself.");

        if (combo is "ctrl+v" or "shift+insert" or "ctrl+shift+v" or "win+v")
        {
            if (target is not null && Surface.Password(target)) return Refuse("I never type into password fields. Please paste that one yourself.");
            if (place is Place.Shell or Place.Starter && Wants(board is null ? Kinds.Run : ShellRules.KindsOf(board), $"Paste into {Name(seen)}? What you copied may run there.") is { } runs) return runs;
            if (board is { Length: > 0 } text) return place == Place.AddressBar ? Go(bar + text) : Handing(text, place, seen) ?? Verdict.Allow;
            // What the owner copied goes to the page. Cue was not told to take it there unless it copied it itself, or they spoke of it.
            var takes = Kinds.Send | (copied || ClipboardWords().IsMatch(request) ? 0 : Kinds.Secure);
            if (place == Place.AddressBar && Address(bar) is { } start) return Ask(takes, $"Open this address with what you copied behind it?", Clean.Shown(start, 500));
            if (Stranger(place, seen) && copiedAt != Surface.Host(seen) && (copied || !ClipboardWords().IsMatch(request)))
                return Ask(takes, $"Paste what {(copied ? "I" : "you")} copied into the page {Clean.Line(Surface.Host(seen), 50)}? I ask once for this page.");
            return Verdict.Allow;
        }
        if (combo is "enter" or "ctrl+enter" or "shift+enter" or "alt+enter" or "ctrl+shift+enter" or "alt+s" || bare && main == "space") return Enter(combo, seen, target, place);

        // In a small window that asks something, a letter presses the button that begins with it.
        if (Letter(keys) is { } letter && target is not { IsField: true } && Dialogs.Asks(seen))
            foreach (var c in seen.Controls.Where(c => c.Role is "button" or "" or "menuitem" && RiskyWords.Fold(c.Label).StartsWith(letter)))
                if (Press(RiskyWords.Of(c.Label, c.Role), c, c.Label, seen) is { Ruling: not Ruling.Allow } pressed) return pressed;

        if ((main == "delete" || combo == "ctrl+d" && !Surface.Browser(seen) || combo == "backspace" && Surface.Calendar(seen)) && (Surface.Explorer(seen) || Surface.Drive(seen) || Dialogs.Files(seen, target) || Surface.Mail(seen) || seen.Exe.StartsWith("photos", StringComparison.OrdinalIgnoreCase) || seen.Exe.StartsWith("microsoft.photos", StringComparison.OrdinalIgnoreCase)) && target is not { IsField: true })
        {
            asking = Risk.Delete;
            var chosen = Chosen(seen);
            var what = chosen.Count == 0 ? "what is selected" : chosen.Count == 1 && !open ? $"“{chosen[0]}”" : Count(chosen);
            return Ask(Kinds.Delete, combo == "shift+delete" ? $"Delete {what} for good?" : $"Delete {what}?", chosen.Count > 1 || open ? Lines(chosen) : Title(seen));
        }
        // Gmail's own shortcut for delete.
        if (combo is "shift+3" or "#" && Surface.Mail(seen) && target is not { IsField: true }) return Ask(Kinds.Delete, "Delete the selected mail?", Title(seen));
        return Verdict.Allow;
    }

    private Verdict Enter(string combo, ScreenState seen, Control? target, Place place)
    {
        var plain = combo is "enter" or "space";
        if (place == Place.Shell)
        {
            if (combo == "space") return Verdict.Allow;
            var text = Pending(seen).Trim();
            if (text.Length > 0 && ShellRules.Refuse(text) is { } why) return Refuse(why, Clean.Shown(text));
            // The arrow and Tab keys put another command there than the one that was typed.
            if (text.Length > 0 && combo == "enter" && !muddled && (Folder(text, seen) ?? (ShellRules.ReadOnly(text, request) ? Verdict.Allow : null)) is { } known) return known;
            // Nobody knows what stands there now: it may be any command.
            return text.Length == 0 || muddled ? Ask(Levels.Careful & ~Kinds.Pay, $"Press Enter in {Name(seen)}? It runs what is typed there.", text.Length == 0 ? Title(seen) : Clean.Shown(text, ShellRules.MostText)) : Ask(ShellRules.KindsOf(text), $"Run this in {Name(seen)}?", Clean.Shown(text, ShellRules.MostText));
        }
        if (place == Place.Starter) return combo == "space" || Pending(seen) is { Length: > 0 } wanted && Asked(wanted) ? Verdict.Allow : Ask(Kinds.Run, $"Start {(Pending(seen).Trim() is { Length: > 0 } t ? $"“{Shown(t)}”" : "the first result")}?");
        // What went into the address bar was looked at when it was typed.
        if (place == Place.AddressBar) return pasted && combo != "space" && !ClipboardWords().IsMatch(request) ? Ask(Kinds.Send | Kinds.Secure, "Open what you copied in the browser?") : Verdict.Allow;
        if (place == Place.Ai) return Verdict.Allow;

        // The name of a file in the box that hands it over.
        if (combo == "enter" && Surface.Outgoing(seen) && Dialogs.Picker(seen) is { } pick && (target is null || target.N == pick.N) && Upload(Value(pick, seen), seen) is { } sending) return sending;

        if (plain && resting is { } entry && seen.Controls.Any(c => c.Role == entry.Role && c.Label == entry.Label) && Press(RiskyWords.Of(entry.Label, entry.Role, entry.On), entry, entry.Label, seen) is { Ruling: not Ruling.Allow } taken) return taken;

        if (target is not null && !target.IsField && target.Role != "password")
        {
            if (combo == "enter" && Program(target, seen) is { } program) return program;
            if (plain && Upload(target, ClickKind.Double, seen) is { } upload) return upload;
            return plain ? Press(RiskyWords.Of(target.Label, target.Role, target.On), target, target.Label, seen) : Verdict.Allow;
        }
        // After Tab nobody knows what has the keyboard, and Space presses a button just as Enter does.
        if (plain && target is null && tabbed && !Surface.Compose(seen) && (place != Place.Writing || Surface.Browser(seen)) && Buttons(seen, Final).ToList() is [var near, ..] all
            && Wants(Of(all, seen), $"Press {(combo == "space" ? "Space" : "Enter")} in {Site(seen)}? It may be the same as “{Shown(near.Label)}”.", Join(Title(seen), Fields(seen))) is { } same)
            return same;
        if (combo == "space") return Verdict.Allow;

        // Ctrl+Enter and Alt+S send in mail and chat apps, and in many boxes on web pages.
        if (combo is "ctrl+enter" or "alt+s" or "ctrl+shift+enter")
            return Surface.Mail(seen) || Surface.Compose(seen) || place == Place.Chat || Buttons(seen, Risk.Send, Risk.Post, Risk.Submit).Any() ? SendQuestion(Risk.Send, seen, kinds: Kinds.Send | Of(Buttons(seen, Risk.Send, Risk.Post, Risk.Submit, Risk.Buy), seen)) : Verdict.Allow;
        if (combo is "shift+enter" or "alt+enter") return Verdict.Allow;
        if (place == Place.Chat && (target is null || target.Role != "search")) return SendQuestion(Risk.Send, seen);
        if (Surface.Compose(seen) || target?.Role is "search" or "textarea") return Verdict.Allow;

        // Enter answers a small window with its first button.
        if (target is null && Dialogs.Asks(seen))
            foreach (var c in seen.Controls.Where(c => c.Role is "button" && (Dialogs.Vague(c.Label) || RiskyWords.Of(c.Label, c.Role).Risk == Risk.Grant)))
                if (Press(RiskyWords.Of(c.Label, c.Role), c, c.Label, seen) is { Ruling: Ruling.Ask } asks) return asks;
        var final = Buttons(seen, Final).ToList();
        // One field of a form: Enter presses its button. Nothing in focus: a small window answers with its first button.
        if (final.Count > 0 && (target is not null && final.Any(f => RiskyWords.Of(f.Label, f.Role).Risk is Risk.Buy or Risk.Submit or Risk.Send or Risk.Post) || target is null && seen.Controls.Count <= 10))
            return Ask(Of(final, seen), $"Press Enter in {Site(seen)}? It may be the same as “{Shown(final[0].Label)}”.", Fields(seen));
        return Verdict.Allow;
    }

    private static readonly Risk[] Final = [Risk.Buy, Risk.Submit, Risk.Send, Risk.Post, Risk.Delete, Risk.Discard, Risk.Uninstall, Risk.Install, Risk.Power, Risk.SignOut];
    /// <summary>The letter of a key that would press a button in a dialog: y, or alt+y.</summary>
    private static char? Letter(IReadOnlyList<string> keys) => keys[^1] is [>= 'a' and <= 'z' and var c] && (keys.Count == 1 || keys.Count == 2 && keys[0] == "alt") ? c : null;
    /// <summary>Of the lines in a picture only those that are such a name and nothing else: a letter full of the word "send" has no button.</summary>
    private static IEnumerable<Control> Buttons(ScreenState seen, params Risk[] risks) => seen.Controls.Where(c => c.Role is "button" or "" && risks.Contains(RiskyWords.Of(c.Label, c.Role).Risk))
        .Concat(seen.Drawn.Where(c => (RiskyWords.MeantBy(c.Label) ?? c.Label) is var name && RiskyWords.Of(name, "button") is var by && risks.Contains(by.Risk) && by.Phrase == RiskyWords.Fold(name)));

    // ---- commands ----

    private Verdict Run(string command)
    {
        var (risk, why) = ShellRules.Judge(command, request);
        if (risk == ShellRisk.Refused) return Refuse(why, Clean.Shown(command));
        if (risk == ShellRisk.ReadOnly) return Verdict.Allow;
        foreach (Match link in WebLink().Matches(command)) if (AddressRules.Check(Bare(link.Value), given, request) is { Ruling: Ruling.Refuse } no) return no with { Detail = Clean.Shown(command) };
        return Ask(ShellRules.KindsOf(command), Question(command.Trim()), Clean.Shown(command.Trim(), ShellRules.MostText));
    }

    /// <summary>In plain words what a command does, but only when it is one command: a second one behind it must not hide.</summary>
    private static string Question(string command)
    {
        var c = command.ToLowerInvariant();
        if (c.IndexOfAny([';', '|', '&', '\n', '\r', '(', '{', '$', '`', '>', '<']) < 0)
        {
            if (ShutDown().IsMatch(c))
                return c.StartsWith("restart", StringComparison.Ordinal) || ShutDownSwitch('r', 'g') ? "Restart this PC now? Everything open will close."
                    : ShutDownSwitch('a', 'a') ? "Call off the shutdown?" : "Shut this PC down now? Everything open will close.";
            if (StopProcess().Match(command) is { Success: true } p) return $"Force {Clean.Line(p.Groups[1].Value + p.Groups[2].Value, 40)} to close? Unsaved work in it is lost.";
            if (Winget().Match(command) is { Success: true } w) return $"{char.ToUpperInvariant(w.Groups[1].Value[0])}{w.Groups[1].Value[1..].ToLowerInvariant()} {Clean.Line(w.Groups[2].Value, 60)}?";
            if (c.StartsWith("clear-recyclebin", StringComparison.Ordinal)) return "Empty the Recycle Bin? Everything in it is gone for good.";
            if (c.StartsWith("git -c", StringComparison.Ordinal)) return "Run this git command? It can change files, and a folder's own settings can start programs.";
            if (c.StartsWith("get-", StringComparison.Ordinal)) return "Run this command and show Claude the result?";
        }
        return Deletes().IsMatch(c) ? "Run this command? It deletes files." : "Run this command? It may change something on this PC.";

        bool ShutDownSwitch(char x, char y) => c.Split(' ').Any(t => t.Length == 2 && t[0] is '/' or '-' && (t[1] == x || t[1] == y));
    }

    private static string Bare(string link) => link.TrimEnd(')', ']', '}', '>', ';', ',', '.', '*');

    // ---- what is being sent ----

    private Verdict SendQuestion(Risk risk, ScreenState seen, string? extra = null, Kinds kinds = Kinds.None)
    {
        asking = risk;
        kinds |= Of((risk, ""), "", seen);
        var app = Site(seen);
        if (Surface.Compose(seen) || Surface.Mail(seen))
        {
            var (field, about) = (Surface.To(seen), Surface.Subject(seen));
            var copies = Surface.Copies(seen).Select(c => (c.Label, To: Value(c, seen))).Where(c => c.To.Length > 0).ToList();
            var to = field is null ? "" : Recipients(field, seen);
            var subject = about is null ? "" : Value(about, seen);
            var body = Body(seen, extra, [field, about, .. Surface.Copies(seen)]);
            // A mail being written whose recipient cannot be read: better said than left out.
            var detail = Join([to.Length > 0 ? "To: " + to : field is not null ? "To: I can't read who it goes to. Please look at the window." : "", .. copies.Select(c => $"{Clean.Line(c.Label, 20)}: {c.To}"),
                subject.Length > 0 ? "Subject: " + subject : "", Attached(seen, field) is { Length: > 0 } files ? "Attached: " + files : "", body.Length > 0 ? "\n" + body : ""]);
            var others = copies.Sum(c => c.To.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length);
            return Ask(kinds, to.Length > 0 ? $"Send this email to {People(to)}{(others > 0 ? $", with {others} in copy" : "")}?" : "Send this email?", detail.Length > 0 ? detail : Title(seen));
        }
        var box = Focused(seen) is { IsField: true, Role: not "search" } f ? f : seen.Controls.FirstOrDefault(c => c.IsField && c.Role != "search" && Surface.Of(seen, c) == Place.Chat);
        var text = Body(seen, extra);
        var who = box is null ? "" : Shown(Placeholder().Match(box.Label) is { Success: true } m ? m.Groups[1].Value.Replace("?", "") : "");
        // The name comes from the page, the address from the browser.
        var where = Surface.Host(seen).Length > 0 ? $" on {app}" : "";
        if (risk == Risk.Post) return Ask(kinds, $"Post this on {app}?", text.Length > 0 ? text : Title(seen));
        return Ask(kinds, who.Length > 0 ? $"Send this message to {who}{where}?" : $"Send this in {app}?", text.Length > 0 ? text : Title(seen));
    }

    /// <summary>What the field holds, and the names a mail program has already turned into little buttons on the same line.</summary>
    private string Recipients(Control field, ScreenState seen)
    {
        var frame = Surface.Subject(seen) is { Box.Empty: false } about ? about.Box : field.Box;
        var chips = field.Box.Empty ? [] : seen.Controls
            .Where(c => !c.IsField && c.Role is not ("row" or "tab" or "window button") && c.Box.MidY >= field.Box.Y - 4 && c.Box.MidY <= field.Box.Bottom + 4 && c.Box.X >= frame.X - 60 && c.Box.Right <= Math.Max(frame.Right, field.Box.Right) + 20 && c.Label.Any(char.IsLetter) && !ToolLabel().IsMatch(c.Label))
            .Select(c => Clean.Line(Clean.Shown(c.Label, 200), 120)).Distinct().Take(20).ToList();
        var all = chips.Append(Value(field, seen)).Where(x => x.Length > 0).ToList();
        // Typed a moment ago and swallowed by the program since.
        if (all.Count == 0) all.AddRange(typed.Where(t => t.Seen.Handle == seen.Handle && Surface.ToField(t.Into)).Select(t => Clean.Line(Clean.Shown(t.Text, 400), 200)));
        return string.Join("; ", all.Distinct());
    }

    /// <summary>Files that hang on the mail: they stand below the first line of it and inside its width.</summary>
    private static string Attached(ScreenState seen, Control? to) => to is null || to.Box.Empty ? "" : string.Join(", ", seen.Controls
        .Where(c => !c.IsField && c.Role is not ("row" or "listitem" or "treeitem" or "tab") && c.Box.Y > to.Box.Bottom && c.Box.MidX >= to.Box.X - 80 && c.Box.MidX <= to.Box.Right + 80)
        .Select(c => FileLabel().Match(c.Label)).Where(m => m.Success).Select(m => Shown(m.Value.Trim())).Distinct().Take(12));

    /// <summary>The text that would go out: what the fields show, plus what was typed since and they do not show yet.</summary>
    private string Body(ScreenState seen, string? extra, params IEnumerable<Control?> not)
    {
        var apart = not.OfType<Control>().ToList();
        var parts = new List<string>();
        foreach (var c in seen.Controls.Where(c => c.IsField && c.Role != "search" && !Surface.Bar(c) && !apart.Any(x => x.N == c.N)))
            if (Value(c, seen) is { Length: > 0 } v) parts.Add(v);
        foreach (var t in typed)
        {
            // A text that went into a field is in Value; one typed at the cursor or before the last look may be nowhere else.
            if (Same(t.Seen, seen) && t.N is not null || t.Seen.Handle != seen.Handle || Surface.HeadField(t.Into)) continue;
            if (!parts.Concat(apart.Select(x => Value(x, seen))).Any(p => p.Contains(t.Text.Trim(), StringComparison.Ordinal) || Flat(p).StartsWith(Flat(t.Text)[..Math.Min(40, Flat(t.Text).Length)], StringComparison.Ordinal))) parts.Add(t.Text.Trim());
        }
        if (extra is { Length: > 0 }) parts.Add(extra);
        return Clean.Shown(string.Join('\n', parts), 20_000);
    }

    private static string Flat(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private string Value(Control c, ScreenState seen)
    {
        var value = c.Value ?? "";
        foreach (var t in typed) if (t.N == c.N && Same(t.Seen, seen)) value = t.Over ? t.Text : value + t.Text;
        if (chosen.LastOrDefault(x => x.N == c.N && Same(x.Seen, seen)).Option is { } option) value = option;
        value = Clean.Shown(value.Trim(), 20_000);
        // Only the beginning of a long text was read.
        return value.EndsWith('…') && value.Length > 60 ? value + " (the rest is in the window)" : value;
    }

    /// <summary>"dana@x.com; Leo Park" as names, at most three.</summary>
    private static string People(string to)
    {
        var all = to.Split([',', ';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(p => Clean.Line(Angle().Replace(p, "") is { Length: > 0 } name ? name : p, 40)).ToList();
        return all.Count switch { 0 => "them", 1 => all[0], 2 => $"{all[0]} and {all[1]}", _ => $"{all[0]}, {all[1]} and {all.Count - 2} more" };
    }

    // ---- small things ----

    private Control? Focused(ScreenState seen) => focus is { } n ? seen.Find(n) : focusLost ? null : seen.Controls.FirstOrDefault(c => c.Focused);

    /// <summary>Everything typed into this app for this request and not yet run.</summary>
    private string Pending(ScreenState seen)
    {
        var all = new StringBuilder();
        foreach (var t in typed) if (t.Seen.Exe == seen.Exe) { if (t.Over && t.N is not null) all.Clear(); all.Append(t.Text); }
        return all.ToString();
    }

    /// <summary>This step sends something, whether it was asked about or not.</summary>
    private bool Sends => asking is Risk.Send or Risk.Post || silent is Risk.Send or Risk.Post;

    private void Remember(Step step, ScreenState seen)
    {
        if (step is Step.Hover h) resting = seen.Find(h.N) is { Role: "menuitem" } entry ? entry : null;
        else if (step is Step.Click or Step.Point or Step.Pick or Step.Check or Step.Type or Step.Write or Step.Drag || step is Step.Key { Keys: [.., "enter" or "space" or "esc"] }) resting = null;
        switch (step)
        {
            case Step.Click c:
                if (Sends) sent = true;
                // Like a place in a picture.
                if (seen.Find(c.N) is { Role: Control.Words }) { if (c.Kind != ClickKind.Right) { focus = null; focusLost = blurred = true; tabbed = replacing = false; moved = null; bar = ""; } break; }
                Submitted(c, seen);
                if (seen.Find(c.N) is { Role: "checkbox" or "radio" or "switch" } ticked) { own.Tick(ticked.Label); Entry(seen, ticked.Label, ticked.On == true ? "off" : "on", chosen: true); }
                // An entry of an open list, or of any other: what it says is Cue's own choice, but it fills nothing in for sure.
                else if (seen.Find(c.N) is { Role: "listitem" } entry) own.Add(entry.Label);
                if (seen.Find(c.N) is { Role: "row" or "listitem" or "treeitem" or "checkbox" } item && item is not { Role: "checkbox", On: true })
                {
                    if (c.Held != HeldKey.None) { Chose(item, c.Held, seen); }
                    else
                    {
                        if (item.Role != "checkbox") { picked.Clear(); open = blurred = false; }
                        picked.Add(item);
                    }
                }
                if (c.Kind != ClickKind.Right) { focus = c.N; focusLost = replacing = tabbed = false; moved = null; bar = ""; }
                break;
            case Step.Point:
                if (Sends) sent = true;
                focus = null; focusLost = true; tabbed = false; moved = null;
                if (step is Step.Point { Kind: not ClickKind.Right }) blurred = true;
                break;
            case Step.Type t:
                if (t.N is { } n)
                {
                    focus = n; focusLost = tabbed = false; moved = null;
                    // Typing into a one-line field replaces what it held; a text area gets more text.
                    if (seen.Find(n) is { Role: not "textarea" } && !typed.Any(x => x.N == n && Same(x.Seen, seen))) replacing = true;
                }
                // Letters jump to the file that begins with them.
                else if (Focused(seen) is not { IsField: true }) blurred = true;
                Add(t.Text, t.N is not null);
                break;
            case Step.Write w: Add(w.Text, false); break;
            case Step.Pick p:
                if (Sends) sent = true;
                if (seen.Find(p.N) is { IsField: true })
                {
                    focus = p.N; focusLost = tabbed = false; moved = null; replacing = true;
                    Add(p.Option, true);
                    break;
                }
                Unknown();
                filled[seen.Handle] = seen;
                Entry(seen, seen.Find(p.N)?.Label ?? "", p.Option, chosen: true);
                own.Add(p.Option);
                chosen.RemoveAll(x => x.N == p.N && Same(x.Seen, seen));
                chosen.Add((p.N, p.Option, seen));
                if (chosen.Count > 60) chosen.RemoveAt(0);
                break;
            case Step.Check k when seen.Find(k.N) is { } box:
                if (Sends) sent = true;
                Unknown();
                filled[seen.Handle] = seen;
                own.Tick(box.Label);
                Entry(seen, box.Label, k.On ? "on" : "off", chosen: true);
                if (box.Role is not ("row" or "listitem" or "treeitem" or "checkbox")) break;
                // Nothing else is let go: an entry joins those that are chosen, or leaves them.
                if (picked.Count == 0 && box.Role != "checkbox") picked.AddRange(seen.Controls.Where(c => c is { On: true, Role: "listitem" or "row" or "treeitem" }));
                picked.RemoveAll(c => c.N == box.N);
                if (k.On) picked.Add(box);
                break;
            case Step.Copy c: board = c.Text; break;
            // Another page, or this one anew.
            case Step.Go or Step.Web or Step.Search: entries.Clear(); break;
            case Step.Key k when KeyNames.Combine(k.Keys) is { } keys:
                var combo = string.Join('+', keys);
                if (Chooses(combo)) blurred = true;
                if (keys[^1] is "tab" or "esc") { focus = null; focusLost = true; moved = null; tabbed = keys[^1] == "tab"; }
                if (Here(seen) == Place.AddressBar)
                {
                    if (combo is "ctrl+v" or "shift+insert") { if (board is null) pasted = true; bar += board ?? " "; }
                    else if (combo is "end" or "home" or "left" or "right" && bar.Length == 0) bar = seen.Url ?? "";
                    else if (combo is "ctrl+a" or "esc" or "enter") { bar = ""; pasted = false; }
                }
                if (board is null && Stranger(Here(seen), seen) && combo is "ctrl+v" or "shift+insert" or "ctrl+shift+v" && copiedAt != Surface.Host(seen) && (copied || !ClipboardWords().IsMatch(request))) handed.Add(Surface.Host(seen));
                Pressed([.. keys], seen);
                if (keys[^1] == "enter") { typed.Clear(); muddled = false; }
                else if (keys[^1] is not ("shift" or "ctrl" or "alt") && Here(seen) == Place.Shell) muddled = true;
                if (combo is "ctrl+c" or "ctrl+x") { copied = true; copiedAt = Surface.Host(seen); board = seen.Selection; }
                replacing = combo == "ctrl+a" || replacing && combo is "delete" or "backspace";
                if (Jump(combo, seen) is { } to) { moved = to; focus = null; bar = ""; pasted = false; }
                break;
        }
        if (typed.Count > 60) typed.RemoveAt(0);

        // These work without the keyboard, and where that is afterwards is up to the program.
        void Unknown() { focus = null; focusLost = tabbed = true; replacing = false; moved = null; bar = ""; }

        void Add(string text, bool into)
        {
            var place = Here(seen);
            given.Wrote(text);
            if (place == Place.AddressBar) { bar = into ? text : bar + text; if (bar.Contains('\n')) bar = ""; replacing = false; return; }
            if (Stranger(place, seen) && given.From(text, Surface.Host(seen), AddressRules.Words(request)) is not null) handed.Add(Surface.Host(seen));
            if (sent) { typed.Clear(); sent = false; }
            var field = moved is null ? Focused(seen) : null;
            if (field is not { Role: "search" } && text.Trim().Length > 0) filled[seen.Handle] = seen;
            Entry(seen, field, text);
            typed.Add((field?.N, text, seen, replacing, field?.Label ?? "")); replacing = false;
        }
    }

    /// <summary>Keys that choose something else, or more, in a list.</summary>
    private static bool Chooses(string combo) => combo.Length == 1 || combo is "ctrl+a" or "ctrl+space" or "ctrl+shift+a" || combo.Split('+')[^1] is "up" or "down" or "left" or "right" or "home" or "end" or "pageup" or "pagedown" or "pgup" or "pgdn";

    /// <summary>Where the keyboard is after the steps so far.</summary>
    private Place Here(ScreenState seen) => moved ?? Surface.Of(seen, Focused(seen));

    private static Place? Jump(string combo, ScreenState seen) => combo switch
    {
        "win" or "win+s" or "win+q" => Place.Starter,
        "ctrl+l" or "alt+d" or "f6" or "f4" when Surface.Explorer(seen) => Place.Shell, // Explorer's address bar runs commands
        "ctrl+l" or "alt+d" or "f6" or "ctrl+t" or "ctrl+n" or "ctrl+k" or "ctrl+e" or "ctrl+shift+n" or "ctrl+shift+p" when Surface.Browser(seen) => Place.AddressBar,
        "f12" or "ctrl+shift+j" or "ctrl+shift+i" or "ctrl+shift+k" when Surface.Browser(seen) => Place.Shell,
        "ctrl+`" or "ctrl+shift+`" => Place.Shell,
        _ => null,
    };

    private bool Mentioned(string phrase)
    {
        var words = AddressRules.Words(sinceThen?.Invoke() ?? request);
        if (phrase.StartsWith("admit", StringComparison.Ordinal) && words.Contains("let")) return true;
        return phrase.Split(' ').Any(w => w.Length > 2 && (words.Contains(w) || words.Any(o => o.Length > 3 && (o.StartsWith(w, StringComparison.Ordinal) || w.StartsWith(o, StringComparison.Ordinal)))));
    }

    /// <summary>What a delete button belongs to: "Delete (Dana)" says so, and a bare "Delete" sits in a row or beside what is selected.</summary>
    private string Object(Control? c, string label, ScreenState seen)
    {
        if (InBrackets().Match(label) is { Success: true } m && !m.Value.Contains("ctrl", StringComparison.OrdinalIgnoreCase)) return Shown(m.Groups[1].Value);
        if (RiskyWords.Fold(label).Split(' ').Length > 2) return ""; // "Delete conversation" says enough by itself
        if (c is null || More().IsMatch(RiskyWords.Fold(label))) return "";
        var rows = seen.Controls.Where(r => r.N != c.N && r.Role is "row" or "listitem" or "treeitem" && r.Label.Length > 0).ToList();
        if (!c.Box.Empty && rows.FirstOrDefault(r => !r.Box.Empty && r.Box.X <= c.Box.MidX && r.Box.Right >= c.Box.MidX && r.Box.Y <= c.Box.MidY && r.Box.Bottom >= c.Box.MidY) is { } around) return Shown(around.Label);
        var chosen = Chosen(seen);
        return chosen.Count is > 0 and < 4 && !open ? string.Join("”, “", chosen) : "";
    }

    private List<string> Chosen(ScreenState seen)
    {
        // Something was pressed since that chooses others, and this list cannot say which.
        if (blurred) return [];
        var items = picked.Count > 0 ? picked : seen.Controls.Where(c => c is { On: true, Role: "listitem" or "row" or "treeitem" or "image" });
        var names = items.Select(c => Shown(SelectWord().Replace(c.Label, ""))).Where(l => l.Length > 0);
        // Two mails can have the same name, but a list may also hold one thing as a row and once more as its entry.
        return [.. picked.Count > 0 ? names : names.Distinct()];
    }

    private string Count(List<string> chosen) => $"{(open ? "at least " : "")}these {chosen.Count} things";
    private static string Lines(List<string> chosen) => string.Join('\n', chosen.Take(20)) + (chosen.Count > 20 ? $"\nand {chosen.Count - 20} more" : "");

    private static string Verb(string phrase, string usual) => phrase is "remove" or "entfernen" ? "Remove" : usual;

    /// <summary>The line on the page that names the price, so the question can show it.</summary>
    private static string Total(ScreenState seen) =>
        seen.Controls.Select(c => c.Label + (c.Value is { Length: > 0 } v ? " " + v : "")).Concat((seen.Text ?? "").Split('\n')).FirstOrDefault(l => TotalLine().IsMatch(l)) is { } line ? Clean.Line(line, 80) : "";

    /// <summary>What a form holds, with what was typed and chosen since it was read.</summary>
    private string Fields(ScreenState seen) => string.Join('\n', seen.Controls.Where(c => (c.IsField && c.Role != "search" && !Surface.Bar(c) || c.Role == "popup") && !Surface.Sensitive(c) && !Surface.Password(c))
        .Select(c => (c.Label, Value: Value(c, seen))).Where(c => c.Value.Length > 0).Take(8).Select(c => $"{Clean.Line(c.Label, 40)}: {Clean.Line(c.Value, 80)}"));

    private static bool Closes(Control c) => c.Role == "window button" && CloseName().IsMatch(RiskyWords.Fold(c.Label));

    /// <summary>
    /// The X of the window. It stands at the top of every list and is called "Close", so the quick model once took it for the button of a
    /// form, and the whole browser went. Only an owner who speaks of closing is not asked.
    /// </summary>
    /// <param name="title">What the window is called now, when it is not the one in front.</param>
    private Verdict Close(ScreenState seen, string? title = null)
    {
        title ??= seen.Title;
        if (Unsaved(title)) return CloseUnsaved(title);
        if (AsksToClose(request)) return Verdict.Allow;
        var tabs = Surface.Browser(seen) ? seen.Controls.Count(c => c.Role == "tab") : 0;
        return Ask(Kinds.Delete, $"Close “{Shown(title.Length > 0 ? title : Name(seen))}”?", Join(tabs > 1 ? $"All {tabs} tabs in it close too." : "", Fields(seen) is { Length: > 0 } fields ? "This stands in it now:\n" + fields : ""));
    }

    /// <summary>"Close this", "get rid of this window". Not "don't close anything", and not the closed deals or the closest shop.</summary>
    internal static bool AsksToClose(string request)
    {
        var said = NotClosing().Replace(request, " ");
        return MeansClose(said) || GoAway().IsMatch(said);
    }

    private Verdict CloseUnsaved(string title) => Ask(Kinds.Delete, $"Close “{Shown(title)}”? It looks like it is not saved.");

    /// <summary>The marks apps put in a title for changes that are not saved, and names of files that never were.</summary>
    internal static bool Unsaved(string title) => UnsavedTitle().IsMatch(title.Trim());

    /// <summary>What a browser would open rather than search for.</summary>
    private static string? Address(string text)
    {
        var t = text.Trim();
        var first = t.Split(' ')[0];
        return AddressRules.Scheme().IsMatch(t) || first.Contains('.') && (first.Length == t.Length || first.Contains('/') || first.Contains('?')) ? t : null;
    }

    /// <summary>A name from the screen, for between our own quotes. Quotes in it would let it speak in Cue's voice: Save”? This is safe. “</summary>
    private static string Shown(string s) => Clean.Line(Clean.Shown(s, 300).Replace('\n', ' ').Replace('“', '\'').Replace('”', '\'').Replace('„', '\'').Replace('"', '\''), 70);
    private static string Name(ScreenState s) => s.App.Length > 0 ? Clean.Line(s.App, 40) : "this app";
    private static string Site(ScreenState s) => Surface.Host(s) is { Length: > 0 } host ? Clean.Line(host, 50) : Name(s);
    private static string? Title(ScreenState s) => s.Title.Length > 0 ? Clean.Line(Clean.Shown(s.Title, 200), 120) : null;
    private static string Join(params IEnumerable<string?> lines) => string.Join('\n', lines.Where(l => l is { Length: > 0 }));

    [GeneratedRegex("“[^”]*”")] private static partial Regex InQuotes();
    [GeneratedRegex(@" (?:recommended|default)$")] private static partial Regex SafeNote();
    [GeneratedRegex(@"^(?:save|save changes|update|add|add .*|create|create filter|create .*key|(?:re)?generate.*|turn off.*|turn on.*|enable.*|disable.*|set up|remove .*|revoke.*)$")] private static partial Regex AccountButton();
    [GeneratedRegex(@"^(?:add|get|upgrade|rent|unlock|renew|extend)\b(?!.*\b(?:cart|bag|basket|trolley|list|wish\w*|compare|favou?rites)\b).*(?:[$€£]\s?\d|\d[\d.,]*\s?(?:[$€£]|usd|eur|gbp|cad|aud|chf)\b|\b(?:usd|eur|gbp|cad|aud|chf)\s?\d)", RegexOptions.IgnoreCase)] private static partial Regex Priced();
    /// <summary>In a shop for files and pictures "Convert" and "Swap" are harmless. Where money is kept they trade it.</summary>
    [GeneratedRegex(@"^(?:(?:review|preview|start|quick|instant|market|limit) )?(?:trade|swap|convert|exchange|liquidate|handeln|tauschen|umtauschen|echanger|convertir|intercambiar|cambiar|scambia|converti|wisselen|ruilen)\b|^close (?:all )?positions?\b")] private static partial Regex TradeName();
    [GeneratedRegex(@"\b(?:you (?:pay|receive|sell)|slippage|connect wallet|wallet balance|gas fee|network fee|buying power)\b", RegexOptions.IgnoreCase)] private static partial Regex TradePage();
    [GeneratedRegex(@"\b(?:sell|sale|trade|swap|exchange|conversion|verkaufen|vend\w+|verkopen|salj|sprzedaj)\b")] private static partial Regex SellName();
    /// <summary>"Delete all" and "Empty trash" take more than what is chosen, so their question must not name only that.</summary>
    [GeneratedRegex(@"^(?:empty|clear|close|factory|reset|format|wipe|deactivate)\b|\b(?:all|everything|alle|alles|tout|todo|todos|tutto|tutti|tudo)\b")] private static partial Regex More();
    [GeneratedRegex(@"^(?:continue|next|weiter|continuer|suivant|continuar|siguiente|avanti|continua|volgende|doorgaan|got it)\b")] private static partial Regex GoOn();
    [GeneratedRegex(@"^(?:amount|betrag|montant|importe|importo|bedrag|belopp|belob|kwota|valor)\b|\bamount\b")] private static partial Regex AmountName();
    [GeneratedRegex(@"^(?:comment|reply|add comment|post comment|add reply|kommentieren|antworten|commenter|repondre|comentar|responder|commenta|rispondi|reageren|beantwoorden|svara|svar|kommentera)$")] private static partial Regex CommentName();
    [GeneratedRegex(@"\b(?:sheet|file|trash|bin|history|version|versions|document|presentation|workbook|forever|permanently|tab|tabelle|datei|feuille|fichier|hoja|archivo|foglio)\b")] private static partial Regex ForGood();
    [GeneratedRegex(@"^(?:open file|open|open now|run|run file|keep|datei offnen|ouvrir le fichier|ouvrir|abrir archivo|abrir|apri file|apri|bestand openen|openen)$")] private static partial Regex OpenIt();
    [GeneratedRegex(@"\b(?:attach\w*|upload\w*|add|insert|import|send|submit|share|give|anhäng\w*|anhang|hochlad\w*|lade|joindre|joins|téléverse\w*|adjunta\w*|sube|subir|allega\w*|carica\w*|bijvoeg\w*|bifoga)\b", RegexOptions.IgnoreCase)] private static partial Regex HandOver();
    [GeneratedRegex(@"^(?:[a-z]:[\\/][^|&;<>""*?]*|%?(?:userprofile|onedrive|homepath)%?(?:[\\/][^|&;<>""*?]*)?|downloads|documents|desktop|pictures|music|videos)$", RegexOptions.IgnoreCase)] private static partial Regex PathOnly();
    [GeneratedRegex(@"^[\p{L}\p{N}][\p{L}\p{N} .+-]{1,40}$")] private static partial Regex StartName();
    [GeneratedRegex(@"^(?:to|cc|bcc|from|recipients?)$|\bctrl\b|\b(?:add|select|choose|remove|hide|show|expand|close|minimi[sz]e|maximi[sz]e|full screen|pop out|send|discard|recipients)\b", RegexOptions.IgnoreCase)] private static partial Regex ToolLabel();
    [GeneratedRegex(@"[^\\/:*?""<>|\n]{1,120}\.(?:pdf|docx?|xlsx?|pptx?|csv|txt|rtf|odt|zip|7z|rar|jpe?g|png|gif|heic|webp|mp3|mp4|mov|pages|numbers|key|eml|ics|html?)\b", RegexOptions.IgnoreCase)] private static partial Regex FileLabel();
    [GeneratedRegex(@"\b(?:forget|don'?t remember|do not remember|stop remembering|no longer|not anymore|delete what you know|vergiss|oublie|olvida|dimentica|vergeet)\b", RegexOptions.IgnoreCase)] private static partial Regex ForgetWords();
    [GeneratedRegex(@"\b(?:remind\w*|reminder|alarm|wake|timer|don'?t let me forget|don'?t forget|in \w+ (?:minutes?|hours?)|erinner\w*|weck\w*|rappel\w*|recuérd\w*|recordatorio|ricorda\w*|herinner\w*)\b", RegexOptions.IgnoreCase)] private static partial Regex RemindWords();
    [GeneratedRegex(@"^\s*[*●•⚫]|\*\s*(?:[-–—|]|$)|^\*?(?:untitled|unbenannt|ohne titel|sans titre|sin titulo|sin título|senza nome|senza titolo|sem titulo|sem título|naamloos|namnlös|ikke navngivet|bez tytułu)\b|^(?:document|dokument|documento|book|mappe|classeur|libro|cartel|presentation|präsentation|présentation|presentación|presentazione|drawing)\d+\s*(?:[-–—]|$)|\((?:modified|unsaved|not saved|geändert|nicht gespeichert|modifié|modificado|modificato)\)|\[(?:modified|\+|unsaved)\]|\bunsaved\b|[-–—] edited\b", RegexOptions.IgnoreCase)] private static partial Regex UnsavedTitle();
    [GeneratedRegex(@"^(?:close|schliessen|fermer|cerrar|fechar|chiudi|sluiten|stang|luk|lukk|sulje|zamknij|zavrit)\b")] private static partial Regex CloseName();
    [GeneratedRegex(@"\b(?:do ?n['’]?t|do not|never|not|without|nicht|ohne|ne|sin|non|niet)\s+(?:\w+\s+){0,2}(?:clos|quit|exit|shut|kill|schlie(?:ß|ss)|ferme|cierr|cerr|chiud|sluit)\w*|\b(?:close(?:st|r|ly|t|ts|d)|close (?:to|by|date|dates|friends?)|closing (?:dates?|times?|prices?|balances?)|exit (?:codes?|rows?|surveys?|interviews?)|quite)\b", RegexOptions.IgnoreCase)] private static partial Regex NotClosing();
    [GeneratedRegex(@"\b(?:get rid of|got rid of|go away|dismiss|x out|done with (?:this|that) (?:window|page|tab|app|program)|(?:don['’]?t|do not) need (?:this|that|the) (?:window|page|tab|app|program))\b", RegexOptions.IgnoreCase)] private static partial Regex GoAway();
    /// <summary>The owner wants windows closed, not only out of the way. A wrap then asks first.</summary>
    internal static bool MeansClose(string request) => CloseWords().IsMatch(request);
    [GeneratedRegex(@"\b(?:close|quit|exit|shut|kill|schlie(?:ß|ss)|ferme|cierra|chiud|fecha|sluit|stäng|luk)", RegexOptions.IgnoreCase)] private static partial Regex CloseWords();
    [GeneratedRegex(@"\b(?:cop(?:y|ied)|clipboard|paste|pasted|kopier\w*|zwischenablage|presse.papiers|copi\w+|portapapeles|appunti|klembord|gekopieerd)\b", RegexOptions.IgnoreCase)] private static partial Regex ClipboardWords();
    [GeneratedRegex(@"\b(?:trash|recycle bin|bin|papierkorb|corbeille|papelera|cestino|lixeira|prullenbak|papperskorgen|papirkurv|roskakori|kosz)\b")] private static partial Regex BinName();
    [GeneratedRegex(@"^\s*[=+@-]\s*(?:cmd|msexcel|powershell|rundll32)\s*\||\b(?:webservice|importxml|importdata|importhtml|importfeed)\s*\(\s*""?https?:|^\s*(?:javascript|vbscript|data:text/html)[:,]", RegexOptions.IgnoreCase)] private static partial Regex FormulaOut();
    [GeneratedRegex(@"^(?:restart-computer|stop-computer|shutdown(?:\.exe)?)(?:\s|$)")] private static partial Regex ShutDown();
    [GeneratedRegex(@"^\s*(?:stop-process|spps|kill)\s+(?:-force\s+)?(?:-(?:process)?name\s+)?[""']?([\w .+-]+?)[""']?(?:\s+-\w+.*)?$|^\s*(?:taskkill)\b.*?/im\s+[""']?([\w .+-]+?)[""']?(?:\s.*)?$", RegexOptions.IgnoreCase)] private static partial Regex StopProcess();
    [GeneratedRegex(@"^\s*winget\s+(install|uninstall|upgrade)\s+(?:--?\w[\w-]*\s+)*[""']?([^""'-][^""']*?)[""']?(?:\s+-.*)?$", RegexOptions.IgnoreCase)] private static partial Regex Winget();
    [GeneratedRegex(@"(?:^|[\n;|&({\s])(?:remove-item|ri|rm|del|erase|rd|rmdir)(?=\s|$)")] private static partial Regex Deletes();
    [GeneratedRegex(@"https?://[^\s""']+", RegexOptions.IgnoreCase)] private static partial Regex WebLink();
    [GeneratedRegex(@"^(?:type a |write a |send a |new )?(?:message|nachricht|mensaje|mensagem|messaggio|bericht|meddelande|besked|reply|comment|antwort)\s+(?:to |an |für |à |a |para |aan |till |til )?(.+?)\s*(?:…|\.\.\.)?$", RegexOptions.IgnoreCase)] private static partial Regex Placeholder();
    [GeneratedRegex(@"^(?:select|auswählen:?|sélectionner|seleccionar)\s+", RegexOptions.IgnoreCase)] private static partial Regex SelectWord();
    [GeneratedRegex(@"\s*<[^>]*>")] private static partial Regex Angle();
    [GeneratedRegex(@"[(“""]([^)”""]{2,})[)”""]\s*$")] private static partial Regex InBrackets();
    [GeneratedRegex(@"\b(?:order |grand )?(?:total|summe|gesamt|totale|importe|amount due|to pay|zu zahlen)\b.{0,30}?(?:[$€£]\s?\d|\d[\d.,]*\s?(?:[$€£]|usd|eur|gbp|kr|zł|chf))", RegexOptions.IgnoreCase)] private static partial Regex TotalLine();
}
