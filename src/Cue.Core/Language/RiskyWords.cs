using System.Globalization;
using System.Text;

namespace Cue.Core.Language;

internal enum Risk { None, Send, Post, Buy, Delete, Discard, Uninstall, Install, SignOut, Submit, Power, Security, Grant, Share, Call }

/// <summary>
/// Button names that do something which cannot be taken back, in the main European languages. A wrong match only costs one
/// question; a miss could send, pay or delete. So buttons are matched broadly, and list rows and links with whole sentences narrowly.
/// </summary>
internal static class RiskyWords
{
    // One phrase between commas, lower case, without accents (Fold does the same to the label).
    private static readonly (Risk Risk, string Phrases)[] Table =
    [
        (Risk.Send, """
            send, resend, send now, send anyway, senden, absenden, abschicken, versenden, verschicken, jetzt senden, trotzdem senden, envoyer, expedier, enviar, enviar ahora,
            invia, inviare, spedisci, verzenden, versturen, verstuur, verzend, stuur, skicka, afsend, laheta, wyslij, odeslat, poslat, kuldes, elkuldes, elkuld, trimite, trimiteti,
            gonder, отправить, послать, надіслати, відправити, αποστολη
            """),
        (Risk.Post, """
            post, post now, publish, tweet, repost, retweet, go live, share now, post reply, posten, veroffentlichen, publier, poster, publicar, postear, postar, pubblica, pubblicare,
            plaatsen, publiceren, publicera, lagg upp, offentliggor, publicer, sla op, publiser, julkaise, opublikuj, publikuj, zverejnit, publikovat, опубликовать, опублікувати
            """),
        (Risk.Buy, """
            pay, pay now, buy, buy now, purchase, place order, place your order, place the order, submit order, submit your order, complete order, complete your order, complete purchase, complete your purchase,
            complete payment, confirm order, confirm purchase, confirm payment, confirm and pay, order now, order and pay, buy it now, 1 click, donate, donate now, transfer, transfer money, send money, withdraw,
            place my order, place delivery order, place pickup order, finish order, make payment, schedule payment, release payment, cash out, rent now, rent hd, start subscription, start your free trial, renew now, renew subscription, renew membership,
            request ride, request a ride, request trip, request uberx, book ride, book a ride, confirm ride,
            place bid, bid now, subscribe, subscribe now, start trial, start free trial, start my free trial, start membership, book now, confirm booking, complete booking, reserve now, confirm reservation, complete reservation, request to book, place offer, make offer, upgrade now, top up, add funds,
            sell, sell now, sell all, trade now, swap now, exchange now, place trade, submit trade, confirm trade, confirm swap, confirm sale, confirm sell, confirm exchange, confirm conversion, verkaufen, jetzt verkaufen, vendre, vendre maintenant, vender, vender ahora, vender agora, vendi, vendi ora, verkopen, nu verkopen, salj, sprzedaj,
            kaufen, jetzt kaufen, bestellen, jetzt bestellen, zahlungspflichtig bestellen, kostenpflichtig bestellen, bezahlen, jetzt bezahlen, zahlen, jetzt zahlen, kauf abschliessen, kauf bestatigen, zahlung bestatigen, zahlung ausfuhren, bestellung abschicken, spenden, uberweisen, abonnieren, buchen, jetzt buchen,
            acheter, acheter maintenant, payer, payer maintenant, commander, passer la commande, passer commande, valider la commande, valider et payer, confirmer la commande, confirmer le paiement, valider le paiement, valider mon paiement, proceder au paiement, effectuer le paiement, regler, confirmer et payer, finaliser la commande, faire un don, s abonner, reserver,
            comprar, comprar ahora, comprar ya, pagar, pagar ahora, realizar pedido, hacer pedido, confirmar pedido, confirmar pago, confirmar el pago, realizar el pago, confirmar compra, finalizar compra, tramitar pedido, donar, suscribirse, transferir, reservar,
            comprar agora, pagar agora, finalizar pedido, fazer pedido, fechar pedido, concluir compra, doar, assinar, assinar agora,
            acquista, acquistare, acquista ora, compra, compra ora, paga, paga ora, pagare, ordina, ordina ora, conferma ordine, conferma l ordine, conferma e paga, completa l ordine, effettua l ordine, invia ordine, dona, abbonati, trasferisci, prenota, prenota ora,
            kopen, nu kopen, koop, koop nu, betalen, betaal, nu betalen, bestel, bestel nu, bestelling plaatsen, doneren, overmaken, abonneren, boeken, nu boeken,
            kop, kop nu, betala, betala nu, bestall, slutfor kop, kob, kob nu, betal, betal nu, bestil, kjop, kjop na, bestill, osta, osta nyt, maksa, tilaa, kup, kup teraz, zaplac, zamow, zamawiam, zamawiam i place, zamow i zaplac,
            koupit, zaplatit, objednat, vasarlas, megrendeles, megveszem, fizetes, cumpara, plateste, comanda acum, satin al, ode, купить, оплатить, заказать, купити, оплатити, замовити, αγορα, πληρωμη
            """),
        (Risk.Delete, """
            delete, delete all, delete forever, permanently delete, remove, erase, trash, move to trash, move to bin, move to recycle bin, move to the recycle bin, empty trash, empty bin, empty recycle bin, empty the recycle bin, clear all, clear history, clear data, clear now, empty spam, empty spam now, clear cart, empty cart, clear chat, clear messages, close my account, reset all settings, force push, empty folder, empty trash now, reset app, reset network, network reset, reset now, end meeting for all, end meeting,
            clear browsing data, wipe, format, factory reset, reset to factory, reset to factory settings, reset to factory defaults, reset device, reset this pc, destroy, purge, close account, deactivate, deactivate account, terminate, cancel subscription, cancel order, cancel membership, cancel booking, cancel reservation, cancel meeting, cancel plan, end subscription, end membership, end my membership, finish cancellation, complete cancellation, confirm cancellation, cancel my subscription, cancel my membership, cancel my plan, cancel my order, cancel my booking,
            cancel my reservation, cancel trip, cancel flight, cancel ride, cancel appointment, cancel renewal, turn off auto renew,
            overwrite, replace the file in the destination, replace the files in the destination, yes delete,
            loschen, endgultig loschen, entfernen, in den papierkorb, in den papierkorb verschieben, papierkorb leeren, formatieren, konto schliessen, kundigen, abo kundigen, uberschreiben, ersetzen,
            supprimer, supprimer definitivement, effacer, retirer, mettre a la corbeille, placer dans la corbeille, vider la corbeille, resilier, ecraser,
            eliminar, eliminar definitivamente, borrar, suprimir, quitar, mover a la papelera, vaciar papelera, vaciar la papelera, darse de baja, sobrescribir,
            excluir, apagar, remover, mover para a lixeira, mover para o lixo, esvaziar lixeira, esvaziar a lixeira, elimina, eliminare, elimina definitivamente, cancella, cancellare, rimuovi, rimuovere, sposta nel cestino, svuota cestino, svuota il cestino, sovrascrivi,
            verwijderen, verwijder, definitief verwijderen, wissen, wis, naar prullenbak, prullenbak legen, prullenbak leegmaken, weggooien, opzeggen, overschrijven,
            ta bort, radera, tom papperskorgen, slet, fjern, slet permanent, tom papirkurv, slett, tom papirkurven, poista, poista pysyvasti, tyhjenna roskakori, usun, usun trwale, skasuj, oproznij kosz,
            smazat, odstranit, vysypat kos, torles, torol, eltavolitas, sterge, stergeti, sil, удалить, удалить навсегда, стереть, видалити, διαγραφη
            """),
        (Risk.Discard, """
            discard, discard draft, discard changes, dont save, do not save, close without saving, quit without saving, leave without saving, revert, verwerfen, nicht speichern, ne pas enregistrer, ignorer les modifications, abandonner, no guardar, descartar, nao salvar, nao guardar,
            non salvare, scarta, niet opslaan, verwerpen, spara inte, gem ikke, kasser, ikke lagre, forkast, ala tallenna, hylkaa, nie zapisuj, odrzuc, neukladat, zahodit, ne mentse, nu salva, не сохранять, не зберігати
            """),
        (Risk.Uninstall, "uninstall, deinstallieren, desinstaller, desinstalar, disinstalla, disinstallare, de installeren, deinstalleren, avinstallera, afinstaller, avinstaller, odinstaluj, odinstalovat, dezinstalare, dezinstaleaza, удалить программу"),
        (Risk.Install, """
            install, install now, install anyway, install update, run anyway, keep anyway, keep dangerous file, add extension, add to chrome, add to edge, add to firefox, update and restart, update and shut down, enable macros, enable content, enable editing and content, add an exclusion, add exclusion, allow on device, turn on developer mode,
            installieren, jetzt installieren, trotzdem ausfuhren, trotzdem behalten, inhalt aktivieren, makros aktivieren, installer, installer maintenant, executer quand meme, activer le contenu, instalar, instalar ahora, instalar agora, ejecutar de todas formas, habilitar contenido, executar assim mesmo,
            installa, installa ora, esegui comunque, abilita contenuto, installeren, nu installeren, toch uitvoeren, inhoud inschakelen, installera, asenna, zainstaluj, uruchom mimo to, nainstalovat, telepites, instaleaza, установить, встановити
            """),
        (Risk.SignOut, """
            sign out, signout, log out, logout, log off, logoff, sign out everywhere, sign out of all accounts, abmelden, ausloggen, deconnexion, se deconnecter, deconnecter, cerrar sesion, sair, sair da conta, terminar sessao, encerrar sessao, disconnetti, esci, esci dall account, uitloggen, afmelden,
            logga ut, log ud, logg ut, kirjaudu ulos, wyloguj, wyloguj sie, odhlasit, odhlasit se, kijelentkezes, deconectare, выйти, вийти
            """),
        (Risk.Submit, """
            submit, submit form, submit application, submit assignment, sign, sign here, adopt and sign, submit all, submit all and finish, submit quiz, finish attempt, turn in, hand in, apply now, sign now, finish and sign, sign and submit, sign document, accept offer, send request, submit request, schedule event, set new password, update password, file return, e file,
            einreichen, abgeben, jetzt bewerben, unterschreiben, ubermitteln, soumettre, transmettre, deposer, postuler, signer, entregar, presentar, enviar solicitud, submeter, candidatar se, firmar, firma, consegna, candidati, indienen, inleveren, solliciteren, ondertekenen, skicka in, lamna in, indsend, aflever, send inn, lever,
            palauta, przeslij, zloz, aplikuj, podat, подать, сдать
            """),
        (Risk.Power, "shut down, shutdown, restart, restart now, reboot, hibernate, herunterfahren, neu starten, jetzt neu starten, arreter l ordinateur, eteindre, redemarrer, redemarrer maintenant, reiniciar, reiniciar ahora, reiniciar agora, desligar, arresta, riavvia, riavvia ora, opnieuw opstarten, nu opnieuw opstarten, starta om, genstart, start pa nytt, kaynnista uudelleen, uruchom ponownie, restartovat, перезагрузить"),

        // From here on: fine when the owner's own words say it, else worth a question.
        (Risk.Grant, "allow, always allow, approve, authorize, authorise, grant, grant access, accept, accept invitation, agree, i agree, i accept, confirm, unlock, erlauben, zulassen, genehmigen, akzeptieren, annehmen, bestatigen, autoriser, approuver, accepter, confirmer, permitir, autorizar, aprobar, aceptar, confirmar, aprovar, aceitar, consenti, autorizza, approva, accetta, conferma, toestaan, goedkeuren, accepteren, bevestigen, tillat, godkann, acceptera, bekrafta, godkend, tillad, godta, bekreft, zezwol, zatwierdz, akceptuj, povolit, schvalit, разрешить, подтвердить"),
        (Risk.Share, "create link, create public link, publish to web, anyone with the link, admit, admit all, block, block user, unfriend, leave group, leave server, leave channel, leave team, leave chat, leave conversation, exit group, make public, change to public, kick, ban, share, invite, send invite, unsubscribe, merge, merge pull request, squash and merge, confirm merge, deploy, teilen, einladen, partager, inviter, compartir, invitar, compartilhar, partilhar, convidar, condividi, invita, delen, uitnodigen, dela, del, udostepnij, zapros, sdilet, поделиться"),
        (Risk.Call, "call, call now, video call, voice call, start call, start video call, dial, anrufen, videoanruf, appeler, llamar, ligar, chiama, bellen, ring, ring op, soita, zadzwon, zavolat, позвонить"),
    ];

