using Cue.Core.Scenes;

namespace Cue.Core.Tests.Scenes;

public class PrivateWordsTests
{
    [Theory]
    [InlineData("New Incognito tab - Google Chrome")]
    [InlineData("Page - Google Chrome (Incognito)")]
    [InlineData("Page - [InPrivate] - Microsoft\u200B Edge")]
    [InlineData("Neuer Tab - [InPrivate] - Microsoft\u200B Edge")]
    [InlineData("Page - Mozilla Firefox Private Browsing")]
    [InlineData("Page - Brave (Private)")]
    [InlineData("Page - Brave (Private with Tor)")]
    [InlineData("Neuer Inkognito-Tab - Google Chrome")]
    [InlineData("Seite - Google Chrome (Inkognito)")]
    [InlineData("Seite — Mozilla Firefox (Privater Modus)")]
    [InlineData("Seite — Mozilla Firefox Privater Modus")]
    [InlineData("Seite - Opera (Privat)")]
    [InlineData("Seite - Vivaldi Privat")]
    [InlineData("Page - Google Chrome (Navigation privée)")]
    [InlineData("Page - Google Chrome (navigation prive\u0301e)")]
    [InlineData("Página - Google Chrome (Incógnito)")]
    [InlineData("Página — Mozilla Firefox (Navegación privada)")]
    [InlineData("Pagina - Google Chrome (in incognito)")]
    [InlineData("Pagina — Mozilla Firefox (Navigazione anonima)")]
    [InlineData("Nova guia anônima - Google Chrome")]
    [InlineData("Página - Google Chrome (Anônima)")]
    [InlineData("Página — Navegação privativa do Firefox")]
    [InlineData("Pagina — Mozilla Firefox (Privénavigatie)")]
    [InlineData("Strona — Mozilla Firefox (Tryb prywatny)")]
    [InlineData("Страница - Google Chrome (инкогнито)")]
    [InlineData("Страница — Mozilla Firefox (Приватный просмотр)")]
    [InlineData("Сторінка — Mozilla Firefox (Приватний перегляд)")]
    [InlineData("Sayfa - Google Chrome (Gizli)")]
    [InlineData("Yeni G\u0130ZL\u0130 sekme - Google Chrome")]
    [InlineData("ページ - Google Chrome (シークレット)")]
    [InlineData("ページ — Mozilla Firefox (プライベートブラウジング)")]
    [InlineData("페이지 - Google Chrome (시크릿 모드)")]
    [InlineData("页面 - Google Chrome（无痕模式）")]
    [InlineData("新無痕式分頁 - Google Chrome")]
    [InlineData("页面 — Mozilla Firefox 隐私浏览")]
    [InlineData("صفحة - Google Chrome (التصفّح المتخفي)")]
    [InlineData("דף - Google Chrome (גלישה בסתר)")]
    [InlineData("Trang - Google Chrome (Ẩn danh)")]
    [InlineData("Új inkognitólap - Google Chrome")]
    [InlineData("Σελίδα - Google Chrome (Ανώνυμη περιήγηση)")]
    public void APrivateWindowIsKnownInItsOwnLanguage(string title) => Assert.True(PrivateWords.InTitle(title));

    [Theory]
    [InlineData("")]
    [InlineData("Private beaches - Google Chrome")]
    [InlineData("Privat laptop kaufen - Google Chrome")]
    [InlineData("Saving Private Ryan - Wikipedia - Google Chrome")]
    [InlineData("Privatkunden | Bank - Google Chrome")]
    [InlineData("Inkognito (Film) – Wikipedia - Google Chrome")]
    [InlineData("Opera - Privat - Google Chrome")]
    [InlineData("シークレットガーデン - Google Chrome")]
    [InlineData("Anonima studio - Mozilla Firefox")]
    [InlineData("Inbox (3) - Gmail - Google Chrome")]
    [InlineData("cut in half \ud83d")]
    public void OrdinaryPagesAreNotPrivate(string title) => Assert.False(PrivateWords.InTitle(title));

    [Theory]
    [InlineData("Incognito", "", true)]
    [InlineData("InPrivate", "EdgeAvatarToolbarButton", true)]
    [InlineData("Inkognito (2)", "AvatarToolbarButton", true)]
    [InlineData("Navigation privée", "AvatarToolbarButton", true)]
    [InlineData("シークレット", "AvatarToolbarButton", true)]
    [InlineData("Privat", "BraveAvatarToolbarButton", true)]
    [InlineData("Alex", "AvatarToolbarButton", false)]
    // A folder of bookmarks: every window has it, and all pages would be left out of every scene.
    [InlineData("Privat", "BookmarkFolderButton", false)]
    [InlineData("Incognito bar", "BookmarkButton", false)]
    [InlineData("Privat", "", false)]
    [InlineData("", "AvatarToolbarButton", false)]
    public void OnlyTheProfileButtonSaysPrivate(string name, string cls, bool isPrivate) => Assert.Equal(isPrivate, PrivateWords.InButton(name, cls));

    [Fact]
    public void APrivateBrowserWindowInAnotherLanguageIsNotPartOfAScene()
    {
        var page = Make.Page("https://bank.example/", "Bank") with { Title = "Bank - Google Chrome (Inkognito)" };
        Assert.True(SceneItems.IsNoise(page));
        // The same words in the name of a document are only its name.
        Assert.False(SceneItems.IsNoise(Make.Word(@"C:\t\Navigation privée.docx")));
    }
}
