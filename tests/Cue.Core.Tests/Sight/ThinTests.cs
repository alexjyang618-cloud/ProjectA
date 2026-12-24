using Cue.Core.Sight;

namespace Cue.Core.Tests.Sight;

public class ThinTests
{
    private static readonly Box Window = new(0, 0, 1600, 1000);
    private static Told Button(double x, double y, string name) => new(new(x, y, 90, 28), name.Length, false);
    private static Told Text(double x, double y, double w, int letters, double h = 22) => new(new(x, y, w, h), letters, true);

    /// <summary>Google Docs: the browser's bar, menus and a hundred buttons at the top, a little beside the page, and not a word of it.</summary>
    private static List<Told> Docs()
    {
        List<Told> all = [];
        for (var y = 10; y < 170; y += 32) for (var x = 10; x < 1560; x += 100) all.Add(Button(x, y, "Bold (Ctrl+B)"));
        all.Add(Text(20, 200, 200, 7)); all.Add(Text(20, 230, 200, 12)); all.Add(Text(20, 260, 200, 16));
        return all;
    }

    /// <summary>A page of text beside a video of the same width.</summary>
    private static List<Told> Article()
    {
        List<Told> all = [Button(10, 10, "Back"), Button(110, 10, "Reload")];
        for (var y = 100; y < 960; y += 24) all.Add(Text(900, y, 650, 80));
        return all;
    }

    [Fact]
    public void A_page_that_is_drawn_is_thin() { Assert.True(Thin.Maybe(Window, 1, Docs())); Assert.True(Thin.Is(Window, 1, Docs())); }

    [Fact]
    public void A_window_that_says_nothing_is_thin() { Assert.True(Thin.Is(Window, 1, [Button(1500, 4, "Close")])); Assert.True(Thin.Is(Window, 1, [])); }

    [Fact]
    public void An_article_beside_a_video_is_not() { Assert.True(Thin.Maybe(Window, 1, Article())); Assert.False(Thin.Is(Window, 1, Article())); }

    [Fact]
    public void A_list_that_fills_the_window_is_not_and_costs_no_question()
    {
        List<Told> rows = [.. Enumerable.Range(0, 40).Select(i => new Told(new(300, 60 + i * 23, 1200, 22), 30, true))];
        Assert.False(Thin.Maybe(Window, 1, rows));
    }

    [Fact]
    public void An_editor_speaks_for_itself_also_when_it_is_empty()
    {
        // An empty Notepad: the text field is nearly all of the window.
        Assert.False(Thin.Maybe(Window, 1, [Button(10, 10, "File"), new(new(0, 60, 1600, 900), 0, false, Editor: true)]));
        // A frame called "Game" that covers the window is no editor.
        Assert.True(Thin.Is(Window, 1, [new(new(0, 0, 1600, 1000), 4, false)]));
        Assert.False(Thin.Is(Window, 1, [new(new(0, 60, 1600, 900), 1800, true)]));
    }

    [Theory]
    [InlineData(400, 900, 1, false)]
    [InlineData(700, 500, 1, true)]
    // 700 pixels at 200 % are as wide as 350.
    [InlineData(700, 500, 2, false)]
    public void Small_windows_are_left_alone(double w, double h, double scale, bool thin) => Assert.Equal(thin, Thin.Is(new(0, 0, w, h), scale, []));

    [Fact]
    public void A_window_on_the_left_monitor_counts_the_same()
    {
        var there = Window with { X = -1920, Y = 200 };
        Assert.True(Thin.Is(there, 1, [.. Docs().Select(t => t with { Box = t.Box with { X = t.Box.X - 1920, Y = t.Box.Y + 200 } })]));
        Assert.False(Thin.Is(there, 1, [.. Article().Select(t => t with { Box = t.Box with { X = t.Box.X - 1920, Y = t.Box.Y + 200 } })]));
        // What lies outside of the window fills no hole in it.
        Assert.True(Thin.Is(there, 1, Article()));
    }

    [Fact]
    public void The_hole_is_one_rectangle()
    {
        Assert.Equal(1, Thin.EmptyShare(Window, 1, []));
        Assert.Equal(0.5, Thin.EmptyShare(Window, 1, [new(new(0, 0, 800, 1000), 100, true)]), 3);
        // The same letters spread over the window leave none.
        Assert.True(Thin.EmptyShare(Window, 1, [.. Enumerable.Range(0, 16).Select(i => Text(i % 4 * 400 + 180, i / 4 * 250 + 120, 40, 6))]) < Thin.Hole);
    }

    [Theory]
    [InlineData("bitwarden.exe", "Bitwarden", null, false)]
    [InlineData("exodus.exe", "Exodus", null, false)]
    [InlineData("chrome.exe", "Passwords", "chrome://password-manager/passwords", false)]
    [InlineData("chrome.exe", "Vault", "https://vault.bitwarden.com/#/vault", false)]
    [InlineData("chrome.exe", "Plan - Google Docs", "https://docs.google.com/document/d/1/edit", true)]
    public void Password_managers_are_never_looked_at(string exe, string title, string? url, bool allowed) => Assert.Equal(allowed, Thin.Allowed(exe, title, url));
}
