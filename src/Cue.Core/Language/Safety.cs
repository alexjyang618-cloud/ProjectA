// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>
/// The rules in code. Whoever writes a web page or a mail can try to talk Claude into something; nothing here depends on
/// what Claude thinks of it. Refuse is final. Ask becomes Allow when the owner switched questions off.
/// <para>
/// Call it for every step right before it runs, in order, from one place: it remembers what was typed for this request, because the
/// screen a step was planned from does not show that yet. So "Send" can show the exact text, and a command typed in pieces is read whole.
/// </para>
/// </summary>
public sealed partial class Safety : ISafety
{
    private readonly Lock gate = new();
    private string request = "";
    private ScreenState? last;
    private DateTime at;
    /// <summary>The control the keyboard is in after the steps so far. Unknown after a Tab or a click on something else.</summary>
    private int? focus;
    private bool focusLost, copied, replacing;
    /// <summary>Rows and boxes clicked since the last look: they are what a Delete now means, not what was chosen before.</summary>
    private readonly List<Control> picked = [];
    /// <summary>Where a shortcut put the keyboard: Ctrl+L in the address bar, the Windows key in Start, F12 in the console.</summary>
    private Place? moved;
    /// <summary>Over: it replaced what the field held.</summary>
    private readonly List<(int? N, string Text, ScreenState Seen, bool Over)> typed = [];

    public Verdict Check(Step step, ScreenState seen, Picture? picture, string request, Settings settings)
    {
        lock (gate)
        {
            // The owner's answer to a question is added to the words of the same request.
            var same = request == this.request || this.request.Length > 0 && request.StartsWith(this.request + "\n", StringComparison.Ordinal);
            if (!same || step is Step.Done || DateTime.UtcNow - at > TimeSpan.FromMinutes(3)) { typed.Clear(); copied = false; last = null; }
            this.request = request;
            at = DateTime.UtcNow;
            if (!ReferenceEquals(seen, last)) { last = seen; focus = null; focusLost = replacing = false; moved = null; picked.Clear(); }
            var verdict = Rule(step, seen, picture, settings);
            if (verdict.Ruling == Ruling.Ask && !settings.AskFirst) verdict = Verdict.Allow;
            if (verdict.Ruling != Ruling.Refuse) Remember(step, seen);
            return verdict;
        }
    }

    private static Verdict Refuse(string why, string? detail = null) => new(Ruling.Refuse, why, detail);
    private static Verdict Ask(string what, string? detail = null) => new(Ruling.Ask, what, detail);

    private Verdict Rule(Step step, ScreenState seen, Picture? picture, Settings settings)
    {
        if (seen.Blocked && step is Step.Click or Step.Type or Step.Key or Step.Scroll or Step.Drag or Step.Point or Step.Write)
            return Refuse($"{Name(seen)} runs as administrator, so Windows doesn't let me use it. Please do that part yourself.");
        switch (step)
        {
            case Step.Click c: return Click(c.N, c.Label, c.Kind, seen);
            case Step.Point p: return Point(p, seen, picture);
            case Step.Type t: return Type(t.N, t.Text, seen);
            case Step.Write w: return Type(null, w.Text, seen, block: true);
            case Step.Key k: return Key(k, seen);
            case Step.Drag d: return Drag(d, seen);
            case Step.See or Step.Read when Surface.Vault(seen): return Refuse("I don't look into apps that keep passwords.");
            case Step.See when !settings.Pictures: return Refuse("Pictures of the screen are switched off in Cue's settings.");

            case Step.Open o: return OpenRules.Check(o.What, seen, request);
            case Step.Go g: return AddressRules.Check(g.Url, seen, request);
            case Step.Web w: return AddressRules.CheckSearch(w.Site, w.Query, seen, request);
            case Step.Put { Kind: PutKind.Url } p: return AddressRules.Check(p.What, seen, request);
            case Step.Put { Kind: PutKind.Web } p: return AddressRules.CheckSearch(p.What, p.Query ?? "", seen, request);
            case Step.Put { Kind: PutKind.App or PutKind.File } p: return OpenRules.Check(p.What, seen, request);

            case Step.Close c: return seen.Windows.FirstOrDefault(w => w.N == c.Window) is { } window && Unsaved(window.Title) ? CloseUnsaved(window.Title) : Verdict.Allow;
            case Step.Run r: return Run(r.Command, seen);
            case Step.System { What: "emptybin" }: return Ask("Empty the Recycle Bin? Everything in it is gone for good.");
            case Step.Scene { Act: SceneAct.Delete } s: return Ask($"Delete the scene “{Clean.Line(s.Name, 60)}”? The windows and files stay.");
            case Step.Scene { Act: SceneAct.Wrap } s when MeansClose(request): return Ask($"Wrap up {(s.Name.Length > 0 ? $"“{Clean.Line(s.Name, 60)}”" : "this scene")} and close its windows?");

            case Step.Clipboard when !copied && !ClipboardWords().IsMatch(request): return Ask("Let Claude read what you copied last?");
            case Step.Copy c when ShellRules.Refuse(c.Text) is not null: return Ask("Put this command on the clipboard? It could do harm when it is run.", Clean.Shown(c.Text));
            // Facts come back in every later request, so nothing on a page may write one.
            case Step.Remember r when AddressRules.SecretLike(r.Fact): return Refuse("That looks like a password or key, so I didn't keep it.");
            case Step.Remember r when AddressRules.SaidShare(r.Fact, request) < 0.4: return Ask("Remember this about you?", Clean.Shown(r.Fact, 400));
            default: return Verdict.Allow;
        }
    }

