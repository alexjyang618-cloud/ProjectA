using System.Text.RegularExpressions;

namespace Cue.Core.Claude;

/// <summary>
/// Quick for nearly everything: it is as fast, does what a screen command needs, and costs a twentieth. It can also hand over by
/// itself (the "hard" step), so this only catches the requests whose words already say that they need more.
/// </summary>
public sealed partial class TierPolicy(Func<Settings> settings, UsageLedger ledger) : ITierPolicy
{
    /// <summary>From here on, "auto" saves what is left of the plan's 5-hour or weekly allowance.</summary>
    private const double PlanNearlyUsed = 0.92;
    private const int BigScreen = 90;

    public Tier Start(string request, ScreenState screen)
    {
        var s = settings();
        if (Saving(s)) return Tier.Quick;
        // What is left of the plan is saved, but not on a list that goes into a form: there the quick model saved a wrong box in one
        // job of three (measured), and wrong data that is saved in silence costs the owner more than the plan does. Their decision.
        if (s.Power != "best" && ledger.PlanNearlyUsed(PlanNearlyUsed) && !ListJob(Folded(request))) return Tier.Quick;
        var want = Judge(request, screen);
        if (s.Power == "best" && want == Tier.Quick) want = Tier.Smart;
        while (want != Tier.Quick && ledger.Limited(want)) want--;
        return want;
    }

    public Tier? Escalate(Tier from)
    {
        var s = settings();
        if (Saving(s)) return null;
        for (var next = from + 1; next <= Tier.Deep; next++)
            if (!ledger.Limited(next)) return next;
        return null;
    }

    /// <summary>
    /// Asked when the conversation of a job with items starts over. Such a job is a list being entered, so a plan that is nearly used
    /// does not take its model away (see Start); Saver, the daily limit and usage that would be paid extra still do.
    /// </summary>
    public Tier GoOn(Tier from)
    {
        var s = settings();
        if (Saving(s)) return Tier.Quick;
        while (from != Tier.Quick && ledger.Limited(from)) from--;
        return from;
    }

    private bool Saving(Settings s) => s.Power == "saver" || ledger.PaysExtra || ledger.OverSoftLimit(s.DailySoftLimit);

    internal static string Folded(string request) => Spaces().Replace(request.Trim().ToLowerInvariant().Replace('’', '\''), " ");

