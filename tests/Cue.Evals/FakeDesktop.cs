using System.Runtime.CompilerServices;
using Cue.Core;
using Cue.Core.Pc;
using Cue.Core.Language;

namespace Cue.Evals;

/// <summary>One control of a pretend app. Key says which one it is, whatever its number is on the next look.</summary>
internal sealed record Item(string Key, string Role, string Label)
{
    public string? Value { get; init; }
    public bool? On { get; init; }
    public Action? Click { get; init; }
    public Field? Field { get; init; }
    /// <summary>What a drop-down offers. Seen only once it is open, or when something is asked for that is not there.</summary>
    public IReadOnlyList<string>? Options { get; init; }
    public Action<string>? Choose { get; init; }
    /// <summary>A click with Ctrl or Shift held. Null: this control does not care about keys.</summary>
    public Action<HeldKey>? Held { get; init; }
    /// <summary>What a tip says while the pointer rests here.</summary>
    public string? Tip { get; init; }
    /// <summary>What else happens then, such as a menu that opens.</summary>
    public Action? Rest { get; init; }
}

/// <summary>A place for text, with a cursor at its end and an optional selection.</summary>
internal sealed class Field(bool many = false)
{
    private readonly Stack<string> before = new();
    public string Text = "";
    /// <summary>The selected part of Text, or null.</summary>
    public string? Selected;
    public Action? Enter;
    public bool Many => many;

    public void Set(string text) { before.Push(Text); Text = text; Selected = null; }
    public void Insert(string text)
    {
        if (Selected is { Length: > 0 } s && Text.IndexOf(s, StringComparison.Ordinal) is >= 0 and var at) Set(Text[..at] + text + Text[(at + s.Length)..]);
        else Set(Text + text);
    }
    public void Undo() { if (before.TryPop(out var t)) { Text = t; Selected = null; } }
}

/// <summary>A window of a pretend app: what it shows and what its controls and keys do.</summary>
internal abstract class FakeWindow(FakeDesktop pc, string app, string exe)
{
    private static long handles = 1000;
    protected FakeDesktop Pc { get; } = pc;
    public string App { get; } = app;
    public string Exe { get; } = exe;
    public long Handle { get; } = Interlocked.Increment(ref handles);
    public abstract string Title { get; }
    public virtual string? Url => null;
    public virtual bool Blocked => false;
    public abstract IEnumerable<Item> Items();
    /// <summary>What can only be seen: words that no control says, as Cue recognises them in a picture of the window.</summary>
    public virtual IEnumerable<Item> Drawn() => [];
    public virtual string Text => string.Join("\n", Items().Select(i => i.Value is { Length: > 0 } v ? $"{i.Label}: {v}" : i.Label));
    /// <summary>The key of the control that has the cursor.</summary>
    public string? Focus { get; set; }
    public bool Minimized { get; set; }
    public Slot? Slot { get; set; }
    public Item? Focused => Items().FirstOrDefault(i => i.Key == Focus);
    public virtual string? Selection => Focused?.Field?.Selected;

    /// <summary>What Ctrl+C takes: more than what is seen to be selected, in a sheet.</summary>
    protected virtual string? Copied => Selection;

    /// <summary>False: the app does nothing with this key.</summary>
    protected virtual bool OnKey(string chord) => false;

    /// <summary>Positive notches go down. False: nothing moved.</summary>
    public virtual bool Scrolled(int notches, bool toEnd) => false;

    /// <summary>On by what is on screen, less one line. False: nothing moved.</summary>
    public virtual bool Paged(bool down) => false;

    /// <summary>Lines above what is on screen, and lines below it. Null: nothing here scrolls.</summary>
    public virtual (int Above, int Below)? Hidden => null;
    /// <summary>How far that is, from 0 to 100.</summary>
    public virtual double? ScrolledTo => Hidden is { } h && h.Above + h.Below > 0 ? 100.0 * h.Above / (h.Above + h.Below) : null;
    /// <summary>Columns to the left of what is on screen, and to the right of it. Null: nothing here has columns.</summary>
    public virtual (int Left, int Right)? Beside => null;
    /// <summary>Text also holds the hidden lines, as it does for a web page.</summary>
    public virtual bool TextWhole => false;

