using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>
/// Control numbers belong to the screen Claude saw. This finds the same control on a newer screen, or says that it is not
/// there. Never a guess: a wrong click is worse than another look.
/// </summary>
internal static partial class Aim
{
    /// <summary>Finds the control again by role and name. When several look the same, their neighbours in the list decide.</summary>
    public static Control? Again(Control was, ScreenState then, ScreenState now)
    {
        if (ReferenceEquals(then, now)) return was;
        if (!SamePage(then, now)) return null;
        // Two pictures of one line can be read a little differently, and what stands twice has no number that lasts.
        if (was.Role == Control.Words)
            return then.Drawn.Count(c => Sight.Recognised.Same(c.Label, was.Label)) == 1 && now.Drawn.Where(c => Sight.Recognised.Same(c.Label, was.Label)).Take(2).ToList() is [var line] ? line
                : now.Drawn.FirstOrDefault(c => Sight.Recognised.Same(c.Label, was.Label) && Near(c.Box, now.Bounds, was.Box, then.Bounds));
        var same = now.Controls.Where(c => c.Role == was.Role && c.Label == was.Label).ToList();
        if (was.Label.Length == 0) return same.Where(c => c.N == was.N && Near(c.Box, now.Bounds, was.Box, then.Bounds)).FirstOrDefault();
        var before = then.Controls.Count(c => c.Role == was.Role && c.Label == was.Label);
        if (same.Count == 1 && before == 1) return same[0];
        same = [.. same.Where(c => Beside(was, then, -1) == Beside(c, now, -1) && Beside(was, then, 1) == Beside(c, now, 1))];
        return same.Count == 1 ? same[0] : null;
    }

    /// <summary>The same window, still on the same page.</summary>
    public static bool SamePage(ScreenState a, ScreenState b)
    {
        if (a.Handle != b.Handle || a.Blocked != b.Blocked) return false;
        if (a.Url is not null || b.Url is not null) return Page(a.Url) == Page(b.Url);
        return !Router.IsBrowser(a) || a.Title == b.Title;
    }

    private static string Page(string? url) => (url ?? "").Split('#')[0].TrimEnd('/');

    private static (string, string) Beside(Control c, ScreenState s, int step) => s.Find(c.N + step) is { } n ? (n.Role, n.Label) : ("", "");

    private static bool Near(Box a, Box windowA, Box b, Box windowB) =>
        Math.Abs(a.X - windowA.X - (b.X - windowB.X)) < 6 && Math.Abs(a.Y - windowA.Y - (b.Y - windowB.Y)) < 6;

    /// <summary>
    /// A click names its control. When the number and the name disagree, the name wins if exactly one control has it; otherwise
    /// nothing is clicked. Nor is anything when both fit, each in its way (<see cref="Rival"/>).
    /// </summary>
    public static (Control? Control, string? Why) Named(int n, string? label, ScreenState seen)
    {
        var at = seen.Find(n);
        var wanted = Spoken.Compact(label ?? "");
        if (wanted.Length == 0) return at is null ? (null, $"control {n} is not on the list") : (at, null);
        if (at is not null && Spoken.Compact(at.Label) == wanted) return (at, null);
        if (Rival(n, label, seen) is { } rival) return (null, $"control {n} is \"{Words.Cut(at!.Label, 60)}\" and control {rival.N} is \"{Words.Cut(rival.Label, 60)}\", so nothing was clicked: write the whole name of the one you mean");
        var exact = seen.Controls.Concat(seen.Drawn).Where(c => Spoken.Compact(c.Label) == wanted).Take(2).ToList();
        if (exact.Count == 1) return (exact[0], null);
        // "lnsert" in the picture, and Claude writes the word that was meant. Only when no line is called that to the letter.
        if (exact.Count == 0 && at is { Role: Control.Words } && Sight.Recognised.Same(at.Label, label!)) return (at, null);
        if (at is null) return (null, $"control {n} is not on the list");
        var has = Spoken.Compact(at.Label);
        // Long names are cut short, and a control without a name can be called anything.
        if (has.Length == 0 || has.StartsWith(wanted, StringComparison.Ordinal) || wanted == has + Spoken.Compact(at.Role) || wanted == Spoken.Compact(at.Role) + has || (wanted.Length >= 4 && has.Contains(wanted, StringComparison.Ordinal))) return (at, null);
        // A cell called by what it holds: 9 "1850" for the field B3 = "1850".
        if (at.IsField && Spoken.Compact(at.Value ?? "") is { Length: > 0 } held && (held == wanted || wanted.Length >= 4 && held.StartsWith(wanted, StringComparison.Ordinal))) return (at, null);
        return (null, $"control {n} is called \"{Words.Cut(at.Label, 60)}\", not \"{Words.Cut(label, 60)}\", so it was not clicked");
    }

