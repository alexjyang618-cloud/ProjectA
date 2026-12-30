using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>
/// "Click Save", "open the File menu", "check Remember me": a control that the owner calls by its name. Only when exactly one control in
/// front has that very name. The step is the one Claude would write, and <see cref="Language.Safety"/> judges it the same way.
/// </summary>
public sealed partial class Router
{
    private static readonly string[] Files = ["listitem", "row", "treeitem"], Fields = ["field", "textarea", "search"];

    /// <summary>What people call a control, and what it then has to be.</summary>
    private static readonly Dictionary<string, string[]> KindRoles = new()
    {
        ["button"] = ["button", "window button"], ["link"] = ["link"], ["tab"] = ["tab"], ["menu"] = ["menu", "menuitem", "popup"], ["checkbox"] = ["checkbox"], ["tickbox"] = ["checkbox"],
        ["box"] = ["checkbox", .. Fields], ["field"] = Fields, ["textfield"] = Fields, ["textbox"] = Fields, ["icon"] = ["button", "image", "listitem", "link"], ["switch"] = ["switch"], ["toggle"] = ["switch"],
        ["dropdown"] = ["popup"], ["radiobutton"] = ["radio"], ["file"] = Files, ["folder"] = Files,
    };

    private void Clicks()
    {
        When("(double |right |left )?click .+|(press|hit|tap) .+", (_, now) =>
        {
            if (Clicking().Match(now.Text) is not { Success: true } text || Clicking().Match(now.Low) is not { Success: true } low) return null;
            // "Press home" is a key to some and a button to others: the keys have their own rule, and that one looks whether it is in doubt.
            if (text.Groups["v"].Value.ToLowerInvariant() is "press" or "hit" && Chord(low.Groups["x"].Value) is not null) return null;
            // A click in the middle of a slider would set it to a half.
            return Called(now, text.Groups["x"].Value, low.Groups["x"].Value) is { Role: not "slider" } c
                ? new Step.Click(c.N, c.Label, low.Groups["how"].Value switch { "double" => ClickKind.Double, "right" => ClickKind.Right, _ => ClickKind.Single }) : null;
        });
        // Without "click" only a menu or a tab, and only when it was called one: "open Home" can be anything.
        When("(open|go to|switch to|select|choose) .+ (?<k>menu|tab)", (m, now) =>
            Opening().Match(now.Text) is { Success: true } text && Opening().Match(now.Low) is { Success: true } low && !OtherTab().IsMatch(low.Groups["x"].Value)
            && Called(now, text.Groups["x"].Value, low.Groups["x"].Value) is { } c && (KindRoles[m.Groups["k"].Value].Contains(c.Role) || Fold(c.Label).EndsWith(m.Groups["k"].Value, StringComparison.Ordinal)) ? new Step.Click(c.N, c.Label) : null);
        When("(check|tick|uncheck|un check|untick) .+", (_, now) =>
        {
            if (Ticking().Match(now.Text) is not { Success: true } text || Ticking().Match(now.Low) is not { Success: true } low) return null;
            var (verb, what) = (low.Groups["v"].Value, low.Groups["x"].Value);
            // "Check my mail" wants it looked at.
            if (verb == "check" && LookAt().IsMatch(what)) return null;
            var on = !verb.StartsWith("un", StringComparison.Ordinal);
            return Called(now, text.Groups["x"].Value, what) is { } c && (c.Role == "checkbox" || on && c.Role == "radio" || !on && c.Role == "switch") ? new Step.Check(c.N, c.Label, on) : null;
        });
    }