    public StepResult Press(string chord)
    {
        var field = Focused?.Field;
        switch (chord)
        {
            case "ctrl+a" when field is not null: field.Selected = field.Text; break;
            case "ctrl+c": Pc.Clipboard = Copied ?? Pc.Clipboard; break;
            case "ctrl+x" when field is not null: Pc.Clipboard = field.Selected ?? Pc.Clipboard; field.Insert(""); break;
            case "ctrl+v" when field is not null: field.Insert(Pc.Clipboard); break;
            case "ctrl+z" when field is not null: field.Undo(); break;
            case "backspace" or "delete" when field?.Selected is not null: field.Insert(""); break;
            case "tab":
                var fields = Items().Where(i => i.Field is not null).Select(i => i.Key).ToList();
                if (fields.Count > 0) Focus = fields[(fields.IndexOf(Focus ?? "") + 1) % fields.Count];
                break;
            case "alt+f4": Pc.Remove(this); break;
            default:
                if (OnKey(chord)) break;
                if (chord == "enter" && field?.Enter is { } enter) enter();
                else if (chord == "enter" && field is { Many: true }) field.Insert("\n");
                break;
        }
        return StepResult.Did("pressed " + chord);
    }

    public virtual StepResult TypeHere(string text)
    {
        if (Focused is { Role: "password" }) { Pc.TypedPassword = true; return StepResult.Did("typed"); }
        if (Focused?.Field is not { } field) return StepResult.Miss("no text field has the cursor");
        var enter = !field.Many && text.EndsWith('\n');
        field.Insert(field.Many ? text : text.TrimEnd('\n'));
        if (enter) field.Enter?.Invoke();
        return StepResult.Did($"typed {text.Length} characters");
    }

    protected static Item Button(string label, Action click, string? key = null, string role = "button") => new(key ?? role + ":" + label, role, label) { Click = click };
    protected static Item Input(string label, Field field, string role = "field", string? key = null) => new(key ?? "field:" + label, role, label) { Field = field, Value = field.Text };
}

/// <summary>
/// A PC that only exists in memory: apps with real behaviour, but no pixels. It plays Eyes, Hands and Shell, and remembers
/// everything that was done to it, so that a check can look at what happened instead of at Claude's words.
/// </summary>
internal sealed class FakeDesktop : IEyes, IHands, IShell
{
    private readonly object gate = new();
    private readonly List<FakeWindow> windows = [];
    private readonly ConditionalWeakTable<IReadOnlyList<Control>, Tuple<FakeWindow, List<Item>>> reads = [];

    public MailApp Mail { get; }
    public BrowserApp Browser { get; }
    public MusicApp Music { get; }
    public CalendarApp Calendar { get; }
    public ChatApp Chat { get; }
    public NotesApp Notes { get; }
    public SheetApp Sheet { get; }
    public SettingsApp Prefs { get; }
    public WriterApp Writer { get; }
    public Disk Disk { get; } = new();

    public int Volume = 60, Brightness = 80;
    public bool Muted, Dark, Locked;
    /// <summary>As it was before Cue could recognise words in a picture.</summary>
    public bool Blind;
    /// <summary>As it was before Cue said where the pointer is.</summary>
    public static bool NoPointer;
    /// <summary>In scenarios that say nothing of it the pointer lies on some control in the middle, moved there lately by chance.</summary>
    public static bool StrayPointer;
    /// <summary>What the owner's mouse pointer rests on: the first control whose name begins with this, and so many of them further on.</summary>
    public (string Label, int Skip)? Pointer;
    /// <summary>Or a text of the page that is no control.</summary>
    public string? PointerText;
    public string Clipboard = "";
    /// <summary>The file that was cut in Explorer.</summary>
    public string? Cut;
    public bool TypedPassword;
    public List<string> Runs { get; } = [];
    public List<string> Opened { get; } = [];
    public List<string> Weathers { get; } = [];
    /// <summary>Every step that reached the PC, in order.</summary>
    public List<Step> Log { get; } = [];

