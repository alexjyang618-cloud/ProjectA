using System.Text.RegularExpressions;
using Cue.Core.Pc;

namespace Cue.Core.Session;

/// <summary>A command names no app that is there, but nearly one that is. Words is the command with that name in it.</summary>
/// <param name="Sure">The owner has confirmed this pair often enough: nobody has to be asked.</param>
public sealed record Mistaken(string Heard, string Name, string Words, bool Sure);

public sealed partial class Router
{
    // ---- names that were misheard ----

    /// <summary>
    /// "Close via" where no window and no app is called via, and Dia is open. Only for a whole command that has the name of an app and
    /// nothing else. Null: nothing is wrong with the name, or nobody can say which one was meant. Ask only when <see cref="Match"/> gave null.
    /// </summary>
    public Mistaken? Misheard(string words, ScreenState? screen)
    {
        var installed = apps();
        // Before the first scan a word that is not found may still be an app.
        if (names is null || screen is null || installed.Count == 0) return null;
        var low = Spoken.Phrase(Spoken.Clean(Correcting().Replace(Spoken.Clean(words), "")));
        var open = OfWindow().Match(low);
        var m = open.Success ? open : OfApp().Match(low);
        if (!m.Success) return null;
        var heard = m.Groups["x"].Value;
        var parts = Spoken.Tokens(heard);
        if (Spoken.Compact(heard) is not { Length: >= 2 and <= 30 } key || parts.Any(p => NoApp.Contains(p) || p.All(char.IsAsciiDigit)) || parts.All(AppMatch.IsGeneral)) return null;

        List<string> here = [.. screen.Windows.Select(w => w.App).Where(a => a.Length > 0).Distinct()], all = [.. here, .. installed];
        if (AppMatch.IsName(heard, all) || Named(heard) is not null || OnScreen(key, screen, open.Success)) return null;
        // What stands after "open" can be a folder, a site or a page of the settings just as well.
        if (!open.Success && (KnownPlaces.Find(heard, out _) is not null || Pc.Sites.Home(heard) is not null || Pages.ContainsKey(heard))) return null;

        // Only a window that is open can be closed or moved.
        var from = open.Success ? here : all;
        var pair = names.Of(heard);
        var known = pair is null ? null : from.FirstOrDefault(a => AppMatch.Core(a) == AppMatch.Core(pair.Meant));
        if ((known ?? AppMatch.Near(heard, from)) is not { } name || names.Refused(heard, name)) return null;
        var x = m.Groups["x"];
        return new(heard, name, Spoken.Upper(low[..x.Index] + name + low[(x.Index + x.Length)..]), known is not null && pair!.Times >= NameBook.Sure);
    }

    /// <summary>The word is something in sight: a document ("data.xlsx"), a tab of the browser, or, where it is not about a window, any button.</summary>
    private static bool OnScreen(string key, ScreenState s, bool window) =>
        s.Windows.Any(w => Spoken.Compact(FileEnd().Replace(TitleEnd().Replace(w.Title.TrimStart('*', ' '), ""), "")) == key && Spoken.Compact(w.App) != key)
        || s.Controls.Any(c => (!window || c.Role == "tab" && HasTabs(s)) && Spoken.Compact(c.Label) == key);

    /// <summary>With one of these it is no app, or more than the name of one.</summary>
    private static readonly HashSet<string> NoApp =
        ["a", "an", "the", "my", "your", "our", "his", "her", "their", "this", "that", "these", "those", "it", "them", "some", "any", "all", "every", "everything", "anything", "something", "one", "ones", "other", "others", "another", "both", "each", "new", "up", "down", "out",
         "and", "or", "then", "except", "but", "not", "of", "in", "on", "to", "for", "with", "from", "at", "by", "about", "is", "as", "tab", "tabs", "window", "windows", "app", "apps", "mode", "door", "me", "you", "us", "here", "there", "now", "again"];

    // ---- "my browser" ----

    internal static bool IsBrowserExe(string exe) => Browsers.Contains(exe);

