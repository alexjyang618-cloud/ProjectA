using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>
/// Words that only make sense together with an earlier request: "also set them to active", "send the same to Mia", "keep going". What
/// is missed here costs what a follow-up always cost, one line about the job. A wrong hit costs about 200 tokens and does no harm.
/// </summary>
internal static partial class FollowUp
{
    /// <summary>The words may go on from an earlier job, so Claude should see what was done there.</summary>
    public static bool Matches(string words) => Start().IsMatch(words.Trim()) || Anywhere().IsMatch(words) || About().IsMatch(words);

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

    [GeneratedRegex(@"^(?:(?:ok(?:ay)?|great|good|perfect|thanks|alright|oh|yes)[ ,.!]+)*(?:now|then|and|also|next|plus|but|no|not|actually|wait|i mean|i meant|sorry)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Start();

    [GeneratedRegex(@"\b(?:also|as well|again|same|another|one more|(?:two|three|four|five|a few|some|any) more|the (?:rest|others|other(?! (?:tabs?|windows?))|remaining|last one|previous)|the ones|which ones|instead|after that|continue|keep going|carry on|go on|finish|left (?:off|out)|undo|redo|earlier|before that|just (?:did|made|wrote|sent|entered)|them|they|those|both|each (?:one|of)|that (?:one|list|job)|resume (?:it|that|the job|where|what))\b|\btoo[.!?]?$|\bthat(?=[.!?]?$| (?:to|into|in|as|on|for)\b)|\b(?:which|what|any|anything|anyone|nothing|many|did)\b.*\b(?:failed|missed|missing|skipped|left)[.!?]?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Anywhere();

    [GeneratedRegex(@"\b(?:did|have|had|were) you\b|\byou (?:did|just|were|have|wrote|sent|typed|entered|put|made|missed|skipped)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex About();

    // "Go on and tell me a joke" and "continue with the next mail" are requests of their own, so only a limit may follow.
    [GeneratedRegex(@"^(?:(?:yes|now|then)[ ,]+)*(?:keep (?:going|at it)|continue|go on|carry on|(?:continue|go on|carry on) with (?:it|that|the (?:job|rest))|(?:continue|finish|resume) (?:it|that|the job|the rest|what you (?:started|were doing))|finish(?: it)? up|do the rest|(?:continue|resume|pick up|carry on|go on)(?: from)? where you (?:left off|stopped|were))(?:(?: now)?[ ,]+(?<more>(?:but|except|only|just|without)\b.*))?(?: now)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Going();
}