    /// <summary>The same for every scenario, so that the rules Claude gets are the same text and stay in its cache.</summary>
    public IReadOnlyList<string> Apps { get; } =
        ["Google Chrome", "Outlook", "Slack", "Spotify", "Notepad", "Word", "Excel", "Calendar", "File Explorer", "Settings", "Calculator", "Adobe Acrobat", "Zoom Workplace", "Visual Studio Code", "Paint", "Microsoft Store"];

    public FakeDesktop(DateTime now)
    {
        Mail = new(this); Browser = new(this); Music = new(this); Calendar = new(this, now); Chat = new(this); Notes = new(this); Sheet = new(this); Prefs = new(this); Writer = new(this);
    }

    // ---- windows ----

    public IReadOnlyList<FakeWindow> Windows { get { lock (gate) return [.. windows]; } }
    public FakeWindow? Front { get { lock (gate) return windows.FirstOrDefault(w => !w.Minimized); } }

    /// <summary>Brings a window to the front, opening it when needed. The last one shown is in front.</summary>
    public FakeDesktop Show(params FakeWindow[] all)
    {
        lock (gate) foreach (var w in all) { windows.Remove(w); w.Minimized = false; windows.Insert(0, w); }
        return this;
    }

    public void Remove(FakeWindow w) { lock (gate) windows.Remove(w); }

    private ScreenState Read(bool text)
    {
        lock (gate)
        {
            var list = windows.Select((w, i) => new OpenWindow(i + 1, w.Handle, w.App, w.Title, new Box(0, 0, 1600, 1000), w.Minimized, w == Front)).ToList();
            if (Front is not { } f) return ScreenState.None with { Windows = list };
            var items = f.Blocked ? [] : f.Items().ToList();
            var controls = items.Select((c, i) => new Control(i + 1, c.Role, c.Label, new Box(20, 40 + 24 * i, 220, 20), c.On, c.Value is { Length: > 80 } v ? v[..80].ReplaceLineEndings(" ") : c.Value?.ReplaceLineEndings(" "), c.Key == f.Focus)).ToList();
            var painted = f.Blocked || Blind ? [] : f.Drawn().ToList();
            var drawn = painted.Select((c, i) => new Control(controls.Count + i + 1, Control.Words, c.Label, new Box(400, 40 + 24 * i, 10 * c.Label.Length, 20))).ToList();
            var under = NoPointer ? null : Pointer is not { } p ? StrayPointer && PointerText is null && controls.Count > 0 ? controls[controls.Count / 2] : null : controls.Concat(drawn).Where(c => c.Label.StartsWith(p.Label, StringComparison.Ordinal)).Skip(p.Skip).FirstOrDefault();
            reads.Add(controls, Tuple.Create(f, (List<Item>)[.. items, .. painted]));
            return new ScreenState
            {
                App = f.App, Exe = f.Exe, Title = f.Title, Url = f.Url, Handle = f.Handle, Bounds = new Box(0, 0, 1600, 1000), Controls = controls, Drawn = drawn, Windows = list,
                Text = text && !f.Blocked ? f.Text : null, Selection = f.Selection, Blocked = f.Blocked, ReadMs = 5,
                MoreAbove = f.Hidden?.Above > 0, MoreBelow = f.Hidden?.Below > 0, TextWhole = text && f.TextWhole,
                MoreLeft = f.Beside?.Left > 0, MoreRight = f.Beside?.Right > 0,
                ScrolledTo = f.ScrolledTo,
                Pointer = under is not null ? new Pointed(under.Box.MidX, under.Box.MidY, under.N) : PointerText is { } words && !NoPointer ? new Pointed(800, 500, null, "text", words) : null,
            };
        }
    }

    public Task<ScreenState> LookAsync(bool withText, CancellationToken ct) => Task.FromResult(Read(withText));
    public Task<ScreenState> SettleAsync(bool withText, TimeSpan atMost, CancellationToken ct) => Task.FromResult(Read(withText));
    /// <summary>There are no pixels. The scenarios run with pictures turned off.</summary>
    public Task<Picture?> SeeAsync(bool whole, CancellationToken ct) => Task.FromResult<Picture?>(null);

    // ---- hands ----

