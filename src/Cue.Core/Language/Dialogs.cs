using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>
/// Buttons whose name says nothing, such as "Yes", "OK" and "Continue". What they do is written around them, so the window's
/// title and text decide. Also the other places where a name alone does not tell: files whose ending Windows hides, and the
/// box for choosing a file to hand over.
/// </summary>
internal static partial class Dialogs
{
    public static bool Vague(string label) => VagueName().IsMatch(RiskyWords.Fold(label));
    private static bool Declines(string label) => NoName().IsMatch(RiskyWords.Fold(label));

    /// <summary>A small window that asks something: there is a way to say no.</summary>
    public static bool Asks(ScreenState s) => s.Controls.Count <= 16 && WayOut(s);
    private static bool WayOut(ScreenState s, string but = "") => WaysOut(s, but) > 0;
    private static int WaysOut(ScreenState s, string but = "") => s.Controls.Count(c => c.Role is "button" or "link" or "" && c.Label != but && OutName().IsMatch(RiskyWords.Fold(c.Label)));

    /// <summary>A question came up since: another window, or one more way to say no on the same page.</summary>
    public static bool CameUp(ScreenState before, ScreenState now) => now.Handle != before.Handle ? WayOut(now) : WaysOut(now) > WaysOut(before);

    /// <summary>The sentence that says what cannot be taken back once this button is pressed, or null.</summary>
    public static string? Consequence(string label, ScreenState s)
    {
        var declines = Declines(label);
        if (!declines && !Vague(label))
        {
            // Whatever it is called: beside a way out, under words like "cannot be undone", it is the button that does it.
            var name = RiskyWords.Fold(label);
            return s.Text is null || !Asks(s) || !WayOut(s, label) || OutName().IsMatch(name) || Aside().IsMatch(name) ? null : Sentences(s.Title + "\n" + s.Text).FirstOrDefault(x => NoWayBack().IsMatch(x));
        }
        var sentences = Sentences(s.Title + "\n" + s.Text).ToList();
        var saving = sentences.FirstOrDefault(x => SaveQuestion().IsMatch(x));
        if (declines) return saving;
        if (sentences.FirstOrDefault(x => Money().IsMatch(x)) is { } money) return money;
        if (!WayOut(s, label)) return null;
        // "Save the changes?" Yes.
        if (saving is not null && !LeaveName().IsMatch(RiskyWords.Fold(label))) return null;
        return sentences.FirstOrDefault(x => NoWayBack().IsMatch(x)) ?? (Asks(s) ? sentences.FirstOrDefault(x => Danger().IsMatch(x) || x.EndsWith('?') && Acts().IsMatch(x)) : null);
    }

    /// <summary>Somewhere on this page stands that it costs money or cannot be taken back, whatever button it is about.</summary>
    public static bool Grave(ScreenState s) => Sentences(s.Title + "\n" + s.Text).Any(x => Money().IsMatch(x) || NoWayBack().IsMatch(x) || Danger().IsMatch(x));

    /// <summary>This text says somewhere that something is charged.</summary>
    public static bool Costs(string text) => Sentences(text).Any(x => Money().IsMatch(x));

    /// <summary>What a text says will happen, by its words. Only English is read, and "Are you sure?" says nothing: then it is 'unknown'.</summary>
    public static Kinds KindsOf(string text, Kinds unknown) =>
        ((Costs(text) || Paid().IsMatch(text) ? Kinds.Pay : 0) | (Sent().IsMatch(text) ? Kinds.Send : 0) | (Gone().IsMatch(text) ? Kinds.Delete : 0) | (Started().IsMatch(text) ? Kinds.Run : 0) | (Guarded().IsMatch(text) ? Kinds.Secure : 0)) is not Kinds.None and var all ? all : unknown;

    private static IEnumerable<string> Sentences(string text) => Ends().Split(text.Length > 14_000 ? text[..14_000] : text).Select(x => x.Trim()).Where(x => x.Length > 2);

    /// <summary>A yes to "Delete a.txt?" also covers the question Windows puts after it, unless that one says something new.</summary>
    public static bool Follows(Risk asked, string sentence) => !Graver().IsMatch(sentence) && (asked switch
    {
        Risk.Delete => Deleting(), Risk.Send or Risk.Post => Sending(), Risk.Buy => Money(), Risk.Uninstall or Risk.Install => Installing(), Risk.Power => Closing(), _ => null,
    })?.IsMatch(sentence) == true;

