using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>
/// Words that only make sense together with an earlier request: "also set them to active", "send the same to Mia", "keep going". What
/// is missed here costs what a follow-up always cost, one line about the job. A wrong hit costs about 200 tokens and does no harm.
/// </summary>
internal static partial class FollowUp
{
    /// <summary>The words may go on from an earlier job, so Claude should see what was done there.</summary>
    public static bool Matches(string words) => Anywhere().IsMatch(words.Trim()) || About().IsMatch(Spoken.Clean(words));

    /// <summary>"Keep going", "do the rest": the job that stopped is meant, whatever is in front.</summary>
    /// <param name="more">What comes on top of it, such as "but skip Texas", or empty.</param>
    public static bool GoOn(string words, out string more)
    {
        var m = Going().Match(Spoken.Clean(words));
        more = m.Success ? Spoken.Phrase(m.Groups["more"].Value) : "";
        return m.Success;
    }

    public static bool GoOn(string words) => GoOn(words, out var more) && more.Length == 0;

    /// <summary>
    /// The same order once more, in the same words or nearly: four of five are in both. "Them" and "those" may well be those on the screen.
    /// But "add one more" or "do the same again", said twice, needs the job before.
    /// </summary>
    public static bool Repeats(string words, string before)
    {
        HashSet<string> a = [.. Spoken.Tokens(Spoken.Clean(words))], b = [.. Spoken.Tokens(Spoken.Clean(before))];
        return a.Count > 0 && a.Count(b.Contains) * 5 >= a.Union(b).Count() * 4 && !Asks(words) && !Needs().IsMatch(words);
    }