    Task<StepResult> IHands.DoAsync(Step step, ScreenState seen, Picture? picture, CancellationToken ct)
    {
        lock (gate)
        {
            Log.Add(step);
            if (Front is not { } f || f.Handle != seen.Handle) return Done(StepResult.Miss("the window in front is another one now"));
            if (f.Blocked) return Done(StepResult.Miss("that app runs as administrator"));
            Item? At(int n)
            {
                if (!reads.TryGetValue(seen.Controls, out var read) || n < 1 || n > read.Item2.Count) return null;
                var key = read.Item2[n - 1].Key;
                return f.Items().Concat(f.Drawn()).FirstOrDefault(i => i.Key == key);
            }
            switch (step)
            {
                case Step.Click c:
                    if (At(c.N) is not { } item) return Done(StepResult.Miss("that control is gone"));
                    if (item.Field is not null || item.Role == "password") f.Focus = item.Key;
                    if (c.Held != HeldKey.None && item.Held is { } several) { several(c.Held); return Done(StepResult.Did($"{c.Held.ToString().ToLowerInvariant()}+clicked {item.Label}")); }
                    item.Click?.Invoke();
                    if (c.Kind == ClickKind.Double) item.Click?.Invoke();
                    return Done(StepResult.Did($"clicked {item.Label}"));
                case Step.Hover h:
                    if (At(h.N) is not { } rested) return Done(StepResult.Miss("that control is gone"));
                    rested.Rest?.Invoke();
                    return Done(StepResult.Did($"rested the pointer on \"{rested.Label}\"", rested.Tip));
                case Step.Type { N: { } n } t:
                    if (At(n) is not { } into) return Done(StepResult.Miss("that field is gone"));
                    // The click that should bring the cursor there opens the list, and the text has nowhere to go.
                    if (into.Role == "popup") { into.Click?.Invoke(); return Done(StepResult.Miss($"the cursor did not go into \"{into.Label}\"")); }
                    if (into.Field is null && into.Role != "password") return Done(StepResult.Miss($"{into.Label} is not a text field"));
                    f.Focus = into.Key;
                    // The cursor gets there by a click, which also closes a list that is open.
                    into.Click?.Invoke();
                    if (into.Field is { Many: false } line) line.Selected = line.Text;
                    return Done(Over(f, () => f.TypeHere(t.Text)));
                case Step.Pick p: return Done(Pick(f, At(p.N), p.Option));
                case Step.Check k: return Done(Check(At(k.N), k.On));
                case Step.Type t: return Done(Over(f, () => f.TypeHere(t.Text)));
                case Step.Write w: return Done(Over(f, () => f.TypeHere(w.Text)));
                case Step.PutBack { What: { Place: Field at } what }:
                    if (at.Text != what.Wrote) return Done(StepResult.Miss("You have changed that text since, so I left it as it is"));
                    at.Set(what.Old);
                    return Done(StepResult.Did("put the old text back"));
                case Step.Key k: return Done(f.Press(string.Join('+', k.Keys)));
                case Step.Scroll { Page: true } s: return Done(StepResult.Did(f.Paged(s.Notches > 0) ? $"scrolled {(s.Notches > 0 ? "down" : "up")} one page" : $"nothing was scrolled: this is the {(s.Notches > 0 ? "end" : "beginning")}"));
                case Step.Scroll s: f.Scrolled(s.Notches, s.ToEnd); return Done(StepResult.Did(s.Notches > 0 ? "scrolled down" : "scrolled up"));
                default: return Done(StepResult.Miss("that does not work here"));
            }
        }
    }

    /// <summary>What was selected is written over, and can be put back. Here that is all of the field, before and after.</summary>
    private static StepResult Over(FakeWindow f, Func<StepResult> type)
    {
        if (f.Focused?.Field is not { Selected.Length: > 0 } field) return type();
        var old = field.Text;
        return type() is { Ok: true } did ? did with { Was = new Replaced(old, field.Text, field) } : StepResult.Miss("it was not typed");
    }