    /// <summary>
    /// click 2 "New hire", where 2 is the tab "New hire - Northwind" and 31 the link "New hire": the first words of one control are
    /// all of another's name, and either can be meant. This is the other one. Null: the click has only one meaning, or none.
    /// </summary>
    public static Control? Rival(int n, string? label, ScreenState seen)
    {
        var wanted = Spoken.Compact(label ?? "");
        if (wanted.Length == 0 || seen.Find(n) is not { } at) return null;
        var has = Spoken.Compact(at.Label);
        if (has.Length == wanted.Length || !has.StartsWith(wanted, StringComparison.Ordinal)) return null;
        return seen.Controls.Where(c => Spoken.Compact(c.Label) == wanted).Take(2).ToList() is [var one] ? one : null;
    }

    /// <summary>
    /// "Tell Mia ...", and the box on screen says "Message general": the name of the person the owner said, when the list shows them
    /// as somebody else. Null: nothing speaks against writing there.
    /// </summary>
    public static string? SomebodyElse(Control box, ScreenState seen, string request)
    {
        if (!box.IsField || Writes().Match(box.Label) is not { Success: true } m) return null;
        var said = Spoken.Tokens(request).ToHashSet();
        int Said(string name) => Spoken.Tokens(name).TakeWhile(said.Contains).Count();
        var best = seen.Controls.Where(c => c.Role is "treeitem" or "listitem" or "row" && c.Label.Length > 2 && char.IsUpper(c.Label[0])).MaxBy(c => Said(c.Label));
        if (best is null || Said(best.Label) <= Said(m.Groups[1].Value)) return null;
        // Sam Miller for Sam Ortiz. When both were named ("tell Sam. No, tell Mia"), Claude knows better who is meant.
        return Said(m.Groups[1].Value) == 0 || Spoken.Tokens(best.Label)[0] == Spoken.Tokens(m.Groups[1].Value)[0] ? best.Label : null;
    }

    [GeneratedRegex(@"^(?:message|write to|send (?:a )?message to|type a message to|chat with)\s+(.+)$", RegexOptions.IgnoreCase)] private static partial Regex Writes();

    /// <summary>Whether the window in front is the one a step was meant to bring there.</summary>
    public static bool Arrived(Step step, ScreenState planned, ScreenState before, ScreenState now)
    {
        switch (step)
        {
            case Step.Focus f:
                return planned.Windows.FirstOrDefault(w => w.N == f.Window)?.Handle is { } handle && handle == now.Handle;
            case Step.Open o:
                return now.Handle != before.Handle || Mentions(now, o.What);
            case Step.Web or Step.Go:
                return now.Handle != before.Handle || now.Url is not null || Router.IsBrowser(now);
            case Step.Close or Step.Minimize or Step.Snap or Step.System or Step.Scene or Step.Curtain or Step.Run:
                return now.Handle == before.Handle;
            // A click or a key may open a dialog of the same app. Another app that pops up in between is not the plan.
            default:
                return now.Handle == before.Handle || now.Exe == before.Exe || now.Exe.Length == 0 || before.Exe.Length == 0;
        }
    }

    private static bool Mentions(ScreenState s, string what)
    {
        var name = Spoken.Compact(Words.Thing(what));
        if (name.Length < 2) return false;
        return Spoken.Compact(s.App).Contains(name, StringComparison.Ordinal) || Spoken.Compact(s.Title).Contains(name, StringComparison.Ordinal)
            || (s.App.Length > 2 && name.Contains(Spoken.Compact(s.App), StringComparison.Ordinal));
    }

    private static readonly HashSet<string> Refusing = ["cancel", "no", "dontsave", "notnow", "dontallow", "keep", "goback", "abort"];

    /// <summary>A question came up that was not there before: a way to say no, and beside it another button.</summary>
    public static bool Asks(ScreenState before, ScreenState now)
    {
        static IEnumerable<string> Ways(ScreenState s) => s.Controls.Where(c => c.Role == "button").Select(c => Spoken.Compact(c.Label)).Where(Refusing.Contains);
        var known = now.Handle == before.Handle ? Ways(before).ToHashSet() : [];
        return Ways(now).Any(w => !known.Contains(w)) && now.Controls.Count(c => c.Role == "button") > 1;
    }

    /// <summary>Claude would be told the very same list again.</summary>
    public static bool Same(ScreenState a, ScreenState b) =>
        ReferenceEquals(a, b) || a.Handle == b.Handle && a.App == b.App && a.Title == b.Title && a.Url == b.Url && a.Selection == b.Selection && a.Blocked == b.Blocked && a.Partial == b.Partial
        && a.Controls.SequenceEqual(b.Controls) && a.Drawn.SequenceEqual(b.Drawn) && a.Windows.SequenceEqual(b.Windows) && Told(a.MoreBelow, b.MoreBelow) && Told(a.MoreAbove, b.MoreAbove) && Told(a.MoreRight, b.MoreRight) && Told(a.MoreLeft, b.MoreLeft);

    /// <summary>
    /// The control is there as it was, and so is everything around it. Which one has the keyboard and what stands in a field does not matter.
    /// Words in a picture have to be at the same place too, because nothing that is shown there goes with them.
    /// </summary>
    public static bool Stands(Control was, ScreenState then, ScreenState now) =>
        Again(was, then, now) is { } still && (was.Role != Control.Words || Near(still.Box, now.Bounds, was.Box, then.Bounds)) && now.Controls.Select(c => (c.Role, c.Label, c.On)).SequenceEqual(then.Controls.Select(c => (c.Role, c.Label, c.On)));

