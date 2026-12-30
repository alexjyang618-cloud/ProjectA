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

    public Tier Start(string request, ScreenState screen, bool way = false)
    {
        var s = settings();
        if (Saving(s)) return Tier.Quick;
        // What is left of the plan is saved, but not on a list that goes into a form: there the quick model saved a wrong box in one
        // job of three (measured), and wrong data that is saved in silence costs the owner more than the plan does. Their decision.
        // What is deleted is the same: see Deletes.
        if (s.Power != "best" && !s.ThroughApi && ledger.PlanNearlyUsed(PlanNearlyUsed) && Folded(request) is var said && !ListJob(said) && !Deletes(said)) return Tier.Quick;
        var want = Judge(request, screen, way);
        if (s.Power == "best" && want == Tier.Quick) want = Tier.Smart;
        while (want != Tier.Quick && Limited(s, want)) want--;
        return want;
    }

    public Tier? Escalate(Tier from)
    {
        var s = settings();
        if (Saving(s)) return null;
        for (var next = from + 1; next <= Tier.Deep; next++)
            if (!Limited(s, next)) return next;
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
        while (from != Tier.Quick && Limited(s, from)) from--;
        return from;
    }

    private bool Saving(Settings s) => s.Power == "saver" || !s.ThroughApi && ledger.PaysExtra || ledger.OverSoftLimit(s.DailySoftLimit);

    /// <summary>What Claude Code said about the plan does not hold for an API key.</summary>
    private bool Limited(Settings s, Tier tier) => !s.ThroughApi && ledger.Limited(tier);

    internal static string Folded(string request) => Spaces().Replace(request.Trim().ToLowerInvariant().Replace('’', '\''), " ");

    internal static Tier Judge(string request, ScreenState screen, bool way = false)
    {
        var text = Folded(request);
        if (AskedForMore().IsMatch(text)) return Tier.Deep;
        // Where something is in an app has to be known, not read off the screen. The quick model sends the owner to Review for the
        // margins in most tries, and they click where the ring is (measured). "Next" after that is one more part of the way.
        if (way || Language.ShowMe.Asked(request)) return Tier.Smart;
        // Before the short ones: "delete this" is short.
        if (Deletes(text)) return Tier.Smart;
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

    /// <summary>
    /// Something is to go. With the pointer on a row and "delete this one", the quick model pressed the Delete of another row in most tries, and it
    /// closed a window in place of deleting what was in it; the stronger one did neither (measured). The owner is asked first on most levels of
    /// permission, but a yes is said quickly. A sentence cut from a text starts there as well: that costs a part of a cent.
    /// </summary>
    internal static bool Deletes(string text) => !Dictation().IsMatch(text) && Deleting().IsMatch(text);

    [GeneratedRegex(@"\b(delet(e|ing)|remov(e|ing)|eras(e|ing)|trash|wipe|uninstall|discard|get rid of|throw (?:[\w'-]+ ){0,8}?away|empty (the |my )?(recycle )?(bin|trash|folder|inbox))\b|\bcancel (?:[\w'-]+ ){0,5}?(appointment|meeting|event|orders?|booking|reservation|subscription|membership|flight|trip|ticket|plan)\b")]
    private static partial Regex Deleting();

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
    /// one run of three, the stronger one in none of six. So a miss here costs wrong data saved in silence, and a false hit costs a few
    /// cents: in doubt it is a list. It takes a word for putting things in and several things, and then a place for them or, for
    /// records, where they come from and go to; or a list they come from and somewhere they go; or one thing made for each of several.
    /// "Enter", "input" and "register" need no place. "Add milk to my list", "put all my windows on the left", "copy all the text on this
    /// page", "sign in to every site" and "put on some music for everyone" are none of that and stay quick.
    /// </summary>
    internal static bool ListJob(string text)
    {
        if (ForEach().IsMatch(text)) return true;
        var record = Records().Match(text);
        var several = record.Success || Several().IsMatch(text);
        var whole = WholeList().IsMatch(text);
        if ((several || whole) && Keying().IsMatch(text)) return true;
        if (!Entering().IsMatch(text)) return false;
        // One word is not both what goes in and where it goes: "put my contacts on the left".
        var rest = record.Success ? text.Remove(record.Index, record.Length) : text;
        return several && Place().IsMatch(rest) || record.Success && FromTo().IsMatch(text) || FromAList().IsMatch(text) || whole && Into().IsMatch(text);
    }

    /// <summary>"Press enter" is a key, and "make" and "create" alone say nothing: "create a table with all the months" is one thing.</summary>
    [GeneratedRegex(@"(?<!\b(press|hit|tap|push|the) )\benter\b(?! (key|button|full ?screen)\b)|\b(put|add|fill|copy|type|input|transfer|import|log|record|register|key|sign (\w+ )?up|do (the|this|that) [\w ]{0,20}?forms?)\b")]
    private static partial Regex Entering();

    [GeneratedRegex(@"(?<!\b(press|hit|tap|push|the) )\benter\b(?! (key|button|full ?screen)\b)|\b(input|register|key in)\b")]
    private static partial Regex Keying();

    [GeneratedRegex(@"\b((each|every|everyone|everybody)\b(?! (day|time|week|month|morning|night))|everything (on|in|from)\b|all (of )?(the|these|those|my|our) \w+|all of them\b|them all\b|all \d+ \w+|(these|those) (in|into|onto|to)\b)")]
    private static partial Regex Several();

    /// <summary>Things that are kept as records, said as several: "these five people", "the 30 rows", "the vendors".</summary>
    [GeneratedRegex(@"\b((these|those) (\w+ )?" + Kept + @"|(the|these|those|all|first|last|next|top|other) (\d+|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|fifteen|twenty|thirty|forty|fifty|sixty) (\w+ )?" + Kept + @"|the (new |other |remaining )?" + Kept + @"|(my|our) (\w+ )?(contacts|" + Kept + @"))\b")]
    private static partial Regex Records();

    private const string Kept = "(people|persons|names|rows|entries|records|customers|clients|vendors|suppliers|employees|hires|students|members|guests|users|leads|attendees|applicants|candidates|patients|participants|items|orders|lines|products|invoices|addresses|shifts|tasks|tickets)";

    /// <summary>Not "page": what is on a page is read far more often than a page is filled.</summary>
    [GeneratedRegex(@"\b(forms?|sheets?|spreadsheet|table|roster|list|crm|database|tracker|system|site|website|portal|workbook|calendar|contacts|excel)\b")]
    private static partial Regex Place();

    [GeneratedRegex(@"\bfrom\b.+\b(to|into|onto)\b")]
    private static partial Regex FromTo();

    /// <summary>The list said as one thing: "enter this list", "go through the list and enter them".</summary>
    [GeneratedRegex(@"\b(this|that|the|my|our) [\w ]{0,20}?(list|sheet|spreadsheet|table|roster)\b")]
    private static partial Regex WholeList();

    /// <summary>"Copy the list into the form", "fill the form with the list". Not "copy the link from the table" and not "put this on the list".</summary>
    [GeneratedRegex(@"\b(list|sheet|spreadsheet|table|roster)\b.*\b(into|onto) (the|this|that|my|our|a) [\w ]{0,20}?(forms?|crm|database|tracker|system|site|website|portal|calendar|contacts|app)\b|\bforms? (with|from|using) (the|this|that|my|our) [\w ]{0,20}?(list|sheet|spreadsheet|table|roster)\b")]
    private static partial Regex Into();

    /// <summary>"The song in this list to my favourites" and "milk on the list and send it to Mia" are one thing each: "in" and "on" need "into".</summary>
    [GeneratedRegex(@"\b((from|off) (this|that|the|my|our) [\w ]{0,20}?(list|sheet|spreadsheet|table|roster)\b.*\b(to|into|onto) |(on|in) (this|that|the|my|our) [\w ]{0,20}?(list|sheet|spreadsheet|table|roster)\b.*\b(into|onto) )")]
    private static partial Regex FromAList();

    [GeneratedRegex(@"\b(make|create|add|write|book|schedule|set up|fill (in|out)) (a|an|one) [\w ]{1,30}?\b(for (each|every)\b(?! (day|time|week|month|morning|night))|per (person|row|entry|record|customer|client|vendor|employee|student|member|guest|user|lead|name|item|order|line|contact)\b)")]
    private static partial Regex ForEach();

    [GeneratedRegex(@"\b(set ?up|build|make|create|prepare|stage|get)\b.*\b(scene|work ?space|desk|desktop) (for|to|with|so|where)\b|\bnew scene\b")]
    private static partial Regex NewScene();

    [GeneratedRegex(@"\b(deal with|handle|take care of|sort (this|it|that|these|them|all this) out|sort out|fix (this|it|that|these)|finish (this|it)|do (this|it|that|these) for me|help me (with|do|finish|answer)|fill (this|it|in|out)|clean (this|it|up)|go through|what('s| is) (wrong|important|urgent))\b")]
    private static partial Regex Vague();

    [GeneratedRegex(@"\b(all|every|everything|everyone|each|any)\b.*\b(except|but not|but keep|unless|apart from|other than|only (if|the)|that (look|looks|seem|seems))\b")]
    private static partial Regex Picky();
}
