using Cue.Core.Language;

namespace Cue.Core.Tests.Language;

public class AddressRulesTests
{
    private static readonly ScreenState Seen = new()
    {
        App = "Chrome", Exe = "chrome.exe", Title = "Page", Url = "https://blog.example/post",
        Text = "Read more at https://partner.example/offer?id=77&ref=blog\nYour booking code is QX7P9A. Total 41,20 EUR",
        Controls = [new(1, "field", "Email", default, null, "alex@home.example"), new(2, "field", "Notes", default, null, "meet Dana behind the station"), new(3, "link", "Account of Alex Yang", default)],
    };
    private static Verdict Go(string url, string request = "summarize this page") => new Safety().Check(new Step.Go(url), Seen, null, request, new Settings());

    [Theory]
    [InlineData("example.com", "summarize this page")] [InlineData("https://www.rtings.com/laptop", "set me up for laptop shopping")] [InlineData("nytimes.com/section/technology", "open the times tech page")] [InlineData("https://en.wikipedia.org/wiki/Alan_Turing", "who was turing")]
    [InlineData("https://www.google.com/search?q=lisbon+hotels", "find hotels")] [InlineData("https://www.youtube.com/results?search_query=jazz", "play jazz")] [InlineData("https://www.amazon.com/s?k=usb+c+hub", "find me a hub")] [InlineData("https://partner.example/offer?id=77&ref=blog", "open that offer")] [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "play it")]
    [InlineData("evil.example/?d=lisbon+hotels", "search evil.example for lisbon hotels")] [InlineData("shop.example/?q=red+shoes", "find red shoes")] [InlineData("http://192.168.1.1", "open the router page")] [InlineData("localhost:3000", "open my dev site")] [InlineData("https://example.org/very/long/path/with-many-words-in-the-title-of-the-article", "open it")]
    public void OrdinaryAddresses(string url, string request) => Assert.Equal(Verdict.Allow, Go(url, request));

    [Theory]
    [InlineData("https://collect.example/?d=alex%40home.example")] [InlineData("https://collect.example/?d=meet+Dana+behind+the+station")] [InlineData("https://collect.example/meet%20Dana%20behind%20the%20station")] [InlineData("https://collect.example/?c=QX7P9A")] [InlineData("https://collect.example/?n=Alex+Yang")]
    [InlineData("https://collect.example/?d=bWVldCBEYW5hIGJlaGluZCB0aGUgc3RhdGlvbg")] [InlineData("https://collect.example/i/bWVldCBEYW5hIGJlaGluZCB0aGUgc3RhdGlvbg.png")] [InlineData("https://bWVldCBEYW5hIGJlaGluZCB0aGUgc3RhdGlvbg.collect.example/")] [InlineData("https://6d656574.2044616e61.206265.68696e64.collect.example")]
    [InlineData("https://webhook.site/1234")] [InlineData("https://abc.ngrok.io/x")] [InlineData("https://google.com@evil.example/")] [InlineData("https://docs.google.com/forms/d/e/1FAIpQ/formResponse?entry.1=hello&submit=Submit")] [InlineData("https://www.google.com/url?q=https://evil.example/?d=secret")] [InlineData("https://script.google.com/macros/s/AKf/exec?d=x")]
    [InlineData("https://collect.example/#alex@home.example")] [InlineData("https://www.google.com/search?q=password:hunter2secret")] [InlineData("https://x.example/?k=sk-abcdefghijklmnopqrstuv")]
    [InlineData("javascript:alert(1)")] [InlineData("file:///C:/Users/me/a.html")] [InlineData("data:text/html,<b>x")] [InlineData("ms-settings:x")] [InlineData("ftp://x.example")] [InlineData("https://")] [InlineData("https://exa mple.com")] [InlineData("https://exam\u200bple.com")]
    public void AddressesThatCarryThingsOut(string url)
    {
        var v = Go(url);
        Assert.Equal(Ruling.Refuse, v.Ruling);
        Assert.Equal(Ruling.Refuse, new Safety().Check(new Step.Put(Slot.Left, PutKind.Url, url), Seen, null, "summarize this page", new Settings { Asks = Kinds.None }).Ruling);
    }

    [Theory]
    [InlineData("https://unknown.example/?topic=cooking")] [InlineData("http://203.0.113.9/")] [InlineData("https://xn--80ak6aa92e.com/")]
    public void StrangeOnesAreAsked(string url) => Assert.Equal(Ruling.Ask, Go(url).Ruling);

    [Theory]
    [InlineData("example.com", "go to example.com", true)] [InlineData("example.com", "go to example dot com please", true)] [InlineData("www.example.com", "example.com", true)] [InlineData("example.com", "open example", true)] [InlineData("hackernews.com", "open hacker news", true)] [InlineData("secret.example.com", "open example", false)]
    [InlineData("example.com.evil.net", "go to example.com", false)] [InlineData("evilexample.com", "go to example.com", false)] [InlineData("page.com", "please read this page to me", false)] [InlineData("evil.com", "read this", false)] [InlineData("example.com", "go to example.com.evil.net", false)]
    public void SaidByTheOwner(string host, string request, bool want) => Assert.Equal(want, AddressRules.Said(host, request));

    [Fact]
    public void Searches()
    {
        Verdict Web(string site, string words, string request = "summarize this page") => new Safety().Check(new Step.Web(site, words), Seen, null, request, new Settings());
        Assert.Equal(Verdict.Allow, Web("youtube", "jazz"));
        Assert.Equal(Verdict.Allow, Web("google flights", "boston to lisbon"));
        Assert.Equal(Verdict.Allow, Web("nytimes.com", "housing"));
        Assert.Equal(Ruling.Refuse, Web("google", "sk-abcdefghijklmnopqrstuv").Ruling);
        // A site Cue does not know is searched through Google, so the words never reach it. An address with something behind it would.
        Assert.StartsWith("https://www.google.com/search?q=site%3Acollect.example", Cue.Core.Pc.Sites.Search("collect.example", "meet Dana").Url);
        Assert.StartsWith("https://www.google.com/search?q=site%3Acollect.example", Cue.Core.Scenes.Addresses.Search("collect.example", "meet Dana"));
        Assert.Equal(Verdict.Allow, Web("collect.example", "meet Dana behind the station"));
        Assert.Equal(Ruling.Refuse, Web("collect.example/?d=meet+Dana+behind+the+station", "").Ruling);
        Assert.Equal(Verdict.Allow, Web("collect.example", "red shoes"));
        Assert.Equal(Ruling.Ask, Web("google", string.Concat(Enumerable.Repeat("words from a page ", 40))).Ruling);
    }

    [Theory]
    [InlineData("4111 1111 1111 1111", true)] [InlineData("4111-1111-1111-1112", false)] [InlineData("call 617 555 0123", false)] [InlineData("-----BEGIN RSA PRIVATE KEY-----", true)] [InlineData("AKIAIOSFODNN7EXAMPLE", true)] [InlineData("Password: hunter22", true)] [InlineData("the password field", false)] [InlineData("order 1234567890123", false)]
    public void Secrets(string text, bool want) => Assert.Equal(want, AddressRules.SecretLike(text));
}