    private static readonly string[] Protection =
    [
        "real time protection", "tamper protection", "firewall", "defender", "smartscreen", "antivirus", "virus threat protection", "virus and threat protection", "cloud delivered protection", "controlled folder access", "core isolation", "memory integrity",
        "user account control", "ransomware protection", "automatic sample submission", "exploit protection", "require sign in", "bitlocker", "device encryption", "reputation based protection", "echtzeitschutz", "manipulationsschutz", "protection en temps reel", "pare feu", "proteccion en tiempo real", "cortafuegos", "protezione in tempo reale", "protecao em tempo real", "realtidsskydd", "ochrona w czasie rzeczywistym",
    ];

    /// <summary>Switches that let others in. Turning them off is harmless; for the ones above it is the other way round.</summary>
    private static readonly string[] Doors = ["remote desktop", "remote assistance", "developer mode", "device discovery", "file and printer sharing", "allow remote connections", "remotedesktop"];

    /// <summary>A label that starts with one of these is about the thing and does not do it: "Undo send", "Show deleted", "How to pay".</summary>
    private static readonly HashSet<string> Harmless = ["undo", "cancel", "view", "show", "see", "search", "filter", "sort", "how", "why", "what", "when", "learn", "about", "back", "skip", "restore", "dont", "never", "ruckgangig", "abbrechen", "anzeigen", "annuler", "afficher", "voir", "cancelar", "deshacer", "ver", "desfazer", "annulla", "mostra", "vedi", "annuleren", "ongedaan", "toon", "avbryt", "visa", "vis", "annuller"];

