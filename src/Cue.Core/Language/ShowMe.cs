using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>
/// "Show me how to add a layer mask", "where is the mute button?": requests in which the owner wants to click for themselves. The step for
/// it stands in no rule. Claude is told of it in the turns of such a request, so that no other request pays for it or reads differently.
/// What is missed here is answered in words, as ever. A wrong hit costs about a hundred tokens, because the line leaves it to Claude.
/// The tests are two lists: a new word needs a row in the first and must leave the second alone.
/// </summary>
internal static partial class ShowMe
{
    /// <summary>What Claude is told, before the REQUEST.</summary>
    public const string Line = """
        (Asked for the way to do something in an app, which button to press, or where a button, menu or setting is: the owner clicks, never you. show 12 "Click ..." puts a ring and your words, at most 8, at control 12 until they have done it. Then look, and show the next control, also each field to fill in and the Save at the end. Nothing left to show: say "That was it.", done. Open a closed app or page yourself. Where a meeting, mail, file or person is, and what they want to see: as always.)
        """;
    /// <summary>With a picture.</summary>
    public const string InPicture = "(show 640 210 \"Click here\" puts the ring at that place of the picture.)";

    public static bool Asked(string words) => (Shown().IsMatch(words) || Where().IsMatch(words) || Mark().IsMatch(words)) && !DoIt().IsMatch(words);

    /// <summary>
    /// The clicks are the owner's without a doubt, so a click of Claude's is a slip and is shown in place of done. "Where is the budget
    /// review?" is none of these: to answer it a mail may have to be opened.
    /// </summary>
    public static bool Theirs(string words) => (Shown().IsMatch(words) || Mark().IsMatch(words) || Where().IsMatch(words) && Things().IsMatch(words)) && !DoIt().IsMatch(words) && !Ordered(words);

    /// <summary>
    /// "Open Spotify and then show me where the search is": what stands before the asking is an order to Cue, which it carries out itself.
    /// So not every click is the owner's, and Claude decides which part is done and which is shown.
    /// </summary>
    public static bool Ordered(string words) => Asking(words) is > 0 and var at && Order().IsMatch(words[..at]);

    /// <summary>Where the asking begins in the words, or -1.</summary>
    private static int Asking(string words)
    {
        var first = -1;
        foreach (var m in (ReadOnlySpan<Match>)[Shown().Match(words), Where().Match(words), Mark().Match(words)])
            if (m.Success && (first < 0 || m.Index < first)) first = m.Index;
        return first;
    }

    /// <summary>Who does the clicking, from the owner's words. The one source for the prompt, the model and what the runner lets through.</summary>
    /// <param name="before">What the request before was.</param>
    /// <param name="goesOn">The words are added to that request. Otherwise only "next", "done" and the like go on with it.</param>
    public static Way Of(string words, Way before, bool goesOn = false)
    {
        if (DoIt().IsMatch(words)) return Way.None;
        if (Theirs(words)) return Way.Theirs;
        var own = Asked(words) ? Way.Asked : Way.None;
        return (goesOn || Next(words)) && before > own ? before : own;
    }

    /// <summary>"Which key do I press ...": a key has no place on the screen, though a tab may have its name.</summary>
    public static bool Keys(string words) => Key().IsMatch(words);

    /// <summary>
    /// Opening this very thing is what the owner wants to be shown: "show me how to open Spotify". Everything else that has to be open first
    /// Cue opens itself.
    /// </summary>
    public static bool Opens(string words, string what)
    {
        // "Open Spotify and show me where the search is" asks Cue to open it. Only an opening that is asked about is the owner's.
        if (Opening().Match(words, Math.Max(0, Asking(words))) is not { Success: true } m) return false;
        var rest = Session.Spoken.Tokens(m.Groups[1].Value);
        var page = what.StartsWith("settings:", StringComparison.OrdinalIgnoreCase) ? what[9..].Replace('-', ' ') : null;
        string[] names = page is not null ? [page + " settings", "settings"] : [Session.Words.Thing(what), what];
        return names.Select(Session.Spoken.Tokens).Any(name => name.Length > 0 && name.Length <= rest.Length && name.SequenceEqual(rest[..name.Length])
            && (rest.Length == name.Length || rest[name.Length] is "app" or "window" or "program" or "page" or "site" or "on" or "from" or "with" or "using" or "and" or "then" or "here" or "again" or "please" or "now" or "myself"));
    }

    /// <summary>Asked where one thing is, and this is the thing: once the owner has clicked it, there is nothing more to say.</summary>
    public static bool Found(string words, string label) => (Where().IsMatch(words) || Mark().IsMatch(words)) && !Shown().IsMatch(words)
        && Session.Spoken.Tokens(label).Where(w => w.Length > 2).Intersect(Session.Spoken.Tokens(words)).Any();

