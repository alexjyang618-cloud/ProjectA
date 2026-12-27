using System.Text.RegularExpressions;
using Cue.Core.Claude;

namespace Cue.Core.Language;

/// <summary>
/// One yes for the Submit of a job with many items. Thirty people in a form with a Submit button were thirty questions, and the first
/// one nobody answered ended the job. The owner decided: when they asked for several items, the question says that it is asked once.
/// The yes is for the form the owner saw (<see cref="FormSeen"/>) and not for a place: whatever is new there asks again. Everything that
/// is not a plain form goes on being asked about each time, and whatever cannot be made out for sure counts as not plain.
/// </summary>
public sealed partial class Safety
{
    internal const string Once = "I won't ask again for this button during this job.";
    internal const string Changed = "The page has changed, so I ask again.";

    /// <summary>The forms the owner has said yes to, for each button. The runner only goes on after a yes; a no ends the request, and with it all of this.</summary>
    private readonly Dictionary<string, List<FormSeen>> agreed = [];
    /// <summary>What was filled in on each page since something was last submitted there, and all that was submitted.</summary>
    private readonly Dictionary<string, SortedDictionary<string, string>> entries = [];
    private readonly HashSet<string> submitted = [];
    /// <summary>What drop-downs and boxes showed on a page before its first yes: an empty form goes back to that.</summary>
    private readonly Dictionary<string, HashSet<string>> shown = [];
    private readonly OwnValues own = new();
    /// <summary>The request goes on with one that was about several items ("now do the rest").</summary>
    private bool goesOnWithSeveral;
    private (string Button, FormSeen Form)? offered;
    /// <summary>What the last step changed here, in case it turns out not to have happened.</summary>
    private (string Page, SortedDictionary<string, string>? Entries, string? Submitted)? undo;

    public void Several() { lock (gate) goesOnWithSeveral = true; }

    /// <summary>A click that missed has handed nothing in, and a text that did not get there is not filled in.</summary>
    public void Missed(Step step, ScreenState seen)
    {
        lock (gate)
        {
            if (undo is not { } u || u.Page != PageOf(seen)) return;
            if (u.Entries is null) entries.Remove(u.Page); else entries[u.Page] = u.Entries;
            if (u.Submitted is not null) submitted.Remove(u.Submitted);
            undo = null;
        }
    }

    private void ForgetRepeats() { agreed.Clear(); entries.Clear(); submitted.Clear(); shown.Clear(); own.Clear(); goesOnWithSeveral = false; offered = null; undo = null; }

    /// <summary>
    /// The owner's words decide and not how much was entered by now: a page can make Claude fill a form in twice, but it cannot say
    /// "everyone on this list". And the first question has to know already, because it says what the yes is for.
    /// </summary>
    private bool ManyItems => PlainWords(TierPolicy.Folded(request)) && (goesOnWithSeveral || TierPolicy.ListJob(TierPolicy.Folded(request)));

    /// <summary>These words are about entering several items somewhere, and about nothing that costs, deletes, sends or signs.</summary>
    internal static bool SeveralPlain(string words) => TierPolicy.Folded(words) is var text && PlainWords(text) && TierPolicy.ListJob(text);

    /// <summary>Apart from the choice of the model on purpose: that one may take any wording for a list, this one must not.</summary>
    private static bool PlainWords(string text) =>
        !Weighty().IsMatch(text) && !RiskyWords.Names(Moving().Replace(RiskyWords.Fold(text), " "), FormSeen.Strong) && !Myself().IsMatch(text) && (!OneThing().IsMatch(text) || Each().IsMatch(text));

    /// <summary>In a job, a window that was filled in since the last Submit is the next form and no question about that one.</summary>
    private bool NextItem(ScreenState seen) => ManyItems && PageOf(seen) is { } page && Entered(page).Length > 0;

    /// <summary>Called for a plain click only: no key, no place in a picture, no entry of a list.</summary>
    private Verdict Repeated(Step.Click step, ScreenState seen, Verdict v)
    {
        if (v.Ruling != Ruling.Ask || asking != Risk.Submit || step.Kind != ClickKind.Single || step.Held != HeldKey.None || !ManyItems) return v;
        if (seen.Find(step.N) is not { } c || !PlainSubmit(c, seen) || PageOf(seen) is not { } page) return v;
        var button = page + "\n" + RiskyWords.Fold(c.Label);
        var filled = Entered(page);
        if (filled.Length == 0 || submitted.Contains(button + "\n" + filled)) return v;
        if (entries[page].Values.Any(x => x.StartsWith(Risky, StringComparison.Ordinal))) return v;
        var form = FormSeen.Of(seen, own, shown.GetValueOrDefault(page));
        if (!agreed.TryGetValue(button, out var forms))
        {
            // The owner reads "Submit in crm.example" and has heard the promise: it is not made again for another page of that site.
            var known = agreed.Where(a => SameSite(a.Key, button)).SelectMany(a => a.Value).ToList();
            if (known.Count > 0)
            {
                if (!FormSeen.IsGrave(page) && known.Min(f => form.NewsSince(f, own)) != News.Grave) offered = (button, form);
                return v with { What = $"{v.What} {Changed}" };
            }
            offered = (button, form);
            return v with { What = $"{v.What} {Once}" };
        }
        var news = forms.Min(f => form.NewsSince(f, own));
        if (news == News.None) return Verdict.Allow;
        // Another yes takes in what is only new. What speaks of money, deleting and the like is asked about every time.
        if (news == News.Some) offered = (button, form);
        return v with { What = $"{v.What} {Changed}" };
    }

