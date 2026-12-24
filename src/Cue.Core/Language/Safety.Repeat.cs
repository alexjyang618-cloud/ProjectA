using System.Text.RegularExpressions;
using Cue.Core.Claude;

namespace Cue.Core.Language;

/// <summary>
/// One yes for the Submit of a job with many items. Thirty people in a form with a Submit button were thirty questions, and the first
/// one nobody answered ended the job. The owner decided: when they asked for several items, the question says that it is asked once,
/// and the yes then holds for that very button on that very page until the request is over. Everything that is not a plain form goes
/// on being asked about each time, and whatever cannot be made out for sure counts as not plain.
/// </summary>
public sealed partial class Safety
{
    internal const string Once = "I won't ask again for this button during this job.";

    /// <summary>Buttons the owner has been asked about once for all. The runner only goes on after a yes; a no ends the request, and with it all of this.</summary>
    private readonly HashSet<string> agreed = [];
    /// <summary>What was filled in on each page since something was last submitted there, and all that was submitted.</summary>
    private readonly Dictionary<string, SortedDictionary<string, string>> entries = [];
    private readonly HashSet<string> submitted = [];
    /// <summary>The request goes on with one that was about several items ("now do the rest").</summary>
    private bool goesOnWithSeveral;
    private string? offered;

    public void Several() { lock (gate) goesOnWithSeveral = true; }

    private void ForgetRepeats() { agreed.Clear(); entries.Clear(); submitted.Clear(); goesOnWithSeveral = false; offered = null; }

    /// <summary>
    /// The owner's words decide and not how much was entered by now: a page can make Claude fill a form in twice, but it cannot say
    /// "everyone on this list". And the first question has to know already, because it says what the yes is for.
    /// </summary>
    private bool ManyItems => goesOnWithSeveral || TierPolicy.ListJob(TierPolicy.Folded(request));

    /// <summary>In a job, a window that was filled in since the last Submit is the next form and no question about that one.</summary>
    private bool NextItem(ScreenState seen) => ManyItems && PageOf(seen) is { } page && Entered(page).Length > 0;

    /// <summary>Called for a plain click only: no key, no place in a picture, no entry of a list.</summary>
    private Verdict Repeated(Step.Click step, ScreenState seen, Verdict v)
    {
        if (v.Ruling != Ruling.Ask || asking != Risk.Submit || step.Kind != ClickKind.Single || !ManyItems) return v;
        if (seen.Find(step.N) is not { } c || !PlainSubmit(c, seen) || PageOf(seen) is not { } page) return v;
        var button = page + "\n" + RiskyWords.Fold(c.Label);
        var filled = Entered(page);
        if (agreed.Contains(button) && filled.Length > 0 && !submitted.Contains(button + "\n" + filled)) return Verdict.Allow;
        offered = button;
        return v with { What = $"{v.What} {Once}" };
    }

    /// <summary>A click on such a button uses up what was filled in, whether it was asked about or not: once more needs something new.</summary>
    private void Submitted(Step.Click step, ScreenState seen)
    {
        if (seen.Find(step.N) is not { } c || !SubmitName(c.Label) || PageOf(seen) is not { } page) return;
        submitted.Add(page + "\n" + RiskyWords.Fold(c.Label) + "\n" + Entered(page));
        entries.Remove(page);
    }

    private void Entry(ScreenState seen, string label, string value)
    {
        if (PageOf(seen) is not { } page) return;
        (entries.TryGetValue(page, out var all) ? all : entries[page] = new(StringComparer.Ordinal))[label] = value;
    }

    private string Entered(string page) => entries.TryGetValue(page, out var all) ? string.Join('\n', all.Select(e => $"{e.Key}={e.Value}")) : "";

    /// <summary>
    /// The site and the path of its page, without what stands behind "?": many forms add "saved=1" there. A part behind "#" can be a page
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
        // Without its words nobody knows what the page says about it.
        return seen.Text is { Length: > 0 } && Dialogs.Consequence(c.Label, seen) is null && !Dialogs.Grave(seen);
    }

    /// <summary>"Submit", "Submit and add another", "Send request". Not "Submit payment", "Sign", "Apply now" or "Set new password".</summary>
    private static bool SubmitName(string label) => PlainName().IsMatch(RiskyWords.Fold(label));

    [GeneratedRegex(@"^(?:submit|send request|einreichen|ubermitteln|soumettre|enviar solicitud|submeter|indienen|skicka in|indsend|send inn|przeslij)(?: (?:and|und|et|y|e|en|och|og|add|start|create|new|next|another|one|more|a|the|this|form|formular|request|response|entry|record|item|row|person))*$")] private static partial Regex PlainName();
}