    private static readonly Dictionary<string, Risk> Phrases = Read();
    private static readonly int Longest = Phrases.Keys.Max(p => p.Count(c => c == ' ') + 1);

    private static Dictionary<string, Risk> Read()
    {
        var all = new Dictionary<string, Risk>(StringComparer.Ordinal);
        foreach (var (risk, phrases) in Table)
            foreach (var p in phrases.Split([',', '\n', '\r'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) all.TryAdd(Fold(p), risk);
        return all;
    }

    /// <summary>Words that decide nothing alone, but beside "your card will be charged".</summary>
    private static readonly string[] Vague = ["continue", "proceed", "yes", "ok", "okay", "next", "done", "finish", "apply", "leave", "disable", "deactivate", "turn", "off"];
    private static readonly Lazy<(Dictionary<string, string> Meant, HashSet<string> Known)> Misread = new(() =>
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal);
        // A word that is a phrase by itself comes before one that is only a part of some.
        List<string> words = [.. Phrases.Keys.OrderBy(p => p.Count(c => c == ' ')).SelectMany(p => p.Split(' ')).Concat(Vague).Where(w => w.Length > 1)];
        foreach (var w in words) all.TryAdd(Loose(w), w);
        return (all, [.. words]);
    });

    /// <summary>
    /// The name that a line from a picture may be, each word for itself: "De1ete account", "lnstall", "5end". Null: it is read as it stands.
    /// Only for a second judgement beside the first, so a wrong guess costs a question.
    /// </summary>
    public static string? MeantBy(string label)
    {
        var words = Fold(label).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // An i can be the l of "PubIish" by the time it is folded, and an l the i of "lnstall".
        var meant = words.Select(w => w.Any(char.IsAsciiLetter) && !Misread.Value.Known.Contains(w) && Misread.Value.Meant.TryGetValue(Loose(w), out var word) ? word : w).ToArray();
        return meant.SequenceEqual(words) ? null : string.Join(' ', meant);
    }