    /// <summary>Buttons of one name on the same site or in the same program. The key is the page, a line break and the name.</summary>
    private static bool SameSite(string a, string b)
    {
        return Name(a) == Name(b) && Site(a) == Site(b);
        static string Name(string key) => key[(key.LastIndexOf('\n') + 1)..];
        static string Site(string key) => key.IndexOf("://", StringComparison.Ordinal) is > 0 and var at ? key[(at + 3)..].Split('/', '#', '\n')[0] : key.Split('\n')[0];
    }

    /// <summary>A click on such a button uses up what was filled in, whether it was asked about or not: once more needs something new.</summary>
    private void Submitted(Step.Click step, ScreenState seen)
    {
        if (seen.Find(step.N) is not { } c || !SubmitName(c.Label) || PageOf(seen) is not { } page) return;
        var key = page + "\n" + RiskyWords.Fold(c.Label) + "\n" + Entered(page);
        if (submitted.Add(key)) undo = undo is { } u ? u with { Submitted = key } : (page, null, key);
        entries.Remove(page);
    }

    /// <summary>Called before a step is remembered.</summary>
    private void KeepForUndo(ScreenState seen) => undo = PageOf(seen) is { } page ? (page, entries.TryGetValue(page, out var all) ? new(all, StringComparer.Ordinal) : null, null) : null;

    private const string Risky = "\u0001";

    /// <param name="chosen">It was chosen or ticked, so its name says what the form will do.</param>
    private void Entry(ScreenState seen, string label, string value, bool chosen = false)
    {
        if (PageOf(seen) is not { } page || Finding().IsMatch(RiskyWords.Fold(label))) return;
        if (!agreed.Keys.Any(b => b.StartsWith(page + "\n", StringComparison.Ordinal)))
            (shown.TryGetValue(page, out var before) ? before : shown[page] = []).UnionWith(FormSeen.StatesOf(seen));
        if (chosen && FormSeen.IsStrong(value is "on" or "off" ? label : value)) value = Risky + value;
        (entries.TryGetValue(page, out var all) ? all : entries[page] = new(StringComparer.Ordinal))[label] = value;
    }

    /// <summary>Text for a field that is known. One that ends with Enter may have handed the form in, and an empty one takes away what was there.</summary>
    private void Entry(ScreenState seen, Control? field, string text)
    {
        if (PageOf(seen) is not { } page) return;
        if (text.Contains('\n') && (field?.Role != "textarea" || text.TrimEnd(' ', '\t').EndsWith('\n'))) { entries.Remove(page); return; }
        if (text.Trim().Length > 0) own.Add(text.Trim(), typed: true);
        if (field is null or { Role: "search" }) return;
        if (text.Trim().Length > 0) Entry(seen, field.Label, text.Trim());
        else if (entries.TryGetValue(page, out var all)) all.Remove(field.Label);
    }

    /// <summary>These may hand the form in, load the page anew or take away what was typed.</summary>
    private void Pressed(string[] keys, ScreenState seen)
    {
        if (PageOf(seen) is { } page && (keys[^1] is "enter" or "space" or "delete" or "backspace" or "f5" || string.Join('+', keys) is "ctrl+r" or "ctrl+x" or "ctrl+z" or "alt+left" or "alt+right")) entries.Remove(page);
    }

    private string Entered(string page) => entries.TryGetValue(page, out var all) ? string.Join('\n', all.Select(e => $"{e.Key}={e.Value}")) : "";

    /// <summary>
    /// The site and the path of its page, without what stands behind "?": <see cref="FormSeen"/> looks at that. A part behind "#" can be a page
    /// of its own, so it counts. A program is known by its window. Null: a browser that does not tell its address.
    /// </summary>
    private static string? PageOf(ScreenState s)
    {
        if (s.Url is not { Length: > 0 } url) return Surface.Browser(s) ? null : $"{s.Exe.ToLowerInvariant()}\n{s.Handle}";
        return Uri.TryCreate(url.Contains("://", StringComparison.Ordinal) ? url : "https://" + url, UriKind.Absolute, out var u) ? $"{u.Scheme}://{u.Authority}{u.AbsolutePath.TrimEnd('/')}{u.Fragment}" : null;
    }