    // Also what speaks of a part: "starting from number 9", "everyone after Omar", "who is not in yet". Claude's own note says which are left.
    [GeneratedRegex(@"\b(?:again|same|more|(?<!\bafter )another|also|too|as well|instead|rest|(?<!\bafter the )others?|remaining|missing|skipped|half|not (?:yet in|in yet|yet)|(?:who|that|which|ones) (?:have )?(?:failed|missed)|starting (?:from|at|with)|from (?:number|row|line)|just told|(?:everyone|everybody|people|names|rows|all) after (?!that|this|the other|each)\w+|for (?:all|each|every\w*)\b.*\bin the|left (?:over|out)|next (?:one|sheet|list|page|row)|last one|previous)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Needs();

    /// <summary>
    /// A complete order to enter a list: "put everyone on this list into the new hire form in the next tab". Whatever was done before, this is for
    /// the list in front, and not the rest of that. With "again" or "the others" it is not, nor with a "them" that nothing in it explains.
    /// </summary>
    public static bool NewList(string words) => Claude.TierPolicy.ListJob(Claude.TierPolicy.Folded(words)) && !Asks(words) && !Needs().IsMatch(words) && (!Pointing().IsMatch(words) || Named().IsMatch(words));

    /// <summary>
    /// "Into the badge form" after "into the new hire form": both have a name, and no word of one is like a word of the other. "Into the form"
    /// names none, and then nobody can tell.
    /// </summary>
    public static bool OtherPlace(string words, string before)
    {
        List<string> a = Place(words), b = Place(before);
        return a.Count > 0 && b.Count > 0 && !Alike(a, b);
    }

    /// <summary>Both name the same form.</summary>
    public static bool SamePlace(string words, string before) => Alike(Place(words), Place(before));

    private static bool Alike(List<string> a, List<string> b) => a.Any(x => b.Any(y => x[..Math.Min(3, x.Length)] == y[..Math.Min(3, y.Length)]));

    private static List<string> Place(string words) => Into().Matches(words) is [.., var last] ? [.. Spoken.Tokens(last.Groups[1].Value).Where(w => w is not ("the" or "my" or "our" or "this" or "that" or "a" or "new" or "other" or "online" or "web"))] : [];

    [GeneratedRegex(@"\b(?:into|to|in|on) ((?:(?!into\b|to\b|in\b|on\b|from\b|and\b)[\w'-]+ ){1,5}?)(?:forms?|sheet|spreadsheet|table|crm|database|tracker|system|site|page|portal|workbook|calendar|app)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Into();

    [GeneratedRegex(@"\b(?:them|those|these|that|it|both)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pointing();
    [GeneratedRegex(@"\b(?:list|sheet|spreadsheet|table|roster|notes|everyone|everybody|every \w+|people|persons|names|rows|entries|contacts|records|vendors|customers|members|items)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Named();

    /// <summary>"Add one more", "do the rest", "enter the others": more work of the same kind, wherever the owner is now.</summary>
    public static bool MoreItems(string words) => GoOn(words, out _) || Spoken.Clean(words) is var s && Again().IsMatch(s) && Entering().IsMatch(s);

    /// <summary>An order that fits a form or a list: "add Eastgate, Utah", "change it to active". Only while that is in front.</summary>
    public static bool Enters(string words) => Spoken.Clean(words) is var s && (Entering().IsMatch(s) || Changing().IsMatch(s));

    [GeneratedRegex(@"\b(?:(?:one|two|three|four|five) more|another one|the (?:rest|others|other ones?|remaining|same)|same (?:with|for)|the next (?:one|sheet|list|page))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Again();
    [GeneratedRegex(@"^(?:(?:then|also|yes|great|good|perfect|thanks)[ ,]+)*(?:enter|put|add|fill|type|input|transfer|import|record|register|include|do|repeat|one more|another one)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Entering();
    [GeneratedRegex(@"^(?:(?:then|also|no|actually)[ ,]+)*(?:set|change|fix|correct|edit|update|mark|untick|uncheck|tick|check|delete|remove|save)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Changing();

    /// <summary>A question, which may well be answered from memory.</summary>
    public static bool Asks(string words) => words.TrimEnd().EndsWith('?') || Asking().IsMatch(Spoken.Clean(words));

    [GeneratedRegex(@"^(?:how|what|whats|what's|which|who|whos|who's|why|where|when|did|does|is|are|was|were|has|had|can|could|should|(?:do|have) (?:you|i|we|they|those|these|any)|tell me)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Asking();

    /// <summary>"I already entered them two minutes ago. I didn't repeat it": an answer that rests on an earlier job.</summary>
    public static bool Rests(string said) => Resting().IsMatch(said);

    // "The wifi is already off" is an answer like any other, and so is a haiku with a dawn "before" it.
    [GeneratedRegex(@"\balready (?:been )?(?:entered|added|saved|submitted|filled|put|recorded|registered|created|done|in\b)|\b(?:did ?n['’]?t|did not|have ?n['’]?t|won['’]?t|not) (?:repeat|(?:enter|add|save|put|do) (?:it|them|anyone|anybody|those|these) (?:in )?(?:again|twice))|\bavoid(?:ing)? duplicates?\b|\b(?:entered|added|saved)\b.{0,60}\b(?:earlier|before|minutes? ago|just now)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Resting();

    // "Now", "also" and "sorry" begin any request, and "they" can be a shop. So the words here point at something, or at what is left of it.
    [GeneratedRegex(@"\b(?:as well|(?:do|try|run|send|say|open|make) (?:it |that |this )?again|again(?=[.!?]?$)|the same|same (?:for|with|as before)|another one|one more|(?:two|three|four|five|a few|some) more|the (?:rest|others|other one|remaining|last one|previous)|the other (?=\w+ (?:as well|too)\b)|the ones|which ones|instead|after that|keep going|carry on|go on|(?:continue|finish|resume) (?:it|that|the (?:job|rest|list)|what|where)|continue(?=[.!?]?$)|left (?:off|out)|(?:undo|redo) (?:it|that|this|the last)|undo(?=[.!?]?$)|before that|i mean|i meant|just (?:did|made|wrote|sent|entered)|them|those|both|each (?:one|of)|that (?:one|list|job)|skipped|is missing|was missed|why did (?:it|you)|how many (?:were|did|have|of|are (?:there|in|left|done|missing)))\b|\btoo[.!?]?$|\bthat(?=[.!?]?$| (?:to|into|in|as|on|for)\b)|\b(?:which|what|any|anything|anyone|nothing|many|did)\b.*\b(?:failed|missed|missing|left)[.!?]?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Anywhere();

    [GeneratedRegex(@"\b(?:did|have|had|were) you\b(?! know\b)|\byou(?:'ve)? (?:did|just|were|have|wrote|sent|typed|entered|put|made|missed|skipped|forgot|left)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex About();

    // "Go on and tell me a joke" and "continue with the next mail" are requests of their own, so only a limit may follow.
    [GeneratedRegex(@"^(?:(?:yes|now|then)[ ,]+)*(?:keep (?:on )?(?:going|at it)|continue|go on|carry on|(?:continue|go on|carry on) with (?:it|that|the (?:job|rest))|(?:continue|finish|resume) (?:it|that|the job|the rest|what you (?:started|were doing))|finish(?: it)? up|do the rest|(?:continue|resume|pick up|carry on|go on)(?: from)? where you (?:left off|stopped|were))(?:(?: now)?[ ,]+(?<more>(?:but|except|only|just|without)\b.*)|(?<=keep (?:on )?going)[ ,]+(?<more>with\b.*))?(?: now)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Going();
}
