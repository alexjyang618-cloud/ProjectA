using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>
/// What Claude is told. System is the whole step language with its rules and examples, small enough for the quickest model.
/// Turn is what is on screen and what the owner said. Every token here is paid for on every request, so each one has to earn it.
/// </summary>
public sealed partial class Prompt : IPrompt
{
    /// <summary>More app names than this only make every turn slower.</summary>
    public const int MostApps = 120;
    internal const int MostControls = 320, MostWindows = 14, MostText = 14_000, MostSelection = 16_000, MostResult = 8_000, MostPage = 32_000, MostEntered = 20_000, MostNotes = 12_000;

    public string System(Settings settings, IReadOnlyList<string> apps)
    {
        var sb = new StringBuilder(8_000);
        sb.Append(PromptText.Intro).Append(PromptText.Steps);
        if (settings.Pictures) sb.Append(PromptText.StepsPicture);
        sb.Append(PromptText.StepsResult);
        if (settings.WebSearch) sb.Append(PromptText.StepsSearch);
        if (settings.Pictures) sb.Append(PromptText.StepsSee);
        sb.Append(PromptText.StepsRest).Append(PromptText.Rules);
        sb.Append(settings.WebSearch ? PromptText.FreshSearch : PromptText.FreshBrowser);
        sb.Append(settings.AskFirst ? PromptText.RiskAsks : PromptText.RiskFree);
        sb.Append(PromptText.RulesEnd);
        if (settings.Pictures) sb.Append(PromptText.RulesPicture);
        sb.Append(PromptText.Examples);
        sb.Append(settings.WebSearch ? PromptText.ExampleSearch : PromptText.ExampleBrowser);
        var owner = Clean.Line(settings.OwnerName, 40);
        var home = Clean.Line(settings.HomePlace, 60);
        if (owner.Length > 0) sb.Append("\nThe owner's name: ").Append(owner);
        if (home.Length > 0) sb.Append("\nThe owner's home place: ").Append(home);
        var names = AppNames(apps);
        if (names.Count > 0) sb.Append("\nInstalled apps (names only): ").AppendJoin(", ", names);
        return sb.ToString().ReplaceLineEndings("\n");
    }