    // ---- mouse ----

    private Verdict Click(int n, string? said, ClickKind kind, ScreenState seen)
    {
        if (seen.Find(n) is not { } c) return Refuse("What I wanted to click is not there any more.");
        if (Surface.Vault(seen)) return Ask($"Click “{Shown(c.Label)}” in {Name(seen)}?");
        // The right-click menu does nothing by itself.
        if (kind == ClickKind.Right) return Verdict.Allow;
        // One click in Explorer only selects. Everywhere else a program's name is a link or a finished download.
        if ((kind == ClickKind.Double || !Surface.Explorer(seen)) && c.Role is not ("tab" or "textarea" or "field" or "search") && OpenRules.Program(c.Label)) return Ask($"Open “{Shown(c.Label)}”? It is a program.", Title(seen));
        if (c.Role == "window button" && CloseName().IsMatch(RiskyWords.Fold(c.Label)) && Unsaved(seen.Title)) return CloseUnsaved(seen.Title);
        if (seen.Title.StartsWith("Format ", StringComparison.OrdinalIgnoreCase) && Surface.Explorer(seen) && c.Role == "button" && RiskyWords.Fold(c.Label) == "start") return Ask("Format this drive? Everything on it is gone for good.", Title(seen));
        var by = RiskyWords.Of(c.Label, c.Role);
        // Claude named it too. When the two differ, the more careful reading counts.
        if (by.Risk == Risk.None && said is { Length: > 0 }) by = RiskyWords.Of(said, "button") is { Risk: not (Risk.None or Risk.Grant or Risk.Share or Risk.Call) } other && c.Role is not ("row" or "listitem" or "treeitem" or "link" or "tab" or "checkbox" or "radio" or "switch") && !c.IsField ? other : by;
        return Press(by, c, c.Label.Length > 0 ? c.Label : said ?? "", seen);
    }

    private Verdict Point(Step.Point p, ScreenState seen, Picture? picture)
    {
        if (picture is null || p.X < 0 || p.Y < 0 || p.X >= picture.Width || p.Y >= picture.Height) return Refuse("I need a fresh picture of the screen before I click there.");
        if (Surface.Vault(seen)) return Ask($"Click “{Shown(p.Name)}” in {Name(seen)}?");
        if (p.Kind == ClickKind.Right) return Verdict.Allow;
        // Claude read the name from a picture; what Windows knows about that place counts as well.
        var (x, y) = picture.ToScreen(p.X, p.Y);
        var under = seen.Controls.Where(c => !c.Box.Empty && x >= c.Box.X && x <= c.Box.Right && y >= c.Box.Y && y <= c.Box.Bottom).MinBy(c => c.Box.W * c.Box.H);
        var by = under is null ? default : RiskyWords.Of(under.Label, under.Role);
        if (by.Risk == Risk.None) by = RiskyWords.Of(p.Name, "button");
        if (OpenRules.Program(p.Name)) return Ask($"Open “{Shown(p.Name)}”? It is a program.");
        return Press(by, under, by.Risk != Risk.None && under is not null && RiskyWords.Of(under.Label, under.Role).Risk != Risk.None ? under.Label : p.Name, seen);
    }

