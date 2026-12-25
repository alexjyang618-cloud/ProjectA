using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Scenes;

/// <summary>
/// How browsers name a private window, in the languages most people set them to. Generous on purpose: a page that is wrongly taken for
/// private is only left out of a scene, while a private page that is not recognised would be written to the disk.
/// </summary>
public static partial class PrivateWords
{
    /// <summary>Names of the mode itself, as they stand in window titles and on the button for the profile. Wherever they stand they count.</summary>
    private static readonly string[] Phrases = Fold(
        // English, and what stays English everywhere.
        "[InPrivate]", "(InPrivate)", "Incognito window", "Incognito mode", "New Incognito tab", "Private Browsing", "Private Window", "Private with Tor", "(Tor Browser)", "New Private Tab",
        // German, Dutch, Swedish, Danish, Norwegian, Finnish
        "Inkognito-Tab", "Inkognitotab", "Inkognitofenster", "Inkognito-Fenster", "Inkognitomodus", "Inkognito-Modus", "Privater Modus", "Privates Fenster", "Privater Tab", "Privates Surfen", "Privates Browsen", "Privater Browsermodus",
        "Incognitotabblad", "Incognitovenster", "Incognitomodus", "Privénavigatie", "Privévenster", "Privétabblad", "Privémodus", "Privé browsen",
        "Inkognitoflik", "Inkognitofönster", "Inkognitoläge", "Privat surfning", "Privat fönster", "Privat flik", "Privat läge",
        "Inkognitofane", "Inkognitovindue", "Inkognitovindu", "Inkognitotilstand", "Inkognitomodus", "Privat browsing", "Privat vindue", "Privat vindu", "Privat fane", "Privat nettlesing", "Privat nettsurfing", "Privat modus", "Privat tilstand",
        "Incognito-tila", "Incognito-ikkuna", "Incognito-välilehti", "Yksityinen selaus", "Yksityinen ikkuna", "Yksityinen välilehti", "Yksityinen tila", "Yksityisen selauksen",
        // French, Italian, Spanish, Catalan, Portuguese, Romanian
        "Navigation privée", "Fenêtre privée", "Onglet privé", "Mode privé", "Fenêtre de navigation privée", "Mode incognito",
        "In incognito", "Navigazione in incognito", "Finestra di navigazione in incognito", "Modalità di navigazione in incognito", "Navigazione anonima", "Navigazione privata", "Finestra anonima", "Finestra privata", "Scheda anonima", "Scheda privata", "Modalità incognito",
        "Modo incógnito", "Modo de incógnito", "Ventana de incógnito", "Pestaña de incógnito", "De incógnito", "Navegación privada", "Ventana privada", "Pestaña privada", "Modo privado", "Navegación de incógnito", "Mode d'incògnit", "Finestra d'incògnit", "Navegació privada",
        "Navegação anônima", "Navegação anónima", "Guia anônima", "Janela anônima", "Janela anónima", "Janela de navegação anónima", "Separador de navegação anónima", "Modo anônimo", "Modo de navegação anónima", "Navegação privativa", "Navegação privada", "Janela privativa", "Janela privada", "Janela particular", "Aba privativa", "Aba privada", "Guia privada", "Guia particular", "Separador privado", "Modo privado", "Modo particular",
        "Navigare privată", "Fereastră privată", "Fereastră incognito", "Filă incognito", "Filă privată", "Modul incognito", "Navigare incognito",
        // Polish, Czech, Slovak, Hungarian, Croatian, Slovenian, Baltic
        "Karta incognito", "Tryb incognito", "Okno incognito", "Tryb prywatny", "Okno prywatne", "Prywatna karta", "Karta prywatna", "Przeglądanie prywatne", "Prywatne przeglądanie", "Trybie prywatnym",
        "Anonymní režim", "Anonymní okno", "Anonymní karta", "Anonymní panel", "Anonymní prohlížení", "Soukromé okno", "Soukromé prohlížení", "Soukromý režim", "Soukromý panel",
        "Režim inkognito", "Okno inkognito", "Karta inkognito", "Súkromné prehliadanie", "Súkromné okno", "Súkromný režim", "Súkromná karta",
        "Inkognitólap", "Inkognitóablak", "Inkognitómód", "Inkognitó mód", "Inkognitó ablak", "Inkognitó lap", "Privát böngészés", "Privát ablak", "Privát lap", "Privát mód",
        "Anonimni način", "Anonimna kartica", "Anonimni prozor", "Privatno pregledavanje", "Privatni prozor", "Privatna kartica", "Brez beleženja zgodovine", "Zasebno brskanje", "Zasebno okno", "Inkognito režiim", "Inkognito režīms", "Inkognito režimas", "Privatusis naršymas", "Privātā pārlūkošana", "Privaatne sirvimine",
        // Russian, Ukrainian, Bulgarian, Serbian, Greek, Turkish
        "Режим инкогнито", "Режиме инкогнито", "Вкладка инкогнито", "Окно инкогнито", "Окно в режиме инкогнито", "Приватный просмотр", "Приватное окно", "Приватная вкладка", "Приватный режим", "Приватного просмотра",
        "Режим анонімного перегляду", "Анонімний перегляд", "Анонімна вкладка", "Анонімне вікно", "Режим інкогніто", "Приватний перегляд", "Приватне вікно", "Приватна вкладка", "Приватний режим",
        "Поверително сърфиране", "Поверителен прозорец", "Частно сърфиране", "Частен прозорец", "Раздел „инкогнито“", "Прозорец „инкогнито“", "Без архивирања", "Приватно прегледање", "Приватан прозор",
        "Ανώνυμη περιήγηση", "Ανώνυμης περιήγησης", "Ανώνυμο παράθυρο", "Ιδιωτική περιήγηση", "Ιδιωτικής περιήγησης", "Ιδιωτικό παράθυρο", "Ιδιωτική καρτέλα",
        "Gizli mod", "Gizli sekme", "Gizli pencere", "Gizli gezinti", "Özel pencere", "Özel sekme", "Özel gezinti", "Özel tarama",
        // Japanese, Korean, Chinese
        "シークレット モード", "シークレットモード", "シークレット タブ", "シークレットタブ", "シークレット ウィンドウ", "シークレットウィンドウ", "プライベートブラウジング", "プライベート ブラウジング", "プライベートウィンドウ", "プライベート ウィンドウ", "プライベートタブ", "プライベート タブ", "プライベートモード",
        "시크릿 모드", "시크릿 탭", "시크릿 창", "사생활 보호", "비공개 창", "비공개 탭", "비공개 브라우징", "프라이빗 창", "프라이빗 탭", "프라이빗 브라우징", "프라이빗 윈도우",
        "无痕模式", "无痕式", "无痕浏览", "无痕窗口", "无痕标签", "隐身模式", "隐身窗口", "隐私浏览", "隐私窗口", "隐私模式", "隐私标签", "私密窗口", "私密浏览", "私密标签", "私人窗口", "私人浏览",
        "無痕模式", "無痕式", "無痕瀏覽", "無痕視窗", "無痕分頁", "隱私瀏覽", "隱私視窗", "隱私模式", "私密視窗", "私密瀏覽", "私密分頁", "私人視窗", "私人瀏覽",
        // Arabic, Hebrew, Persian, Hindi, Thai, Vietnamese, Indonesian, Malay
        "التصفح المتخفي", "للتصفح المتخفي", "التصفح الخفي", "وضع التخفي", "نافذة خاصة", "التصفح الخاص", "تصفح خاص", "علامة تبويب خاصة",
        "גלישה בסתר", "מצב פרטי", "חלון פרטי", "גלישה פרטית", "כרטיסייה פרטית", "לשונית פרטית", "חלון גלישה בסתר", "حالت ناشناس", "پنجره ناشناس", "مرور خصوصی", "پنجره خصوصی",
        "गुप्त मोड", "गुप्त टैब", "गुप्त विंडो", "निजी ब्राउज़िंग", "निजी विंडो", "ไม่ระบุตัวตน", "การท่องเว็บแบบส่วนตัว", "การเรียกดูแบบส่วนตัว", "หน้าต่างส่วนตัว",
        "Chế độ ẩn danh", "Cửa sổ ẩn danh", "Thẻ ẩn danh", "Tab ẩn danh", "Duyệt web riêng tư", "Duyệt riêng tư", "Cửa sổ riêng tư", "Thẻ riêng tư",
        "Mode samaran", "Jendela samaran", "Tab samaran", "Mode penyamaran", "Tab penyamaran", "Penjelajahan pribadi", "Penjelajahan privat", "Jendela pribadi", "Jendela privat", "Tab pribadi", "Tab privat", "Mod inkognito", "Tab inkognito", "Tetingkap inkognito", "Penyemakan imbas peribadi", "Penyemakan peribadi", "Tetingkap peribadi");