    /// <summary>Nothing about this button or this page speaks of more than handing in a form.</summary>
    private static bool PlainSubmit(Control c, ScreenState seen)
    {
        if (c.Role != "button" || !SubmitName(c.Label)) return false;
        // Two of one name: nobody can say which one the yes was for.
        if (seen.Controls.Count(o => o.Role == "button" && RiskyWords.Fold(o.Label) == RiskyWords.Fold(c.Label)) != 1) return false;
        if (Surface.Money(seen) || Surface.Account(seen) || Surface.Vault(seen) || Surface.Mail(seen) || Surface.Chat(seen) || Surface.Compose(seen)) return false;
        if (seen.Controls.Any(o => Surface.Password(o) || Surface.Sensitive(o)) || Total(seen).Length > 0) return false;
        if (FormSeen.SaysRisk(seen)) return false;
        // Without its words nobody knows what the page says about it.
        return seen.Text is { Length: > 0 } && Dialogs.Consequence(c.Label, seen) is null && !Dialogs.Grave(seen);
    }

    /// <summary>"Submit", "Submit and add another". Not "Submit payment", "Send request", "Sign", "Apply now" or "Set new password".</summary>
    private static bool SubmitName(string label) => PlainName().IsMatch(RiskyWords.Fold(label));

    [GeneratedRegex(@"^(?:submit|einreichen|soumettre|submeter|indienen)(?: (?:and|und|et|y|e|en|och|og|add|start|create|new|next|another|one|more|a|the|this|form|formular|response|entry|record|item|row|person))*$")] private static partial Regex PlainName();
    /// <summary>Looking something up fills nothing in, and neither does ticking everything that is there.</summary>
    [GeneratedRegex(@"^(?:search|find|filter|such\w*|filtern?|recherche\w*|chercher|filtrer|busca\w*|filtra\w*|cerca|zoek\w*|sok|szukaj|select all|check all|mark all|select|all|alle(?:s)? (?:auswahlen|selecteren)|tout selectionner|seleccionar todo|seleziona tutto)\b")] private static partial Regex Finding();
    /// <summary>An order with one of these gets a question each time. Too many words here cost questions, too few cost more.</summary>
    [GeneratedRegex(@"\b(?:refund\w*|re-?pay\w*|pay(?:s|ing|ment|ments|out|outs)?|paid|(?<!\bin (?:\w+ )?)order(?:s|ed|ing)?|bids?|bidding|buy\w*|purchas\w*|sell\w*|delet\w*|remov\w*|eras\w*|wip(?:e|es|ing)|cancel\w*|terminat\w*|clos(?:e|es|ing)|admin\w*|sign(?:s|ed|ing|ature|atures)?|appl(?:y|ies|ied|ying|ication|ications)|messag\w*|sends?|sending|sent|post(?:s|ed|ing)?(?! ?codes?\b)|publish\w*|tweet\w*|shar(?:e|es|ing)|invit\w*|unsubscrib\w*|subscri\w*|donat\w*|charg(?:e|es|ing)|invoic\w*|bill(?:s|ing)?|withdraw\w*|deposit\w*|funds?|money|transfer\w* (?:of )?[$€£\d]|book(?:s|ing|ings)?|reserv\w*|approv\w*|grant\w*|authori[sz]\w*|permission\w*|agree\w*|consent\w*|vot(?:e|es|ing)|resign\w*|block\w*|ban|bans|deactivat\w*|disabl\w*|passwords?|bank\w*|transfers|wir(?:e|es|ed|ing)|payroll|salar(?:y|ies)|wages?|loans?|credits?|debits?|iban|lay-? ?offs?|laid off|dismiss\w*|fir(?:e|ed|ing)|access|rights|roles?|privileg\w*)\b")] private static partial Regex Weighty();
    /// <summary>"Transfer the names into the form" moves no money, and a post code is not posted.</summary>
    [GeneratedRegex(@"\btransfer\b|\bpost(?= codes?\b)")] private static partial Regex Moving();
    /// <summary>"Type in the code from the list on the screen": one thing, although there is a list.</summary>
    [GeneratedRegex(@"\b(?:type|enter|put|add|fill|copy|input|key|log|record|register|import)(?: in)? (?:the|this|that|my|a|an) (?:[\w'-]+ ){0,2}?(?!(?:list|data|roster|table|people|info|information|details|content|contents|staff|team|rest|sheet|spreadsheet|everything|everyone)\b)[\w'-]+(?<!s) (?:from|off|on|in) ")] private static partial Regex OneThing();
    /// <summary>"Register me for every course": the owner is the one that is entered, each time, and nobody hands that in unasked.</summary>
    [GeneratedRegex(@"\b(?:register|sign|enrol|enroll|enter|put|add|book|list|log|record|type|fill|key|input)(?: (?:in|up|down))? (?:me|myself|us|ourselves|my (?:own )?(?:name|names|e-?mail|address|phone|number|details|data|info|information|application|bid|offer|vote|answer|answers|signature))\b|\bmyself\b")] private static partial Regex Myself();
    [GeneratedRegex(@"\b(?:each|every|everyone|everybody|everything|all)\b")] private static partial Regex Each();
}