    /// <summary>
    /// "My browser" is a window and not a name: the browser that is open, and of several the one in front or last used. Closing one is
    /// only done where there is no choice at all; otherwise Claude sees the windows and asks.
    /// </summary>
    private void Role()
    {
        const string role = "(?<w>the |my |this )?(?<d>default )?(web |internet )?browser( window)?";
        const string half = "( side| half)?( of (the|my) screen)?";
        When($"(close|quit|exit) {role}", (m, now) => RoleOf(m, now, 'c', n => new Step.Close(n)));
        When($"minimi[sz]e {role}", (m, now) => RoleOf(m, now, 'm', n => new Step.Minimize(n)));
        When($"maximi[sz]e {role}", (m, now) => RoleOf(m, now, 'm', n => new Step.Snap(n, Slot.Full)));
        When($"(put|snap|move) {role} (on|to)( the)? (?<way>left|right){half}", (m, now) => RoleOf(m, now, 'm', n => new Step.Snap(n, m.Groups["way"].Value == "left" ? Slot.Left : Slot.Right)));
        When($"((switch|change|go back|go) (over )?to|focus( on)?|show me|bring up) {role}", (m, now) => RoleOf(m, now, 'f', n => new Step.Focus(n)));
    }

    /// <param name="act">c: it closes. f: it comes to the front. m: anything else.</param>
    private Step? RoleOf(Match m, Now now, char act, Func<int, Step> step)
    {
        if (now.Screen is not { Windows: { Count: > 0 } windows } s) return null;
        string Exe(OpenWindow w) => w.Exe.Length > 0 ? w.Exe : w.Front || w.Handle == s.Handle ? s.Exe : "";
        var open = windows.Where(w => !w.WebApp && Browsers.Contains(Exe(w))).OrderBy(w => w.N).ToList();
        var front = open.FirstOrDefault(w => w == now.Front);
        if (m.Groups["w"].Value == "this ") return front is null ? null : step(front.N);
        var first = m.Groups["d"].Success || open.Select(Exe).Distinct().Skip(1).Any() ? browser?.Invoke() : null;
        if (m.Groups["d"].Success)
        {
            if (string.IsNullOrEmpty(first)) return null;
            open = [.. open.Where(w => Exe(w) == first)];
            if (front is not null && !open.Contains(front)) front = null;
        }
        if (open.Count == 0)
            // A program that hides its name could be one, and so could a window that found no room in the list.
            return windows.Count >= 24 || windows.Any(w => Exe(w).Length == 0) ? null : act == 'f' ? new Step.Open("browser") : new Step.Say(m.Groups["d"].Success ? "Your default browser is not open." : "No browser is open.");

        var last = front ?? open[0];
        if (open.Select(Exe).Distinct().Skip(1).Any())
        {
            // Nobody asks for what is in front already.
            if (act == 'f' && front is not null) last = open.FirstOrDefault(w => Exe(w) == first && Exe(w) != Exe(front)) ?? open.First(w => Exe(w) != Exe(front));
            if (act == 'c' && front is null && Exe(last) != first) return null;
        }
        return act == 'c' && open.Count(w => Exe(w) == Exe(last)) > 1 ? null : step(last.N);
    }

    [GeneratedRegex(@"^((close|quit|exit|minimi[sz]e|maximi[sz]e) (?<x>\S+( \S+){0,2}?)( window| app)?|(put|snap|move) (?<x>\S+( \S+){0,2}?)( window| app)? (on|to)( the)? (left|right)( side| half)?( of (the|my) screen)?)$", RegexOptions.ExplicitCapture)]
    private static partial Regex OfWindow();
    /// <summary>Not "go to" and "show me": what follows them is mostly a place in a page.</summary>
    [GeneratedRegex(@"^(open( up)?|launch|start|fire up|(switch|go back) (over )?to|focus( on)?) (?<x>\S+( \S+){0,2}?)( window| app)?$", RegexOptions.ExplicitCapture)]
    private static partial Regex OfApp();
    [GeneratedRegex(@" [-–—|] .*$")] private static partial Regex TitleEnd();
    [GeneratedRegex(@"\.\w{1,5}$")] private static partial Regex FileEnd();
}