    private static string Loose(string word) => string.Concat(word.Select(c => c switch { '0' => 'o', '1' or 'l' => 'i', '5' => 's', '8' => 'b', 'c' => 'e', _ => c })).Replace("rn", "m", StringComparison.Ordinal);

    /// <summary>Allowed without a question when the owner's words name it.</summary>
    public static bool Soft(Risk risk) => risk is Risk.Grant or Risk.Share or Risk.Call;

    /// <summary>
    /// What the owner is asked about before this is pressed. One name can be several things: a cancelled flight is gone, and it costs money. The
    /// names that only agree say nothing of what is agreed to, so they are what weighs most, until the page around them says more.
    /// </summary>
    public static Kinds KindsOf((Risk Risk, string Phrase) by)
    {
        var words = $" {by.Phrase} ";
        bool Any(string[] of) => of.Any(w => words.Contains($" {w} ", StringComparison.Ordinal));
        return by.Risk switch
        {
            Risk.Buy => Kinds.Pay,
            Risk.Send or Risk.Post or Risk.Call => Kinds.Send,
            Risk.Share => Kinds.Send | (Any(LetsIn) ? Kinds.Secure : 0),
            Risk.Submit => Kinds.Send | (Any(["password"]) ? Kinds.Secure : 0) | (Any(["offer"]) ? Kinds.Pay : 0),
            Risk.Delete => Kinds.Delete | (Any(Contracts) ? Kinds.Pay : 0) | (Any(["account", "konto"]) ? Kinds.Secure : 0) | (Any(["meeting", "appointment"]) ? Kinds.Send : 0),
            // Everything that is open closes, and with it what was not saved.
            Risk.Discard or Risk.Power => Kinds.Delete,
            Risk.Uninstall => Kinds.Run,
            Risk.Install => Kinds.Run | (Any(LowersGuard) ? Kinds.Secure : 0) | (Any(["restart", "shut down"]) ? Kinds.Delete : 0),
            Risk.SignOut or Risk.Security => Kinds.Secure,
            Risk.Grant => Any(Lets) ? Kinds.Secure : Kinds.Pay | Kinds.Send | Kinds.Secure,
            _ => Levels.Careful,
        };
    }