    internal static Tier Judge(string request, ScreenState screen)
    {
        var text = Folded(request);
        if (AskedForMore().IsMatch(text)) return Tier.Deep;
        var words = text.Count(c => c == ' ') + 1;
        // "Compare", "fix this": with so few words the screen says it all, and quick hands over when it does not.
        if (words <= 2) return Tier.Quick;
        // Words to put down as they are, however long, need no thought.
        if (Dictation().IsMatch(text)) return Tier.Quick;

        var judgement = Judgement().IsMatch(text) || Trouble().IsMatch(text);
        var writing = LongWriting().IsMatch(text) || words > 24 && Letter().IsMatch(text);
        var steps = Actions().Count(text) >= 4 || words >= 60 || ManyItems().IsMatch(text) || ListJob(text);
        var scene = NewScene().IsMatch(text);
        var vague = (screen.Controls.Count >= BigScreen || screen.Partial) && (Vague().IsMatch(text) || Picky().IsMatch(text));
        return judgement || writing || steps || scene || vague ? Tier.Smart : Tier.Quick;
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    [GeneratedRegex(@"\b(think (really |very )?(hard|harder|carefully|deeply)( about)?|use (your|the) (best|strongest|smartest) (model|brain)|use opus)\b")]
    private static partial Regex AskedForMore();

    [GeneratedRegex(@"^(please )?(type|dictate|write down|note down|take a note|remind me|remember|say)\b")]
    private static partial Regex Dictation();

    [GeneratedRegex(@"\b(compare|pros and cons|recommend|trade-?offs?|which (one |of (these|them) )?.{0,30}(should|would you|is (the )?(best|better))|what should i (do|buy|say|answer|reply|write|pick|choose)|what do you think|is it worth|figure out|work out (why|what|how|whether)|^research|research (the|some|into|on|about|for)|investigate|analy[sz]e|critique|feedback on|review (this|my|the)|proof-?read|prioriti[sz]e|organi[sz]e|plan (my|a|an|the|out|our)|come up with|brainstorm|troubleshoot|debug|diagnose)\b")]
    private static partial Regex Judgement();

    [GeneratedRegex(@"\bwhy (won't|isn't|doesn't|can't|don't|didn't)\b|\bwhy (is|does|do|did|can|has)\b.*\b(not|broken|failing|crash(ing)?|error)\b|\b(isn't|not|stopped) working\b")]
    private static partial Regex Trouble();

    /// <summary>What is to be written, not what it is about: "write an email that the report is late" is short.</summary>
    [GeneratedRegex(@"\b(write|draft|compose|rewrite|make|give)(?: (?!to\b|that\b|about\b|saying\b|for\b)[\w'-]+){0,6}? (essay|cover letter|letter|report|article|proposal|speech|story|blog post|blog|statement|outline|paragraphs|pages|presentation|\d{3,}[- ]words?)\b")]
    private static partial Regex LongWriting();

    [GeneratedRegex(@"\b(write|draft|compose|reply|answer|respond|email|message)\b")] private static partial Regex Letter();

    /// <summary>Things to do, each at the start of its part of the sentence: "open x, find y and send it to z".</summary>
    [GeneratedRegex(@"(?<=^|[,;.] ?|\band |\bthen |\balso )(please |then |also )*(open|close|click|go|type|write|send|find|copy|paste|move|put|make|create|delete|archive|reply|save|download|search|look|turn|set|play|add|rename|switch|fill|select|check|start|stop|take|show|tell|read|scroll|book|order|pick|sort|email|message)\b")]
    private static partial Regex Actions();

    /// <summary>The same thing to several items of a list: one missed or one too many is what the quick model gets wrong.</summary>
    [GeneratedRegex(@"\b(archive|delete|remove|move|mark|label|unsubscribe|rename|sort|reply to|answer|forward)\b.*\b(all|every|each|both|any)\b(?! (day|time|week|month))")]
    private static partial Regex ManyItems();

    /// <summary>
    /// A list that goes into a form, entry by entry. Measured on eight people with a form of boxes: the quick model saved a wrong box in
    /// one run of three, the stronger one in none of six. It takes a word for putting things in, and then either several of them
    /// together with a place for them, or a list they come from and somewhere they go. "Add milk to my list", "put all my windows on the
    /// left" and "put on some music for everyone" are none of that and stay quick.
    /// </summary>
    internal static bool ListJob(string text) => Entering().IsMatch(text) && (Several().IsMatch(text) && Place().IsMatch(text) || FromAList().IsMatch(text));

    [GeneratedRegex(@"\b(enter|put|add|fill|copy|type|input|transfer|import|log|record|register|key|create|make|sign)\b")]
    private static partial Regex Entering();

    [GeneratedRegex(@"\b((each|every|everyone|everybody)\b(?! (day|time|week|month|morning|night))|all (of )?(the|these|those|my|our) \w+)")]
    private static partial Regex Several();

    [GeneratedRegex(@"\b(forms?|sheet|spreadsheet|table|roster|list|crm|database|tracker|system|site|page|portal|workbook|calendar|contacts)\b")]
    private static partial Regex Place();

    [GeneratedRegex(@"\b(from|off|on|in) (this|that|the|my|our) [\w ]{0,20}?(list|sheet|spreadsheet|table|roster)\b.*\b(to|into|onto) ")]
    private static partial Regex FromAList();

    [GeneratedRegex(@"\b(set ?up|build|make|create|prepare|stage|get)\b.*\b(scene|work ?space|desk|desktop) (for|to|with|so|where)\b|\bnew scene\b")]
    private static partial Regex NewScene();

    [GeneratedRegex(@"\b(deal with|handle|take care of|sort (this|it|that|these|them|all this) out|sort out|fix (this|it|that|these)|finish (this|it)|do (this|it|that|these) for me|help me (with|do|finish|answer)|fill (this|it|in|out)|clean (this|it|up)|go through|what('s| is) (wrong|important|urgent))\b")]
    private static partial Regex Vague();

    [GeneratedRegex(@"\b(all|every|everything|everyone|each|any)\b.*\b(except|but not|but keep|unless|apart from|other than|only (if|the)|that (look|looks|seem|seems))\b")]
    private static partial Regex Picky();
}
