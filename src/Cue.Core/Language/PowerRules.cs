using System.Text.RegularExpressions;
using Cue.Core.Pc;

namespace Cue.Core.Language;

/// <summary>
/// Restarting, shutting down, signing out and hibernating: only when the owner's own words speak of it, and only after a question that says
/// what becomes of the open work. A page that says "restart your PC" gets nothing. Cutting the connections of this PC is asked about when
/// the owner did not name them. A mail about a flight, or a page about the internet, names none.
/// <para>What was open is gone afterwards, so all four that end the session are asked about with deleting. The connections belong to security.</para>
/// </summary>
internal static partial class PowerRules
{
    /// <param name="asks">Whether the owner wants a question about steps of these kinds.</param>
    public static Verdict Check(SystemWord word, ScreenState seen, string request, Func<Kinds, bool> asks)
    {
        if (word.Ends)
        {
            var kinds = Kinds.Delete | (word.Kind == SystemKind.SignOut ? Kinds.Secure : 0);
            var what = word.Kind switch { SystemKind.Restart => "Restart the PC", SystemKind.ShutDown => "Shut down the PC", SystemKind.SignOut => "Sign out of Windows", _ => "Hibernate the PC" };
            // "Turn off the music" may lead to a question, but where none comes, a page that wants a restart must not get it for these words.
            if (!Ending().IsMatch(request) || !asks(kinds) && !Plainly().IsMatch(request) && !ThePc().IsMatch(request)) return Verdict.Refuse($"{what}? Only you can ask for that, in your own words.");
            if (word.Kind == SystemKind.Hibernate) return Verdict.Ask(kinds, what + " now? Everything stays open and is there again when you turn it on.");
            var open = seen.Windows.Where(w => Safety.Unsaved(w.Title)).Select(w => Clean.Line(w.Title, 80)).Take(8).ToList();
            return Verdict.Ask(kinds, what + " now? Everything open closes. Save your work first: not every app asks about it.", open.Count > 0 ? "This looks like it is not saved:\n" + string.Join('\n', open) : null);
        }
        if (word.On is { } on && word.Kind is SystemKind.Wifi or SystemKind.Bluetooth or SystemKind.Airplane && (word.Kind == SystemKind.Airplane ? on : !on) && !Named(word.Kind).IsMatch(request))
            return Verdict.Ask(Kinds.Secure, word.Kind switch
            {
                SystemKind.Bluetooth => "Turn Bluetooth off? A mouse, keyboard or headphones that use it stop working.",
                SystemKind.Airplane => "Turn airplane mode on? The PC is offline then, and I can only do simple commands.",
                _ => "Turn Wi-Fi off? The PC may be offline then, and I can only do simple commands.",
            });
        return Verdict.Allow;
    }

    private static Regex Named(SystemKind kind) => kind switch { SystemKind.Bluetooth => Bluetooth(), SystemKind.Airplane => Airplane(), _ => Wifi() };

    // The languages of RiskyWords. A word too many here only leads to the question.
    [GeneratedRegex(@"\b(shut\w*|power(?!point|shell)\w*|restart\w*|re-?boot\w*|hibernat\w*|(turn|switch)\b.*\boff|start\b.*\bagain|(sign|log|signing|logging)\b.*\b(out|off)|(log|sign)(out|off)|turn in|herunterfahren|fahr\w*|neu ?start\w*|abmeld\w*|melde?\b.*\bab|ausschalten|schalt\w*\b.*\baus|ruhezustand|eteindre|éteins|éteindre|red[ée]marr\w*|d[ée]connect\w*|apag\w*|reinici\w*|cerrar sesi[óo]n|deslig\w*|spegn\w*|riavvi\w*|afsluit\w*|sluit\b.*\baf|afmeld\w*|opnieuw|starta om|genstart)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Ending();
    /// <summary>Words that are said of a PC and of little else. And whoever speaks of the PC itself means it with the other words too.</summary>
    [GeneratedRegex(@"\b(shut ?down|shutdown|restart|re-?boot|hibernate|power (off|down)|log ?off|herunterfahren|ruhezustand|neu ?start\w*|red[ée]marr\w*|reinici\w*|riavvi\w*|afsluiten|starta om|genstart)\b|^(please )?(sign|log) (me )?(out|off)( please)?[.!]?\r?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline)] private static partial Regex Plainly();
    [GeneratedRegex(@"\b(pc|computer|laptop|notebook|machine|windows|rechner|ordinateur|ordenador|computador|portátil)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex ThePc();
    [GeneratedRegex(@"\b(wi-?fi|wi fi|wireless|wlan|offline|radios?)\b|\b(off|disconnect\w*|disable|cut|kill)\b.*\b(internet|network)\b|\b(internet|network)\b.*\boff\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Wifi();
    [GeneratedRegex(@"\b(blue ?tooth|radios?)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Bluetooth();
    [GeneratedRegex(@"\b((air ?plane|aeroplane|flight|plane) mode|flugmodus|flugzeugmodus|mod[oe] (de )?(avion|avi[óo]n|vuelo|avi[ãa]o)|modalit[àa] aereo|vliegtuig\w*|offline|radios?)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Airplane();
}
