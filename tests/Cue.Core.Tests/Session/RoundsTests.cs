using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>What counts as getting on.</summary>
public class RoundsTests
{
    private static readonly Control Name = new(1, "field", "Name", default), Mail = new(2, "field", "Email", default), Save = new(3, "button", "Save", default),
        Country = new(4, "popup", "Country", default), Germany = new(5, "listitem", "Germany", default), Active = new(6, "checkbox", "Active", default, false), Find = new(7, "search", "Search", default);

    private static Progress Type(Rounds r, Control into, string text) => r.Did(new Step.Type(into.N, text), into, text.Contains('\n') ? Effect.Large : Effect.Small, ScreenState.None);
    private static Progress Click(Rounds r, Control at) => r.Did(new Step.Click(at.N, at.Label), at, Effects.Of(new Step.Click(at.N), at), ScreenState.None);
    private static Progress Key(Rounds r, params string[] keys) => r.Did(new Step.Key(keys), null, Effects.Of(new Step.Key(keys), null), ScreenState.None);

    [Fact]
    public void A_new_text_is_an_input_and_save_ends_the_round()
    {
        var r = new Rounds();
        Assert.Equal(Progress.Input, Type(r, Name, "Ann Lee"));
        Assert.Equal(Progress.Input, Type(r, Mail, "ann@x.org"));
        Assert.Equal(Progress.None, Click(r, Country));
        Assert.Equal(Progress.Input, Click(r, Germany));
        Assert.Equal(Progress.Round, Click(r, Save));
        Assert.Equal(["1. Ann Lee, ann@x.org, Germany -> Save"], r.Ledger);
        // Another person from the same country.
        Assert.Equal(Progress.Input, Type(r, Name, "Bob Ray"));
        Click(r, Country);
        Assert.Equal(Progress.None, Click(r, Germany));
        Assert.Equal(["1. Ann Lee, ann@x.org, Germany -> Save", "begun, not saved yet: Bob Ray, Germany"], r.Ledger);
        Assert.Equal(Progress.Round, Click(r, Save));
        Assert.Equal((2, "I entered 2"), (r.Count, r.Far));
    }

    [Fact]
    public void The_same_record_again_is_nothing_and_does_not_stand_in_the_line_of_the_next()
    {
        var r = new Rounds();
        for (var i = 0; i < 3; i++) { Type(r, Name, i == 1 ? "ANN  LEE" : "Ann Lee"); Click(r, Save); }
        Assert.Equal(1, r.Count);
        Type(r, Name, "Bob"); Click(r, Save);
        Assert.Equal("2. Bob -> Save", r.Ledger[^1]);
    }