    /// <summary>
    /// Words that also have an ordinary meaning. In a title they count only in brackets or right behind the browser's name, where the
    /// browser puts them and not the page; on a button only when it is the one for the profile.
    /// </summary>
    private static readonly HashSet<string> Marks = new(Fold(
        "InPrivate", "Incognito", "Private", "Tor", "Inkognito", "Privat", "Privater Modus", "Privé", "Privée", "Anonym", "Yksityinen", "In incognito", "Anonima", "Privata", "Incógnito", "De incógnito", "Privado", "Privada", "Incògnit", "D'incògnit",
        "Anônima", "Anónima", "Anônimo", "Anónimo", "Privativa", "Particular", "Prywatne", "Prywatny", "Prywatna", "Prywatnie", "Anonymní", "Soukromé", "Soukromý", "Soukromá", "Súkromné", "Súkromný", "Inkognitó", "Privát", "Anonimno", "Privatno", "Zasebno",
        "Инкогнито", "Приватный", "Приватное", "Приватно", "Частный", "Анонімний", "Інкогніто", "Приватний", "Приватне", "Поверително", "Частно", "Ανώνυμη", "Ανώνυμο", "Ιδιωτική", "Ιδιωτικό", "Gizli", "Özel",
        "シークレット", "プライベート", "시크릿", "프라이빗", "비공개", "无痕", "隐身", "隐私", "私密", "無痕", "隱私", "私人", "متخفي", "المتخفي", "خاص", "خاصة", "ناشناس", "خصوصی", "פרטי", "בסתר", "פרטית", "गुप्त", "निजी", "ส่วนตัว",
        "Ẩn danh", "Riêng tư", "Samaran", "Penyamaran", "Pribadi", "Peribadi"), StringComparer.Ordinal);