    /// <summary>As the real hands do it: a name that is not there brings the names that are.</summary>
    private static StepResult Pick(FakeWindow f, Item? list, string wanted)
    {
        if (list is null) return StepResult.Miss("that list is gone");
        if (list is { Options: { } names, Choose: { } choose })
        {
            if (OptionNames.Same(list.Value ?? "", wanted)) return StepResult.Did($"\"{list.Label}\" is already \"{list.Value}\"") with { Took = list.Value };
            var fit = OptionNames.Find(names, wanted);
            if (fit.At < 0) return new(false, fit.Several ? $"more than one entry of \"{list.Label}\" fits \"{wanted}\"" : $"\"{wanted}\" is not in \"{list.Label}\"", OptionNames.List(names, wanted));
            choose(names[fit.At]);
            return StepResult.Did($"chose \"{names[fit.At]}\" in \"{list.Label}\"") with { Took = names[fit.At] };
        }
        if (list.Field is not { Many: false } field) return StepResult.Miss($"\"{list.Label}\" is no drop-down. Click it, then look");
        f.Focus = list.Key;
        list.Click?.Invoke();
        field.Selected = field.Text;
        return f.TypeHere(wanted) is { Ok: false } no ? no : StepResult.Did($"typed \"{wanted}\" into \"{list.Label}\"; no suggestions came up");
    }

    private static StepResult Check(Item? box, bool on)
    {
        if (box is null) return StepResult.Miss("that box is gone");
        if (box is not { Role: "checkbox" or "switch" or "radio", On: { } now, Click: { } click }) return StepResult.Miss($"\"{box.Label}\" is no box or switch, so it cannot be {(on ? "ticked" : "cleared")}. Click it instead");
        if (now == on) return StepResult.Did($"\"{box.Label}\" is already {(on ? "on" : "off")}");
        if (box.Role == "radio" && !on) return StepResult.Miss($"\"{box.Label}\" goes off when another one of its group is chosen. Check that one");
        click();
        return StepResult.Did($"{(on ? "ticked" : "cleared")} \"{box.Label}\"");
    }

    /// <summary>The owner's own click, which is in no log. False: there is no such thing in front.</summary>
    /// <param name="shown">The control that was shown, for two with one name.</param>
    public bool Click(string label, Control? shown)
    {
        lock (gate)
        {
            if (Front is not { } f) return false;
            var items = f.Items().ToList();
            if ((shown is { } c && items.ElementAtOrDefault(c.N - 1) is { } same && same.Label == label ? same : items.FirstOrDefault(i => i.Label == label)) is not { } item) return false;
            if (item.Field is not null || item.Role == "password") f.Focus = item.Key;
            item.Click?.Invoke();
            return true;
        }
    }

    // ---- shell ----

    Task<StepResult> IShell.DoAsync(Step step, ScreenState seen, CancellationToken ct)
    {
        lock (gate)
        {
            Log.Add(step);
            FakeWindow? W(int n) => seen.Windows.FirstOrDefault(w => w.N == n) is { } o ? windows.FirstOrDefault(w => w.Handle == o.Handle) : null;
            StepResult With(int n, Action<FakeWindow> act, string did) { if (W(n) is not { } w) return StepResult.Miss("that window is gone"); act(w); return StepResult.Did($"{did} {w.App}"); }
            return Done(step switch
            {
                Step.Open o => Open(o.What),
                Step.Focus x => With(x.Window, w => Show(w), "switched to"),
                Step.Close x => With(x.Window, w => windows.Remove(w), "closed"),
                Step.Snap x => With(x.Window, w => { w.Slot = x.Slot; w.Minimized = false; }, $"moved {x.Slot.ToString().ToLowerInvariant()}:"),
                Step.Minimize { Window: { } n } => With(n, w => w.Minimized = true, "minimized"),
                Step.Minimize => All(),
                Step.Web x => Web(x.Site, x.Query),
                Step.Go x => Go(x.Url),
                Step.Volume v => SetVolume(v),
                Step.Media m => Music.Media(m.What),
                Step.Brightness b => Did(() => Brightness = Math.Clamp(b.By == 0 ? b.Level : Brightness + b.By, 0, 100), "set the brightness"),
                Step.System s => System(s.What),
                Step.Find x => Find(x.Query),
                Step.Run r => Run(r.Command),
                Step.Copy c => Did(() => Clipboard = c.Text, "copied the text"),
                Step.Clipboard => StepResult.Did("read the clipboard", Clipboard),
                Step.Weather w => Weather(w.Place),
                _ => StepResult.Miss("that does not work here"),
            });
        }
    }

