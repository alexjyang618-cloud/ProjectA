using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>
/// Words that only make sense together with an earlier request: "also set them to active", "send the same to Mia", "keep going". What
/// is missed here costs what a follow-up always cost, one line about the job. A wrong hit costs about 200 tokens and does no harm.
/// </summary>
internal static partial class FollowUp
{
    /// <summary>The words may go on from an earlier job, so Claude should see what was done there.</summary>
    public static bool Matches(string words) => Anywhere().IsMatch(words.Trim()) || About().IsMatch(words);

    /// <summary>"Keep going", "do the rest": the job that stopped is meant, whatever is in front.</summary>
    /// <param name="more">What comes on top of it, such as "but skip Texas", or empty.</param>
    public static bool GoOn(string words, out string more)
    {
        var m = Going().Match(Spoken.Clean(words));
        more = m.Success ? Spoken.Phrase(m.Groups["more"].Value) : "";
        return m.Success;
    }

    public static bool GoOn(string words) => GoOn(words, out var more) && more.Length == 0;

    /// <summary>"Do the rest", "the same with the second sheet": as much work as the job before, however short the words are.</summary>
    public static bool MoreOfIt(string words) => GoOn(words, out _) || More().IsMatch(words);

    [GeneratedRegex(@"\b(?:the rest|the others|the remaining|(?:do|enter|repeat) the same|same (?:with|for|again))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex More();

    // "Now", "also" and "sorry" begin any request, and "they" can be a shop. So the words here point at something, or at what is left of it.
    [GeneratedRegex(@"\b(?:as well|(?:do|try|run|send|say|open|make) (?:it |that |this )?again|again(?=[.!?]?$)|the same|same (?:for|with|as before)|another one|one more|(?:two|three|four|five|a few|some) more|the (?:rest|others|other one|remaining|last one|previous)|the other (?=\w+ (?:as well|too)\b)|the ones|which ones|instead|after that|keep going|carry on|go on|(?:continue|finish|resume) (?:it|that|the (?:job|rest|list)|what|where)|continue(?=[.!?]?$)|left (?:off|out)|(?:undo|redo) (?:it|that|this|the last)|undo(?=[.!?]?$)|before that|i mean|i meant|just (?:did|made|wrote|sent|entered)|them|those|both|each (?:one|of)|that (?:one|list|job)|skipped|is missing|was missed|why did (?:it|you)|how many (?:were|did|have|of|are (?:there|in|left|done|missing)))\b|\btoo[.!?]?$|\bthat(?=[.!?]?$| (?:to|into|in|as|on|for)\b)|\b(?:which|what|any|anything|anyone|nothing|many|did)\b.*\b(?:failed|missed|missing|left)[.!?]?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Anywhere();

    [GeneratedRegex(@"\b(?:did|have|had|were) you\b(?! know\b)|\byou(?:'ve)? (?:did|just|were|have|wrote|sent|typed|entered|put|made|missed|skipped|forgot|left)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex About();

    // "Go on and tell me a joke" and "continue with the next mail" are requests of their own, so only a limit may follow.
    [GeneratedRegex(@"^(?:(?:yes|now|then)[ ,]+)*(?:keep (?:on )?(?:going|at it)|continue|go on|carry on|(?:continue|go on|carry on) with (?:it|that|the (?:job|rest))|(?:continue|finish|resume) (?:it|that|the job|the rest|what you (?:started|were doing))|finish(?: it)? up|do the rest|(?:continue|resume|pick up|carry on|go on)(?: from)? where you (?:left off|stopped|were))(?:(?: now)?[ ,]+(?<more>(?:but|except|only|just|without)\b.*)|(?<=keep (?:on )?going)[ ,]+(?<more>with\b.*))?(?: now)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Going();
}