    /// <summary>The one control with this name. Null: none has it, or two, or the words do not name one.</summary>
    /// <param name="text">As the owner said it. "Buy now" is a name, and so is "Buy".</param>
    /// <param name="low">Without "now" and "for me" at the end.</param>
    private static Control? Called(Now now, string text, string low)
    {
        // A list that is not complete may have left out the other one of that name.
        if (now.Screen is not { Blocked: false, Partial: false } s) return null;
        // As with the numbers: Cue keeps its hands off an app that keeps passwords. Claude is not shown it, and says so.
        if (Language.Surface.Vault(s)) return null;
        var names = new List<(string Key, string[]? Roles)>();
        foreach (var said in new[] { text, low }.Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Second().IsMatch(said) || OnlyKind().IsMatch(said)) return null;
            foreach (var one in new[] { said, Leading().Replace(said, "") }.Distinct())
            {
                if (Unnamed(one)) return null;
                names.Add((Fold(one), null));
                if (Kinded().Match(one) is not { Success: true } kind) continue;
                var stem = kind.Groups["s"].Value;
                // "The red button" and "the first link" say how it looks or where it is.
                if (Unnamed(stem) || Describing().IsMatch(stem) || OnlyKind().IsMatch(stem) && kind.Groups["k"].Value.ToLowerInvariant() is not ("menu" or "tab")) return null;
                names.Add((Fold(stem), KindRoles[Spoken.Compact(kind.Groups["k"].Value)]));
            }
        }
        if (names.Any(n => n.Key.Length < 3)) return null;
        var hits = s.Controls.Where(c => c.Label.Length > 0 && Fold(c.Label) is { Length: > 0 } key && names.Any(n => n.Key == key && (n.Roles is null || n.Roles.Contains(c.Role)))).Take(2).ToList();
        // Words that were recognised in a picture may be the button that is meant.
        return hits is [var hit] && !s.Drawn.Any(d => Fold(d.Label) is var key && names.Any(n => n.Key == key)) ? hit : null;
    }

    /// <summary>"It", "here", "the second one" or a number.</summary>
    private static bool Unnamed(string said) => NothingNamed().IsMatch(said) || Spoken.Whole(said) is not null || Spoken.Compact(said).All(char.IsAsciiDigit);

    /// <summary>Capitals, punctuation, accents and spaces do not count. Everything else does. "report dot pdf" is a file.</summary>
    private static string Fold(string name)
    {
        var flat = new StringBuilder();
        foreach (var c in name.Replace(" dot ", ".", StringComparison.OrdinalIgnoreCase).Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) flat.Append(c);
        return Spoken.Compact(flat.ToString());
    }

    private const RegexOptions AnyCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;
    [GeneratedRegex(@"^((?<how>double|right|left)[ -])?(?<v>click|press|hit|tap) (?<x>.+)$", AnyCase)] private static partial Regex Clicking();
    [GeneratedRegex(@"^(open|go to|switch to|select|choose) (?<x>.+)$", AnyCase)] private static partial Regex Opening();
    [GeneratedRegex(@"^(?<v>check|tick|uncheck|un[ -]check|untick) (?<x>.+)$", AnyCase)] private static partial Regex Ticking();
    [GeneratedRegex(@"^(on )?(the |my )?(?=\S)", AnyCase)] private static partial Regex Leading();
    [GeneratedRegex(@"^(?<s>.+?) (?<k>radio button|button|link|tab|menu|check ?box|tick ?box|text ?box|text ?field|box|field|icon|switch|toggle|drop[ -]?down|file|folder)$", AnyCase)] private static partial Regex Kinded();
    [GeneratedRegex(@"^(on )?(it|this|that|here|there|these|those|them|him|her|something|anything|everything|nothing|somewhere|away|outside|again|twice|both|all)\b|\b(ones?|here|there|again|twice|times|instead)$|^(on )?(the )?(first|second|third|fourth|fifth|sixth|seventh|eighth|ninth|tenth|\d+(st|nd|rd|th))\b", AnyCase)] private static partial Regex NothingNamed();
    [GeneratedRegex(@"^(on )?(the )?(last|other|same|only|new|old|top|bottom|middle|left|right|upper|lower|big|small|little|large|long|round|red|blue|green|yellow|orange|purple|pink|black|white|gr[ae]y|dark|bright|current|a|an|any|another|every|each)\b", AnyCase)] private static partial Regex Describing();
    /// <summary>"The button", "the file": any of them. But "File" alone is the name of a menu, and "the menu" is mostly a button called Menu.</summary>
    [GeneratedRegex(@"^(on )?(((the|my|a|an|this|that) )?(button|link|tab|check ?box|tick ?box|text ?box|text ?field|box|field|icon|switch|toggle|drop[ -]?down|radio button|folder)|(the|my|a|this|that) file)$", AnyCase)] private static partial Regex OnlyKind();
    /// <summary>A place among the tabs, or a tab that is not there yet. The rules for tabs and Claude know those.</summary>
    [GeneratedRegex(@"^(the |my |a |an )*(next|previous|new|private|incognito|blank|start|context|right[ -]click)\b", AnyCase)] private static partial Regex OtherTab();
    [GeneratedRegex(@"^((the|my|our|this|that|all) )*((new|unread) )?(e ?mails?|mail|inbox|messages?|notifications?|calendar|schedule|weather|news|updates?|time|date|battery|spelling|grammar|status|progress|scores?|traffic|prices?)$|^(if|whether|for|out|in|on|with|how|what|when|where|who|why)\b", AnyCase)] private static partial Regex LookAt();
}