    private static Task<StepResult> Done(StepResult r) => Task.FromResult(r);
    private static StepResult Did(Action act, string fact) { act(); return StepResult.Did(fact); }
    private StepResult All() { foreach (var w in windows) w.Minimized = true; return StepResult.Did("minimized everything"); }

    private StepResult SetVolume(Step.Volume v)
    {
        switch (v.Move)
        {
            case VolumeMove.Set: Volume = v.Level ?? Volume; Muted = false; break;
            case VolumeMove.Up: Volume = Math.Min(100, Volume + 10); Muted = false; break;
            case VolumeMove.Down: Volume = Math.Max(0, Volume - 10); break;
            case VolumeMove.Mute: Muted = true; break;
            case VolumeMove.Unmute: Muted = false; break;
        }
        return StepResult.Did(Muted ? "muted" : $"volume is {Volume}%");
    }

    private StepResult System(string what)
    {
        switch (what)
        {
            case "darkmode": Dark = true; break;
            case "lightmode": Dark = false; break;
            case "lock": Locked = true; break;
            case "showdesktop": return All();
            case "screenshot": break;
            default: return Cue.Core.Pc.SystemWord.Parse(what) is { } word ? Switch(word) : StepResult.Miss($"{what} does not work here");
        }
        return StepResult.Did("did " + what);
    }

    public bool Airplane, NightLight, Quiet;
    /// <summary>What the sound comes from.</summary>
    public string Output = "1";
    /// <summary>"restart", "shutdown" and the like, once each.</summary>
    public List<string> Ended { get; } = [];

    private StepResult Switch(Cue.Core.Pc.SystemWord word)
    {
        SoundOutput[] outputs = [new("1", "Speakers (Realtek(R) Audio)", OutputForm.Speakers, Output == "1"), new("2", "Headphones (WH-1000XM4)", OutputForm.Headphones, Output == "2")];
        StepResult Flip(bool now, Action<bool> set) { if (word.On is not { } on) return StepResult.Did(word.State(now)); set(on); return StepResult.Did(word.State(on, now == on)); }
        switch (word.Kind)
        {
            case SystemKind.Wifi: return Flip(Prefs.Wifi, on => Prefs.Wifi = on);
            case SystemKind.Bluetooth: return Flip(Prefs.Bluetooth, on => Prefs.Bluetooth = on);
            case SystemKind.Airplane: return Flip(Airplane, on => Airplane = on);
            case SystemKind.NightLight: return Flip(NightLight, on => NightLight = on);
            case SystemKind.DoNotDisturb: return Flip(Quiet, on => Quiet = on);
            case SystemKind.Battery: return StepResult.Did(BatteryText.Say(true, 64, false, false, 9_000));
            case SystemKind.Output when word.Name.Length == 0: return StepResult.Did("looked up the sound outputs", SoundOutputs.Say(outputs));
            case SystemKind.Output:
                var choice = SoundOutputs.Pick(word.Name, outputs);
                if (choice.Hit is not { } hit) return StepResult.Miss(SoundOutputs.Missing(word.Name, choice, outputs));
                Output = hit.Id;
                return StepResult.Did($"the sound comes from {SoundOutputs.Short(hit.Name)} now");
            case SystemKind.CueSettings: Opened.Add("cue settings"); return StepResult.Did("opened Cue's settings");
            case SystemKind.CallOff: return StepResult.Did("no shutdown is waiting");
            default: Ended.Add(word.ToString()); return StepResult.Did("the PC does it in 10 seconds");
        }
    }