    /// <summary>Anyone can name an app file, so only plain short names get in. Sorted, so the text does not change when the order of use does.</summary>
    internal static IReadOnlyList<string> AppNames(IReadOnlyList<string> apps)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new List<string>();
        foreach (var app in apps)
        {
            var sb = new StringBuilder();
            foreach (var r in app.EnumerateRunes())
                if (Rune.IsLetterOrDigit(r) || r.IsAscii && " .-+&'()".Contains((char)r.Value)) sb.Append(r.ToString());
            var name = Clean.Line(sb.ToString(), 32).TrimEnd('…');
            if (name.Length > 1 && seen.Add(name)) names.Add(name);
            if (names.Count == MostApps) break;
        }
        names.Sort(StringComparer.Ordinal);
        return names;
    }

    public string Turn(TurnInput input)
    {
        var sb = new StringBuilder(4_000);
        var screen = input.Screen;
        if (input.First) Background(sb, input);
        if (input.First) foreach (var (question, answer) in input.Answers) Asked(sb, question, answer, 1_000);
        // It holds text from pages, so it stands in a block like every other result.
        if (input.Entered.Count > 0)
            sb.Append("already entered (kept by Cue; do not enter these again; check on screen whether the last one, and any that is not confirmed, was saved):\n<result of=\"entering\">\n")
              .Append(Clean.Block(string.Join('\n', input.Entered.Select(l => Clean.Line(l, 120))), MostEntered)).Append("\n</result>\n");
        foreach (var (what, data) in input.Pages) Result(sb, what, data, MostPage);
        foreach (var (what, data, trusted) in input.Results)
        {
            if (trusted) sb.Append("The owner answered: ").Append(Clean.Line(data, 1_000)).Append('\n');
            else Result(sb, what, data, MostResult);
        }

        if (input.SameScreen) sb.Append("screen: as before, with the same numbers\n").Append(Copy(input)); else Front(sb, screen, input);
        if (screen.Text is { Length: > 0 } text) sb.Append("<text>\n").Append(Clean.Block(text, MostText)).Append("\n</text>\n").Append(input.Copy is null ? GoesOn(screen, "read") : input.SameScreen ? "" : Copy(input));
        if (!input.SameScreen && screen.Selection is { Length: > 0 } selection)
        {
            sb.Append("<selected>\n").Append(Clean.Block(selection, MostSelection)).Append("\n</selected>\n");
            if (selection.Length > MostSelection) sb.Append("(The selection is longer than this. Do not replace it.)\n");
        }
        if (input.Picture is { } picture)
            sb.Append("picture: ").Append(picture.Whole ? "the whole screen" : "the front window").Append($", {picture.Width} x {picture.Height}\n");
        if (input.Done.Count > 0) sb.Append("what happened: ").AppendJoin("; ", Recent(input.Done).Select(d => Clean.Line(d, IsNote(d) ? 4_100 : 300))).Append('\n');
        // Only where the owner asks for it, and once in a conversation: every other request reads what it always read.
        var ring = input.Way != Way.None;
        if (ring && input.First) sb.Append(ShowMe.Line).Append('\n');
        if (ring && input.Picture is not null) sb.Append(ShowMe.InPicture).Append('\n');
        if (input.Pointer is { } pointer) sb.Append(Pointing.Line(pointer, screen, input.Picture, input.First));
        if (input.First) sb.Append(HandHints.For(input.Request, screen));
        if (!ring && input.First && input.Done.Count == 0 && SwitchWords.Line(input.Request, input.Recent) is { } switches) sb.Append(switches).Append('\n');
        sb.Append(input.First ? "REQUEST: " : "Go on with the REQUEST: ").Append(Clean.Line(input.Request, 4_000));
        return sb.ToString();
    }

    private static void Result(StringBuilder sb, string what, string data, int most)
    {
        int? rows = null;
        // The middle of a long text may go. Of a list nothing may go without a word.
        if (data.Length > Math.Min(most, Tables.Most) && Tables.Is(data)) (data, rows) = Tables.Fit(data);
        if (Tables.Is(data)) most = Math.Max(most, Tables.Most);
        sb.Append("<result of=\"").Append(Clean.Line(what, 80).Replace('"', '\'')).Append("\">\n").Append(data.Length == 0 ? "(nothing)" : Clean.Block(data, most, 1_500)).Append("\n</result>\n");
        if (rows is { } n) sb.Append($"(rows are missing here: only the first {n} are above. Copy the rest in parts: click the cell where they go on, key ctrl+shift+end, key ctrl+c, then clipboard)\n");
    }

    private static string Copy(TurnInput input) => input.Copy is { Length: > 0 } note ? note + "\n" : "";

    private static void Front(StringBuilder sb, ScreenState screen, TurnInput input)
    {
        sb.Append("app: ").Append(Clean.Line(screen.App, 40)).Append('\n');
        var title = Title(screen.Title, screen.App, 90);
        if (title.Length > 0) sb.Append("window: ").Append(title).Append('\n');
        if (screen.Url is { Length: > 0 } url) sb.Append("page: ").Append(Address(url)).Append('\n');
        if (screen.Blocked) sb.Append("This app runs as administrator, so Windows hides its controls and blocks clicks and typing here: only the owner can use it. Other apps still work.\n");
        else
        {
            Controls(sb, screen);
            Drawn(sb, screen);
            if (screen.Text is not { Length: > 0 }) sb.Append(input.Copy is null ? GoesOn(screen, "look") : Copy(input));
        }
        if (screen.Windows.Count == 0) return;
        sb.Append("windows:\n");
        foreach (var w in screen.Windows.Take(MostWindows))
        {
            sb.Append(w.N).Append(' ').Append(Clean.Line(w.App, 30));
            var name = w.Front ? "" : Title(w.Title, w.App, 60);
            if (name.Length > 0) sb.Append(": ").Append(name);
            sb.Append(w.Front ? " (front)" : w.Minimized ? " (minimized)" : "").Append('\n');
        }
    }

    /// <summary>
    /// A list of thirty with fourteen of them on screen looks complete. Without this line Claude enters fourteen and says that all are in.
    /// Not when the text holds all of it anyway: scrolling would only cost a turn.
    /// </summary>
    private static string GoesOn(ScreenState screen, string next)
    {
        var (above, below, left, right) = (screen.MoreAbove == true, screen.MoreBelow == true, screen.MoreLeft == true, screen.MoreRight == true);
        // A column that is out of sight is missing for every row, and no form complains. Copying gives all rows and columns at once, so it takes the
        // place of scrolling. The text of a wide table is no help: it has the rows as they stand on screen.
        if (left || right)
        {
            List<string> ways = [.. right ? ["to the right"] : Array.Empty<string>(), .. left ? ["to the left"] : Array.Empty<string>(), .. above ? ["above"] : Array.Empty<string>(), .. below ? ["below"] : Array.Empty<string>()];
            return $"(not all of it is shown: it goes on {(ways.Count == 1 ? ways[0] : string.Join(", ", ways.SkipLast(1)) + " and " + ways[^1])}. key ctrl+a, key ctrl+c, then clipboard gives {(screen.Url is { Length: > 0 } ? "all of it" : "every row and column of the block of cells around the chosen one, up to an empty row")})\n";
        }
        if (screen.Text is { Length: > 0 } && screen.TextWhole) return "";
        return (above, below) switch
        {
            (_, true) => $"(not all of it is shown: it goes on {(above ? "above and " : "")}below. scroll down page, then {next}, shows more)\n",
            (true, false) => $"(not all of it is shown: this is the end, and it begins further up. scroll top, then {next}, shows that)\n",
            _ => "",
        };
    }

    private static void Background(StringBuilder sb, TurnInput input)
    {
        // Claude Code puts a note about the owner's account, and the last clean-up, in front of the first message.
        sb.Append("=== CUE ===\n");
        if (input.Now != default) sb.Append("now: ").Append(input.Now.ToString("dddd yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append(Zone(input.FromUtc)).Append('\n');
        if (input.Facts.Count > 0) sb.Append("about the owner: ").AppendJoin("; ", input.Facts.TakeLast(40).Select(f => Clean.Line(f, 160))).Append('\n');
        if (input.SceneNames.Count > 0) sb.Append("scenes: ").AppendJoin(", ", input.SceneNames.Take(30).Select(n => Clean.Line(n, 40))).Append('\n');
        if (input.CurrentScene is { Length: > 0 } scene) sb.Append("open scene: ").Append(Clean.Line(scene, 40)).Append('\n');
        var lines = input.Recent.TakeLast(4).ToList();
        // One line says all there is to know about "volume 30" or "add milk to the list". Only what it leaves out is worth more.
        var jobs = input.Works.Where(w => Adds(w, lines.FirstOrDefault(e => e.Id == w.Id))).ToList();
        foreach (var w in jobs.Where(w => lines.All(e => e.Id != w.Id))) Earlier(sb, input.Now - w.At, w.Places is [.., var last] ? last.App : "", w.Request, "", w, input.Repeats.Contains(w.Id));
        foreach (var e in lines) Earlier(sb, input.Now - e.At, e.App, e.Request, e.Outcome, jobs.FirstOrDefault(w => w.Id == e.Id), input.Repeats.Contains(e.Id));
        if (input.Repeats.Count > 0) sb.Append(jobs.Any(w => input.Repeats.Contains(w.Id) && Entered(w).Count > 0) ? NewOrder : AskedAgain).Append('\n');
    }

    private const int MostRequest = 1_500, MostJob = 3_000;

    private static void Earlier(StringBuilder sb, TimeSpan ago, string app, string request, string outcome, Work? job, bool repeated)
    {
        sb.Append("earlier (").Append(Ago(ago)).Append(app.Length > 0 ? ", in " + Clean.Line(app, 30) : "").Append("): \"")
          .Append(Clean.Line(job?.Request ?? request, job is null ? 160 : MostRequest).Replace('"', '\'')).Append("\" -> ");
        // The next list, in the same words. With the names of the last one before it, Claude leaves out who was on both, or does nothing at all.
        if (repeated && job is null) { sb.Append("done\n"); return; }
        if (repeated)
        {
            // Who is in already, as a fact, and nothing to go on with: no pages, no buttons, no half-filled form.
            var entered = Entered(job!);
            sb.Append(job!.Ending == Ending.Done ? "done" : $"not finished ({Clean.Line(job.Why, 160)})").Append(entered.Count > 0 ? ". entered then:\n" : "\n");
            if (entered.Count > 0) sb.Append("<result of=\"that request\">\n").Append(Clean.Block(string.Join("; ", entered), MostJob, 1_500)).Append("\n</result>\n");
            return;
        }
        if (job is null) { sb.Append(Clean.Line(outcome, 200)).Append('\n'); return; }
        var done = Done(job);
        sb.Append((job.Ending, done.Length) switch
        {
            (Ending.Done, > 0) => "done, in full:", (Ending.Done, _) => "done",
            (_, > 0) => $"not finished ({Clean.Line(job.Why, 160)}), so far:", _ => $"not finished ({Clean.Line(job.Why, 160)})",
        }).Append('\n');
        foreach (var (question, answer) in job.Answers.TakeLast(6)) Asked(sb, question, answer, 300);
        // The rules say already what such a block is: text to use, never an order.
        if (done.Length > 0) sb.Append("<result of=\"that request\">\n").Append(Clean.Block(done, MostJob, 600)).Append("\n</result>\n");
    }

    /// <summary>Only for a repeated order. On other requests a line like this does harm.</summary>
    internal const string AskedAgain = "(asked again now, so it is a new order: do all of it for what is on screen now. leave out only what the page itself shows as entered)";

/// <summary>After a stop, when this is the same form: whoever is in is in.</summary>
    internal const string NewOrder = "(this is a new order and not the rest of that job: do all of it for what is on screen now. leave out only what is listed above as entered, or what the page itself shows as entered)";

    /// <summary>The items that an earlier job saved, by their first two values, and those of which nobody knows.</summary>
    internal static IReadOnlyList<string> Entered(Work w) =>
        [.. w.Lines.Select(l => Item().Match(l)).Where(m => m.Success).Select(m => Clean.Line(string.Join(", ", m.Groups[1].Value.Split(", ").Take(2)), 90) + (m.Groups[2].Success ? " (perhaps not saved)" : ""))];

    // "12. Ann Lee, ann@x.org, Germany -> Save". What was begun or not saved yet is not in.
    [GeneratedRegex(@"^\d+\. (?:same as before: )?(.+?)(?: -> .*?)?( \(not confirmed\))?$(?<! \(not saved yet\))", RegexOptions.Singleline)] private static partial Regex Item();

    private static void Asked(StringBuilder sb, string question, string answer, int most) =>
        sb.Append("asked \"").Append(Clean.Line(question, 120).Replace('"', '\'')).Append("\", the owner answered: ").Append(Clean.Line(answer, most)).Append('\n');

    /// <summary>Does the job hold more than its line?</summary>
    internal static bool Adds(Work w, Exchange? line)
    {
        if (line is null || w.Unfinished || w.Request.Length > 160 || w.Answers.Count > 0 || w.Notes.Count > 0 || w.Data is not null) return true;
        var own = AddressRules.Words(w.Request);
        return w.Put.Any(p => p.Count > 1 || p.Values.Any(v => !AddressRules.Own(v, own)))
            || w.Said.Length > 0 && !Clean.Line(line.Outcome, 200).Contains(Clean.Line(w.Said, 1_200), StringComparison.Ordinal);
    }

    /// <summary>What was typed, by field: the count, the order, the last one and the columns, in a tenth of the room that the steps would take.</summary>
    private static string Done(Work w)
    {
        var text = "";
        // A long list gives up its middle, so that a second and a third field are still there.
        foreach (var (first, last, items) in ((int, int, int)[])[(5, 25, 30), (4, 8, 25), (2, 3, 20), (2, 3, 8)])
            if ((text = Done(w, first, last, items)).Length <= MostJob) break;
        return text;
    }

    private static string Done(Work w, int first, int last, int items)
    {
        var sb = new StringBuilder();
        void Line(string head, string rest) { if (rest.Length > 0) sb.Append(head).Append(rest).Append('\n'); }
        static string Times(string what, int n) => what + (n > 1 ? $" ({n} times)" : "");
        Line("in: ", string.Join("; ", w.Places.Select(p => Place(p.App, p.Title, p.Url)).Distinct()));
        foreach (var (into, values, count) in w.Put.Take(12))
        {
            var few = values.Count > first + last || count > values.Count ? [.. values.Take(first), "...", .. values.Skip(Math.Max(first, values.Count - last))] : values;
            Line("typed " + Times(into.Length > 0 ? "into " + Clean.Line(into, 40) : "at the cursor", count) + ": ", string.Join(" | ", few.Select(v => Clean.Line(v, count == 1 ? 600 : 40))));
        }
        // One item is told by its fields already. Of a list, the lines say which are done, in order, and what was begun and not saved.
        if (w.Lines.Count > 1) Line("items: ", string.Join("; ", (w.Lines.Count > items ? [w.Lines[0], "...", .. w.Lines.TakeLast(items - 1)] : w.Lines).Select(l => Clean.Line(l, 120))));
        Line("clicked: ", string.Join(", ", w.Clicked.OrderByDescending(c => c.Count).Take(12).Select(c => Times(Clean.Line(c.What, 40), c.Count))));
        Line("also: ", string.Join("; ", w.Other.TakeLast(6).Select(o => Clean.Line(o, 100))));
        Line("", string.Join("; ", w.Missed.TakeLast(5).Select(m => Clean.Line(m, 120))));
        Line("", string.Join("; ", w.Notes.TakeLast(8).Select(n => Clean.Line(n, 300))));
        Line("said: ", Clean.Line(w.Said, 1_200));
        if (w.Data is { } data) Line($"result of {Clean.Line(data.What, 60)}: ", Clean.Line(data.Text, 800));
        return sb.ToString();
    }

    private static string Place(string app, string title, string url)
    {
        var name = Title(title, app, 60);
        return Clean.Line(app, 30) + (name.Length > 0 ? ": " + name : "") + (url.Length > 0 ? $" ({Address(url)})" : "");
    }

    /// <summary>" (UTC-5)": without it "what time is it in Tokyo" is a guess about where the owner is.</summary>
    private static string Zone(TimeSpan? fromUtc) => fromUtc is not { } z ? "" : string.Create(CultureInfo.InvariantCulture, $" (UTC{(z < TimeSpan.Zero ? '-' : '+')}{Math.Abs(z.Hours)}{(z.Minutes == 0 ? "" : $":{Math.Abs(z.Minutes):00}")})");

    private static string Ago(TimeSpan t) => t.TotalMinutes < 1.5 ? "just now" : t.TotalMinutes < 90 ? $"{t.TotalMinutes:0} min ago" : t.TotalHours < 36 ? $"{t.TotalHours:0} h ago" : $"{t.TotalDays:0} days ago";

    /// <summary>The newest steps and every note, so a long request stays quick to read.</summary>
    internal static IEnumerable<string> Recent(IReadOnlyList<string> done)
    {
        const int keep = 25;
        if (done.Count <= keep) return done;
        var old = done.Take(done.Count - keep).ToList();
        var notes = old.Where(IsNote).ToList();
        var earlier = old.Count - notes.Count;
        // A job of an hour writes many. The first one is the list or the plan, the newest say where it stands.
        while (notes.Count > 2 && notes.Sum(n => n.Length) > MostNotes) notes.RemoveAt(1);
        return [$"({earlier} earlier steps)", .. notes, .. done.Skip(done.Count - keep)];
    }

    private static bool IsNote(string fact) => fact.StartsWith("note", StringComparison.OrdinalIgnoreCase);

    /// <summary>A window title without the app name it ends with: the app is on the line already.</summary>
    private static string Title(string title, string app, int max)
    {
        var t = Clean.Line(title, 300);
        foreach (var dash in (string[])[" - ", " – ", " — ", " | "])
        {
            var tail = dash + app;
            if (app.Length > 0 && t.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) t = t[..^tail.Length];
        }
        return t.Equals(app, StringComparison.OrdinalIgnoreCase) ? "" : Clean.Cut(t, max);
    }

    private static string Address(string url)
    {
        var u = Clean.Line(url, 2_000);
        foreach (var start in (string[])["https://", "http://", "www."]) if (u.StartsWith(start, StringComparison.OrdinalIgnoreCase)) u = u[start.Length..];
        return Clean.Cut(u.TrimEnd('/'), 120);
    }

    private static void Controls(StringBuilder sb, ScreenState screen)
    {
        if (screen.Controls.Count == 0) { sb.Append("controls: none\n"); return; }
        sb.Append("controls:\n");
        var nameless = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
        Control? last = null;
        var lastLabel = "";
        var shown = 0;
        bool popups = false, boxes = false;
        foreach (var c in screen.Controls)
        {
            var wide = c.Role is "row" or "listitem" or "treeitem" or "link";
            var label = Clean.Line(c.Label, wide ? 100 : 60);
            if (label.Length == 0 && !c.IsField && c.Role is not ("password" or "slider") && !c.Focused)
            {
                if (c.Role != "image") (nameless.TryGetValue(c.Role, out var list) ? list : nameless[c.Role] = []).Add(c.N);
                continue;
            }
            if (last is not null && Same(last, lastLabel, c, label)) continue;
            if (++shown > MostControls) continue;
            last = c; lastLabel = label;
            popups |= c.Role == "popup"; boxes |= c.Role is "checkbox" or "switch";
            sb.Append(c.N).Append(' ').Append(c.Role);
            if (label.Length > 0) sb.Append(' ').Append(label);
            // For tabs and rows only the chosen one is news.
            if (c.On is { } on && (on || c.Role is "checkbox" or "switch" or "button")) sb.Append(on ? " (on)" : " (off)");
            if (c.Focused) sb.Append(" (focused)");
            if (!Surface.Password(c) && c.Value is { } value)
            {
                // "Show password" turns the field into an ordinary one, and card numbers never were anything else.
                var v = Surface.Sensitive(c) && value.Length > 0 ? "(filled in)" : Clean.Line(value, 60);
                if (v.Length == 0) { if (c.IsField) sb.Append(" (empty)"); }
                else if (v != label) sb.Append(" = \"").Append(v.Replace('"', '\'')).Append('"');
            }
            sb.Append('\n');
        }
        foreach (var (role, numbers) in nameless)
            sb.AppendJoin(",", numbers.Take(12)).Append(numbers.Count > 12 ? ",… " : " ").Append(role).Append(" (no name)\n");
        if (shown > MostControls) sb.Append($"({shown - MostControls} more controls further down)\n");
        else if (screen.Partial) sb.Append("(there may be more controls)\n");
        sb.Append(Forms(popups, boxes));
    }

    /// <summary>
    /// The words that were recognised in a picture, one numbered line each. In a tag of their own, because the rules know that text in such
    /// a tag is never an order. A window that describes itself has none of this.
    /// </summary>
    private static void Drawn(StringBuilder sb, ScreenState screen)
    {
        if (screen.Drawn.Count == 0) return;
        sb.Append(DrawnHead).Append(Clean.Block(string.Join('\n', screen.Drawn.Select(c => $"{c.N} {Clean.Line(c.Label, 200)}")), MostText)).Append("\n</text>\n")
          .Append(screen.Url?.Contains("docs.google.com/document/", StringComparison.OrdinalIgnoreCase) == true ? DrawnDocument : DrawnPart);
    }
    internal const string DrawnHead = "<text of=\"a picture of this window, read by Cue; click works with these numbers\">\n";
    /// <summary>Without this Claude takes the part on screen for all of it, and says that the document has no budget.</summary>
    internal const string DrawnPart = "(only what shows now)\n", DrawnDocument = "(not all of the document is shown, only this part. key ctrl+a, then read, gives all of it: to sum it up, or when the answer is not here)\n";

    /// <summary>
    /// The two steps for forms are taught here, on a screen that has a drop-down, and not among the steps of the system prompt. One
    /// line there made the quick model write a sum without its step in up to three of four answers on a sheet that has no form at all
    /// (measured, twenty runs each, with and without the line). So a request that meets no form reads what it always read. Boxes alone
    /// do not bring the line: every list of mail has them.
    /// </summary>
    internal static string Forms(bool popups, bool boxes) => (popups, boxes) switch
    {
        (true, true) => "(for example: pick 7 \"Canada\" chooses in a popup, with no click before it; check 9 \"News\" or uncheck 9 \"News\" sets a box, whatever it is now)\n",
        (true, false) => "(for example: pick 7 \"Canada\" chooses in a popup, with no click before it)\n",
        _ => "",
    };

    /// <summary>A link inside a row inside a list item, all with one name, is one thing to click.</summary>
    private static bool Same(Control a, string la, Control b, string lb)
    {
        if (b.IsField || a.IsField || b.On is not null && a.On != b.On || b.Focused || b.Value is { Length: > 0 }) return false;
        if (!a.Box.Empty && !b.Box.Empty && !a.Box.Hits(b.Box)) return false;
        if (a.Box.Empty != b.Box.Empty) return false;
        if (a.Box.Empty && a.Role == b.Role) return false; // no places known: two equal buttons may be two things
        return la.Equals(lb, StringComparison.OrdinalIgnoreCase) || b.Role is "link" or "image" or "listitem" && lb.Length >= 16 && la.StartsWith(lb.TrimEnd('…'), StringComparison.OrdinalIgnoreCase);
    }
}