    /// <summary>"The PDF is saved. That was it.", with a ring around anything: it was meant to be said.</summary>
    public static bool Ends(string caption) => End().IsMatch(caption);

    /// <summary>
    /// show 3 "Click Layout to find the margins", and 3 is Insert: the words say which one is meant. Null when they name no control, or the
    /// numbered one. Only what stands right after the verb counts: "Click here, then Save" is not about Save.
    /// </summary>
    public static Control? Named(string caption, Control at, IReadOnlyList<Control> all)
    {
        if (Verb().Match(caption) is not { Success: true } verb) return null;
        var rest = Session.Spoken.Tokens(caption[verb.Length..]);
        bool Begins(Control c) => Session.Spoken.Tokens(c.Label) is { Length: > 0 } name && name.Length <= rest.Length && name.SequenceEqual(rest[..name.Length]);
        if (Begins(at) || at.Label.Length > 0 && caption.Contains(at.Label, StringComparison.OrdinalIgnoreCase)) return null;
        var named = all.Where(Begins).ToList();
        if (named.Count == 0) return null;
        var longest = named.Max(c => Session.Spoken.Tokens(c.Label).Length);
        return named.Where(c => Session.Spoken.Tokens(c.Label).Length == longest).ToList() is [var one] ? one : null;
    }

    /// <summary>
    /// say "Press Place order to buy this." to somebody who asked which button: the quick model answers in words more often than not.
    /// The words name the control, so the ring can go there. Null unless they begin with what to press and exactly one control is called that.
    /// "Press Home." may be the key, so a control with the name of one is left to the words.
    /// </summary>
    public static Control? Told(string said, IReadOnlyList<Control> all)
    {
        if (Verb().Match(said) is not { Success: true } verb) return null;
        var rest = Session.Spoken.Tokens(said[verb.Length..]);
        var named = all.Where(c => Session.Spoken.Tokens(c.Label) is { Length: > 0 } name && name.Length <= rest.Length && name.SequenceEqual(rest[..name.Length])).ToList();
        if (named.Count == 0) return null;
        var longest = named.Max(c => Session.Spoken.Tokens(c.Label).Length);
        return named.Where(c => Session.Spoken.Tokens(c.Label).Length == longest).ToList() is [var one] && KeyNames.Parse(one.Label) is null ? one : null;
    }

    /// <summary>"Done", "what's next": the owner did what was shown. Right after a walk that ended, it goes on.</summary>
    public static bool Next(string words) => Onward().IsMatch(string.Join(' ', Session.Spoken.Tokens(words)));

    /// <summary>Said while the ring waits, and about what it shows: "I don't see it", "no, the other one", "what does that do?"</summary>
    public static bool About(string words) => Session.Router.Replaces(words) || Unsure().IsMatch(words);

    /// <summary>What an app has to be clicked. No link: "I can't find the link that Sam sent" is about a mail.</summary>
    private const string Thing = @"(?:button|menu|setting|settings|option|tab|icon|switch|toggle|checkbox|field|slider|tool)";