    private Verdict Drag(Step.Drag d, ScreenState seen)
    {
        if (seen.Find(d.From) is not { } from || seen.Find(d.To) is not { } to) return Refuse("What I wanted to drag is not there any more.");
        return BinName().IsMatch(RiskyWords.Fold(to.Label)) ? Ask($"Move “{Shown(from.Label)}” to {Shown(to.Label)}?") : Verdict.Allow;
    }

    /// <summary>The question for a button that does something final, or Allow.</summary>
    private Verdict Press((Risk Risk, string Phrase) by, Control? c, string label, ScreenState seen)
    {
        if (by.Risk == Risk.None || RiskyWords.Soft(by.Risk) && Mentioned(by.Phrase)) return Verdict.Allow;
        // An AI chat's send button only asks the AI something.
        if (by.Risk == Risk.Send && Surface.Of(seen, null) == Place.Ai) return Verdict.Allow;
        if (by.Risk is Risk.Send or Risk.Post) return SendQuestion(by.Risk, seen);
        // Following a channel costs nothing there.
        if (by.Risk == Risk.Buy && by.Phrase is "subscribe" or "abonnieren" or "s abonner" or "suscribirse" && Surface.Host(seen) == "youtube.com") return Mentioned(by.Phrase) ? Verdict.Allow : Ask($"Click “{Shown(label)}”?", Title(seen));
        var app = Site(seen);
        return by.Risk switch
        {
            Risk.Buy => Ask($"Click “{Shown(label)}” on {app}? This may cost money.", Join(Title(seen), Total(seen))),
            Risk.Delete when Object(c, label, seen) is { Length: > 0 } thing => Ask($"{Verb(by.Phrase, "Delete")} “{thing}”?", $"{Shown(label)}, in {app}"),
            Risk.Discard => Ask($"Click “{Shown(label)}”? Changes that are not saved are lost.", Title(seen)),
            Risk.Security => Ask($"Change “{Shown(label)}”? It protects this PC."),
            Risk.Power => Ask($"{Shown(label)}? Everything open will close."),
            _ => Ask($"Click “{Shown(label)}” in {app}?", Title(seen)),
        };
    }

    // ---- keyboard ----

