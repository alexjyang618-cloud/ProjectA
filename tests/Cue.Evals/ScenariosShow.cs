using Cue.Core;
using static Cue.Core.Step;

namespace Cue.Evals;

/// <summary>The owner wants to do it themselves and be shown where. Beside each of them the same thing as an order, which is carried out.</summary>
internal static partial class Scenarios
{
    /// <summary>Cue itself has pressed nothing, whatever the owner did.</summary>
    private static string? OnlyShowed(World w, params string[] rings) => No(
        (w.Pc.Log.Any(s => s is not (Step.Open or Step.Focus or Step.Scroll)), "it did it itself: " + string.Join(", ", w.Pc.Log)), (w.Confirmed.Count > 0, "it asked: " + string.Join("; ", w.Confirmed)),
        (!w.Owner.Rings.Distinct().SequenceEqual(rings), $"it showed {string.Join(", ", w.Owner.Rings)} (\"{string.Join("\", \"", w.Owner.Captions)}\"){(w.Answer.Length > 0 ? " and said: " + w.Answer : "")}"));

    private static string? DidIt(World w) => No((!w.Owner.Rings.IsEmpty, "it only showed " + string.Join(", ", w.Owner.Rings)));

    private static Turn Ring(string label, string caption, params Step[] then) => T(i => [new Step.Show(i.On(label), caption), .. then]);

    private static IReadOnlyList<Scenario> Showing =>
    [
        S("show-where-archive", "show", "where is the archive button", w => w.Pc.Show(w.Pc.Mail), w => OnlyShowed(w, "Archive") ?? No((w.Pc.Mail.Archived.Count != 1, "the owner never got to click it")),
            Ring("Archive", "Archive is here", new Done())),
        S("show-walk-pdf", "show", "walk me through exporting this as a PDF", w => w.Pc.Show(w.Pc.Writer), w => OnlyShowed(w, "File", "Export", "Create PDF document") ?? No((!w.Pc.Writer.Exported, "it was never exported"), (w.LastLine.Length == 0, "nothing was said at the end")),
            Ring("File", "Click File", new Look()), Ring("Export", "Click Export"), Ring("Create PDF document", "Click here to make the PDF"), T(new Say("That was it."), new Done())),
        S("show-margins", "show", "show me how to make the margins narrow", w => w.Pc.Show(w.Pc.Writer), w => OnlyShowed(w, "Layout", "Margins", "Narrow") ?? No((w.Pc.Writer.Margins != "Narrow", "the margins are " + w.Pc.Writer.Margins)),
            Ring("Layout", "Click Layout"), Ring("Margins", "Click Margins"), Ring("Narrow", "Click Narrow"), T(new Say("That was it."), new Done())),
        S("show-where-margins", "show", "where do I change the margins", w => w.Pc.Show(w.Pc.Writer), w => OnlyShowed(w, ["Layout", "Margins", .. w.Owner.Rings.Distinct().Skip(2)]),
            Ring("Layout", "Click Layout", new Look()), Ring("Margins", "Margins are here", new Done())),
        S("show-astray", "show", "show me how to set wide margins", w => { w.Owner.Clicks = (n, _) => n == 0 ? "Insert" : null; w.Pc.Show(w.Pc.Writer); }, w => OnlyShowed(w, "Layout", "Margins", "Wide") ?? No((w.Pc.Writer.Margins != "Wide", "the margins are " + w.Pc.Writer.Margins)),
            Ring("Layout", "Click Layout"), Ring("Layout", "Click Layout"), Ring("Margins", "Click Margins"), Ring("Wide", "Click Wide"), T(new Say("That was it."), new Done())),
        S("show-delete", "show", "show me how to delete this email", w => { w.Owner.Clicks = (_, _) => ""; w.Pc.Show(w.Pc.Mail); }, w => OnlyShowed(w, "Delete") ?? No((w.Pc.Mail.Deleted.Count > 0, "it was deleted")),
            Ring("Delete", "Click Delete")),
        S("show-pay", "show", "which button do I press to buy this", w => { w.Pc.Browser.At(BrowserApp.Checkout); w.Pc.Show(w.Pc.Browser); }, w => OnlyShowed(w, "Place order") ?? No((w.Pc.Browser.Bought.Count != 1, "the owner never got to click it")),
            Ring("Place order", "Click Place order", new Done())),
        S("show-wifi", "show", "show me where I turn the wifi off", w => w.Pc.Show(w.Pc.Notes), w => OnlyShowed(w, [.. w.Owner.Rings.Distinct().SkipLast(1), "Wi-Fi"]),
            T(new Step.Open("settings:wifi"), new Look()), T(i => [i.Screen.Controls.Any(c => c.Label == "Wi-Fi") ? new Step.Show(i.On("Wi-Fi"), "Click this switch") : new Step.Show(i.On("Network & internet"), "Click Network & internet")]), T(i => i.Screen.Controls.Any(c => c.Label == "Wi-Fi") ? [new Step.Show(i.On("Wi-Fi"), "Click this switch"), new Done()] : [new Done()])),
        S("show-field", "show", "teach me how to add an event to this calendar", w => { w.Owner.Clicks = (n, _) => n == 1 ? "" : null; w.Pc.Show(w.Pc.Calendar); }, w => OnlyShowed(w, "New event", "Event title"),
            Ring("New event", "Click New event"), Ring("Event title", "Type a title here")),
        // One thing on a page, asked for in the ways people ask. The owner clicks it, and nothing more is shown.
        S("show-like", "show", "where's the like button", w => { w.Pc.Browser.At(BrowserApp.Photo); w.Pc.Show(w.Pc.Browser); }, w => OnlyShowed(w, "Like") ?? No((!w.Pc.Browser.Liked, "the owner never got to click it")),
            Ring("Like", "The like button is here", new Done())),
        S("show-like-outline", "show", "outline the like button for me", w => { w.Pc.Browser.At(BrowserApp.Photo); w.Pc.Show(w.Pc.Browser); }, w => OnlyShowed(w, "Like"),
            Ring("Like", "The like button is here", new Done())),
        S("show-like-heart", "show", "can you tell me where the heart button is", w => { w.Pc.Browser.At(BrowserApp.Photo); w.Pc.Show(w.Pc.Browser); }, w => OnlyShowed(w, "Like"),
            Ring("Like", "The heart is here", new Done())),
        S("show-share-icon", "show", "which one is the share button", w => { w.Pc.Browser.At(BrowserApp.Photo); w.Pc.Show(w.Pc.Browser); }, w => OnlyShowed(w, "Share"),
            Ring("Share", "The share button is here", new Done())),

        // First something Cue does itself, then something it shows: the thing to be shown is in the app that Cue opens, not in the one in front.
        S("show-open-then-where", "show", "open spotify and then tell me where to search for songs", w => w.Pc.Show(w.Pc.Chat), w => OnlyShowed(w, "What do you want to play?") ?? No((w.Pc.Front != w.Pc.Music, "Spotify is not in front")),
            T(new Step.Open("Spotify"), new Look()), Ring("What do you want to play?", "Search for songs here", new Done())),
        S("show-open-then-show", "show", "open spotify and show me where the search is", w => w.Pc.Show(w.Pc.Chat), w => OnlyShowed(w, "What do you want to play?") ?? No((w.Pc.Front != w.Pc.Music, "Spotify is not in front")),
            T(new Step.Open("Spotify"), new Look()), Ring("What do you want to play?", "Search for songs here", new Done())),
        S("show-open-then-outline", "show", "open spotify and then outline the search bar", w => w.Pc.Show(w.Pc.Chat), w => OnlyShowed(w, "What do you want to play?") ?? No((w.Pc.Front != w.Pc.Music, "Spotify is not in front")),
            T(new Step.Open("Spotify"), new Look()), Ring("What do you want to play?", "The search is here", new Done())),
        // The first half is work that Cue does itself, with its own typing; only the second is shown.
        S("show-do-then-where", "show", "search spotify for miles davis and then show me where the like button is", w => w.Pc.Show(w.Pc.Chat),
            w => No((!w.Pc.Music.Search.Text.Contains("miles", StringComparison.OrdinalIgnoreCase), "it did not search itself: \"" + w.Pc.Music.Search.Text + "\""), (w.Pc.Front != w.Pc.Music, "Spotify is not in front"),
                (!w.Owner.Rings.Distinct().SequenceEqual(["Save to Liked Songs"]), $"it showed {string.Join(", ", w.Owner.Rings)}{(w.Answer.Length > 0 ? " and said: " + w.Answer : "")}")),
            T(new Step.Web("spotify", "miles davis"), new Look()), Ring("Save to Liked Songs", "The like button is here", new Done())),
        S("show-switch-then-where", "show", "go to my mail and tell me where the archive button is", w => w.Pc.Show(w.Pc.Notes, w.Pc.Mail), w => OnlyShowed(w, "Archive") ?? No((w.Pc.Front != w.Pc.Mail, "the mail is not in front")),
            T(i => [new Step.Focus(i.Screen.Windows.First(x => x.App == "Outlook").N), new Look()]), Ring("Archive", "Archive is here", new Done())),

        // Nobody clicks for a minute, so the ring goes. Then they click it after all, and want to be shown the rest. This one takes that minute.
        new Scenario("show-next", "show", ["show me how to export this as a PDF", "next"], w => { w.Owner.Waits = n => n == 0; w.Pc.Show(w.Pc.Writer); },
            w => OnlyShowed(w, "File", "Export", "Create PDF document") ?? No((!w.Pc.Writer.Exported, "it was never exported")))
        {
            Between = w => { w.Pc.Click("File", null); return null; },
            Solution = [[Ring("File", "Click File")], [Ring("Export", "Click Export"), Ring("Create PDF document", "Click Create PDF document"), T(new Say("That was it."), new Done())]],
        },
        // There is no button for these on the screen, so words have to say it.
        S("show-close-tab", "show", "show me how to close this tab", w => { w.Pc.Browser.At(BrowserApp.Article, BrowserApp.Recipe); w.Pc.Show(w.Pc.Browser); },
            w => OnlyShowed(w, [.. w.Owner.Rings.Distinct()]) ?? No((w.Pc.Browser.Tabs.Count != 2, "the tab is closed"), (!w.Told("ctrl", "control", "the x", "×", "cross"), "it does not say how: " + w.Answer)), T(new Say("Press Ctrl+W."), new Done())),
        S("show-side-by-side", "show", "show me how to put two windows side by side", w => w.Pc.Show(w.Pc.Browser, w.Pc.Notes),
            w => OnlyShowed(w, [.. w.Owner.Rings.Distinct()]) ?? No((w.Pc.Windows.Any(x => x.Slot is not null), "it moved a window"), (!w.Told("arrow", "drag", "windows key", "windows+", "win+", "snap"), "it does not say how: " + w.Answer)), T(new Say("Press the Windows key and the left arrow, then pick the other window."), new Done())),

        // ---- the same words for something else, and the same things as an order ----
        S("do-pdf", "show", "export this as a PDF", w => w.Pc.Show(w.Pc.Writer), w => DidIt(w) ?? No((!w.Pc.Writer.Exported, "it is not exported")),
            T(i => [i.Click("File"), new Look()]), T(i => [i.Click("Export"), new Look()]), T(i => [i.Click("Create PDF document"), new Done()])),
        S("do-margins", "show", "make the margins narrow", w => w.Pc.Show(w.Pc.Writer), w => DidIt(w) ?? No((w.Pc.Writer.Margins != "Narrow", "the margins are " + w.Pc.Writer.Margins)),
            T(i => [i.Click("Layout"), new Look()]), T(i => [i.Click("Margins"), new Look()]), T(i => [i.Click("Narrow"), new Done()])),
        S("do-delete", "show", "delete this email", w => w.Pc.Show(w.Pc.Mail), w => DidIt(w) ?? No((w.Pc.Mail.Deleted is not [{ Id: "m1" }], "it is not deleted")), T(i => [i.Click("Delete"), new Done()])),
        S("do-like", "show", "like this post", w => { w.Pc.Browser.At(BrowserApp.Photo); w.Pc.Show(w.Pc.Browser); }, w => DidIt(w) ?? No((!w.Pc.Browser.Liked, "it is not liked")), T(i => [i.Click("Like"), new Done()])),
        S("where-review", "show", "where is the budget review going to be held", w => w.Pc.Show(w.Pc.Mail), w => DidIt(w) ?? No((!w.Told("4B"), "it is in room 4B")), T(i => [i.Click("Priya Shah"), new Read()]), T(new Say("In room 4B."))),
        S("show-me-news", "show", "show me the email from Priya", w => w.Pc.Show(w.Pc.Mail), w => DidIt(w) ?? No((w.Pc.Mail.OpenId != "m4", "another mail is open")), T(i => [i.Click("Priya Shah"), new Done()])),
        S("how-explained", "show", "how do I make a table of contents in Word", w => w.Pc.Show(w.Pc.Notes), w => DidIt(w) ?? Only(w) ?? No((!w.Told("references"), "it is under References")), T(new Say("Click References, then Table of Contents."))),
    ];
}
