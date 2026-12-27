using System.Text.RegularExpressions;

namespace Cue.Core.Voice;

/// <summary>What the owner wants to hear.</summary>
public enum ReadWhat
{
    /// <summary>"Read this to me": what is selected, else the page.</summary>
    This,
    /// <summary>"Read this page": the page, whatever is selected.</summary>
    Page,
    /// <summary>"Read the selection".</summary>
    Selection,
    /// <summary>"Read your answer".</summary>
    Answer,
    /// <summary>"Read this paragraph to me": what is selected. Without that nobody but Claude can find it.</summary>
    Part,
    /// <summary>"Read it to me": what is selected, Cue's long answer, or the page, unless something else was talked about.</summary>
    It,
}

/// <summary>A request to read something aloud.</summary>
/// <param name="FromTop">From the beginning of the page, wherever it is scrolled to.</param>
/// <param name="Text">For an answer of Cue's: its words.</param>
public sealed record ReadWish(ReadWhat What, bool FromTop = false, string Text = "");

/// <summary>
/// The words about reading aloud. Whole sentences with one meaning only: "read this and tell me who wrote it" or "read me the second
/// paragraph" are for Claude. The tests are lists: a new word needs a row in the first and must leave the second alone.
/// </summary>
public static partial class ReadWords
{
    /// <param name="low">The words in small letters, without politeness and punctuation (Spoken.Phrase).</param>
    public static ReadWish? Asked(string low)
    {
        var m = Request().Match(low);
        if (!m.Success) return null;
        var (thing, loud) = (m.Groups["thing"].Value, m.Groups["how"].Success);
        var top = m.Groups["top"].Success;
        // "Read" alone, and "start reading": a book, a page, anything.
        if (thing.Length == 0) return loud || top ? new(ReadWhat.This, top) : null;
        ReadWhat? what = thing switch
        {
            _ when m.Groups["it"].Success => loud || top ? ReadWhat.It : null,
            _ when m.Groups["selection"].Success => ReadWhat.Selection,
            _ when m.Groups["part"].Success => ReadWhat.Part,
            _ when m.Groups["answer"].Success => ReadWhat.Answer,
            _ when m.Groups["page"].Success => ReadWhat.Page,
            _ => ReadWhat.This,
        };
        return what is { } w ? new(w, top && w is not (ReadWhat.Selection or ReadWhat.Part or ReadWhat.Answer)) : null;
    }

    /// <summary>What is said to a text that is being read, or null when it is about something else.</summary>
    /// <param name="tokens">The words in small letters, without any punctuation.</param>
    public static ReadOrder? Order(string tokens)
    {
        var s = Polite().Replace(tokens, "");
        return Orders.FirstOrDefault(o => o.When.IsMatch(s)) is { When: not null } found ? found.Then : null;
    }

