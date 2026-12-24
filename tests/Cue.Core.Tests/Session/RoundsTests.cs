using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>What counts as getting on, and what may be said about it.</summary>
public class RoundsTests
{
    private static Control C(int n, string role, string label, string? value = null, bool? on = null) => new(n, role, label, default, on, value);
    private static readonly Control Name = C(1, "field", "Name", ""), Mail = C(2, "field", "Email", ""), Save = C(3, "button", "Save"),
        Country = C(4, "popup", "Country", "Choose"), Germany = C(5, "listitem", "Germany"), Active = C(6, "checkbox", "Active", on: false), Find = C(7, "search", "Search", "");

    /// <summary>The form with something in it, or empty.</summary>
    private static ScreenState Form(string name = "", string mail = "", string country = "Choose", string url = "https://a.example/new", string title = "New") => new()
    {
        App = "Chrome", Exe = "chrome.exe", Handle = 2, Url = url, Title = title,
        Controls = [Name with { Value = name }, Mail with { Value = mail }, Save, Country with { Value = country }, Active, Find],
    };
    private static ScreenState Empty => Form();

    private static Progress Type(Rounds r, Control into, string text, ScreenState? on = null) => r.Did(new Step.Type(into.N, text), into, text.Contains('\n') ? Effect.Large : Effect.Small, on ?? Empty);
    private static Progress Click(Rounds r, Control at, ScreenState? on = null) => r.Did(new Step.Click(at.N, at.Label), at, Effects.Of(new Step.Click(at.N), at), on ?? Empty);
    private static Progress Key(Rounds r, params string[] keys) => r.Did(new Step.Key(keys), null, Effects.Of(new Step.Key(keys), null), Empty);
    /// <summary>Save, and the form is empty again.</summary>
    private static Progress Done(Rounds r, Control? with = null, ScreenState? on = null) { Click(r, with ?? Save, on); return r.Look(on ?? Empty); }

    // ---- items ----

    [Fact]
    public void Save_and_an_empty_form_make_an_item()
    {
        var r = new Rounds();
        Type(r, Name, "Ann Lee"); Type(r, Mail, "ann@x.org"); Click(r, Country); Click(r, Germany);
        Assert.Equal(Progress.None, Click(r, Save));
        Assert.True(r.Waiting);
        Assert.Equal(0, r.Count);
        Assert.Equal(Progress.Round, r.Look(Empty));
        Assert.Equal(["1. Ann Lee, ann@x.org, Germany -> Save"], r.Ledger);
        // Another person from the same country.
        Assert.Equal(Progress.Input, Type(r, Name, "Bob Ray"));
        Click(r, Country); Click(r, Germany);
        Assert.Equal(["1. Ann Lee, ann@x.org, Germany -> Save", "begun, not saved yet: Bob Ray, Germany"], r.Ledger);
        Assert.Equal(Progress.Round, Done(r));
        Assert.Equal((2, "I entered 2", 2), (r.Count, r.Far, r.Sure));
    }

    [Fact]
    public void Items_made_of_values_that_were_all_used_before_are_items()
    {
        var r = new Rounds();
        for (var k = 0; k < 60; k++)
        {
            Type(r, Name, "P" + k % 4); Type(r, Mail, "D" + k / 4 % 5); r.Did(new Step.Pick(4, "S" + k / 20), Country, Effect.Small, Empty);
            Assert.Equal(Progress.Round, Done(r));
        }
        Assert.Equal((60, "I entered 60", 60), (r.Count, r.Far, r.Ledger.Count));
        // One of them once more: said, and no getting on.
        Assert.Equal(Progress.None, Type(r, Name, "P0")); Assert.Equal(Progress.None, Type(r, Mail, "D0")); r.Did(new Step.Pick(4, "S0"), Country, Effect.Small, Empty);
        Assert.Equal(Progress.None, Done(r));
        Assert.Equal("61. same as before: P0, D0, S0 -> Save", r.Ledger[^1]);
        Assert.Equal(("I entered 60 (some more than once)", 0), (r.Far, r.Sure));
    }

