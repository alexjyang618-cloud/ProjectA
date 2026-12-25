using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>
/// The words after "system" for switches, the sound output and the power. They stand in no rule: Claude is told of the ones that fit in
/// the first turn of a request that speaks of them, so every other request reads exactly what it always read and pays nothing. A wrong hit
/// costs about forty tokens. The tests are two lists.
/// </summary>
internal static partial class SwitchWords
{
    /// <summary>One line for before the REQUEST, or null.</summary>
    /// <param name="recent">"Turn it back on" does not say what: then the request before says it.</param>
    public static string? Line(string request, IReadOnlyList<Exchange> recent)
    {
        var words = request;
        if (recent.Count > 0 && Back().IsMatch(request)) words += "\n" + recent[^1].Request;
        // "How do I turn on night light?" wants to be told, not done.
        if (HowTo().IsMatch(request)) return null;
        List<string> steps = [];
        void Switch(string word, bool named) { if (named) steps.Add($"system {word} on | system {word} off | system {word} (is it on?)"); }
        Switch("wifi", Wifi().IsMatch(words)); Switch("bluetooth", Bluetooth().IsMatch(words)); Switch("airplane", Airplane().IsMatch(words));
        Switch("nightlight", NightLight().IsMatch(words)); Switch("dnd", Quiet().IsMatch(words));
        if (Output().IsMatch(words)) steps.Add("system output \"headphones\" (the sound comes from there; it has to be connected already) | system output (which there are)");
        if (Battery().IsMatch(words)) steps.Add("system battery (how full, how long it lasts, is it charging; no run needed)");
        if (Power().IsMatch(words)) steps.Add("system restart | system shutdown | system signout | system hibernate (the whole PC, now; not for an app, a site or a later time)");
        if (Own().IsMatch(words)) steps.Add("system cuesettings (opens your own settings, Cue's)");
        return steps.Count == 0 ? null : $"(Also steps, quicker than Settings: {string.Join(" | ", steps)})";
    }

    [GeneratedRegex(@"\b(wi-?fi|wi fi|wlan)\b", RegexOptions.IgnoreCase)] private static partial Regex Wifi();
    [GeneratedRegex(@"\bblue ?tooth\b", RegexOptions.IgnoreCase)] private static partial Regex Bluetooth();
    [GeneratedRegex(@"\b(air ?plane|aeroplane|flight|plane) mode\b", RegexOptions.IgnoreCase)] private static partial Regex Airplane();
    [GeneratedRegex(@"\b(night ?light|blue light|(warmer|yellower|less blue)\b.*\b(screen|display|colou?rs?)|(screen|display)\b.*\b(warmer|yellower|less blue))\b", RegexOptions.IgnoreCase)] private static partial Regex NightLight();
    [GeneratedRegex(@"\b(do not disturb|don'?t disturb|dnd|focus assist|(silence|mute|pause|stop|no|turn off)( all)?( the| my| these)? notifications)\b", RegexOptions.IgnoreCase)] private static partial Regex Quiet();
    /// <summary>"Connect my headphones" is about Bluetooth, and nothing to switch to is there yet.</summary>
    [GeneratedRegex(@"^(?!.*\b(connect|pair|disconnect|buy|order|find me)\b).*\b(speakers|head ?phones|headset|ear ?buds|air ?pods|jabra|sound ?bar|(sound|audio) (output|device)|output device|(sound|audio)\b.*\b(through|from|to|on) (the|my) (tv|monitor|hdmi|laptop|speaker))\b", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex Output();
    [GeneratedRegex(@"\b((my|laptop|computer|pc)('?s)? battery|how much battery|(the )?battery (left|remaining|level|percentage)|(does|do|will|is|has|if|when) the battery\b(?! (of|in|for|life of)\b)|plugged in|(pc|laptop|computer) charging)\b", RegexOptions.IgnoreCase)] private static partial Regex Battery();
    [GeneratedRegex(@"\b((shut ?down|shut|restart|reboot|power off|power down|hibernate)\b(?=.*\b(pc|computer|laptop|machine|windows|system|it|now|everything|this)\b|$)|(turn|switch) (off )?(the |my |this )?(pc|computer|laptop|machine)( off)?|(sign|log) (me )?(out|off) of (windows|(the |my |this )?(pc|computer|laptop)))\b", RegexOptions.IgnoreCase)] private static partial Regex Power();
    [GeneratedRegex(@"\b(cue'?s?|your)( own)? (settings|preferences|options)\b", RegexOptions.IgnoreCase)] private static partial Regex Own();
    [GeneratedRegex(@"\b(back (on|off)|(turn|switch|put) (it|that|them)( back)? (on|off)|(turn|switch) (on|off)( again)?$|undo (it|that)|again)\b", RegexOptions.IgnoreCase)] private static partial Regex Back();
    [GeneratedRegex(@"^(how (do|can|would|to)|where|why|what does|what is|what's)\b(?!.*\b(output|battery)\b)", RegexOptions.IgnoreCase)] private static partial Regex HowTo();
}
