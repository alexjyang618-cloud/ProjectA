using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>
/// Two ways of the hands that few requests need: choosing several things with Ctrl and Shift, and resting the pointer on something. They
/// stand in no rule. Claude is told of them in the first turn of a request that sounds like it, so every other request reads what it always
/// read. The tests are lists: a new word needs a row in the right one and must leave the other alone.
/// </summary>
internal static partial class HandHints
{
    internal const string Several = "(Several files, rows or cells: click the first, then click 9 \"Last one\" shift takes all up to that one, and click 6 \"Another\" ctrl adds just that one. All of them in one answer.)";
    internal const string Hover = "(hover 4 \"Insert\" only rests the pointer there and presses nothing; the next turn shows the tip or menu that comes up. For what a button or icon does: hover it, then say it.)";

    /// <summary>What Claude is told before the REQUEST, each with its line break. Empty: nothing.</summary>
    public static string For(string words, ScreenState screen) => (Many(words, screen) ? Several + "\n" : "") + (Rests(words) ? Hover + "\n" : "");

    /// <summary>
    /// The owner says that several are to be selected. "Delete the last two" counts only where files are listed: a mail page does not
    /// know Ctrl and Shift, and there the rule holds that takes one after the other.
    /// </summary>
    internal static bool Many(string words, ScreenState screen) =>
        Selecting().IsMatch(words) && Plural().IsMatch(words) && !All().IsMatch(words) || Surface.Explorer(screen) && Doing().IsMatch(words) && Counted().IsMatch(words);

    internal static bool Rests(string words) => Resting().IsMatch(words);

    private const string Number = @"(?:two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|[2-9]|[1-9]\d{1,2}|several|both|a few|a couple of)";
    private const string Things = @"(?:files|folders|documents|docs|pdfs|photos|pictures|images|screenshots|videos|songs|tracks|rows|columns|lines|cells|items|entries|mails|emails|messages|slides|layers|shortcuts|icons)";

    [GeneratedRegex(@"\b(?:select|highlight|mark)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Selecting();
    /// <remarks>"Select Canada" and "select the first paragraph" are one thing. So is "Terms and Conditions", so "and" alone says nothing.</remarks>
    [GeneratedRegex(@"\b" + Number + @"\b|\b" + Things + @"\b|\b(?:cells?|rows?|columns?|lines?) \w+ (?:to|through|and) \w+\b|\b(?:everything|all) (?:from|between|except|but)\b|\b(?:these|those)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Plural();
    /// <summary>All of everything is Ctrl+A.</summary>
    [GeneratedRegex(@"\b(?:select|highlight|mark) (?:all|everything)(?: (?:of )?(?:the |my |these |those )?" + Things + @"?)?(?: (?:here|in (?:here|this folder|the folder)))?[.!?]?$|\bmark\b.*\bas\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex All();
    [GeneratedRegex(@"\b(?:delete|remove|move|copy|cut|drag|open|zip|compress|share|print|trash|bin)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Doing();
    [GeneratedRegex(@"\b" + Number + @" (?:[\w.'-]+ ){0,3}?(?:" + Things + @"|of (?:them|these|those))\b|\b(?:first|last|top|bottom|newest|oldest|latest|biggest|largest|other) " + Number + @"\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Counted();

    [GeneratedRegex(@"\bhover(?:s|ing)?\b|\bmouse over\b|\b(?:rest|put|hold|move) (?:the |my )?(?:mouse|pointer|cursor) (?:on|over|onto)\b|\btool ?tips?\b"
        + @"|\bwhat (?:does|do|is|are|would|will)\b(?: \w+){0,6} (?:icon|icons|button|buttons|symbol|symbols|switch|toggle)\b(?! (?:say|says)\b)|\bwhat(?:'s|’s) (?:this|that|the)\b(?: \w+){0,4} (?:icon|button|symbol)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Resting();
}