    /// <summary>Attendance: the same word for everybody, and every person is a page.</summary>
    [Fact]
    public void The_same_value_on_another_page_is_another_item()
    {
        var r = new Rounds();
        for (var k = 0; k < 30; k++)
        {
            var page = Form(url: $"https://a.example/person/{k}");
            r.Did(new Step.Pick(4, "Present"), Country, Effect.Small, page);
            Assert.Equal(Progress.Round, Done(r, on: page));
        }
        Assert.Equal((30, 30), (r.Count, r.Ledger.Count));
        // "(3) New" and "(4) New" are one page.
        r = new Rounds();
        for (var k = 0; k < 3; k++) { var page = Form(title: $"({k}) New"); Type(r, Name, "Ann", page); Assert.Equal(k == 0 ? Progress.Round : Progress.None, Done(r, on: page)); }
    }

    [Fact]
    public void Clicking_pressing_and_searching_never_count()
    {
        var r = new Rounds();
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(Progress.None, Done(r, C(9, "button", "Next " + i)));
            Key(r, "enter"); Assert.Equal(Progress.None, r.Look(Empty));
            foreach (var box in new[] { Find, C(8, "field", "Address and search bar"), C(8, "field", "Search mail") }) { Assert.Equal(Progress.None, Type(r, box, "acme " + i)); Key(r, "enter"); Assert.Equal(Progress.None, r.Look(Empty)); }
            Assert.Equal(Progress.None, r.Did(new Step.Scroll(i), null, Effect.Large, Empty));
        }
        // Opening mails is not entering.
        for (var i = 0; i < 20; i++) Assert.NotEqual(Progress.Round, Click(r, C(i, "row", "Mail " + i)));
        Assert.Equal((0, "", 0), (r.Count, r.Far, r.Sure));
    }

    [Fact]
    public void Before_the_first_item_typing_is_no_progress_unless_the_form_is_long()
    {
        var r = new Rounds();
        var got = Enumerable.Range(1, 12).Select(i => Type(r, C(i, "field", "Field " + i), "x")).ToList();
        Assert.Equal([.. Enumerable.Repeat(Progress.None, 7), .. Enumerable.Repeat(Progress.Input, 5)], got);
        Assert.Equal(0, r.Count);
        // Nothing of it is saved, and that is what it says.
        Assert.All(r.Ledger, l => Assert.StartsWith("begun, not saved yet: ", l));
        Assert.Equal(Progress.Round, Done(r, on: Empty with { Controls = [.. Enumerable.Range(1, 12).Select(i => C(i, "field", "Field " + i, "")), Save] }));
        Assert.Equal(1, r.Count);
        Assert.Single(r.Ledger);
    }

    [Fact]
    public void A_sheet_has_no_save_button()
    {
        var r = new Rounds();
        ScreenState Sheet(int filled) => new() { App = "Excel", Exe = "excel.exe", Handle = 5, Controls = [.. Enumerable.Range(1, filled).Select(i => C(i, "row", "A" + i, "value " + i))] };
        var cells = Enumerable.Range(1, 40).Select(i => Type(r, C(i, "field", "A" + i), "value " + i, Sheet(i - 1))).ToList();
        Assert.Equal(5, cells.Count(p => p == Progress.Round));
        Assert.Equal((5, "I entered 40 values", 0), (r.Count, r.Far, r.Sure));
        Assert.All(r.Ledger, l => Assert.True(l.EndsWith(" (not saved yet)") || l.StartsWith("begun, not saved yet: ")));
        r.Did(new Step.Key(["ctrl", "s"]), null, Effect.Large, Sheet(40)); r.Look(Sheet(40));
        Assert.All(r.Ledger, l => Assert.EndsWith(" -> Ctrl+S", l));
        // Three rows of two cells, each with Enter: not "I entered 6".
        r = new Rounds();
        for (var k = 0; k < 3; k++) for (var c = 0; c < 2; c++) { r.Did(new Step.Type(null, $"v{k}{c}\n"), null, Effect.Large, Sheet(k)); r.Look(Sheet(k + 1)); }
        Assert.Equal("I entered 6 values", r.Far);
    }

    // ---- what did not save anything ----

    [Fact]
    public void Cancel_back_and_a_drop_down_that_is_a_button_end_no_item()
    {
        var r = new Rounds();
        foreach (var name in new[] { "Ann", "Bob" }) { Type(r, Name, name); Done(r, C(8, "button", "Cancel")); }
        Assert.Equal((0, ""), (r.Count, r.Far));
        Assert.Empty(r.Ledger);
        Type(r, Name, "Ann"); Done(r); Type(r, Name, "Bob"); Type(r, Mail, "b@x.org");
        foreach (var button in new[] { "Country", "Back", "Close" }) { Click(r, C(8, "button", button)); Assert.Equal(Progress.None, r.Look(Form("Bob", "b@x.org"))); }
        Assert.Equal(["1. Ann -> Save", "begun, not saved yet: Bob, b@x.org"], r.Ledger);
        Assert.False(r.Held);
        Assert.Equal(Progress.Round, Done(r));
        Assert.Equal("2. Bob, b@x.org -> Save", r.Ledger[^1]);
        // Nobody can tell: a button that is not known to save is not believed.
        Type(r, Name, "Cid"); Click(r, C(8, "button", "Country")); r.Look(Empty with { Controls = [C(1, "field", "Name")] });
        Assert.Equal("begun, not saved yet: Cid", r.Ledger[^1]);
    }

    [Fact]
    public void A_save_that_the_form_did_not_take_is_marked_and_its_line_is_replaced()
    {
        var r = new Rounds();
        for (var k = 1; k <= 3; k++)
        {
            Type(r, Name, "N" + k); Type(r, Mail, "0" + k); Click(r, Save);
            Assert.Equal(Progress.None, r.Look(Form("N" + k, "0" + k)));
            Assert.True(r.Held);
            Assert.Equal(($"{k}. N{k}, 0{k} -> Save (not confirmed)", k - 1), (r.Ledger[^1], r.Count));
            Assert.Equal(Progress.None, Type(r, Mail, "+1 0" + k)); Click(r, Save);
            Assert.Equal(Progress.Round, r.Look(Empty));
            Assert.Equal($"{k}. N{k}, +1 0{k} -> Save", r.Ledger[^1]);
        }
        Assert.Equal((3, 3, "I entered 3", 3), (r.Count, r.Ledger.Count, r.Far, r.Sure));
        // Given up: it never was in.
        Type(r, Name, "Dan"); Click(r, Save); r.Look(Form("Dan")); Click(r, C(8, "button", "Cancel"));
        Assert.Equal(3, r.Ledger.Count);
    }

    [Fact]
    public void A_form_that_is_empty_a_moment_later_did_save_and_one_that_comes_back_did_not()
    {
        var r = new Rounds();
        Type(r, Name, "Ann"); Click(r, Save);
        r.Look(Form("Ann"));
        Assert.Equal(Progress.Round, r.Look(Empty));
        Assert.Equal((1, "1. Ann -> Save"), (r.Count, r.Ledger[0]));
        // "Saving...", and then the form again with everything in it.
        Type(r, Name, "Bob"); Click(r, Save);
        r.Look(Empty with { Controls = [C(1, "button", "Please wait")] });
        Assert.Equal(2, r.Count);
        r.Look(Form("Bob"));
        Assert.Equal((1, "2. Bob -> Save (not confirmed)"), (r.Count, r.Ledger[1]));
        // An error in a box of its own says nothing yet.
        r = new Rounds();
        Type(r, Name, "Cid"); Click(r, Save);
        Assert.Equal(Progress.None, r.Look(new ScreenState { App = "Chrome", Exe = "chrome.exe", Handle = 9, Controls = [C(1, "button", "OK")] }));
        Assert.True(r.Waiting);
    }

    [Fact]
    public void A_form_that_keeps_its_values_after_saving_is_counted_but_never_called_entered()
    {
        var r = new Rounds();
        for (var k = 0; k < 6; k++) { var page = Form("item " + k, "9" + k, url: $"https://a.example/product/{k}"); Type(r, Name, "item " + k, page); Type(r, Mail, "9" + k, page); Done(r, on: page); }
        Type(r, Name, "next", Form(url: "https://a.example/product/7"));
        Assert.Equal((6, "I clicked “Save” 6 times", 0), (r.Count, r.Far, r.Sure));
        Assert.All(r.Ledger.Take(6), l => Assert.EndsWith(" (not confirmed)", l));
        // Cue went to another window before it had looked.
        r = new Rounds();
        Type(r, Name, "Ann"); Click(r, Save); r.Did(new Step.Focus(2), null, Effect.Large, Empty);
        Assert.Equal(Progress.Round, r.Look(new ScreenState { App = "Excel", Exe = "excel.exe", Handle = 7 }));
        Type(r, Name, "Bob"); Done(r);
        Assert.Equal(("I clicked “Save” 2 times", 0), (r.Far, r.Sure));
    }

    [Fact]
    public void Writing_over_an_item_that_is_still_there_is_noticed()
    {
        var r = new Rounds();
        Type(r, Name, "Ann"); Click(r, Save); r.Look(Form("Ann"));
        Assert.True(r.Overwrites(new Step.Type(1, "Bob"), Form("Ann")));
        Assert.True(r.Overwrites(new Step.Type(1, "Ann"), Form("Ann")));
        // Apply after each of two settings is ordinary.
        Assert.False(r.Overwrites(new Step.Type(2, "b@x.org"), Form("Ann")));
        Assert.False(r.Overwrites(new Step.Click(3), Form("Ann")));
        r.Look(Empty);
        Assert.False(r.Overwrites(new Step.Type(1, "Bob"), Empty));
        // Also once this button has saved: only the fields of the item are held, and the search box of the page is free.
        Type(r, Name, "Bob"); r.Did(new Step.Check(6), Active, Effect.Small, Empty); Click(r, Save);
        var full = Form("Bob") with { Controls = [.. Form("Bob").Controls.Select(c => c.N == 6 ? c with { On = true } : c)] };
        r.Look(full);
        Assert.False(r.Overwrites(new Step.Type(7, "zebra"), full));
        Assert.True(r.Overwrites(new Step.Check(6), full));
        Assert.True(r.Overwrites(new Step.Check(6, On: false), full));
        Assert.True(r.Overwrites(new Step.Type(null, "somewhere"), full));
    }

    [Fact]
    public void Another_text_in_the_same_field_is_no_getting_on()
    {
        var r = new Rounds();
        Type(r, Name, "Ann"); Done(r);
        Assert.Equal(Progress.Input, Type(r, Name, "try 0"));
        for (var k = 1; k < 20; k++) Assert.Equal(Progress.None, Type(r, Name, "try " + k));
        Assert.Equal(["1. Ann -> Save", "begun, not saved yet: try 19"], r.Ledger);
        // With a Save each time, on a screen that shows nothing.
        r = new Rounds();
        var blind = Empty with { Controls = [C(1, "field", "Name"), Save] };
        for (var k = 0; k < 20; k++) { Type(r, Name, "ref " + k, blind); Done(r, on: blind); }
        Assert.True(r.Alone >= Rounds.SameField);
        // Sixty names in a form of one field are a job.
        r = new Rounds();
        for (var k = 0; k < 60; k++) { Type(r, Name, "name " + k); Assert.Equal(Progress.Round, Done(r)); }
        Assert.Equal((0, "I entered 60"), (r.Alone, r.Far));
    }

    // ---- the words for the owner and the ledger ----

    [Fact]
    public void Items_of_one_form_are_counted_together_and_a_second_page_is_not()
    {
        var r = new Rounds();
        for (var n = 0; n < 5; n++)
        {
            Type(r, Find, "who is " + n); Key(r, "enter"); r.Look(Empty);
            Type(r, Name, "name " + n); Done(r, C(8, "button", "Next"));
            Type(r, Mail, "mail " + n); Done(r);
        }
        Assert.Equal((10, "I entered 5"), (r.Count, r.Far));
        // The last one with another button.
        r = new Rounds();
        for (var n = 0; n < 5; n++) { Type(r, Name, "name " + n); Done(r, n < 4 ? C(8, "button", "Save and add another") : Save); }
        Assert.Equal(("I entered 5", 5), (r.Far, r.Sure));
    }

    [Fact]
    public void Picking_and_clicking_is_done_and_not_entered()
    {
        var r = new Rounds();
        var archive = C(20, "button", "Archive");
        for (var n = 0; n < 4; n++) { var row = C(n + 1, "row", "Mail " + n); Click(r, row, Empty with { Controls = [row, archive] }); Done(r, archive, Empty with { Controls = [archive] }); }
        Assert.Equal(("I got 4 done", 0), (r.Far, r.Sure));
        Assert.Equal("Done with 4.", r.End);
        Click(r, C(1, "row", "Mail 0"), Empty with { Controls = [C(1, "row", "Mail 0"), archive] }); Done(r, archive, Empty with { Controls = [archive] });
        Assert.Equal("Done. I got 4 done (some more than once).", r.End);
        Assert.Equal("", new Rounds().End);
    }

    [Fact]
    public void A_drop_down_whose_entries_are_menu_items_ends_no_item()
    {
        var r = new Rounds();
        Type(r, Name, "Ann"); Click(r, Country); Click(r, C(5, "menuitem", "Germany"));
        Click(r, Country);
        Key(r, "enter");
        Assert.False(r.Waiting);
        Done(r);
        Assert.Equal(["1. Ann, Germany -> Save"], r.Ledger);
    }

    [Fact]
    public void Picks_and_checks_are_inputs_and_what_was_right_already_only_belongs_to_the_item()
    {
        var r = new Rounds();
        Type(r, Name, "Zoe"); Done(r);
        Progress Pick(string option, bool already = false) => r.Did(new Step.Pick(4, option), Country, Effect.Small, Empty, already);
        Progress Check(bool on, bool already = false) => r.Did(new Step.Check(6, "Active", on), Active, Effect.Small, Empty, already);
        Type(r, Name, "Ann");
        Assert.Equal(Progress.Input, Pick("Canada"));
        Assert.Equal(Progress.None, Check(true, already: true));
        Assert.Equal(Progress.Round, Done(r));
        Assert.Equal("2. Ann, Canada, Active -> Save", r.Ledger[^1]);
        Assert.Equal(("Canada", "on"), (r.Entered.Fields[1].Values[0], r.Entered.Fields[2].Values[0]));

        var idle = new Rounds();
        for (var i = 0; i < 50; i++)
        {
            Assert.Equal(Progress.None, idle.Did(new Step.Check(i, "Box " + i), C(i, "checkbox", "Box " + i, on: true), Effect.Small, Empty, already: true));
            Assert.Equal(Progress.None, Done(idle));
        }
        Assert.Equal(0, idle.Count);
    }

    [Theory]
    [InlineData("field", "Card number", "4111 1111 1111 1111")] [InlineData("password", "Password", "hunter2")] [InlineData("password", "", "hunter2")] [InlineData("field", "PIN", "4711")]
    [InlineData("field", "IBAN", "DE89370400440532013000")] [InlineData("field", "Name", "sk-ant-api03-abcdefghijklmnopqrstuvwxyz0123456789")]
    [InlineData("field", "One-time code", "482913")] [InlineData("field", "Verification code", "482913")] [InlineData("field", "OTP", "482913")] [InlineData("field", "2FA code", "482913")] [InlineData("field", "Enter the SMS code", "482913")]
    public void Secrets_are_not_kept(string role, string label, string value)
    {
        var r = new Rounds();
        Type(r, C(1, role, label), value); Done(r);
        Assert.Equal(["1. (filled in) -> Save"], r.Ledger);
        Assert.All(r.Entered.Fields, f => Assert.Equal(["(filled in)"], f.Values));
    }

    [Fact]
    public void What_each_field_got_and_what_was_clicked_can_be_read_as_a_copy()
    {
        var r = new Rounds();
        var letter = C(9, "textarea", "Letter");
        Type(r, letter, new string('l', 900));
        for (var i = 1; i <= 40; i++) { Type(r, Name, "Person " + i); Click(r, Country); Click(r, Germany); Click(r, Active); Click(r, C(30, "row", "Row " + i)); Done(r); }
        var now = r.Entered;
        Type(r, Name, "later"); Done(r);
        Assert.Equal(["Letter", "Name", "Country", "Active"], now.Fields.Select(f => f.Field));
        Assert.Equal((1, 600), (now.Fields[0].Count, now.Fields[0].Values.Single().Length));
        Assert.Equal(40, now.Fields[1].Count);
        Assert.Equal([.. Enumerable.Range(1, 5).Concat(Enumerable.Range(16, 25)).Select(i => "Person " + i)], now.Fields[1].Values);
        Assert.Equal(("Germany", "on"), (now.Fields[2].Values[0], now.Fields[3].Values[0]));
        Assert.Contains(new Clicked("Save", 40), now.Clicks);
        Assert.InRange(now.Clicks.Count, 2, Rounds.MostClicks);
        Assert.Equal(40, now.Lines.Count);
        // Twice in the same field: from then on only its start.
        Type(r, letter, "short");
        Assert.Equal([60, 5], r.Entered.Fields[0].Values.Select(v => v.Length));
        for (var i = 0; i < 30; i++) Type(r, C(50, "field", "Extra " + i), "x");
        Assert.Equal(Rounds.MostFields, r.Entered.Fields.Count);
    }

    [Fact]
    public void The_ledger_keeps_the_newest_lines_short_and_a_copy_goes_its_own_way()
    {
        var r = new Rounds();
        for (var i = 0; i < Rounds.MostLines + 30; i++) { Type(r, Name, $"Person {i} {new string('x', 90)}"); Type(r, Mail, new string('y', 90) + i); Done(r); }
        Assert.Equal(Rounds.MostLines + 1, r.Ledger.Count);
        Assert.Equal("(30 earlier ones are not listed)", r.Ledger[0]);
        Assert.All(r.Ledger, l => Assert.InRange(l.Length, 1, Rounds.MostLine));
        Assert.All(r.Ledger.Skip(1), l => Assert.EndsWith(" -> Save", l));
        // Copied while nobody has looked yet: the copy cannot know, and the first one still finds out.
        Type(r, Name, "Last"); Click(r, Save);
        var copy = new Rounds(r);
        Assert.True(r.Waiting);
        Assert.False(copy.Waiting);
        Assert.Equal((181, 180), (copy.Count, r.Count));
        Assert.Equal("181. Last -> Save (not confirmed)", copy.Ledger[^1]);
        Type(copy, Name, $"Person 3 {new string('x', 90)}"); Type(copy, Mail, new string('y', 90) + 3);
        Assert.Equal(Progress.None, Done(copy));
        Assert.Equal(180, r.Count);
    }
}