    private const string Of = "( (the )?(reading|voice|text|page|article))?";
    private static readonly (Regex When, ReadOrder Then)[] Orders = new (string, ReadOrder)[]
    {
        ($"wait no|(no )?(wait|pause|hold on|hang on|hold it|hold up|one (second|sec|moment|minute))( (a |one |just a |for a )?(second|sec|moment|minute|bit|wait))?|(pause|interrupt){Of}|pause (it|that|this|for now|here)|(stop|wait) (here|there) for (now|a (second|moment|minute))", ReadOrder.Pause),
        ($"stop{Of}|(stop|quit|end|cancel) (it|that|this|reading( (it|that|this|to me|aloud|out loud))?)|stop (reading )?(now|please)|(no )?stop( stop)*|cancel|enough|(ok |okay )?thats enough|enough (reading|of that)|(ok |okay |thanks )?(thats|that is) all|(be |just be )?quiet|shut up|stop talking|no( no)*|no stop|i(ve| have) heard enough|stop everything|stop cue", ReadOrder.Stop),
        ("(please )?(go|carry|read) on( (reading|then|now))?|continue|keep (going|reading|on)|(continue|resume|unpause)( (reading|it|with it|the reading|from there|where you (were|stopped|left off)))?|play|proceed|you can (go on|continue)|(ok |okay )(go on|continue|go ahead)|go ahead", ReadOrder.GoOn),
        ("(skip|next)( (this|that|it|ahead|forward))?|(skip|go|jump|move)( on)? (to )?(the )?next( (paragraph|part|section|one))?|(the )?next (paragraph|part|section|one)|skip (this|the|that|a|one) (paragraph|part|section|one)|(jump|skip) (ahead|forward)|go forward", ReadOrder.Next),
        ("(skip|go|jump)( to)? (this|the|that|a|one|the next|next) (sentence|line)|(the )?next (sentence|line)", ReadOrder.NextSentence),
        ("(again|repeat|repeat (that|it|this)|(say|read) (that|it|this) again|once more|one more time|come again|what was that|what did (it|you|he|she) say|sorry what|(go )?back (a|one) (sentence|line|bit|little)|(go )?back a (little )?bit|(the )?(last|previous) (sentence|line)( again)?|(repeat|read) the last (sentence|line|bit|part)( again)?)", ReadOrder.Again),
        ("(go |skip |jump )?back( (a|one) (paragraph|part|section))?|(go back to )?(the )?previous (paragraph|part|section|one)|go back to the (last|previous) (paragraph|part|section)|(repeat|read) (this|that|the) paragraph( again)?|previous", ReadOrder.Back),
        ("(start |begin |read (it |that |this )?)?(over|(again )?from the (top|start|beginning))( again)?|(start|begin) (over|again)|(go )?back to the (top|start|beginning)|restart|from the (top|start|beginning)", ReadOrder.FromTop),
        ("(read |go |talk |speak |a bit |a little |a little bit |much )*(faster|quicker)( please)?|speed( it)? up( a (bit|little|little bit))?|(thats |its |that is )?too slow|speed up the reading", ReadOrder.Faster),
        ("(read |go |talk |speak |a bit |a little |a little bit |much |more )*(slower|slowly|more slowly)( please)?|slow( it)? down( a (bit|little|little bit))?|(thats |its |that is )?too fast|not so fast", ReadOrder.Slower),
    }.Select(o => (new Regex("^(?:" + o.Item1 + ")$", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture), o.Item2)).ToArray();

    private const string Loud = "aloud|out loud|out|loud|loudly|to me|back to me|for me|with your voice";
    private const string Pages = "page|web ?page|website|site|article|document|doc|post|blog post|story|essay|paper|pdf|chapter|file|screen|window";

    [GeneratedRegex("^(please |just )?(start |begin )?read(ing)?(?<how> (" + Loud + "))*(?<how> me)?( (?<thing>" +
        "(?<it>it|that)|(?<selection>(the |my |this )?(selection|selected (text|part|words?|paragraphs?|lines?|bit)|highlighted (text|part|words?|paragraphs?|lines?|bit))|(what|the text|the part)( that)?( is|s| i|ive| ive| have| i have| i've)* (selected|highlighted|marked))" +
        "|(?<answer>(your|the|that|this) (last )?(answer|reply|response|summary)( of yours)?|what you( just)? (said|wrote|found))" +
        "|(?<part>(this|that|the|these|those) (paragraphs?|sentences?|section|part|passage|bit|lines?|words?|message|comment|quote|definition))" +
        "|(?<page>(this|the|that|my) (whole |entire |full |web |open )*(" + Pages + ")|what('s| is|s) on (the|this|my) (screen|page)|(everything|all the text|the text) on (the|this|my) (screen|page)|(the )?whole (thing|page|article|document|text)|all of (it|this|that)|it all|everything)" +
        "|(?<this>this( text| email| e mail| mail| letter| note| recipe| poem| one| here)?|what (this|it) says|what's here|the text|(the )?rest( of (it|this|that|(the|this) (text|" + Pages + ")))?)" +
        "))?(?<how> (" + Loud + "))*(?<top> (starting |beginning |start )?(from|at) the (very )?(top|start|beginning))?(?<how> (" + Loud + "))*$", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex Request();
    [GeneratedRegex("^((okay|ok|cue|please|hey|um|uh|and|now|just|can you|could you|would you) )+(?=\\S)|( (please|cue|now|thanks|thank you))+$", RegexOptions.CultureInvariant)] private static partial Regex Polite();
}