    /// <summary>The window warns of more than the owner has agreed to: for good, for everyone, all of them.</summary>
    public static bool SaysMore(ScreenState s) => Sentences(s.Title + "\n" + s.Text).Any(x => Graver().IsMatch(x) && (x.EndsWith('?') || NoWayBack().IsMatch(x) || Acts().IsMatch(x)));

    /// <summary>"Turn off 2-Step Verification", or "Disable" under "this makes your account less secure".</summary>
    public static bool Weakens(string label, ScreenState s) => OffName().IsMatch(RiskyWords.Fold(label)) && (Guard().IsMatch(RiskyWords.Fold(label)) || Off(label) && Sentences(s.Title + "\n" + s.Text).Any(x => Weaker().IsMatch(x)));
    /// <summary>A name that switches something off. "Pause" and "Stop" belong to players.</summary>
    public static bool Off(string label) => OffWord().IsMatch(RiskyWords.Fold(label));

    /// <summary>"We use cookies." Agreeing to that is what everybody does all day.</summary>
    public static bool Cookies(string label, ScreenState s) => CookieYes().IsMatch(RiskyWords.Fold(label)) && (s.Controls.Any(c => c.Role == "button" && CookieButton().IsMatch(c.Label)) || s.Text is { } t && CookieText().IsMatch(t));

    // ---- a file to hand over ----

    /// <summary>The Open dialog of a browser, a mail or a chat program: the file chosen there goes to a page or a person.</summary>
    public static Control? Picker(ScreenState s) => s.Controls.Count(c => c.Role == "button" && PickButton().IsMatch(RiskyWords.Fold(c.Label))) > 0
        ? s.Controls.FirstOrDefault(c => c.Role is "field" or "popup" or "search" && FileName().IsMatch(RiskyWords.Fold(c.Label))) : null;
    /// <summary>A file in the list of an Open or Save box: Delete puts the file itself into the bin.</summary>
    public static bool Files(ScreenState s, Control? at) => at?.Role is "listitem" or "row" && s.Controls.Any(c => c.Role is "field" or "popup" && FileName().IsMatch(RiskyWords.Fold(c.Label)));
    public static bool Picks(string label) => PickButton().IsMatch(RiskyWords.Fold(label));

    // ---- Explorer ----

    /// <summary>
    /// What Explorer's list writes beside a name: "12/21/2026 10:00 AM  Application  2,345 KB". Windows leaves out the endings of
    /// names, so setup.exe is only called "setup".
    /// </summary>
    public static string? Beside(string label, ScreenState s)
    {
        if (s.Text is not { Length: > 0 } text || label.Length == 0) return null;
        var lines = text.Split('\n');
        // Windows 11 gives the name alone, and the columns come on the line below it.
        for (var i = 0; i + 1 < lines.Length; i++)
            if (lines[i].Trim().Equals(label.Trim(), StringComparison.OrdinalIgnoreCase) && RowDate().IsMatch(lines[i + 1])) return "  " + lines[i + 1].Trim();
        var rows = lines.Where(l => l.StartsWith(label, StringComparison.OrdinalIgnoreCase) && l.Length > label.Length && l[label.Length] is ' ' or '\t').Select(l => l[label.Length..]).ToList();
        return rows.FirstOrDefault(r => r.StartsWith("  ", StringComparison.Ordinal) && r.Trim().Length > 3) ?? rows.FirstOrDefault(r => RowFacts().IsMatch(r));
    }
    [GeneratedRegex(@"^\s*\d{1,4}[./-]\s?\d{1,2}[./-]\s?\d{2,4}\b")] private static partial Regex RowDate();
    public static bool Starts(string beside) => ProgramType().IsMatch(beside);
    public static bool Folder(string beside) => FolderType().IsMatch(beside);