    /// <summary>"No, do it for me": the owner has had enough of being shown.</summary>
    /// <remarks>"Show me how you do it" asks to be shown.</remarks>
    [GeneratedRegex(@"\b(?:(?<!\b(?:how|where|when|what|way) (?:(?:do|would|did|could|should|can|might) )?)you do (?:it|that)|do (?:it|that|this) (?:for me|yourself)|just do (?:it|that))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DoIt();
    [GeneratedRegex(@"\b(?:which|what) (?:\w+ )?keys?\b|\b(?:shortcuts?|hot ?keys?|keyboard|key combinations?|keys to press)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Key();
    [GeneratedRegex(@"\b(?:open|start|launch|get to|go to|switch to) (?:up )?(?:(?:the|my|a) )?(.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Opening();
    [GeneratedRegex(@"\bwhere (?:do|can|would|should) i\b|\b" + Thing + @"\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Things();
    /// <summary>Everything before the asking, when it is an order of two words or more that ends in "and", "then" or "after that".</summary>
    [GeneratedRegex(@"^\W*(?:(?:hey|okay|ok|so|um|uh|please|cue|can you|could you|would you|will you)[ ,]+)*\w+(?: [\w'’.-]+)+,? (?:and then|and after that|and|then|after that|afterwards)[ ,]+(?:(?:please|can you|could you|just)[ ,]+)*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Order();
    [GeneratedRegex(@"\bthat (?:was|is) (?:it|all)\b|\bthat['’]s (?:it|all)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex End();
    [GeneratedRegex(@"^(?:click|press|open|choose|pick|select|tap)(?: on)?(?: the)? ", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Verb();

    [GeneratedRegex(@"\b(?:(?:show|teach) (?:me|us) (?:how|where|what to|which|the way|the steps)|(?:how|where)\b.*\b(?:show|teach|guide) me\b|walk (?:me|us) (?:through|to)|(?:guide|talk|take|lead) me through|guide me\b|teach me\b|help me find (?:the|a|my) (?:\w+ ){0,4}" + Thing + @"\b|show me (?:the|a|my) (?:\w+ ){0,4}(?:button|menu|setting|option|tab|icon|switch|toggle|checkbox|slider)\b|point (?:me to|out|at) (?:the|a|my) |step by step|(?:which|what) (?:\w+ ){0,2}(?:do|should|must) i (?:click|press|go to)|let me (?:do|click) it myself|i(?:'ll| will| want to) (?:do|click) it myself)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shown();

    /// <summary>
    /// One thing on the screen is to be pointed out: "outline the like button", "which one is the share icon?", "tell me where the like button is".
    /// Only with a thing that is clicked: to highlight a paragraph, or to draw a circle around a face, is work in an app. And not when it is
    /// only the first half of an order: "find the save button and click it".
    /// </summary>
    [GeneratedRegex(@"(?:^|\b(?:and then|and|then)[ ,]+)(?:(?:hey|okay|ok|so|um|uh|please|cue|can you|could you|would you|will you)[ ,]+)*(?:(?:outline|highlight|circle|find|locate|spot|point (?:me )?(?:at|to|out)) (?:me )?|(?:draw|put) (?:an? )?(?:\w+ )?(?:ring|circle|outline|box|line) (?:around|on|over) )(?:the|a|my|that) (?:\w+ ){0,3}" + Seen + @"(?: (?:for me|here|please|on (?:this|the|my) (?:\w+ )?(?:page|screen|site|post|window|app)))*[ .?!]*$|\bwhich (?:one|icon|button|symbol|of (?:these|those|them)) (?:is|was) (?:the|my) (?:\w+ ){0,3}" + Seen + @"\b|\bwhich (?:icon|button|symbol) is for \w+|\b(?:tell me|show me|know|see|find out|say|remember|asking|wondering)[ ,]+where (?:the|a|my|that|this) (?:\w+ ){0,4}" + Thing + @" (?:is|are|was|went)\b|\bwhere (?:was|were) (?:the|my) (?:\w+ ){0,4}" + Thing + @"\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Mark();
    /// <summary>What can be pointed at with one word more than <see cref="Thing"/>, and without what a page of text has too.</summary>
    private const string Seen = @"(?:button|icon|menu|switch|toggle|checkbox|slider|tab|symbol|search (?:bar|box|field))";

    // "How do you say where is the train station in French" asks for words. So the "where" begins the request, or something the owner wants told.
    [GeneratedRegex(@"(?:^(?:(?:hey|okay|ok|so|and|um|uh|please|cue)[ ,]+)*|\b(?:tell me|show me|find out|know|see|find)[ ,]+)where(?:'s|’s| is| are| i| do i| can i| would i| should i| did (?:\w+ ){1,3}(?:put|hide|go))\b|\btell me[ ,]+where to (?:click|press|tap|type|search|look|enter|change|set|adjust|turn|switch|toggle|select|choose|pick|sign|log|upload|save|export|edit|add|write|paste)\b|\bi (?:can't|can’t|cannot|don't|don’t) (?:find|see) (?:the|a|my|any) (?:\w+ ){0,4}" + Thing + @"\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Where();

    [GeneratedRegex(@"^(?:(?:okay|ok|yes|yep|alright|and|so)\s)*(?:done|i(?:m| am) done|did it|i did(?: it| that)?|i(?:ve| have) (?:done|clicked)(?: it| that)?|i clicked(?: it| that| on it)?|clicked(?: it)?|next(?: step| one| please)?|whats next|what is next|what now|now what|and now|then what|and then|keep going|go on|carry on|continue)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Onward();

    [GeneratedRegex(@"\b(?:i (?:can't|can’t|cannot|don't|don’t|do not) (?:see|find|have|get)|not there|isn't there|isn’t there|nothing happen(?:s|ed)|did(?:n't|n’t| not) work|wrong (?:one|button|place)|what (?:does|is|are) (?:that|this|it|these|those)|why (?:that|this)|which one|where(?: is it)?[?]?$|the other one)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Unsure();
}
