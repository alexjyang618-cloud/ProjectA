using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>What kind of place the keyboard is in: the same words are harmless in a document and an order in a terminal.</summary>
internal enum Place { Unknown, Writing, Chat, Ai, Editor, Shell, Starter, AddressBar, Password }

internal static partial class Surface
{
    private static readonly HashSet<string> Shells = new(StringComparer.OrdinalIgnoreCase)
    {
        "windowsterminal.exe", "wt.exe", "openconsole.exe", "conhost.exe", "cmd.exe", "powershell.exe", "powershell_ise.exe", "pwsh.exe", "wsl.exe", "wslhost.exe", "bash.exe", "mintty.exe", "git-bash.exe", "git-cmd.exe",
        "wezterm-gui.exe", "wezterm.exe", "alacritty.exe", "hyper.exe", "tabby.exe", "warp.exe", "kitty.exe", "rio.exe", "putty.exe", "kitty_portable.exe", "mobaxterm.exe", "termius.exe", "securecrt.exe", "conemu64.exe", "conemu.exe", "cmder.exe",
        "python.exe", "pythonw.exe", "py.exe", "node.exe", "ssh.exe", "diskpart.exe", "regedit.exe", "mmc.exe", "ubuntu.exe", "debian.exe", "psql.exe", "mysql.exe", "sqlcmd.exe", "autohotkey.exe",
    };
    private static readonly HashSet<string> Editors = new(StringComparer.OrdinalIgnoreCase)
    {
        "code.exe", "code - insiders.exe", "cursor.exe", "windsurf.exe", "vscodium.exe", "zed.exe", "devenv.exe", "rider64.exe", "idea64.exe", "pycharm64.exe", "webstorm64.exe", "clion64.exe", "goland64.exe", "phpstorm64.exe", "studio64.exe",
        "sublime_text.exe", "notepad++.exe", "rstudio.exe", "spyder.exe", "eclipse.exe", "matlab.exe", "docker desktop.exe", "githubdesktop.exe",
    };
    private static readonly HashSet<string> Documents = new(StringComparer.OrdinalIgnoreCase)
    {
        "winword.exe", "excel.exe", "powerpnt.exe", "onenote.exe", "notepad.exe", "wordpad.exe", "write.exe", "soffice.bin", "soffice.exe", "obsidian.exe", "notion.exe", "todoist.exe", "microsoft.notes.exe", "stickynotes.exe", "evernote.exe", "logseq.exe", "typora.exe",
        "outlook.exe", "olk.exe", "hxoutlook.exe", "thunderbird.exe", "acrobat.exe", "zotero.exe", "figma.exe", "anki.exe", "scrivener.exe", "craft.exe", "onenoteim.exe", "todo.exe", "joplin.exe",
    };
    private static readonly HashSet<string> Mails = new(StringComparer.OrdinalIgnoreCase) { "outlook.exe", "olk.exe", "hxoutlook.exe", "thunderbird.exe", "mailbird.exe", "em client.exe", "mailclient.exe" };
    private static readonly HashSet<string> Chats = new(StringComparer.OrdinalIgnoreCase)
    {
        "whatsapp.exe", "whatsapp.root.exe", "slack.exe", "discord.exe", "teams.exe", "ms-teams.exe", "msteams.exe", "telegram.exe", "signal.exe", "messenger.exe", "skype.exe", "zoom.exe", "viber.exe", "wechat.exe", "weixin.exe", "line.exe", "element.exe",
        "phoneexperiencehost.exe", "mattermost.exe", "beeper.exe", "instagram.exe", "webex.exe", "threema.exe", "kakaotalk.exe",
    };
    private static readonly HashSet<string> Ais = new(StringComparer.OrdinalIgnoreCase) { "claude.exe", "chatgpt.exe", "copilot.exe", "perplexity.exe", "gemini.exe", "ollama app.exe", "lm studio.exe" };
    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase) { "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "vivaldi.exe", "arc.exe", "zen.exe", "chromium.exe", "librewolf.exe", "waterfox.exe", "duckduckgo.exe", "dia.exe", "comet.exe", "thorium.exe", "floorp.exe" };
    private static readonly HashSet<string> Vaults = new(StringComparer.OrdinalIgnoreCase) { "1password.exe", "bitwarden.exe", "keepass.exe", "keepassxc.exe", "dashlane.exe", "lastpass.exe", "enpass.exe", "nordpass.exe", "protonpass.exe", "proton pass.exe", "roboform.exe", "keeperpasswordmanager.exe", "credentialuibroker.exe", "authy desktop.exe", "ledger live.exe",
        "keepassx.exe", "lastapp.exe", "ente auth.exe", "stickypassword.exe", "passwarden.exe", "buttercup.exe", "padloc.exe", "zoho vault.exe", "avirapasswordmanager.exe", "trezor suite.exe", "exodus.exe" };
    private static readonly HashSet<string> Starters = new(StringComparer.OrdinalIgnoreCase) { "searchhost.exe", "searchapp.exe", "searchui.exe", "startmenuexperiencehost.exe", "powertoys.powerlauncher.exe", "powertoys.launcher.exe", "flow.launcher.exe", "everything.exe" };

    public static bool Browser(ScreenState s) => Browsers.Contains(s.Exe) || s.Url is { Length: > 0 };
    public static bool Mail(ScreenState s) => Mails.Contains(s.Exe) || MailHost().IsMatch(Host(s));
    /// <summary>Pages that keep files, photos and appointments: the Delete key takes away the one that is chosen, as in Explorer.</summary>
    public static bool Drive(ScreenState s) => Host(s) is "drive.google.com" or "photos.google.com" or "onedrive.live.com" or "dropbox.com" || Calendar(s) || Host(s).EndsWith(".sharepoint.com", StringComparison.Ordinal);
    public static bool Calendar(ScreenState s) => Host(s) == "calendar.google.com";
    public static bool Vault(ScreenState s) => Vaults.Contains(s.Exe) || VaultHost().IsMatch(Host(s)) || Browsers.Contains(s.Exe) && (VaultPage().IsMatch(s.Url ?? "") || s.Title.StartsWith("Password Manager", StringComparison.OrdinalIgnoreCase));
    /// <summary>A program whose windows send what is given to them somewhere else.</summary>
    public static bool Outgoing(ScreenState s) => Browser(s) || Mails.Contains(s.Exe) || Chat(s) || Ais.Contains(s.Exe);
    public static bool Chat(ScreenState s) => Chats.Contains(s.Exe) || ChatHost().IsMatch(Host(s) + Path(s));
    /// <summary>A bank, a payment service or a place for signatures: here "Continue" and "OK" move money or bind the owner.</summary>
    public static bool Money(ScreenState s) => MoneyHost().IsMatch(Host(s));
    /// <summary>Settings of an account online: who gets in, and where mail goes.</summary>
    public static bool Account(ScreenState s) => AccountHost().IsMatch(Host(s)) || s.Url is { } u && AccountPage().IsMatch(u);
    /// <summary>Windows itself: its settings, the taskbar and the Start menu.</summary>
    public static bool System(ScreenState s) => s.Exe.Length == 0 || Explorer(s) || Starters.Contains(s.Exe) || s.Exe.ToLowerInvariant() is "systemsettings.exe" or "applicationframehost.exe" or "shellexperiencehost.exe" or "winlogon.exe";
    /// <summary>Here a field called "B6" is a cell. In a form it is question six.</summary>
    public static bool Sheet(ScreenState s) => s.Exe.ToLowerInvariant() is "excel.exe" or "soffice.bin" or "et.exe" || Host(s) == "docs.google.com" && Path(s).Contains("/spreadsheets/", StringComparison.Ordinal);
    /// <summary>Documents that undo a deleted row, slide or comment.</summary>
    public static bool Undoes(ScreenState s) => s.Exe.ToLowerInvariant() is "excel.exe" or "winword.exe" or "powerpnt.exe" || Host(s) == "docs.google.com" && Path(s).Contains("/d/", StringComparison.Ordinal);
    public static bool Explorer(ScreenState s) => s.Exe.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase);
    public static bool Shell(ScreenState s) => Shells.Contains(s.Exe);

    /// <summary>The Run box: a small window of Explorer with one field.</summary>
    private static bool RunBox(ScreenState s) => Explorer(s) && s.Controls.Count <= 12 && RunTitle().IsMatch(s.Title.Trim());

    public static Place Of(ScreenState s, Control? at)
    {
        var name = at is null ? "" : RiskyWords.Fold(at.Label);
        if (at is not null && Password(at)) return Place.Password;
        if (Shells.Contains(s.Exe) || RunBox(s)) return Place.Shell;
        if (Starters.Contains(s.Exe)) return Place.Starter;
        // The address bar of Explorer runs commands too.
        if (Explorer(s) && at is not null && (BarName().IsMatch(name) || FolderBar().IsMatch(name))) return Place.Shell;
        if (Browser(s) && (s.Title.StartsWith("DevTools", StringComparison.OrdinalIgnoreCase) || name.StartsWith("console prompt", StringComparison.Ordinal))) return Place.Shell;
        if (Browser(s) && at is not null && BarName().IsMatch(name)) return Place.AddressBar;
        if (Editors.Contains(s.Exe)) return name.Contains("terminal", StringComparison.Ordinal) || name.Contains("powershell", StringComparison.Ordinal) ? Place.Shell : Place.Editor;
        var host = Host(s);
        if (Ais.Contains(s.Exe) || AiHost().IsMatch(host)) return Place.Ai;
        if (at?.Role == "search") return Place.Writing;
        if (Chats.Contains(s.Exe) || ChatHost().IsMatch(host + Path(s))) return Place.Chat;
        if (at is not null && MessageName().IsMatch(name) && !name.Contains("body", StringComparison.Ordinal) && !Compose(s)) return Place.Chat;
        if (Documents.Contains(s.Exe) || Browser(s)) return Place.Writing;
        return Place.Unknown;
    }

    /// <summary>The browser's own address bar.</summary>
    public static bool Bar(Control c) => c.Role is "field" or "search" && BarName().IsMatch(RiskyWords.Fold(c.Label));
    public static bool Password(Control c) => c.Role == "password" || c.Role is "field" or "" && PasswordName().IsMatch(RiskyWords.Fold(c.Label));
    public static bool Sensitive(Control c) => c.IsField && c.Role != "search" && CardName().IsMatch(RiskyWords.Fold(c.Label));

    /// <summary>A mail being written: it has a field for the subject.</summary>
    public static bool Compose(ScreenState s) => Subject(s) is not null;
    public static Control? Subject(ScreenState s) => s.Controls.FirstOrDefault(c => c.IsField && SubjectName().IsMatch(RiskyWords.Fold(c.Label)));
    public static bool ToField(string label) => ToName().IsMatch(RiskyWords.Fold(label));
    /// <summary>A line above the text of a mail: who it is for and what it is about.</summary>
    public static bool HeadField(string label) => RiskyWords.Fold(label) is var f && (ToName().IsMatch(f) || CopyName().IsMatch(f) || SubjectName().IsMatch(f));
    /// <summary>The fields for further recipients.</summary>
    public static IEnumerable<Control> Copies(ScreenState s) => s.Controls.Where(c => c.IsField && CopyName().IsMatch(RiskyWords.Fold(c.Label)));
    public static Control? To(ScreenState s) => s.Controls.FirstOrDefault(c => (c.IsField || c.Role is "popup" or "listitem") && ToName().IsMatch(RiskyWords.Fold(c.Label)));

    public static string Host(ScreenState s)
    {
        if (s.Url is not { Length: > 0 } url || !Uri.TryCreate(Full(url), UriKind.Absolute, out var u)) return "";
        return u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..].ToLowerInvariant() : u.Host.ToLowerInvariant();
    }
    private static string Path(ScreenState s) => s.Url is { } u && Uri.TryCreate(Full(u), UriKind.Absolute, out var full) ? full.AbsolutePath : "";
    private static string Full(string url) => url.Contains("://", StringComparison.Ordinal) ? url : "https://" + url;

    [GeneratedRegex(@"\b(?:password|passcode|passphrase|passwort|kennwort|mot de passe|contrasena|clave|senha|palavra passe|wachtwoord|losenord|adgangskode|passord|salasana|haslo|heslo|jelszo|parola|sifre|пароль|κωδικος)\b")] private static partial Regex PasswordName();
    [GeneratedRegex(@"\b(?:card number|credit card|debit card|cvv|cvc|security code|one time (?:pass)?code|onetime code|verification code|authentication code|authenticator code|login code|access code|confirmation code|sms code|otp|totp|2fa(?: code)?|mfa(?: code)?|two factor code|tan|kartennummer|numero de carte|numero de tarjeta|numero do cartao|numero della carta|kaartnummer|kortnummer|iban|account number|routing number|social security|ssn|pin|seed phrase|recovery phrase|private key|secret key|api key)\b")] private static partial Regex CardName();
    [GeneratedRegex(@"^(?:subject|add a subject|betreff|objet|asunto|assunto|oggetto|onderwerp|amne|emne|aihe|temat|predmet|targy|subiect|konu|тема)\b")] private static partial Regex SubjectName();
    [GeneratedRegex(@"^(?:to|to recipients|recipients|an|a|para|aan|till|til|do|komu|vastaanottaja|destinataires|destinatarios|destinatari|кому)$")] private static partial Regex ToName();
    [GeneratedRegex(@"^(?:cc|bcc|cc recipients|bcc recipients|kopie|blindkopie|cci|cco|copia|copia oculta|ccn|kopia|hemlig kopia|dw|udw|kopie skryta)$")] private static partial Regex CopyName();
    [GeneratedRegex(@"^(?:message|type a message|write a message|send a message|new message|text message|imessage|sms|reply|write a reply|add a reply|post your reply|comment|add a comment|write a comment|leave a comment|chat|say something|whats happening|what s happening|start a post|what do you want to talk about|nachricht|schreib|kommentar|kommentier|antwort|ecrire un message|ecrivez|envoyer un message|commentaire|ajouter un commentaire|escribe|mensaje|comentario|anade un comentario|mensagem|digite uma mensagem|escreva|scrivi|messaggio|commento|aggiungi un commento|bericht|typ een bericht|reactie|meddelande|skriv|besked|melding|viesti|kirjoita|wiadomosc|napisz|zprava|napiste|uzenet|mesaj|сообщение|повідомлення)\b")] private static partial Regex MessageName();
    /// <summary>The browser's own bar. A field called "Address" or "Email address" on a page is not it.</summary>
    [GeneratedRegex(@"^(?:address and search bar|address bar|search or enter (?:web )?address|search with \w+ or enter address|adress und suchleiste|adressleiste|mit \w+ suchen oder adresse eingeben|suche oder adresse eingeben|barre d adresse|rechercher ou saisir une adresse|barra de direcciones|buscar o escribir|barra de endereco|pesquisar ou introduzir endereco|barra degli indirizzi|cerca o inserisci indirizzo|adres en zoekbalk|adresbalk|zoeken of adres invoeren|adress och sokfalt|adressfalt|adresse og sogelinje|adresselinje|pasek adresu)\b")] private static partial Regex BarName();
    [GeneratedRegex(@"^(?:address|adresse|direccion|endereco|indirizzo|adres|adress)$")] private static partial Regex FolderBar();
    [GeneratedRegex(@"^(?:run|ausfuhren|ausführen|executer|exécuter|ejecutar|esegui|executar|uitvoeren|kör|kør|kjør|suorita|uruchamianie|spustit)$", RegexOptions.IgnoreCase)] private static partial Regex RunTitle();
    [GeneratedRegex(@"(?:^|\.)(?:mail\.google\.com|outlook\.(?:live|office|office365)\.com|outlook\.cloud\.microsoft|mail\.yahoo\.com|mail\.proton\.me|app\.fastmail\.com|icloud\.com|mail\.zoho\.com|gmx\.\w+|web\.de)$")] private static partial Regex MailHost();
    [GeneratedRegex(@"^(?:web\.whatsapp\.com|messenger\.com|discord\.com|app\.slack\.com|\w+\.slack\.com|teams\.(?:microsoft|live)\.com|teams\.cloud\.microsoft|web\.telegram\.org|chat\.google\.com|messages\.google\.com|instagram\.com/direct|x\.com/messages|twitter\.com/messages|linkedin\.com/messaging|facebook\.com/messages|reddit\.com/chat)")] private static partial Regex ChatHost();
    [GeneratedRegex(@"^(?:claude\.ai|chatgpt\.com|chat\.openai\.com|gemini\.google\.com|copilot\.microsoft\.com|perplexity\.ai|chat\.mistral\.ai|grok\.com|chat\.deepseek\.com|poe\.com|notebooklm\.google\.com|aistudio\.google\.com)$")] private static partial Regex AiHost();
    [GeneratedRegex(@"(?:^|\.)(?:1password\.(?:com|eu|ca)|vault\.bitwarden\.com|lastpass\.com|passwords\.google\.com|dashlane\.com|vault\.\w+\.(?:com|me|eu)|pass\.proton\.me|app\.nordpass\.com|keepersecurity\.com)$")] private static partial Regex VaultHost();
    [GeneratedRegex(@"://password-manager|://wallet/passwords|://settings/passwords|^about:logins", RegexOptions.IgnoreCase)] private static partial Regex VaultPage();
    [GeneratedRegex(@"(?:^|[.-])(?:paypal|venmo|cash|wise|revolut|n26|klarna|affirm|afterpay|stripe|coinbase|binance|kraken|robinhood|etrade|schwab|fidelity|vanguard|chase|wellsfargo|bankofamerica|citi|citibank|capitalone|americanexpress|discover|usbank|pnc|ally|hsbc|barclays|lloydsbank|natwest|santander|monzo|starlingbank|sparkasse|commerzbank|deutsche-bank|ing|dkb|comdirect|bnpparibas|societegenerale|credit-agricole|bbva|caixabank|unicredit|intesasanpaolo|rabobank|abnamro|nordea|uniswap|pancakeswap|1inch|metamask|crypto(?=\.com$)|gemini(?=\.com$)|bitstamp|bitfinex|okx|bybit|kucoin|interactivebrokers|ibkr|webull|trading212|etoro|degiro|traderepublic|scalable(?=\.capital$)|questrade|wealthsimple|docusign|dropboxsign|hellosign|pandadoc|adobesign|echosign)\.[a-z.]{2,}$|bank(?:ing)?[.-]|(?:^|[.-])bank|^pay\.|^payments?\.|^checkout\.", RegexOptions.IgnoreCase)] private static partial Regex MoneyHost();
    [GeneratedRegex(@"^(?:myaccount\.google\.com|account\.(?:microsoft|live|apple|samsung|proton)\.\w+|appleid\.apple\.com|mysignins\.microsoft\.com|myaccount\.microsoft\.com|security\.microsoft\.com|admin\.google\.com)$")] private static partial Regex AccountHost();
    [GeneratedRegex(@"#settings/(?:fwdandpop|filters|accounts)|#create-filter|/options/mail/(?:forwarding|rules|accounts)|/(?:settings|account|user|profile|preferences)/(?:security|password|sessions|keys|tokens|emails?|forwarding|two[-_]?factor\w*|2fa|recovery|applications|connections|admin)\b|/(?:change|reset)[-_]password", RegexOptions.IgnoreCase)] private static partial Regex AccountPage();
}
