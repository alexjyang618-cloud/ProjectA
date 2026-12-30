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
        // "Compare", "fix this": with so few words the screen says it all, and quick hands over when it does not. "Review this" is the
        // short way to say "review this letter", so it starts where that does.
        if (words <= 2) return JudgeThis().IsMatch(text) ? Tier.Smart : Tier.Quick;
        // Words to put down as they are, however long, need no thought.
        if (Dictation().IsMatch(text)) return Tier.Quick;

        // "Open the organize tab", "click compare": that is its name, and no work.
        var judgement = Judgement().IsMatch(Pressed().Replace(Unnamed(text), " ")) || Trouble().IsMatch(text) || Reading().IsMatch(text);
        var writing = LongWriting().IsMatch(text) || words > 24 && Letter().IsMatch(text);
        var steps = Actions().Count(text) >= 4 || words >= 60 || ManyItems().IsMatch(text) && !OneButton().IsMatch(text) || ListJob(text) || IntoCart().IsMatch(text);
        // A wrong name, sum or box costs more than the half second. One tab too many is the mistake with "all except".
        var careful = Paying().IsMatch(text) || Form().IsMatch(text) || AllBut().IsMatch(text);
        var scene = NewScene().IsMatch(text);
        var vague = (screen.Controls.Count >= BigScreen || screen.Partial) && (Vague().IsMatch(text) || Picky().IsMatch(text));
        return judgement || writing || steps || careful || scene || vague ? Tier.Smart : Tier.Quick;
    }

    /// <summary>
    /// Something is to go. With the pointer on a row and "delete this one", the quick model pressed the Delete of another row in most tries, and it
    /// closed a window in place of deleting what was in it; the stronger one did neither (measured). The owner is asked first on most levels of
    /// permission, but a yes is said quickly. A sentence cut from a text starts there as well: that costs a part of a cent.
    /// "Open the trash" and "how do I delete a page" take nothing away, and neither does "remove the bold".
    /// </summary>
    internal static bool Deletes(string text) =>
        !Dictation().IsMatch(text) && !HowTo().IsMatch(text) && !InTrash().IsMatch(text) && !OnlyLook().IsMatch(text) && Unnamed(text) is var rest && (Deleting().IsMatch(rest) || Clearing().IsMatch(rest));

    /// <summary>
    /// "Open the remove background tool" opens it. Only the one word behind "open the" is taken out, where no order can stand: of "open my inbox
    /// delete the newest mail", said without a pause, the second half stays.
    /// </summary>
    private static string Unnamed(string text) => Opened().Replace(text, " ");

    [GeneratedRegex(@"\b(delet(e|ing)|remov(e|ing)|eras(e|ing)|trash|wipe|uninstall|discard|unsubscribe|get rid of|throw (?:[\w'-]+ ){0,8}?away|empty (the |my )?(recycle )?(bin|trash|folder|inbox)|(move|put|send|take|throw|drag|drop|toss) (?:[\w'-]+ ){1,8}?(in|into|to) (the |my )?(recycle )?(bin|trash))\b|\bcancel (?:[\w'-]+ ){0,5}?(appointment|meeting|event|orders?|booking|reservation|subscription|membership|flight|trip|ticket|plan)\b")]
    private static partial Regex Deleting();

    /// <summary>Other words for it, which need their object: "clear the search box", "drop a pin" and "take a photo of my list" are none.</summary>
    [GeneratedRegex(@"(?<=^|[,;.] ?|\b(and|then|please|you|to|now|just) )(clear (out )?(?:[\w'-]+ ){0,3}?(calendar|schedule|tables?|sheet|spreadsheet|rows?|columns?|cells|inbox|history|list|cart|basket|folder|playlist|queue|board)|drop (the |this |that |these |those )?(?:[\w'-]+ )?(rows?|columns?|records?|entry|entries)|take (?:[\w'-]+ ){1,8}?off (of )?(my|the|our|this) (calendar|schedule|agenda|list|sheet|table|roster))\b")]
    private static partial Regex Clearing();

    [GeneratedRegex(@"\b(open|launch|go to|switch to|bring up|pull up|navigate to|take me to)( up)? (the|my|a|this|that) [\w'-]+")]
    private static partial Regex Opened();

    /// <summary>Not for deleting: "click delete" deletes.</summary>
    [GeneratedRegex(@"\b(click|press|tap|hit)( on)?( the)? [\w'-]+")]
    private static partial Regex Pressed();

    /// <summary>What is in there, or back out of it.</summary>
    [GeneratedRegex(@"^(please )?(what|what's|which|how (many|much)|is|are|show|restore|recover|undelete)\b(?!.*\b(and|then|put|move|empty|clear|delet\w*|remov\w*)\b).*\btrash[?.!]*$")]
    private static partial Regex InTrash();

    /// <summary>A question about how, and about nothing in front: whoever says "this" may well mean that it should be done.</summary>
    [GeneratedRegex(@"^(how (do|can|would|could|should) (i|you|we|one)|how to)\b(?!.*\b(and|then|please|this|that|it|these|those)\b)")]
    private static partial Regex HowTo();

    /// <summary>How words look, and not the words. Not "highlights" or "filter": those are notes and rules in some apps.</summary>
    [GeneratedRegex(@"^(please )?(remove|delete|clear|erase|get rid of) (the |this |that )?(bold|italics?|underlin(e|ing)|strikethrough|highlighting|formatting)( (from|in|on)( (?!and\b|then\b)[\w'-]+)+)?( please)?[.!]*$")]
    private static partial Regex OnlyLook();

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    [GeneratedRegex(@"\b(think (really |very )?(hard|harder|carefully|deeply)( about)?|use (your|the) (best|strongest|smartest) (model|brain)|use opus)\b")]
    private static partial Regex AskedForMore();

    [GeneratedRegex(@"^(please )?(type|dictate|write down|note down|take a note|remind me|remember|say)\b")]
    private static partial Regex Dictation();

    [GeneratedRegex(@"\b(compare|pros and cons|recommend|trade-?offs?|which (one |of (these|them) )?.{0,30}(should|would you|is (the )?(best|better))|what should i (do|buy|say|answer|reply|write|pick|choose)|what do you think|is it worth|figure out|work out (why|what|how|whether)|^research|research (the|some|into|on|about|for)|investigate|analy[sz]e|critique|feedback on|review (this|my|the)(?! (calendar|schedule|agenda|inbox|notifications)\b)|solve (this|that|these|the|for)|do (my|this|the) (homework|assignment|worksheet|taxes)|proof-?read|prioriti[sz]e|organi[sz]e|plan (my|a|an|the|out|our)|come up with|brainstorm|troubleshoot|debug|diagnose)\b")]
    private static partial Regex Judgement();

    /// <summary>"Research" and "organize" alone may be a tab. With "this" they are work.</summary>
    [GeneratedRegex(@"^(compare|review|critique|analy[sz]e|proof-?read|debug|troubleshoot|diagnose|prioriti[sz]e|investigate|solve) (this|that|it|these|those|them)[.!?]*$")]
    private static partial Regex JudgeThis();

    /// <summary>The answer is not in one place: several mails have to be read and weighed.</summary>
    [GeneratedRegex(@"\bneeds? (an? |my )?(answer|reply|response|attention)\b|\bwhat (?:[\w']+ ){0,3}?(decided?|agreed?|concluded?)\b|\bfind (all|every)\b.*\band (tell|summari[sz]e|compare)\b")]
    private static partial Regex Reading();

    [GeneratedRegex(@"\bwhy (won't|isn't|doesn't|can't|don't|didn't)\b|\bwhy (is|does|do|did|can|has)\b.*\b(not|broken|failing|crash(ing)?|error)\b|\b(isn't|not|stopped) working\b")]
    private static partial Regex Trouble();

    /// <summary>
    /// What is to be written, not what it is about: "write an email that the report is late" is short. "Make the statement bigger" writes nothing.
    /// </summary>
    [GeneratedRegex(@"\b(write|draft|compose|rewrite|make|give)(?: (?!to\b|that\b|about\b|saying\b|for\b)[\w'-]+){0,6}? (essay|cover letter|letter|report|article|proposal|speech|story|blog post|blog|statement|outline|paragraphs|pages|presentation|\d{3,}[- ]words?)\b(?! (a (bit|little) )?(bigger|smaller|larger|wider|narrower|bold|full ?screen)\b)|\b(write|draft|compose)(?: (?!to\b|that\b|about\b|saying\b|for\b)[\w'-]+){0,3}? (long|longer|detailed|thorough)(?: [\w'-]+){0,2}? (e-?mail|mail|message|reply|answer|response|note|post|review)\b")]
    private static partial Regex LongWriting();

    [GeneratedRegex(@"\b(write|draft|compose|reply|answer|respond|email|message)\b")] private static partial Regex Letter();

    /// <summary>Things to do, each at the start of its part of the sentence: "open x, find y and send it to z".</summary>
    [GeneratedRegex(@"(?<=^|[,;.] ?|\band |\bthen |\balso )(please |then |also )*(open|close|click|go|type|write|send|find|copy|paste|move|put|make|create|delete|archive|reply|save|download|search|look|turn|set|play|add|rename|switch|fill|select|check|start|stop|take|show|tell|read|scroll|book|order|pick|sort|email|message)\b")]
    private static partial Regex Actions();

    /// <summary>The same thing to several items of a list: one missed or one too many is what the quick model gets wrong.</summary>
    [GeneratedRegex(@"\b(archive|delete|remove|move|mark|label|unsubscribe|rename|sort|reply to|answer|forward)\b.*\b(all|every|each|both|any)\b(?! (day|time|week|month))")]
    private static partial Regex ManyItems();

    /// <summary>"All" is in the name of the button, or it is one step for the windows. "Reply to all of these" and "mark all the mails from Dana" are not that.</summary>
    [GeneratedRegex(@"^(please )?(reply to all( (saying|with|and (say|tell|thank))\b.*)?|mark (all|everything|them all|all of (them|it)) (as )?read|move all (of )?(my |the |these |those )?(open )?windows?\b(?!.*\b(except|but|and)\b).*)( please)?[.!]*$")]
    private static partial Regex OneButton();

    /// <summary>One click for each, as in ManyItems. Not in ListJob: one yes covers all that such a job saves.</summary>
    [GeneratedRegex(@"\b(add|put) (all|every|each|everything|both|these|those)\b.*\b(cart|basket)\b")]
    private static partial Regex IntoCart();

    /// <summary>A sum that goes to somebody, or a bill. What is bought ends with a button that the owner is always asked about.</summary>
    [GeneratedRegex(@"\b(transfer|send|wire|pay|donate) (?:[\w'-]+ ){0,4}?([$€£] ?\d|(dollars?|bucks|euros?|pounds|money)\b)|(?<=^|[,;.] ?|\b(and|then|please|you) )pay (?:[\w'-]+ ){0,4}?(bills?|invoices?|rent|balance|mortgage)\b")]
    private static partial Regex Paying();

    /// <summary>One form is one record of a list job, with the same boxes to get wrong.</summary>
    [GeneratedRegex(@"\bfill (in |out |up )?(?:[\w'-]+ ){0,4}?(forms?|application|questionnaire|survey)\b")]
    private static partial Regex Form();

    [GeneratedRegex(@"\bclose\b.*\b(all|every|everything|each)\b.*\b(except|but|apart from|other than|besides)\b")]
    private static partial Regex AllBut();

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

    [GeneratedRegex(@"\b(set ?up|build|make|create|prepare|stage)\b.*\b(scene|work ?space|desk|desktop) (for|to|with|so|where)\b|\bget\b.*\b(scene|work ?space|desk|desktop) (for(?! me\b)|to|with|so|where)\b|\bnew scene\b")]
    private static partial Regex NewScene();

    [GeneratedRegex(@"\b(deal with|handle|take care of|sort (this|it|that|these|them|all this) out|sort out|fix (this|it|that|these)|finish (this|it)|do (this|it|that|these) for me|help me (with|do|finish|answer)|fill (this|it|in|out)|clean (this|it|up)|go through|what('s| is) (wrong|important|urgent))\b")]
    private static partial Regex Vague();

    [GeneratedRegex(@"\b(all|every|everything|everyone|each|any)\b.*\b(except|but not|but keep|unless|apart from|other than|only (if|the)|that (look|looks|seem|seems))\b")]
    private static partial Regex Picky();
}