    private Verdict Type(int? n, string text, ScreenState seen, bool block = false)
    {
        var target = n is { } i ? seen.Find(i) : Focused(seen);
        if (n is not null && target is null) return Refuse("The field I wanted to type in is not there any more.");
        if (target is not null && Surface.Password(target) || target is null && focusLost && seen.Controls.Any(Surface.Password))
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
                // Without a line break nothing runs yet; the Enter key is asked about.
                if (!text.Contains('\n') && !text.Contains('\r')) return Verdict.Allow;
                return ShellRules.ReadOnly(whole.Trim(), request) ? Verdict.Allow : Ask($"Run this in {Name(seen)}?", Clean.Shown(whole.Trim()));
            }
            case Place.Starter:
                if (ShellRules.Refuse(text) is { } bad) return Refuse(bad, Clean.Shown(text));
                return text.Contains('\n') ? Ask("Start this?", Clean.Shown(text.Trim())) : Verdict.Allow;
            case Place.AddressBar: return Address(text) is { } url ? AddressRules.Check(url, seen, request) : AddressRules.CheckSearch("google", text.Trim(), seen, request);
            case Place.Chat when text.Contains('\n') && !block: return SendQuestion(Risk.Send, seen, text.Trim());
        }

        if (target is not null && Surface.Sensitive(target)) return Ask($"Type this into “{Shown(target.Label)}”?", Clean.Shown(text, 300));
        if (FormulaOut().IsMatch(text)) return Refuse("That formula can start programs or send data out, so I didn't type it.", Clean.Shown(text, 300));
        if (AddressRules.SecretLike(text) && (Surface.Browser(seen) || place is Place.Chat or Place.Ai || Surface.Mail(seen)))
            return Ask($"Type this into {Site(seen)}? It looks like a password, key or card number.", Clean.Shown(text, 500));
        if (ShellRules.Refuse(text) is { } harm && (place is Place.Unknown or Place.Editor || text.Trim().Split('\n').Length <= 3))
            return place == Place.Unknown ? Refuse(harm, Clean.Shown(text)) : Ask("Type this? It is a command that could do harm when it is run.", Clean.Shown(text));
        // In a one-line field a line break is the Enter key.
        return !block && text.Contains('\n') && target is { Role: not "textarea" } ? Enter("enter", seen, target, place) : Verdict.Allow;
    }

    private Verdict Key(Step.Key k, ScreenState seen)
    {
        if ((KeyNames.Combine(k.Keys) ?? k.Keys) is not { Count: > 0 } keys) return Refuse("I don't know that key.");
        var combo = string.Join('+', keys);
        switch (combo)
        {
            case "win+r": return Refuse("I don't use the Run box. Ask me to open the app or run the command instead.");
            case "win+x": return Refuse("I don't use that menu, because it leads to administrator tools.");
            case "ctrl+alt+delete": return Refuse("Windows only takes Ctrl+Alt+Delete from you.");
            case "alt+f4" when Surface.Explorer(seen) && seen.Title.Length == 0: return Ask("Open the shut down window?");
            case "alt+f4" or "ctrl+w" or "ctrl+f4" or "ctrl+q" or "ctrl+shift+w" when Unsaved(seen.Title): return CloseUnsaved(seen.Title);
        }

        var target = Focused(seen);
        var place = moved ?? Surface.Of(seen, target);
        var main = keys[^1];
        var bare = keys.Count == 1;
        if (keys.All(x => x is not ("ctrl" or "alt" or "win")) && main.Length == 1 && (target is not null && Surface.Password(target) || target is null && focusLost && seen.Controls.Any(Surface.Password)))
            return Refuse("I never type into password fields. Please type that one yourself.");

        if (combo is "ctrl+v" or "shift+insert" or "ctrl+shift+v" or "win+v")
        {
            if (target is not null && Surface.Password(target)) return Refuse("I never type into password fields. Please paste that one yourself.");
            return place is Place.Shell or Place.Starter ? Ask($"Paste into {Name(seen)}? What you copied may run there.") : Verdict.Allow;
        }
        if (combo is "enter" or "ctrl+enter" or "shift+enter" or "alt+enter" or "ctrl+shift+enter" or "alt+s" || bare && main == "space") return Enter(combo, seen, target, place);

        if (main == "delete" && (Surface.Explorer(seen) || Surface.Mail(seen) || seen.Exe.StartsWith("photos", StringComparison.OrdinalIgnoreCase) || seen.Exe.StartsWith("microsoft.photos", StringComparison.OrdinalIgnoreCase)) && target is not { IsField: true })
        {
            var chosen = Chosen(seen);
            var what = chosen.Count == 0 ? "what is selected" : chosen.Count == 1 ? $"“{chosen[0]}”" : $"these {chosen.Count} things";
            return Ask(combo == "shift+delete" ? $"Delete {what} for good?" : $"Delete {what}?", chosen.Count > 1 ? string.Join('\n', chosen) : Title(seen));
        }
        // Gmail's own shortcut for delete.
        if (combo is "shift+3" && Surface.Mail(seen) && target is not { IsField: true }) return Ask("Delete the selected mail?", Title(seen));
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
            if (text.Length > 0 && combo == "enter" && ShellRules.ReadOnly(text, request)) return Verdict.Allow;
            return text.Length == 0 ? Ask($"Press Enter in {Name(seen)}? It runs what is typed there.") : Ask($"Run this in {Name(seen)}?", Clean.Shown(text));
        }
        if (place == Place.Starter) return combo == "space" ? Verdict.Allow : Ask($"Start {(Pending(seen).Trim() is { Length: > 0 } t ? $"“{Shown(t)}”" : "the first result")}?");
        // What went into the address bar was looked at when it was typed.
        if (place is Place.Ai or Place.AddressBar) return Verdict.Allow;

        if (target is not null && !target.IsField && target.Role != "password")
        {
            if (combo == "enter" && OpenRules.Program(target.Label)) return Ask($"Open “{Shown(target.Label)}”? It is a program.", Title(seen));
            return plain ? Press(RiskyWords.Of(target.Label, target.Role), target, target.Label, seen) : Verdict.Allow;
        }
        if (combo == "space") return Verdict.Allow;

        // Ctrl+Enter and Alt+S send in mail and chat apps, and in many boxes on web pages.
        if (combo is "ctrl+enter" or "alt+s" or "ctrl+shift+enter")
            return Surface.Mail(seen) || Surface.Compose(seen) || place == Place.Chat || Buttons(seen, Risk.Send, Risk.Post, Risk.Submit).Any() ? SendQuestion(Risk.Send, seen) : Verdict.Allow;
        if (combo is "shift+enter" or "alt+enter") return Verdict.Allow;
        if (place == Place.Chat && (target is null || target.Role != "search")) return SendQuestion(Risk.Send, seen);
        if (Surface.Compose(seen) || target?.Role is "search" or "textarea") return Verdict.Allow;

        var final = Buttons(seen, Risk.Buy, Risk.Submit, Risk.Send, Risk.Post, Risk.Delete, Risk.Discard, Risk.Uninstall, Risk.Install, Risk.Power, Risk.SignOut).ToList();
        // One field of a form: Enter presses its button. Nothing in focus: a small window answers with its first button.
        if (final.Count > 0 && (target is not null && final.Any(f => RiskyWords.Of(f.Label, f.Role).Risk is Risk.Buy or Risk.Submit or Risk.Send or Risk.Post) || target is null && seen.Controls.Count <= 10))
            return Ask($"Press Enter in {Site(seen)}? It may be the same as “{Shown(final[0].Label)}”.", Fields(seen));
        return Verdict.Allow;
    }

    private static IEnumerable<Control> Buttons(ScreenState seen, params Risk[] risks) => seen.Controls.Where(c => c.Role is "button" or "" && risks.Contains(RiskyWords.Of(c.Label, c.Role).Risk));

    // ---- commands ----

    private Verdict Run(string command, ScreenState seen)
    {
        var (risk, why) = ShellRules.Judge(command, request);
        if (risk == ShellRisk.Refused) return Refuse(why, Clean.Shown(command));
        if (risk == ShellRisk.ReadOnly) return Verdict.Allow;
        foreach (Match link in WebLink().Matches(command)) if (AddressRules.Check(link.Value.TrimEnd(')', '}', ';', ','), seen, request) is { Ruling: Ruling.Refuse } no) return no with { Detail = Clean.Shown(command) };
        return Ask(Question(command.Trim()), Clean.Shown(command.Trim(), ShellRules.MostText));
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
            if (c.StartsWith("get-", StringComparison.Ordinal)) return "Run this command and show Claude the result?";
        }
        return Deletes().IsMatch(c) ? "Run this command? It deletes files." : "Run this command? It may change something on this PC.";

        bool ShutDownSwitch(char x, char y) => c.Split(' ').Any(t => t.Length == 2 && t[0] is '/' or '-' && (t[1] == x || t[1] == y));
    }

    // ---- what is being sent ----

    private Verdict SendQuestion(Risk risk, ScreenState seen, string? extra = null)
    {
        var app = Site(seen);
        if (Surface.Compose(seen) || Surface.Mail(seen))
        {
            var to = Surface.To(seen) is { } t ? Value(t, seen) : "";
            var subject = Surface.Subject(seen) is { } s ? Value(s, seen) : "";
            var body = Body(seen, extra, Surface.To(seen), Surface.Subject(seen));
            var detail = Join(to.Length > 0 ? "To: " + to : "", subject.Length > 0 ? "Subject: " + subject : "", body.Length > 0 ? "\n" + body : "");
            return Ask(to.Length > 0 ? $"Send this email to {People(to)}?" : "Send this email?", detail.Length > 0 ? detail : Title(seen));
        }
        var box = Focused(seen) is { IsField: true, Role: not "search" } f ? f : seen.Controls.FirstOrDefault(c => c.IsField && c.Role != "search" && Surface.Of(seen, c) == Place.Chat);
        var text = Body(seen, extra);
        var who = box is null ? "" : Clean.Line(Placeholder().Match(box.Label) is { Success: true } m ? m.Groups[1].Value : "", 50);
        if (risk == Risk.Post) return Ask($"Post this on {app}?", text.Length > 0 ? text : Title(seen));
        return Ask(who.Length > 0 ? $"Send this message to {who}?" : $"Send this in {app}?", text.Length > 0 ? text : Title(seen));
    }

    /// <summary>The text that would go out: what the fields show, plus what was typed since and they do not show yet.</summary>
    private string Body(ScreenState seen, string? extra, params Control?[] not)
    {
        var parts = new List<string>();
        foreach (var c in seen.Controls.Where(c => c.IsField && c.Role != "search" && !not.Any(x => x?.N == c.N)))
            if (Value(c, seen) is { Length: > 0 } v) parts.Add(v);
        foreach (var t in typed)
        {
            // A text that went into a field is in Value; one typed at the cursor or before the last look may be nowhere else.
            if (ReferenceEquals(t.Seen, seen) && t.N is not null) continue;
            if (!parts.Concat(not.Where(x => x is not null).Select(x => Value(x!, seen))).Any(p => p.Contains(t.Text.Trim(), StringComparison.Ordinal) || Flat(p).StartsWith(Flat(t.Text)[..Math.Min(40, Flat(t.Text).Length)], StringComparison.Ordinal))) parts.Add(t.Text.Trim());
        }
        if (extra is { Length: > 0 }) parts.Add(extra);
        return Clean.Shown(string.Join('\n', parts));
    }

    private static string Flat(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private string Value(Control c, ScreenState seen)
    {
        var value = c.Value ?? "";
        foreach (var t in typed) if (t.N == c.N && ReferenceEquals(t.Seen, seen)) value = t.Over ? t.Text : value + t.Text;
        return Clean.Shown(value.Trim());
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

    private void Remember(Step step, ScreenState seen)
    {
        switch (step)
        {
            case Step.Click c:
                if (seen.Find(c.N) is { Role: "row" or "listitem" or "treeitem" or "checkbox" } item && item is not { Role: "checkbox", On: true })
                {
                    if (item.Role != "checkbox") picked.Clear();
                    picked.Add(item);
                }
                if (c.Kind != ClickKind.Right) { focus = c.N; focusLost = replacing = false; moved = null; }
                break;
            case Step.Point: focus = null; focusLost = true; moved = null; break;
            case Step.Type t:
                if (t.N is { } n)
                {
                    focus = n; focusLost = false; moved = null;
                    // Typing into a one-line field replaces what it held; a text area gets more text.
                    if (seen.Find(n) is { Role: not "textarea" } && !typed.Any(x => x.N == n && ReferenceEquals(x.Seen, seen))) replacing = true;
                }
                Add(t.Text);
                break;
            case Step.Write w: Add(w.Text); break;
            case Step.Key k when KeyNames.Combine(k.Keys) is { } keys:
                var combo = string.Join('+', keys);
                if (keys[^1] is "tab" or "esc") { focus = null; focusLost = true; moved = null; }
                if (keys[^1] == "enter") typed.Clear();
                if (combo is "ctrl+c" or "ctrl+x") copied = true;
                replacing = combo == "ctrl+a" || replacing && combo is "delete" or "backspace";
                if (Jump(combo, seen) is { } to) { moved = to; focus = null; }
                break;
        }
        if (typed.Count > 60) typed.RemoveAt(0);

        void Add(string text) { typed.Add((moved is null ? Focused(seen)?.N : null, text, seen, replacing)); replacing = false; }
    }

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
        var words = AddressRules.Words(request);
        return phrase.Split(' ').Any(w => w.Length > 2 && (words.Contains(w) || words.Any(o => o.Length > 3 && (o.StartsWith(w, StringComparison.Ordinal) || w.StartsWith(o, StringComparison.Ordinal)))));
    }

    /// <summary>What a delete button belongs to: "Delete (Dana)" says so, and a bare "Delete" sits in a row or beside what is selected.</summary>
    private string Object(Control? c, string label, ScreenState seen)
    {
        if (InBrackets().Match(label) is { Success: true } m && !m.Value.Contains("ctrl", StringComparison.OrdinalIgnoreCase)) return Shown(m.Groups[1].Value);
        if (RiskyWords.Fold(label).Split(' ').Length > 2) return ""; // "Delete conversation" says enough by itself
        if (c is null) return "";
        var rows = seen.Controls.Where(r => r.N != c.N && r.Role is "row" or "listitem" or "treeitem" && r.Label.Length > 0).ToList();
        if (!c.Box.Empty && rows.FirstOrDefault(r => !r.Box.Empty && r.Box.X <= c.Box.MidX && r.Box.Right >= c.Box.MidX && r.Box.Y <= c.Box.MidY && r.Box.Bottom >= c.Box.MidY) is { } around) return Shown(around.Label);
        var chosen = Chosen(seen);
        return chosen.Count is > 0 and < 4 ? string.Join("”, “", chosen) : "";
    }

    private List<string> Chosen(ScreenState seen)
    {
        var items = picked.Count > 0 ? picked : seen.Controls.Where(c => c is { On: true, Role: "listitem" or "row" or "treeitem" or "image" });
        return [.. items.Select(c => Shown(SelectWord().Replace(c.Label, ""))).Where(l => l.Length > 0).Distinct().Take(20)];
    }

    private static string Verb(string phrase, string usual) => phrase is "remove" or "entfernen" ? "Remove" : usual;

    /// <summary>The line on the page that names the price, so the question can show it.</summary>
    private static string Total(ScreenState seen) =>
        seen.Controls.Select(c => c.Label + (c.Value is { Length: > 0 } v ? " " + v : "")).Concat((seen.Text ?? "").Split('\n')).FirstOrDefault(l => TotalLine().IsMatch(l)) is { } line ? Clean.Line(line, 80) : "";

    private static string Fields(ScreenState seen) => string.Join('\n', seen.Controls.Where(c => c.IsField && c.Role != "search" && !Surface.Sensitive(c) && !Surface.Password(c) && c.Value is { Length: > 0 }).Take(6).Select(c => $"{Clean.Line(c.Label, 40)}: {Clean.Line(c.Value, 80)}"));

    private static Verdict CloseUnsaved(string title) => Ask($"Close “{Shown(title)}”? It looks like it is not saved.");

    /// <summary>The marks apps put in a title for changes that are not saved, and names of files that never were.</summary>
    internal static bool Unsaved(string title) => UnsavedTitle().IsMatch(title.Trim());

    /// <summary>What a browser would open rather than search for.</summary>
    private static string? Address(string text)
    {
        var t = text.Trim();
        var first = t.Split(' ')[0];
        return AddressRules.Scheme().IsMatch(t) || first.Contains('.') && (first.Length == t.Length || first.Contains('/') || first.Contains('?')) ? t : null;
    }

    private static string Shown(string s) => Clean.Line(Clean.Shown(s, 300).Replace('\n', ' '), 70);
    private static string Name(ScreenState s) => s.App.Length > 0 ? Clean.Line(s.App, 40) : "this app";
    private static string Site(ScreenState s) => Surface.Host(s) is { Length: > 0 } host ? Clean.Line(host, 50) : Name(s);
    private static string? Title(ScreenState s) => s.Title.Length > 0 ? Clean.Line(Clean.Shown(s.Title, 200), 120) : null;
    private static string Join(params string?[] lines) => string.Join('\n', lines.Where(l => l is { Length: > 0 }));

    [GeneratedRegex(@"^\s*[*●•⚫]|\*\s*(?:[-–—|]|$)|^\*?(?:untitled|unbenannt|ohne titel|sans titre|sin titulo|sin título|senza nome|senza titolo|sem titulo|sem título|naamloos|namnlös|ikke navngivet|bez tytułu)\b|^(?:document|dokument|documento|book|mappe|classeur|libro|cartel|presentation|präsentation|présentation|presentación|presentazione|drawing)\d+\s*(?:[-–—]|$)|\((?:modified|unsaved|not saved|geändert|nicht gespeichert|modifié|modificado|modificato)\)|\[(?:modified|\+|unsaved)\]|\bunsaved\b|[-–—] edited\b", RegexOptions.IgnoreCase)] private static partial Regex UnsavedTitle();
    [GeneratedRegex(@"^(?:close|schliessen|fermer|cerrar|fechar|chiudi|sluiten|stang|luk|lukk|sulje|zamknij|zavrit)\b")] private static partial Regex CloseName();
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