    [GeneratedRegex(@"^(?:(?:yes|ja|oui|si|sim|tak|ano|igen|da|evet|joo|kylla)\b.*|ok|okay|(?:continue|proceed|confirm|accept|agree|i agree|leave|reload|weiter|fortfahren|bestatigen|continuer|poursuivre|confirmer|continuar|confirmar|aceptar|aceitar|continua|conferma|accetta|doorgaan|bevestigen|fortsatt|fortsaet|fortsette|jatka|kontynuuj|pokracovat)\b.*|go ahead|next|done|finish|apply|got it|suivant|valider|siguiente|avanti|volgende|nasta|naste|dalej|dalsi|cancel \w+.*)$")] private static partial Regex VagueName();
    /// <summary>Buttons of a grave window that do nothing grave: they save, explain or look.</summary>
    [GeneratedRegex(@"^(?:save|close|help|learn|more|details|show|view|see|settings|options|copy|print|minimi[sz]e|maximi[sz]e|restore|search|browse|duplicate|change|modif\w*|edit|choose|download|back up|try|manage|revoir|details|hilfe|mehr|speichern|aide|enregistrer|ayuda|guardar)\b")] private static partial Regex Aside();
    [GeneratedRegex(@"^(?:turn off|switch off|disable|deactivate|ausschalten|deaktivieren|desactiver|desactivar|disattiva|uitschakelen)\b")] private static partial Regex OffWord();
    [GeneratedRegex(@"^(?:turn off|switch off|disable|deactivate|remove|stop|pause|ausschalten|deaktivieren|desactiver|desactivar|disattiva|uitschakelen)\b|\b(?:ausschalten|deaktivieren)$")] private static partial Regex OffName();
    [GeneratedRegex(@"\b(?:protection|security|verification|two factor|2fa|2 step|two step|encryption|firewall|antivirus|defender|lock|passcode|backup|schutz|verschlusselung|protection|chiffrement|proteccion|cifrado)\b")] private static partial Regex Guard();
    [GeneratedRegex(@"\bless (?:secure|protected|safe)\b|\bvulnerable\b|\bat risk\b|\blayer of (?:protection|security)\b|\bunprotected\b|\bweniger (?:sicher|geschützt)\b|\bmoins (?:sûr|protégé)\w*", RegexOptions.IgnoreCase)] private static partial Regex Weaker();
    [GeneratedRegex(@"^(?:no|nein|non|nao|nej|nee|nei|ei|nie|ne)$")] private static partial Regex NoName();
    [GeneratedRegex(@"^(?:leave|reload|continue|proceed|weiter|continuer|continuar|continua|doorgaan)\b")] private static partial Regex LeaveName();
    [GeneratedRegex(@"^(?:cancel|no|no thanks|not now|never mind|dont .*|go back.*|back to .*|stay|stay on page|keep .*|cancel and .*|cancel \w+|abort|dismiss|abbrechen.*|nein|annuler|non|cancelar|volver.*|no gracias|nao|annulla|annuleren|nee|avbryt|nej|annuller|nei|peruuta|ei|anuluj|nie|zrusit|ne|megse|anulare|nu|отмена|нет)$")] private static partial Regex OutName();
    [GeneratedRegex(@"(?<=[.?!])\s+|\s*\n+\s*|\s{3,}")] private static partial Regex Ends();
    [GeneratedRegex(@"\b(?:want to|like to|wish to)?\s*save (?:the |your |these |all )?(?:changes|file|document|work)\b.*\?|\bsave .{1,120}\?$|änderungen .*speichern\?|enregistrer .*modifications.*\?|guardar .*cambios.*\?|salvare .*modifiche.*\?|wijzigingen .*opslaan\?", RegexOptions.IgnoreCase)] private static partial Regex SaveQuestion();
    [GeneratedRegex(@"\b(?:cannot|can't|can not|can’t) be (?:undone|reversed|recovered|restored|canceled|cancelled)|\bpermanently\b|\bwants? (?:to |additional )?access\b|\bwill (?:be able|have access) to\b|\ballow .{1,60} to (?:access|use|view|manage|read|send)\b|\birreversible|\bare you sure\b|\bwill be (?:deleted|removed|erased|lost|reset|overwritten|replaced|shared|published|cancell?ed|closed)\b|\bwill (?:also )?(?:erase|delete|wipe|destroy|overwrite|invalidate|remove all)\b|\b(?:may|might|will) not be saved\b|\b(?:you'll|you will|you’ll|you may|will) lose\b|\bunsaved changes\b|rückgängig gemacht|endgültig|sind sie sicher|définitivement|irréversible|êtes-vous sûr|no se puede deshacer|definitivamente|está seguro|tem certeza|non può essere annullat|sei sicuro|ongedaan worden gemaakt|weet je zeker|weet u zeker", RegexOptions.IgnoreCase)] private static partial Regex NoWayBack();
    [GeneratedRegex(@"\b(?:you|card|account|method)(?: on file)?(?:'ll| will|’ll) be (?:charged|billed|debited)|\bby (?:clicking|tapping|selecting|pressing|continuing|confirming)\b.{0,120}\b(?:pay|purchase|order|charge[ds]?|bill(?:ed)?|subscri|authori[sz]e)|\bfree trial\b.{0,120}[$€£]\s?\d|\b(?:pay|payment|order|total|transfer|send)\b.{0,40}[$€£]\s?\d.{0,60}\?", RegexOptions.IgnoreCase)] private static partial Regex Money();
    [GeneratedRegex(@"\b(?:delete|remove|erase|overwrite|replace|already exists|format|uninstall|install|send|submit|pay|buy|restart|reboot|shut ?down|sign out|log out|discard|lose|lost|reset|disable|turn off|allow|permission|make changes to|trust|run this|unverified|unknown publisher|harm|virus|share|publish|merge|unsubscribe|terminate|end task|stop sharing|löschen|entfernen|überschreiben|ersetzen|installieren|zulassen|supprimer|remplacer|écraser|autoriser|eliminar|borrar|reemplazar|permitir|elimina|eliminare|sostituire|consenti|verwijderen|vervangen|toestaan|ta bort|ersätta|slette?|erstatte?)\b", RegexOptions.IgnoreCase)] private static partial Regex Acts();
    /// <summary>Said without a question mark. "Setup will install VLC. Click Next" is none of these.</summary>
    [GeneratedRegex(@"\balready exists\b|\bharm(?:ful)?\b|\bvirus\b|\bunverified\b|\bunknown publisher\b|\bat risk\b|\bbereits vorhanden\b|\bexiste déjà\b|\bya existe\b|\besiste già\b|\bbestaat al\b", RegexOptions.IgnoreCase)] private static partial Regex Danger();
    [GeneratedRegex(@"\bpermanent|\baccounts?\b|\beverything\b|\bfor good\b|\beveryone\b|\beverybody\b|\ball \d|\b\d{2,} (?:items|files|messages|people|recipients)\b|\bother people\b|\bendgültig|\bdéfinitivement|\bdefinitivamente", RegexOptions.IgnoreCase)] private static partial Regex Graver();
    // For KindsOf. A word too many here only costs a question.
    [GeneratedRegex(@"\b(?:pay(?:s|ing|ment|ments)?|paid|charge[ds]?|bill(?:s|ed|ing)?|buy|purchas\w*|refund\w*|subscri\w+|plan|membership|order(?:s|ed)?|booking|reservation|transfer(?:s|red)?|fees?)\b|[$€£]\s?\d|\d\s?[€£]", RegexOptions.IgnoreCase)] private static partial Regex Paid();
    [GeneratedRegex(@"\b(?:send|sends|sent|sending|submit\w*|share[ds]?|sharing|publi\w+|post|posts|posted|merge[ds]?|unsubscrib\w*|e-?mail(?:s|ed)?|messages?|people|everyone|everybody|anyone|recipients?|attendees|call)\b", RegexOptions.IgnoreCase)] private static partial Regex Sent();
    [GeneratedRegex(@"\b(?:delet\w+|remov\w+|eras\w+|overwrit\w+|replac\w+|already exists|format(?:s|ted|ting)?|lose|lost|discard\w*|reset\w*|(?:not|n['’]t) be (?:saved|recovered|restored)|unsaved|wip(?:e|es|ed|ing)|destroy\w*|clos(?:e|es|ed|ing)|cancell?(?:s|ed|ing|ation)?|terminat\w+|end task|restart\w*|reboot\w*|shut ?down|empt(?:y|ied)|disconnect\w*|sav(?:e|ed|ing))\b", RegexOptions.IgnoreCase)] private static partial Regex Gone();
    [GeneratedRegex(@"\b(?:(?:un|re)?install\w*|run|runs|running|unverified|unknown publisher|make changes to|harm(?:s|ful)?|virus|malware|scripts?|programs?|commands?|macros?|updates?)\b", RegexOptions.IgnoreCase)] private static partial Regex Started();
    [GeneratedRegex(@"\b(?:access|allow\w*|permissions?|trust\w*|sign(?:ed|s|ing)? ?(?:in|out)|log(?:ged|s|ging)? ?(?:in|out)|disabl\w+|turn(?:ed|ing|s)? off|secur\w+|risk|(?:un)?protect\w*|vulnerable|passwords?|passcode|codes?|keys?|invalidat\w+|accounts?|encrypt\w*|unverified|unknown publisher|virus|malware|administrator|location|camera|microphone)\b", RegexOptions.IgnoreCase)] private static partial Regex Guarded();
    [GeneratedRegex(@"\b(?:delete|remove|erase|bin|trash|move|lösch|papierkorb|supprim|corbeille|elimin|borrar|papelera|cestino|verwijder|prullenbak)", RegexOptions.IgnoreCase)] private static partial Regex Deleting();
    [GeneratedRegex(@"\b(?:send|sending|subject|attach|recipient|message|mail|post|senden|betreff|envoyer|objet|enviar|asunto|inviare|oggetto|verzenden)", RegexOptions.IgnoreCase)] private static partial Regex Sending();
    [GeneratedRegex(@"\b(?:install|uninstall|remove|app|program|related info|deinstall|désinstall|desinstal)", RegexOptions.IgnoreCase)] private static partial Regex Installing();
    [GeneratedRegex(@"\b(?:restart|shut|close|sign out|apps? (?:is|are) (?:still )?open|neu starten|redémarrer|reiniciar)", RegexOptions.IgnoreCase)] private static partial Regex Closing();
    [GeneratedRegex(@"^(?:accept|agree|i agree|i accept|allow|ok|okay|got it|yes|continue|akzeptieren|alle akzeptieren|zustimmen|einverstanden|accepter|j accepte|aceptar|acepto|aceitar|accetta|accetto|accepteren|akkoord|acceptera|accepter alle|godta)\b")] private static partial Regex CookieYes();
    [GeneratedRegex(@"\b(?:accept|allow|reject|decline|manage|only|necessary|essential) .{0,20}cookies?\b|\bmanage (?:options|choices|preferences|consent)\b|\breject all\b|\bprivacy (?:settings|preferences|choices|options)\b|\bdo not sell\b|\bnotwendige\b.*|\balle ablehnen\b|\btout refuser\b|\brechazar todo\b|\brifiuta tutto\b", RegexOptions.IgnoreCase)] private static partial Regex CookieButton();
    [GeneratedRegex(@"\b(?:we|this site|this website|our partners|wir|nous|usamos|utilizamos|utilizziamo)\b[^.\n]{0,80}\bcookies?\b", RegexOptions.IgnoreCase)] private static partial Regex CookieText();
    [GeneratedRegex(@"^(?:open|insert|attach|upload|choose|select|offnen|einfugen|auswahlen|ouvrir|inserer|joindre|abrir|insertar|adjuntar|apri|inserisci|openen|invoegen|oppna|infoga|abn|indsaet|apne|sett inn|avaa|otworz|otevrit)$")] private static partial Regex PickButton();
    [GeneratedRegex(@"^(?:file name|filename|dateiname|nom du fichier|nom de fichier|nombre|nombre de archivo|nome file|nome do ficheiro|nome do arquivo|bestandsnaam|filnamn|filnavn|tiedostonimi|nazwa pliku|nazev souboru)$")] private static partial Regex FileName();
    [GeneratedRegex(@"\d{1,2}[./-]\d{1,2}[./-]\d{2,4}|\b\d[\d.,]* ?(?:KB|MB|GB|bytes)\b|\bfile folder\b|\bapplication\b", RegexOptions.IgnoreCase)] private static partial Regex RowFacts();
    [GeneratedRegex(@"\b(?:application(?! extension)|anwendung|aplicaci[oó]n|applicazione|aplicativo|toepassing|windows installer package|windows batch file|windows command script|windows powershell script|registration entries|vbscript script file|vbscript encoded file|jscript script file|javascript file|html application|screen saver|shortcut|internet shortcut|msix package|appx package|python file|disc image file|executable jar file|clickonce|verknüpfung|raccourci|acceso directo)\b", RegexOptions.IgnoreCase)] private static partial Regex ProgramType();
    [GeneratedRegex(@"\b(?:file folder|dateiordner|dossier de fichiers|carpeta de archivos|cartella di file|bestandsmap|filmapp|filmappe|compressed \(zipped\) folder)\b", RegexOptions.IgnoreCase)] private static partial Regex FolderType();
}
