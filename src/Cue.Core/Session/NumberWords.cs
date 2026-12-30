using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>What the owner says about the numbers on the screen, and to them.</summary>
internal static partial class NumberWords
{
    /// <summary>"Show numbers", for the router.</summary>
    public const string Show =
        "(show|display|bring up|put up)( me)?( all)?( the| some)? numbers( again)?( on (the|my) screen| on everything)?|(the )?numbers( on)?( again)?|turn (the )?numbers (back )?on|turn on (the )?numbers|" +
        "number (everything|the (screen|window|page|buttons|controls))|(show me )?(what|where|everything) (can i|i can) (click|press)( on)?( here)?";

    /// <summary>Said while the numbers are up: they are to go, and that is all.</summary>
    public static bool Hides(string words) => Hiding().IsMatch(Phrase(words));

    /// <summary>
    /// The number that is to be pressed. Null: the words are something else. All of them have to be about it, so "volume 12" and "12 percent" are what
    /// they always are. Only meant for the time in which numbers are up.
    /// </summary>
    public static (int N, ClickKind Kind)? Pressed(string words)
    {
        var said = Phrase(words);
        // One short word alone, and what the recogniser likes to make of it. Nowhere else, because "to" and "for" are in every other sentence.
        if (said switch { "to" or "too" => 2, "for" => 4, "ate" => 8, "won" => 1, _ => 0 } is > 0 and var misheard) return (misheard, ClickKind.Single);
        if (Pressing().Match(said) is not { Success: true } m || Number(m.Groups["n"].Value) is not { } n) return null;
        return (n, m.Groups["twice"].Success ? ClickKind.Double : m.Groups["right"].Success ? ClickKind.Right : ClickKind.Single);
    }

    /// <summary>These words are for the numbers, so nobody else has to be asked about them.</summary>
    public static bool Known(string words) => Pressed(words) is not null || Hides(words);

    private static string Phrase(string words) => Spoken.Phrase(Spoken.Clean(words));

    private static int? Number(string said)
    {
        if (said.Contains('%') || said.Contains('-') && said[0] == '-') return null;
        if (Spoken.Whole(said) is { } n) return n is >= 0 and < 10_000 && n == decimal.Truncate(n) ? (int)n : null;
        // "One twenty five" is how many people say 125. No other reading of it is on the screen.
        if (Hundred().Match(said) is not { Success: true } m) return null;
        var rest = m.Groups["oh"].Success ? Spoken.Whole(m.Groups["oh"].Value) is >= 1 and < 10 and var small ? small : null
            : Spoken.Whole(m.Groups["r"].Value) is >= 10 and < 100 and var two ? two : (decimal?)null;
        return rest is { } tail ? 100 + (int)tail : null;
    }

    [GeneratedRegex(@"^(?:(?:hide|remove|clear|close|dismiss|get rid of)(?: all)?(?: the| these| those)? numbers|(?:the )?numbers (?:off|away|gone)|turn (?:the )?numbers off|turn off (?:the )?numbers|(?:no|no more|stop|stop (?:showing )?the|stop showing) numbers)$")]
    private static partial Regex Hiding();
    [GeneratedRegex(@"^(?:(?:(?<twice>double ?(?:click|tap))|(?<right>right ?click)|click|press|tap|push|hit|pick|choose|select)(?: on)? )?(?:(?:the )?number |no\.? (?=\d)|# ?)?(?<n>[a-z0-9 .%-]+?)$")]
    private static partial Regex Pressing();
    [GeneratedRegex(@"^(?:one|1) (?:(?:oh|o|zero) (?<oh>[a-z0-9]+)|(?<r>[a-z0-9 ]+))$")] private static partial Regex Hundred();
}