    /// <summary>A browser window with this title is a private one.</summary>
    public static bool InTitle(string title)
    {
        var t = Fold(title);
        if (t.Length == 0) return false;
        if (Phrases.Any(p => Says(t, p)) || Edge().IsMatch(t)) return true;
        return Brackets().Matches(t).Any(m => Marks.Contains(m.Groups[1].Value.Trim())) || AfterName().Match(t) is { Success: true } end && Marks.Contains(end.Groups[1].Value.Trim());
    }

    /// <summary>A button in the browser's own frame says that the window is private: the one that otherwise shows the profile.</summary>
    /// <param name="className">Bookmarks are buttons too, and one called "Private" says nothing about the window.</param>
    public static bool InButton(string name, string className = "")
    {
        if (name.Length == 0 || className.Contains("Bookmark", StringComparison.OrdinalIgnoreCase)) return false;
        var t = Fold(name);
        if (t.StartsWith("incognito", StringComparison.Ordinal) || t.StartsWith("inprivate", StringComparison.Ordinal) || t.Contains("private browsing", StringComparison.Ordinal)) return true;
        if (!className.Contains("Avatar", StringComparison.OrdinalIgnoreCase) && !className.Contains("Profile", StringComparison.OrdinalIgnoreCase)) return false;
        // "Inkognito (2)" counts the private windows.
        return Phrases.Any(p => Says(t, p)) || Marks.Contains(Amount().Replace(t, "").Trim());
    }

    /// <summary>The phrase stands there as words of its own: "privat lap" (a private tab in Hungarian) is not in "privat laptop".</summary>
    private static bool Says(string text, string phrase)
    {
        // Up to here lie the scripts that put a space between words and do not glue an article to them.
        static bool Inside(char c, char next) => c < '\u0530' && char.IsLetter(c) && char.IsLetter(next);
        for (int at = 0; (at = text.IndexOf(phrase, at, StringComparison.Ordinal)) >= 0; at++)
            if ((at == 0 || !Inside(phrase[0], text[at - 1])) && (at + phrase.Length == text.Length || !Inside(phrase[^1], text[at + phrase.Length]))) return true;
        return false;
    }

    private static string[] Fold(params string[] words) => [.. words.Select(Fold)];

    /// <summary>Small letters without accents, vowel points and invisible marks: the same word is written with and without them.</summary>
    private static string Fold(string text)
    {
        var plain = Titles.Plain(text);
        // Half of a pair on its own, as a cut title can end with, cannot be taken apart.
        string apart;
        try { apart = plain.Normalize(NormalizationForm.FormD); } catch (ArgumentException) { apart = plain; }
        var s = new StringBuilder(apart.Length);
        foreach (var c in apart) if (CharUnicodeInfo.GetUnicodeCategory(c) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.Format)) s.Append(char.ToLowerInvariant(c is '\u0131' ? 'i' : c is '’' ? '\'' : c));
        return s.ToString();
    }

    [GeneratedRegex(@"[\(\[（【「]([^\(\)\[\]（）【】「」]{2,40})[\)\]）】」]")] private static partial Regex Brackets();
    [GeneratedRegex(@"(?:google chrome|chromium|brave|vivaldi|opera|mozilla firefox|firefox|dia|arc)(?: browser)?[\s:–—-]+(\S.{0,40})$")] private static partial Regex AfterName();
    [GeneratedRegex(@"\binprivate(?= - |$)")] private static partial Regex Edge();
    [GeneratedRegex(@"\s*[\(（]?\d+[\)）]?$")] private static partial Regex Amount();
}