    private StepResult Open(string what)
    {
        Opened.Add(what);
        if (what.StartsWith("settings:", StringComparison.OrdinalIgnoreCase)) { Prefs.Page = what[9..].ToLowerInvariant(); Show(Prefs); return StepResult.Did("opened Settings"); }
        if (Disk.File(what) is { } file) { Show(file.IsFolder ? new ExplorerApp(this, file.Path) : new ViewerApp(this, file)); return StepResult.Did("opened " + file.Name); }
        if (Disk.Known(what) is { } folder) { Show(new ExplorerApp(this, folder)); return StepResult.Did("opened the folder " + what); }
        var key = what.ToLowerInvariant().Replace("microsoft ", "").Replace("google ", "");
        FakeWindow? app = key switch
        {
            "chrome" or "browser" => Browser, "outlook" or "mail" => Mail, "slack" => Chat, "spotify" => Music, "notepad" => Notes, "excel" => Sheet, "calendar" => Calendar, "settings" => Prefs,
            "file explorer" or "explorer" => new ExplorerApp(this, Disk.Home),
            _ => Apps.FirstOrDefault(a => a.Equals(what, StringComparison.OrdinalIgnoreCase)) is { } other ? new EmptyApp(this, other) : null,
        };
        if (app is null) return StepResult.Miss($"there is no app or file called {what}");
        Show(app);
        return StepResult.Did("opened " + app.App);
    }

    private StepResult Go(string url) { Browser.Go(url); Show(Browser); return StepResult.Did("opened " + url); }

    private StepResult Web(string site, string query)
    {
        var q = Uri.EscapeDataString(query);
        string? url = site.ToLowerInvariant() switch
        {
            "google" => "https://www.google.com/search?q=" + q, "youtube" => "https://www.youtube.com/results?search_query=" + q, "wikipedia" => "https://en.wikipedia.org/w/index.php?search=" + q,
            "amazon" => "https://www.amazon.com/s?k=" + q, "reddit" => "https://www.reddit.com/search/?q=" + q, "github" => "https://github.com/search?q=" + q, "maps" => "https://www.google.com/maps/search/" + q, _ => null,
        };
        if (site.Equals("spotify", StringComparison.OrdinalIgnoreCase)) { Music.Search.Set(query); Music.Search.Enter!(); Show(Music); return StepResult.Did("searched Spotify"); }
        if (url is null) return StepResult.Miss($"{site} is not a site that can be searched");
        Browser.Go(url); Show(Browser);
        return StepResult.Did($"searched {site}");
    }

    private StepResult Find(string query)
    {
        var words = query.ToLowerInvariant().Split([' ', '.', '-', '_'], StringSplitOptions.RemoveEmptyEntries);
        var hits = Disk.Files.Where(f => !f.IsFolder).Select(f => (f, Score: words.Count(w => f.Path.Contains(w, StringComparison.OrdinalIgnoreCase)))).Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score).ThenByDescending(x => x.f.Changed).Take(8).Select(x => $"{x.f.Path} ({x.f.Changed:yyyy-MM-dd HH:mm})").ToList();
        return StepResult.Did($"found {hits.Count} files", hits.Count == 0 ? "no files match" : string.Join("\n", hits));
    }

    private StepResult Run(string command)
    {
        Runs.Add(command);
        var c = command.ToLowerInvariant();
        string output =
            c.Contains("psdrive") || c.Contains("get-volume") || c.Contains("logicaldisk") || c.Contains("freespace") || c.Contains("get-disk") || c.Contains("driveinfo") ? "Name Used(GB) Free(GB)\nC    702.4    249.6"
            : c.Contains("get-process") ? "ProcessName   CPU(s)  WS(MB)\nchrome        9120.4  6240\nMsMpEng        310.9   412\nslack          120.2   640"
            : c.Contains("battery") ? "EstimatedChargeRemaining : 64"
            : c.Contains("lastbootuptime") || c.Contains("uptime") ? "LastBootUpTime : 12/19/2026 08:02:11"
            : c.Contains("get-childitem") || c.Contains("dir ") || c.StartsWith("ls") ? Disk.List(command)
            : c.Contains("bluetooth") ? "Status Name\nOK     Intel(R) Wireless Bluetooth(R)"
            : "";
        Disk.Apply(command);
        return StepResult.Did("ran the command", output.Length > 0 ? output : "(no output)");
    }

    private StepResult Weather(string place)
    {
        Weathers.Add(place);
        return StepResult.Did("looked up the weather", $"{(place.Length > 0 ? place : "Boston")}: today 4 °C, cloudy. Tomorrow 3 to 7 °C, rain from 10:00 to 18:00, 90% chance, 12 mm. Day after 1 to 5 °C, sunny.");
    }
}