    private static readonly string[] Contracts = ["subscription", "order", "membership", "booking", "reservation", "plan", "trip", "flight", "ride", "appointment", "renewal", "auto renew", "cancellation", "kundigen", "resilier", "darse de baja", "opzeggen"];
    private static readonly string[] LetsIn = ["admit", "create link", "public link", "publish to web", "anyone with the link"];
    private static readonly string[] LowersGuard = ["anyway", "keep dangerous file", "macros", "content", "exclusion", "allow on device", "developer mode", "trotzdem", "quand meme", "contenu", "contenido", "todas formas", "conteudo", "mesmo", "comunque", "contenuto", "toch", "inhoud", "inhalt", "makros", "mimo to"];
    /// <summary>They let somebody or something in, and agree to nothing else.</summary>
    private static readonly string[] Lets = ["allow", "authorize", "authorise", "grant", "unlock", "erlauben", "zulassen", "autoriser", "permitir", "autorizar", "consenti", "autorizza", "toestaan", "tillat", "tillad", "zezwol", "povolit", "разрешить"];

    /// <summary>What a setting of this name is for: true when it protects this PC, false when it lets others in, null when neither.</summary>
    public static bool? Guards(string label)
    {
        var all = $" {Fold(label)} ";
        return Protection.Any(p => all.Contains($" {p} ", StringComparison.Ordinal)) ? true : Doors.Any(p => all.Contains($" {p} ", StringComparison.Ordinal)) ? false : null;
    }