    [Fact]
    public void Clicking_and_pressing_without_an_input_never_counts()
    {
        var r = new Rounds();
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(Progress.None, Click(r, new Control(9, "button", "Next " + i, default)));
            Assert.Equal(Progress.None, Key(r, "enter"));
            Assert.Equal(Progress.None, Key(r, "tab"));
            Assert.Equal(Progress.None, r.Did(new Step.Scroll(i), null, Effect.Large, ScreenState.None));
            Assert.Equal(Progress.None, r.Did(new Step.Focus(i), null, Effect.Large, ScreenState.None));
        }
        Assert.Equal((0, ""), (r.Count, r.Far));
        Assert.Empty(r.Ledger);
    }

    [Fact]
    public void A_sheet_has_no_save_button()
    {
        var r = new Rounds();
        var cells = Enumerable.Range(1, 24).Select(i => Type(r, new Control(i, "field", "A" + i, default), "value " + i)).ToList();
        Assert.Equal(3, cells.Count(p => p == Progress.Round));
        Assert.Equal("I entered 24 values", r.Far);
        Assert.Equal(3, r.Ledger.Count);
    }

    [Fact]
    public void Eight_fields_and_save_are_one_item()
    {
        var r = new Rounds();
        for (var n = 0; n < 3; n++)
        {
            for (var i = 0; i < 8; i++) Type(r, new Control(i + 1, "field", "Field " + i, default), $"{n} {i}");
            Click(r, Save);
        }
        Assert.Equal((3, "I entered 3"), (r.Count, r.Far));
        Assert.Equal("3. 2 0, 2 1, 2 2, 2 3, 2 4, 2 5, 2 6, 2 7 -> Save", r.Ledger[^1]);
    }

    [Fact]
    public void Enter_at_the_end_of_a_text_ends_a_line_of_a_form()
    {
        var r = new Rounds();
        Assert.Equal(Progress.Round, Type(r, Name, "Ann\n"));
        Assert.Equal(Progress.Input, Type(r, new Control(1, "textarea", "Letter", default), "Dear Ann,\n"));
        Assert.Equal(Progress.Round, Key(r, "ctrl", "s"));
    }

    [Fact]
    public void An_item_is_counted_by_its_last_button_and_a_search_is_none()
    {
        var r = new Rounds();
        for (var n = 0; n < 5; n++)
        {
            Type(r, Find, "who is " + n); Key(r, "enter");
            Type(r, Name, "name " + n); Click(r, new Control(8, "button", "Next", default));
            Type(r, Mail, "mail " + n); Click(r, Save);
        }
        Assert.Equal((15, "I entered 5"), (r.Count, r.Far));
    }

    [Fact]
    public void Picking_and_clicking_is_done_and_not_entered()
    {
        var r = new Rounds();
        for (var n = 0; n < 4; n++) { Click(r, new Control(n + 1, "row", "Mail " + n, default)); Click(r, new Control(20, "button", "Archive", default)); }
        Assert.Equal("I got 4 done", r.Far);
    }

    [Fact]
    public void A_drop_down_whose_entries_are_menu_items_ends_no_round()
    {
        var r = new Rounds();
        Type(r, Name, "Ann"); Click(r, Country);
        Assert.Equal(Progress.Input, Click(r, new Control(5, "menuitem", "Germany", default)));
        Click(r, Country);
        Assert.Equal(Progress.None, Key(r, "enter"));
        Assert.Equal(Progress.Round, Click(r, Save));
        Assert.Equal(["1. Ann, Germany -> Save"], r.Ledger);
    }

    [Fact]
    public void A_box_that_is_ticked_and_one_that_is_cleared_are_two_things()
    {
        var r = new Rounds();
        Assert.Equal(Progress.Input, Click(r, Active));
        Assert.Equal(Progress.Input, Click(r, Active with { On = true }));
        Click(r, Save);
        Assert.Equal(["1. Active, Active off -> Save"], r.Ledger);
    }

    [Fact]
    public void Picks_and_checks_are_inputs_and_what_was_right_already_only_belongs_to_the_item()
    {
        var r = new Rounds();
        Progress Pick(string option, bool already = false) => r.Did(new Step.Pick(4, option), Country, Effect.Small, ScreenState.None, already);
        Progress Check(bool on, bool already = false) => r.Did(new Step.Check(6, "Active", on), Active, Effect.Small, ScreenState.None, already);
        Type(r, Name, "Ann");
        Assert.Equal(Progress.Input, Pick("Canada"));
        Assert.Equal(Progress.None, Check(true, already: true));
        Assert.Equal(Progress.Round, Click(r, Save));
        Assert.Equal(["1. Ann, Canada, Active -> Save"], r.Ledger);
        // It was right then, and has to be set now.
        Assert.Equal(Progress.Input, Check(true));
        Assert.Equal(("Canada", "on"), (r.Entered.Fields[1].Values[0], r.Entered.Fields[2].Values[0]));

        var idle = new Rounds();
        for (var i = 0; i < 50; i++)
        {
            Assert.Equal(Progress.None, idle.Did(new Step.Check(i, "Box " + i), new Control(i, "checkbox", "Box " + i, default, true), Effect.Small, ScreenState.None, already: true));
            Assert.Equal(Progress.None, Click(idle, Save));
        }
        Assert.Equal(0, idle.Count);
    }

    [Fact]
    public void Card_numbers_and_passwords_are_not_kept()
    {
        var r = new Rounds();
        Type(r, new Control(1, "field", "Card number", default), "4111 1111 1111 1111");
        Type(r, new Control(2, "password", "Password", default), "hunter2");
        Click(r, Save);
        Type(r, Name, "sk-ant-api03-abcdefghijklmnopqrstuvwxyz0123456789"); Click(r, Save);
        Assert.Equal("2. (filled in) -> Save", r.Ledger[^1]);
        Assert.All(r.Entered.Fields, f => Assert.Equal(["(filled in)"], f.Values));
        Assert.Equal("1. (filled in), (filled in) -> Save", r.Ledger[0]);
    }

    [Fact]
    public void What_each_field_got_and_what_was_clicked_can_be_read_as_a_copy()
    {
        var r = new Rounds();
        var letter = new Control(9, "textarea", "Letter", default);
        Type(r, letter, new string('l', 900));
        for (var i = 1; i <= 40; i++) { Type(r, Name, "Person " + i); Click(r, Country); Click(r, Germany); Click(r, Active); Click(r, new Control(30, "row", "Row " + i, default)); Click(r, Save); }
        var now = r.Entered;
        Type(r, Name, "later"); Click(r, Save);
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
        for (var i = 0; i < 30; i++) Type(r, new Control(50, "field", "Extra " + i, default), "x");
        Assert.Equal(Rounds.MostFields, r.Entered.Fields.Count);
    }

    [Fact]
    public void The_ledger_keeps_the_newest_lines_short_and_a_copy_goes_its_own_way()
    {
        var r = new Rounds();
        for (var i = 0; i < Rounds.MostLines + 30; i++) { Type(r, Name, $"Person {i} {new string('x', 90)}"); Type(r, Mail, new string('y', 90) + i); Click(r, Save); }
        Assert.Equal(Rounds.MostLines + 1, r.Ledger.Count);
        Assert.Equal("(30 earlier ones are not listed)", r.Ledger[0]);
        Assert.All(r.Ledger, l => Assert.InRange(l.Length, 1, Rounds.MostLine));
        Assert.All(r.Ledger.Skip(1), l => Assert.EndsWith(" -> Save", l));
        var copy = new Rounds(r);
        Type(copy, Name, "One more"); Click(copy, Save);
        Assert.Equal((181, 180), (copy.Count, r.Count));
        // It knows what was entered before.
        Type(copy, Name, $"Person 3 {new string('x', 90)}"); Type(copy, Mail, new string('y', 90) + 3);
        Assert.Equal(Progress.None, Click(copy, Save));
    }
}