    /// <summary>A read that did not find out has nothing new to say.</summary>
    private static bool Told(bool? before, bool? now) => now is null || (before ?? false) == now;

    /// <summary>One number for how a screen looks, to notice when nothing changes.</summary>
    /// <param name="places">
    /// Where each window and page was scrolled to when that was last known. A slow app does not always say it in time, and then the
    /// screen counts as standing where it stood: not knowing must not look like a change, or a circle is never noticed.
    /// </param>
    public static int Looks(ScreenState s, Dictionary<(long, string), double>? places = null)
    {
        var h = new HashCode();
        h.Add(s.Handle); h.Add(s.Title); h.Add(s.Url); h.Add(s.Text);
        // A page of nothing but text has the same few controls wherever it is scrolled to.
        var at = s.ScrolledTo;
        if (places is not null)
        {
            var here = (s.Handle, Page(s.Url));
            if (at is { } known) places[here] = known; else if (places.TryGetValue(here, out var was)) at = was;
        }
        h.Add(at is { } place ? (int)Math.Round(place * 10) : -1);
        foreach (var c in s.Controls) { h.Add(c.Role); h.Add(c.Label); h.Add(c.Value); h.Add(c.On); h.Add(c.Focused); h.Add((int)c.Box.Y); }
        foreach (var c in s.Drawn) h.Add(c.Label);
        return h.ToHashCode();
    }

    /// <summary>Words in a picture can be clicked and nothing else. Null: the step names no such line.</summary>
    public static string? OnlyWords(Step step, ScreenState seen)
    {
        var n = step switch { Step.Type t => t.N, Step.Pick p => p.N, Step.Check k => k.N, Step.Drag d => seen.Find(d.From) is { Role: Control.Words } ? d.From : d.To, _ => null };
        return n is { } number && seen.Find(number) is { Role: Control.Words } ? $"{number} is a line of text in a picture, and can only be clicked{(step is Step.Type ? ": click it, then type without a number" : "")}" : null;
    }
}

internal enum Effect
{
    /// <summary>The window in front is as it was.</summary>
    None,
    /// <summary>Text in a field, a box ticked or an entry chosen: the controls stay where they are.</summary>
    Small,
    /// <summary>The window may look different now, or another one is in front.</summary>
    Large,
}

internal static class Effects
{
    public static Effect Of(Step step, Control? target) => step switch
    {
        Step.Type t => t.Text.Contains('\n') ? Effect.Large : Effect.Small,
        Step.Write => Effect.Small,
        // The list of a form is closed again afterwards. The entries of a menu do something, and so does a suggestion in a search box. When a
        // page or a question comes up all the same, the hands say so.
        Step.Pick => target?.Role is "popup" or "field" ? Effect.Small : Effect.Large,
        Step.Check => target?.Role is "checkbox" or "switch" or "radio" or "listitem" or "row" or "treeitem" ? Effect.Small : Effect.Large,
        Step.Click { Kind: ClickKind.Single } when target is not null && (target.IsField || target.Role is "checkbox" or "radio" or "switch") => Effect.Small,
        // With a key held a row is only chosen. Between two of these nothing has to be read again.
        Step.Click { Held: not HeldKey.None } when target?.Role is "row" or "listitem" or "treeitem" => Effect.Small,
        Step.Key k when Harmless(k.Keys) => Effect.Small,
        Step.Volume or Step.Media or Step.Brightness or Step.Copy or Step.Clipboard or Step.Find or Step.Search or Step.Calc or Step.Weather or Step.Timer or Step.Remind or Step.Cancel
            or Step.Stage or Step.Put or Step.System { What: "screenshot" } or Step.Scene { Act: SceneAct.Save or SceneAct.Delete or SceneAct.List or SceneAct.Mood or SceneAct.Back } => Effect.None,
        _ => Effect.Large,
    };

    private static bool Harmless(IReadOnlyList<string> keys) => string.Join('+', keys) is "ctrl+a" or "ctrl+c" or "home" or "end" or "shift+home" or "shift+end" or "ctrl+home" or "ctrl+end" or "backspace" or "delete" or "left" or "right";

    /// <summary>Steps that bring up a window, now or after a while.</summary>
    public static bool Opens(Step step) => step is Step.Open or Step.Focus or Step.Web or Step.Go or Step.Snap or Step.Run or Step.System or Step.Curtain or Step.Scene;

    /// <summary>Steps that use the owner's desktop, so a click or a key of theirs in the window it is about means "let me".</summary>
    public static bool Hands(Step step) => step is Step.Click or Step.Type or Step.Pick or Step.Check or Step.Key or Step.Scroll or Step.Drag or Step.Point or Step.Write or Step.Hover or Step.PutBack
        or Step.Open or Step.Focus or Step.Close or Step.Snap or Step.Minimize or Step.Web or Step.Go or Step.Curtain
        or Step.Scene { Act: SceneAct.Open or SceneAct.Wrap } or Step.System { What: "showdesktop" };
}