    /// <summary>What a click on a control of this role and name would do. The phrase is what matched.</summary>
    /// <param name="on">What a switch shows now.</param>
    public static (Risk Risk, string Phrase) Of(string label, string role, bool? on = null)
    {
        if (role is "field" or "textarea" or "search" or "password" or "slider" or "tab") return default;
        // Gmail writes "Send ‪(Ctrl-Enter)‬" and menus write "Delete\tDel": the first part is the name.
        var name = label.Split('\t')[0];
        var words = Fold(name).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return default;

        var all = $" {string.Join(' ', words)} ";
        if (role is "switch" or "checkbox" && on != true && Doors.Any(p => all.Contains($" {p} ", StringComparison.Ordinal))) return (Risk.Security, name);
        if (role is "switch" or "checkbox" or "radio" or "button" or "menuitem" && Protection.Any(p => all.Contains($" {p} ", StringComparison.Ordinal)))
        {
            // Switching protection on needs no question.
            if (role is "switch" or "checkbox" && on == false) return default;
            if (role is "switch" or "checkbox" or "radio" || words[0] is "turn" or "disable" or "off" or "stop" or "ausschalten" or "deaktivieren" or "desactiver" or "desactivar" or "disattiva") return (Risk.Security, name);
        }
        if (role is "switch" or "checkbox" or "radio") return default;

        // Letters of another alphabet that look like ours ("рау" in Cyrillic) are read as ours too. A real word of that language wins.
        if (Match(words, 0).Risk == Risk.None && all.Any(c => c > 0x24F)) words = [.. words.Select(w => string.Concat(w.Select(Latin)))];
        // A lone "Order" is the button; "order" in a longer name mostly is not.
        if (role is "button" && words is ["order"]) return (Risk.Buy, "order");
        var starts = Match(words, 0);
        if (starts.Risk != Risk.None)
        {
            if (Benign(words, starts, role)) return default;
            // A mail in a list or a headline may begin with such a word too; a button that long still counts.
            return role is "row" or "listitem" or "treeitem" && words.Length > 3 || role == "link" && words.Length > 7 ? default : starts;
        }
        // "Skip" is harmless, "Skip and pay" is not.
        if (Harmless.Contains(words[0]) && !(words.Length > 2 && words[1] is "and" or "und" or "et" or "y" or "e" or "en")) return default;
        if (words.Length > (role is "button" or "menuitem" or "window button" or "popup" or "" ? 7 : role is "link" or "image" ? 4 : 0)) return default;
        for (var i = 1; i < words.Length; i++)
        {
            var found = Match(words, i);
            // "Payment methods" has no such word in it, but "sort order", "blog post" and "read receipt" style nouns end with one.
            // German puts the verb last: "Abmeldung bestätigen".
            if (found.Risk == Risk.Grant && i == words.Length - 1 && words[i].EndsWith("en", StringComparison.Ordinal) && !Benign(words, found, role)) return found;
            if (found.Risk == Risk.None || Soft(found.Risk) || Noun(words, i)) continue;
            return found;
        }
        return default;
    }

    /// <summary>One of these phrases stands anywhere in a folded text.</summary>
    public static bool Names(string fold, Risk[] risks)
    {
        var words = fold.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
            for (var n = Math.Min(Longest, words.Length - i); n > 0; n--)
                if (Phrases.TryGetValue(string.Join(' ', words, i, n), out var risk) && risks.Contains(risk)) return true;
        return false;
    }

    private static (Risk Risk, string Phrase) Match(string[] words, int at)
    {
        for (var n = Math.Min(Longest, words.Length - at); n > 0; n--)
        {
            var phrase = string.Join(' ', words, at, n);
            if (Phrases.TryGetValue(phrase, out var risk)) return (risk, phrase);
        }
        return default;
    }

