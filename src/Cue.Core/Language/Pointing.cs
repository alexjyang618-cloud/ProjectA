using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>
/// "What is this?", "delete this one", "open that": requests in which one word stands for what the mouse pointer rests on. Only these are
/// told where it is, in one line; every other request reads what it always read. What is missed here costs what it always cost, a guess of
/// Claude's. A wrong hit costs about ten tokens, and may lead astray, so words that mean all of a window ("this page", "close this", "sum
/// this up", "make this shorter") do not count. The line says what the owner means and is a yes to nothing: Safety never hears of it.
/// The tests are two lists: a new word needs a row in the first and must leave the second alone.
/// </summary>
internal static partial class Pointing
{
    private const int MostName = 160;

    /// <param name="justTalked">Cue answered or did something a moment ago, and then "that" is about it.</param>
    public static bool Asked(string words, bool justTalked = false)
    {
        var s = Plain(words);
        return Outright().IsMatch(s) || This().IsMatch(s) || !justTalked && This().IsMatch(That().Replace(s, "this"));
    }

    /// <summary>The words name a thing that no selected text can be. Anything else is about the selection when there is one.</summary>
    public static bool Thing(string words) => Plain(words) is var s && (Outright().IsMatch(s) || Things().IsMatch(s));

    /// <summary>the owner points at 14 "Like". "pointer: on 14" was not always taken for "this". Empty when there is nothing to say.</summary>
    /// <param name="first">This conversation has not heard yet what it is on.</param>
    public static string Line(Pointed at, ScreenState screen, Picture? picture, bool first)
    {
        List<string> parts = [];
        if (first)
        {
            var name = Clean.Line(at.Name, MostName).Replace('"', '\'');
            if (at.N is { } n && screen.Find(n) is { } c) parts.Add($"{n} {(Clean.Line(c.Label, 60) is { Length: > 0 } label ? $"\"{label.Replace('"', '\'')}\"" : $"{c.Role} (no name)")}");
            else if (at.Kind.Length > 0) parts.Add($"a {at.Kind} {(name.Length > 0 ? $"\"{name}\"" : "(no name)")}");
        }
        if (picture is not null && Place(at, picture) is { } place) parts.Add($"{place.X} {place.Y} in the picture");
        return parts.Count == 0 ? "" : $"the owner points at {string.Join(", ", parts)}\n";
    }

    /// <summary>The other way round than <see cref="Picture.ToScreen"/>. Null: outside of it.</summary>
    internal static (int X, int Y)? Place(Pointed at, Picture picture)
    {
        if (picture.Area.Empty || picture.Width <= 0 || picture.Height <= 0) return null;
        double x = Math.Floor((at.X - picture.Area.X) * picture.Width / picture.Area.W), y = Math.Floor((at.Y - picture.Area.Y) * picture.Height / picture.Area.H);
        return x >= 0 && y >= 0 && x < picture.Width && y < picture.Height ? ((int)x, (int)y) : null;
    }

    private static string Plain(string words) => words.Replace('’', '\'').Replace('‘', '\'');

    /// <summary>What a window has many of. No "page", "tab", "app", "mail" or "song": this one is mostly the one that is open, or that plays.</summary>
    private const string Noun = @"(?:one|thing|item|row|entry|column|cell|line|button|icon|symbol|logo|link|checkbox|check box|switch|toggle|slider|field|option|setting|menu item|file|photo|picture|image|thumbnail|graph|chart)";
    /// <summary>After an order these too.</summary>
    private const string More = @"(?:" + Noun + @"|folder|song|track|album|playlist|episode|video|book|game|app|comment|post|reminder|event|task|box)";
    /// <summary>Here the sentence, or its part, is over.</summary>
    private const string End = @"(?=\s*(?:$|[.,!?;:]|(?:(?:right |over )?here|there|please|now|then|and|or|for me|again|exactly|anyway|thing)\b))";

    [GeneratedRegex(@"\b(?:"
        // What is this? Who is this? What is this for? Not "what is this about", which is the page.
        + @"(?:what|who)(?:'s|s| is| are| was) this(?: for| called| supposed to (?:be|do|mean))?" + End
        // What kind of bird is this? What day, page or song is this has another answer.
        + @"|(?:what|which|whose) (?!(?:\w+ ){0,3}(?:songs?|tracks?|music|day|date|month|year|time|page|site|website|app|program|window|tab|document|doc|article|e?mail|message|video|movie|film|show|episode|meeting|scene|language) (?:is|was))(?:\w+ ){1,4}(?:is|was) this" + End
        + @"|what (?:does|do|did|will|would) this(?: " + Noun + @")? (?:do|mean|say|stand for|show|open|change)" + End
        + @"|how (?:much|big|large|heavy|expensive) (?:is|are|was|does|do) this(?: cost| weigh)?" + End
        + @"|(?:click|double.click|right.click|press|tap|push|hit|open|start|launch|delete|remove|erase|trash|throw away|get rid of|buy|order|add|play|select|choose|pick|tick|untick|uncheck|enable|disable|activate|toggle|expand|collapse|archive|unarchive|pin|unpin|star|unstar|flag|unflag|bookmark|rename|download|install|uninstall|hide|dismiss|explain|describe|identify|tell me about|tell me more about)(?: on)? this(?: " + More + @")?"
        + @"(?: (?:to|from|in|into) (?:the|my) (?:shopping )?(?:cart|basket|bag|list|queue|playlist|favou?rites|wish ?list|library)| in a new (?:tab|window)| with \w+| as (?:read|unread|done|complete|completed))?" + End
        + @"|put this(?: " + More + @")? (?:in|into|on) (?:the|my) (?:shopping )?(?:cart|basket|bag|queue|wish ?list)\b"
        + @"|(?:turn|switch) (?:this(?: " + Noun + @")? (?:on|off)|(?:on|off) this(?: " + Noun + @")?)" + End
        // "This one", "this button", wherever it stands.
        + @"|this (?:little |small |weird |red |blue |green |grey |gray |yellow |orange |round )*" + Noun + @"(?! of (?:work|thought|business))"
        + @")\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex This();

    /// <summary>
    /// "That" which stands for a thing, and not "tell him that ...", "that file I sent you" or "that's a wrap". It ends its part of the sentence, or a name of
    /// something to click follows. "What does that do" and "how much does that cost" have a word after it.
    /// </summary>
    [GeneratedRegex(@"\bthat(?=(?: (?:button|icon|symbol|link|checkbox|switch|toggle|slider|field|row|cell|column))\b|(?: one)?" + End + @"|(?: (?:do|mean|say|stand for|cost|weigh|for|on|off|called|in a new tab|to (?:the|my) (?:cart|basket|bag)))" + End + ")", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex That();

    [GeneratedRegex(@"\b(?:this|that) (?:\w+ )?(?:one|item|row|button|icon|symbol|logo|checkbox|check box|switch|toggle|slider|menu item|photo|picture|image|thumbnail)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Things();

    /// <summary>The pointer itself is named. "Type it at the cursor" is about the text cursor, and "the battery of my mouse" about the mouse.</summary>
    [GeneratedRegex(@"\b(?:i(?:'m| am) (?:pointing|hovering)|am i (?:pointing|hovering)|(?:click|press|tap)(?: right| just)? here(?=\s*(?:$|[.,!?;]|please|now|then|and))|under (?:my|the) (?:mouse|pointer|cursor|mouse pointer|mouse cursor)|(?:at|on|by) (?:my|the) (?:mouse )?pointer|where (?:my|the) (?:mouse|pointer|mouse pointer|mouse cursor) (?:is|points))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Outright();
}