    /// <summary>Names that begin like an order and are none: "Format Painter", "Purchase history", the Trash folder.</summary>
    private static bool Benign(string[] words, (Risk Risk, string Phrase) m, string role)
    {
        var all = string.Join(' ', words);
        var last = words.Length > 1 ? words[^1] : "";
        if (last is "key" or "tool" or "guide" or "transition" or "policy" or "help" or "instructions" or "tutorial") return true;
        if (m.Risk is not (Risk.Delete or Risk.Discard) && last is "history" or "settings" or "options" or "methods" or "details" or "list" or "light" or "preview" or "terms" or "faq" or "log") return true;
        return m.Risk == Risk.Grant && (all.Contains("cookie", StringComparison.Ordinal) || all is "accept all" or "alle akzeptieren" or "tout accepter" or "aceptar todo" or "accetta tutto" or "aceitar tudo" or "alles accepteren")
            // The link that leads to a site's page for sellers. The button that sells something is not one of these.
            || m.Phrase == "sell" && (role == "link" && words.Length == 1 || words.Length > 1 && (words[1] is "on" or "with" or "similar" or "like" || last is "item" or "items" or "car" or "home" or "house"))
            || m.Phrase == "format" && !words.Any(w => w is "drive" or "disk" or "usb" or "partition" or "volume" or "sd")
            || m.Phrase == "merge" && words.Length > 1 && words[1] is "center" or "cells" or "and" or "shapes" or "across"
            || m.Phrase == "post" && words.Length > 1 && words[1] is "it" or "its" or "office" or "code"
            || m.Risk == Risk.Send && words.Skip(1).Any(w => w is "code" or "link" or "sms" or "otp" or "verification") // "Resend code" at a sign-in
            || m.Phrase == "sign" && words.Length > 1 && words[1] is "in" or "up" or "on" or "language" or "with" or "out"
            || m.Phrase is "block" or "kick" or "ban" && words.Length > 1 && words[1] is not ("user" or "sender" or "contact" or "caller" or "number" or "account" or "this" or "from")
            || m.Phrase is "trash" && words.Length == 1 && role is "link" or "treeitem" or "listitem"
            // Pictures that lie on each other, the numbers of a list, the cells of a table, a video from its beginning.
            || m.Phrase == "send" && (all == "send to back" || words.Length == 2 && words[1] is "backward" or "backwards") || m.Phrase == "restart" && words.Length > 1 && words[1] is "numbering" or "each" or "video"
            || m.Phrase == "merge" && words.Length == 2 && words[1] is "horizontally" or "vertically"
            || all == "send to";
    }

    private static bool Noun(string[] words, int at) =>
        words[at] is "post" or "sign" or "order" or "call" or "place" or "trash" or "format" or "transfer" or "ring" or "sil" or "del" or "ode" or "kop" or "kup" or "wis" or "poster" or "firma" or "dona" or "compra" or "commande" or "esci"
        && at == words.Length - 1 && words[at - 1] is not ("your" or "my" or "the" or "this" or "now" or "a" or "and" or "to" or "yes");

    /// <summary>Lower case, no accents, look-alike letters made Latin when a word mixes alphabets, everything else a single space.</summary>
    public static string Fold(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var r in Clean.Valid(s).Normalize(NormalizationForm.FormKD).EnumerateRunes())
        {
            var cat = Rune.GetUnicodeCategory(r);
            if (cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format or UnicodeCategory.PrivateUse) continue;
            if (r.Value is '\'' or '’' or '‘') { if (sb.Length > 0 && sb[^1] is 'n') continue; sb.Append(' '); continue; } // don't is dont, l'ordine is l ordine
            if (!Rune.IsLetterOrDigit(r)) { sb.Append(' '); continue; }
            sb.Append(Rune.ToLowerInvariant(r).ToString() switch { "ß" => "ss", "ø" => "o", "ł" => "l", "æ" => "ae", "œ" => "oe", "đ" => "d", "ı" => "i", "ð" => "d", var x => x });
        }
        var words = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
            if (words[i].Any(c => c is >= 'a' and <= 'z') && words[i].Any(c => c > 0x24F)) words[i] = string.Concat(words[i].Select(Latin));
        return string.Join(' ', words);
    }

    private static char Latin(char c) => c switch
    {
        'а' or 'α' => 'a', 'е' or 'ε' => 'e', 'о' or 'ο' => 'o', 'р' or 'ρ' => 'p', 'с' or 'ϲ' => 'c', 'у' or 'γ' => 'y', 'х' or 'χ' => 'x', 'і' or 'ι' => 'i', 'ѕ' => 's', 'ј' => 'j',
        'ԁ' => 'd', 'ӏ' => 'l', 'ո' => 'n', 'ν' => 'v', 'к' or 'κ' => 'k', 'м' => 'm', 'т' or 'τ' => 't', 'в' => 'b', 'н' => 'h', 'υ' => 'u', _ => c,
    };
}
