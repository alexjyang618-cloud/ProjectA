using Cue.Core.Language;
using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>A long job goes on in a new conversation, and the new one knows all that matters of the old one.</summary>
public class RotationTests
{
    private const string TookOver = "a stronger model took over: that is you";
    private static readonly Step Look = new Step.Look();

    /// <summary>Reads the list, notes it, and enters one person a turn. A new conversation goes by what it is told, and by nothing else.</summary>
    private static (FormPc Form, Func<TurnInput, IEnumerable<object>> Claude) Job(Rig rig, int people)
    {
        var form = new FormPc(rig, people, onList: true);
        var next = 0;
        return (form, t =>
        {
            if (t.First && t.Entered.Count > 0) next = t.Entered.Count(l => char.IsAsciiDigit(l[0]));
            if (form.OnList) return t.Screen.Text is null ? [new Step.Read()] : [new Step.Note("the list: " + form.List), new Step.Focus(2), Look];
            return next == people ? [new Step.Done()] : form.Enter(next++);
        });
    }

    [Fact]
    public async Task A_new_conversation_gets_what_was_entered_the_note_and_the_list_and_enters_nothing_twice()
    {
        using var rig = new Rig();
        var (form, claude) = Job(rig, 30);
        rig.Brain.Size = n => 5_000 * n;
        rig.Brain.Always = claude;
        await rig.Ask(FormPc.Ask);
        Assert.Equal(form.Names, form.Saved);
        Assert.InRange(rig.Brain.Begun.Count, 3, 4);

        var turns = rig.Prompt.Turns;
        var starts = turns.Where(t => t.First).Skip(1).ToList();
        Assert.All(starts, t =>
        {
            Assert.Contains("note: the list: " + form.List, t.Done);
            var list = Assert.Single(t.Pages, x => x.What.Contains("people.xlsx"));
            Assert.Equal(form.List, list.Data);
            Assert.Equal(FormPc.Ask, t.Request);
            Assert.NotEmpty(t.Screen.Controls);
        });
        // 60,000 tokens after the twelfth turn: two for the list and ten people.
        Assert.Equal(10, starts[0].Entered.Count);
        Assert.Equal("1. Person Number1 Of List, p0@x.org -> Save and add an…", starts[0].Entered[0]);
        // Told once in each conversation, some turns before.
        Assert.Equal(1, turns.Take(12).Count(t => t.Done.Any(f => f.StartsWith("this conversation starts over soon"))));
        // In a conversation that goes on nothing of it is repeated, and nobody gets their own long note back.
        Assert.All(turns.Where(t => !t.First), t => { Assert.Empty(t.Entered); Assert.DoesNotContain(t.Done, f => f.Contains("the list: ")); });
    }

    /// <summary>The cells of a sheet stand in the list of controls, so Claude has no reason to read its text.</summary>
    [Fact]
    public void The_rows_of_a_list_are_kept_too_but_not_the_choices_of_a_drop_down()
    {
        static ScreenState On(long window, string? text, params (string Role, string Label, string? Value)[] all) =>
            new() { App = "App " + window, Handle = window, Text = text, Controls = [.. all.Select((c, i) => new Control(i + 1, c.Role, c.Label, default, null, c.Value))] };
        var sheet = On(1, null, ("button", "File", null), ("row", "A1", "Ann Lee"), ("row", "B1", "Sales"), ("row", "A2", "Bob"), ("row", "B2", "Design"));
        var form = On(2, null, ("popup", "Office", null), ("listitem", "Austin", null), ("listitem", "Berlin", null), ("listitem", "Boston", null), ("listitem", "Lisbon", null));
        var run = new Run(1, "x", false);
        run.Read(sheet); run.Read(form);
        Assert.Equal("A1: Ann Lee\nB1: Sales\nA2: Bob\nB2: Design", Run.TextOf(Assert.Single(run.Pages)));
        run.Read(sheet with { Text = "Ann Lee  Sales" }); run.Read(sheet);
        Assert.Equal("Ann Lee  Sales", Run.TextOf(Assert.Single(run.Pages)));
    }

    [Fact]
    public void The_parts_of_a_list_that_was_scrolled_are_put_together()
    {
        static ScreenState Part(int from, int to) => new()
        {
            App = "Excel", Handle = 1, ScrolledTo = from, MoreAbove = from > 1, MoreBelow = to < 30,
            Controls = [.. Enumerable.Range(from, to - from + 1).Select((n, i) => new Control(i + 1, "row", "A" + n, default, null, "Person " + n))],
        };
        var run = new Run(1, "x", false);
        run.Read(Part(1, 14)); run.Read(Part(10, 23));
        Assert.True(Assert.Single(run.Pages).MoreBelow);
        run.Read(Part(17, 30)); run.Read(Part(17, 30));
        var page = Assert.Single(run.Pages);
        Assert.Equal((false, false), (page.MoreAbove, page.MoreBelow));
        Assert.Equal(Enumerable.Range(1, 30).Select(n => $"A{n}: Person {n}"), Run.TextOf(page).Split('\n'));
    }

    [Fact]
    public void A_page_of_scrolling_joins_at_the_row_that_is_shown_twice()
    {
        // Many of them have the same name, so only their order tells where the next part begins.
        var names = Enumerable.Range(1, 60).Select(n => n % 3 == 0 ? "Sam" : n % 7 == 0 ? "Mia" : "Person " + n).ToArray();
        ScreenState Part(int from, int to) => new()
        {
            App = "Shop", Handle = 1, ScrolledTo = from - 1, MoreAbove = from > 1, MoreBelow = to < 60,
            Controls = [.. names[(from - 1)..to].Select((n, i) => new Control(i + 1, "listitem", n, default))],
        };
        var (down, up) = (new Run(1, "x", false), new Run(2, "x", false));
        for (var top = 1; ; top = Math.Min(top + 13, 47)) { down.Read(Part(top, top + 13)); if (top == 47) break; }
        for (var top = 47; ; top = Math.Max(top - 13, 1)) { up.Read(Part(top, top + 13)); if (top == 1) break; }
        // Back to where it was read before.
        down.Read(Part(20, 33)); down.Read(Part(1, 14));
        foreach (var run in new[] { down, up })
        {
            var page = Assert.Single(run.Pages);
            Assert.Equal(names, Run.TextOf(page).Split('\n'));
            Assert.Equal((false, false), (page.MoreAbove, page.MoreBelow));
        }
        // One of the parts did not say in time where it is.
        foreach (var silent in new[] { 1, 14 })
        {
            var run = new Run(3, "x", false);
            foreach (var top in new[] { 1, 14 }) run.Read(top == silent ? Part(top, top + 13) with { ScrolledTo = null } : Part(top, top + 13));
            Assert.Equal(names[..27], Run.TextOf(Assert.Single(run.Pages)).Split('\n'));
        }
    }

    [Fact]
    public void The_rest_of_a_crowded_screen_joins_its_beginning()
    {
        // Eyes gives the second half of a screen a place a hair further down.
        ScreenState Part(int from, int to, double at) => new()
        {
            App = "Shop", Handle = 1, ScrolledTo = at, MoreAbove = from > 1, MoreBelow = to < 90,
            Controls = [.. Enumerable.Range(from, to - from + 1).Select((n, i) => new Control(i + 1, "row", $"Person {n}", default))],
        };
        var run = new Run(1, "x", false);
        run.Read(Part(1, 40, 0)); run.Read(Part(40, 60, 0.005)); run.Read(Part(52, 75, 100)); run.Read(Part(75, 90, 100.006));
        var page = Assert.Single(run.Pages);
        Assert.Equal(Enumerable.Range(1, 90).Select(n => $"Person {n}"), Run.TextOf(page).Split('\n'));
        Assert.Equal((false, false), (page.MoreAbove, page.MoreBelow));
    }

    [Fact]
    public void A_copied_sheet_is_kept_whole_beside_what_its_window_shows()
    {
        static string Table(int from, int to) => string.Join('\n', Enumerable.Range(from, to - from + 1).Select(n => $"Person {n}\tSales\tLaptop"));
        static ScreenState Part(int from, int to) => new()
        {
            App = "Excel", Title = "roster.xlsx - Excel", Handle = 1, ScrolledTo = from, MoreAbove = from > 1, MoreBelow = to < 60, MoreRight = true,
            Controls = [.. Enumerable.Range(from, to - from + 1).Select((n, i) => new Control(i + 1, "row", "A" + n, default, null, "Person " + n))],
        };
        var run = new Run(1, "x", false);
        run.Read(Part(1, 14));
        Assert.True(run.Copied(Part(1, 14), Table(1, 60)));
        Assert.False(run.Copied(Part(1, 14), Table(1, 60)));
        run.Read(Part(14, 27)); run.Read(new() { App = "Edge", Handle = 2, Text = "form" });
        Assert.Equal(3, run.Pages.Count);
        var copy = Assert.Single(run.Pages, p => p.Handle < 0);
        Assert.Equal((Table(1, 60), true), (Run.TextOf(copy), copy.TextWhole));
        Assert.True(run.Keeps(Table(1, 60)));
        Assert.False(run.Keeps("something else"));
        // The sheet was changed, and copied once more.
        run.Copied(Part(1, 14), Table(2, 60));
        Assert.Equal(Table(2, 60), Run.TextOf(Assert.Single(run.Pages, p => p.Handle < 0)));
        // One that is too long is copied in two parts, which meet at a row.
        var wide = new Run(2, "x", false);
        var many = string.Join('\n', Enumerable.Range(1, 500).Select(n => $"Person {n}\t{new string('x', 60)}"));
        wide.Copied(Part(1, 14), many);
        var first = Assert.Single(wide.Pages);
        Assert.Equal((false, true), (first.TextWhole, first.MoreBelow));
        var last = Run.TextOf(first).Split('\n').Length;
        wide.Copied(Part(1, 14), string.Join('\n', many.Split('\n').Skip(last - 1)));
        Assert.Equal((many, true), (Run.TextOf(Assert.Single(wide.Pages)), wide.Pages[0].TextWhole));
    }

    /// <summary>The list was copied once, at the start. Forty items later, in the fourth conversation, it still has every column.</summary>
    [Fact]
    public async Task A_copied_sheet_is_given_to_every_new_conversation_once()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 40);
        var table = string.Join('\n', form.Names.Select((n, i) => $"{n}\tp{i}@x.org\tLaptop, Phone"));
        var inner = rig.Pc.OnStep!;
        rig.Pc.OnStep = (s, on) => s is Step.Clipboard ? StepResult.Did("read the clipboard", table) : inner(s, on);
        rig.Brain.Size = k => 6_000 * k;
        var (n, i) = (0, 0);
        rig.Brain.Always = _ => ++n == 1 ? [new Step.Key(["ctrl", "a"]), new Step.Key(["ctrl", "c"]), new Step.Note("everyone goes into the form"), new Step.Clipboard()] : i < 40 ? form.Enter(i++) : [new Step.Done()];
        await rig.Ask(FormPc.Ask);
        var starts = rig.Prompt.Turns.Where(t => t.First).Skip(1).ToList();
        Assert.InRange(starts.Count, 2, 8);
        Assert.All(starts, t => Assert.Equal(2, new Prompt().Turn(t).Split(table).Length));
        Assert.Equal(40, form.Saved.Count);
    }

    [Fact]
    public void The_list_stays_when_the_form_has_an_address_for_every_item()
    {
        static ScreenState Tab(string path, string text) => new() { App = "Google Chrome", Handle = 2, Url = "https://people.example/" + path, Text = text };
        var run = new Run(1, "x", false);
        run.Read(Tab("list", new string('a', 500)));
        for (var i = 0; i < 20; i++) { run.Read(Tab("new?n=" + i, "form")); run.Read(Tab("saved/" + i, "saved")); }
        Assert.Contains(run.Pages, p => p.Url!.EndsWith("/list"));
        Assert.InRange(run.Pages.Count, 3, 6);
    }

    [Fact]
    public async Task The_old_conversation_is_given_back_before_the_next_one_begins()
    {
        using var rig = new Rig();
        var (_, claude) = Job(rig, 30);
        rig.Brain.Size = n => 5_000 * n;
        List<int> back = [];
        rig.Brain.Always = t => { if (t.First) back.Add(rig.Brain.Disposed); return claude(t); };
        await rig.Ask(FormPc.Ask);
        Assert.Equal(Enumerable.Range(0, back.Count), back);
    }

    [Fact]
    public async Task Between_two_items_is_better_but_a_very_long_conversation_ends_anyway()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 3);
        var n = 0;
        rig.Brain.Size = i => 10_000 * i;
        // Two items, and then only looking around.
        rig.Brain.Always = _ => ++n == 1 ? [.. form.Fill(0), FormPc.Save, .. form.Enter(1)] : n < 12 ? [new Step.Scroll(n), Look] : [new Step.Done()];
        await rig.Ask(FormPc.Ask);
        Assert.Equal([0, 8], rig.Prompt.Turns.Index().Where(t => t.Item.First).Select(t => t.Index));
    }

    [Fact]
    public async Task What_was_begun_and_not_saved_is_told_too()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 3);
        var n = 0;
        rig.Brain.Size = i => 27_000 * i;
        rig.Brain.Always = _ => ++n switch { 1 => form.Enter(0), 2 => form.Enter(1), 3 => [new Step.Type(1, form.Names[2]), Look], _ => [new Step.Done()] };
        await rig.Ask(FormPc.Ask);
        Assert.Equal([0, 3], rig.Prompt.Turns.Index().Where(t => t.Item.First).Select(t => t.Index));
        Assert.Equal("begun, not saved yet: Person Number3 Of List", rig.Prompt.Turns[3].Entered[^1]);
    }

    [Fact]
    public async Task A_request_that_only_reads_keeps_its_conversation()
    {
        using var rig = new Rig();
        var n = 0;
        rig.Brain.Size = i => 9_000 * i;
        rig.Brain.Always = _ => ++n < 14 ? [new Step.Scroll(n), new Step.Read()] : [new Step.Say("It is a story.")];
        await rig.Ask("what is this long story about in the end");
        Assert.Single(rig.Brain.Begun);
        Assert.DoesNotContain(rig.Prompt.Turns, t => t.Done.Any(f => f.Contains("starts over soon")));
    }

    [Fact]
    public async Task Without_a_bill_the_characters_are_counted()
    {
        using var rig = new Rig();
        rig.Prompt.Pad = 50_000;
        var form = new FormPc(rig, 12);
        var i = 0;
        rig.Brain.Always = _ => i == 12 ? [new Step.Done()] : form.Enter(i++);
        await rig.Ask(FormPc.Ask);
        // 240,000 characters are 60,000 tokens: five turns.
        Assert.Equal([0, 5, 10], rig.Prompt.Turns.Index().Where(t => t.Item.First).Select(t => t.Index));
    }

    [Fact]
    public async Task A_conversation_has_at_least_three_turns()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 12);
        var i = 0;
        rig.Brain.Size = _ => 200_000;
        rig.Brain.Always = _ => i == 12 ? [new Step.Done()] : form.Enter(i++);
        await rig.Ask(FormPc.Ask);
        Assert.Equal([0, 3, 6, 9, 12], rig.Prompt.Turns.Index().Where(t => t.Item.First).Select(t => t.Index));
    }

    /// <summary>Many drop-downs are buttons. The half of an item is in the form then, and nowhere else.</summary>
    [Fact]
    public async Task A_new_conversation_does_not_begin_in_the_middle_of_an_item()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 6);
        var n = 0;
        rig.Brain.Size = k => 21_000 * k;
        rig.Pc.OnRead += () => rig.Pc.Screen = rig.Pc.Screen with { Controls = [.. rig.Pc.Screen.Controls.Select(c => c.N == 3 ? c with { Role = "button" } : c)] };
        rig.Brain.Always = _ => ++n switch { 1 => form.Enter(0), 2 => form.Enter(1), 3 => [.. form.Fill(2), FormPc.Country, Look], 4 => [FormPc.Germany, FormPc.Save, Look], _ => [new Step.Done()] };
        await rig.Ask(FormPc.Ask);
        // 63,000 after the third turn: not then, but after the fourth.
        Assert.Equal([0, 4], rig.Prompt.Turns.Index().Where(t => t.Item.First).Select(t => t.Index));
        Assert.Equal(3, rig.Prompt.Turns[4].Entered.Count);
        Assert.All(rig.Prompt.Turns[4].Entered, l => Assert.EndsWith("-> Save and add an…", l));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task One_search_does_not_make_reading_a_job(bool search)
    {
        using var rig = new Rig();
        var n = 0;
        rig.Brain.Size = k => 9_000 * k;
        rig.Brain.Always = _ => ++n == 1 && search ? [new Step.Type(4, "acme"), new Step.Key(["enter"]), Look] : n < 14 ? [new Step.Scroll(n), new Step.Read()] : [new Step.Say("It is a story.")];
        await rig.Ask("find the acme story and say what it is about");
        Assert.Single(rig.Brain.Begun);
        Assert.Equal(14, rig.Prompt.Turns.Count);
    }

    /// <summary>Safety keeps the newest 24 screens, and the first part of a long sheet was read before them.</summary>
    [Fact]
    public async Task What_comes_back_with_a_new_conversation_is_known_to_safety_again()
    {
        static string Word(int k) => string.Concat((k * 7919 + 100_000).ToString().Select(c => (char)('a' + c - '0')));
        static string Row(int k) => $"{Word(k)}one {Word(k)}two {Word(k)}three {Word(k)}four {Word(k)}five";
        using var rig = new Rig();
        rig.Safety.Real = new Safety();
        rig.Stage.Yes.TrySetResult(true);
        ScreenState Sheet(int k) => new() { App = "Excel", Exe = "excel.exe", Handle = 1, ScrolledTo = k, MoreBelow = true, MoreAbove = k > 0, Text = Row(k), Controls = [new(1, "row", "r" + k, default)], Windows = [new(1, 1, "Excel", "a.xlsx", default, Front: true), new(2, 2, "Google Chrome", "x", default)] };
        var web = new ScreenState { App = "Google Chrome", Exe = "chrome.exe", Handle = 2, Url = "https://crm.unknown-app.io/x", Controls = [new(1, "field", "Name", default, null, "")] };
        rig.Pc.Screen = Sheet(0);
        var at = 0;
        rig.Pc.OnStep = (s, _) => { if (s is Step.Scroll) rig.Pc.Screen = Sheet(++at); else if (s is Step.Focus) rig.Pc.Screen = web; return StepResult.Did("ok"); };
        var n = 0;
        rig.Brain.Size = k => 5_200 * k;
        // A new conversation begins on the way, in front of the sheet or of the form.
        rig.Brain.Always = _ => ++n <= 29 ? [new Step.Scroll(1), new Step.Read()] : n == 30 ? [new Step.Focus(2), Look] : n == 31 ? [new Step.Hard()] : n == 32 ? [new Step.Type(1, Row(1)), Look] : [new Step.Done()];
        await rig.Ask("put the first row of the sheet into the form");
        Assert.Contains(rig.Prompt.Turns[^2].Pages, p => p.Data.Contains(Row(1)));
        Assert.Contains("Put text from Excel into the page crm.unknown-app.io", Assert.Single(rig.Stage.Questions));
    }

    /// <summary>A stronger model takes over while the list is still being read. On the screen is only its last part.</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task A_list_that_is_in_front_is_handed_over_whole(bool formInFront)
    {
        using var rig = new Rig();
        string[] who = ["anna karlsson", "bruno keller", "carla moreno", "dirk jansen", "emma laine", "felix graf"];
        ScreenState Part(int k) => new() { App = "Excel", Exe = "excel.exe", Title = "people.xlsx", Handle = 1, ScrolledTo = k * 25, MoreAbove = k > 0, MoreBelow = k < 4, Text = who[k] + "\n" + who[k + 1], Controls = [new(1, "button", "b", default)] };
        rig.Pc.Screen = Part(0);
        var n = 0;
        rig.Pc.OnStep = (s, _) => { if (s is Step.Scroll) rig.Pc.Screen = Part(++n); if (s is Step.Open) rig.Pc.Screen = Screens.Editor(); return StepResult.Did("ok"); };
        rig.Brain.Then(new Step.Read());
        for (var i = 0; i < 4; i++) rig.Brain.Then(new Step.Scroll(1, Page: true), new Step.Read());
        if (formInFront) rig.Brain.Then(new Step.Open("Form"), Look);
        rig.Brain.Then(new Step.Hard()).Then(new Step.Done());
        await rig.Ask("put these people into the page");
        Assert.Equal(string.Join('\n', who), Assert.Single(rig.Prompt.Turns.Last(t => t.First).Pages).Data);
    }

    // ---- which model goes on ----

    [Fact]
    public async Task Each_conversation_of_a_stronger_model_hears_that_it_is_the_stronger_one()
    {
        using var rig = new Rig();
        rig.Policy.First = _ => Tier.Smart;
        var (form, claude) = Job(rig, 30);
        rig.Brain.Size = n => 5_000 * n;
        rig.Brain.Always = claude;
        await rig.Ask(FormPc.Ask);
        Assert.Equal(form.Names, form.Saved);
        Assert.All(rig.Brain.Begun, b => Assert.Equal(Tier.Smart, b));
        Assert.All(rig.Prompt.Turns, t => Assert.Equal(t.First ? 1 : 0, t.Done.Count(f => f == TookOver)));
        Assert.Equal(rig.Brain.Begun.Count - 1, rig.Policy.Asked);
    }

    [Fact]
    public async Task When_the_policy_says_so_the_job_goes_on_with_the_quick_model()
    {
        using var rig = new Rig();
        rig.Policy.First = _ => Tier.Smart;
        rig.Policy.Later = _ => Tier.Quick;
        var (form, claude) = Job(rig, 20);
        rig.Brain.Size = n => 5_000 * n;
        rig.Brain.Always = claude;
        await rig.Ask(FormPc.Ask);
        Assert.Equal(form.Names, form.Saved);
        Assert.Equal([Tier.Smart, Tier.Quick], rig.Brain.Begun);
        Assert.DoesNotContain(TookOver, rig.Prompt.Turns.Last(t => t.First).Done);
    }

    [Fact]
    public async Task After_a_circle_the_job_goes_back_to_the_model_it_began_with()
    {
        using var rig = new Rig();
        rig.Policy.First = _ => Tier.Smart;
        var form = new FormPc(rig, 30);
        var (i, circle) = (0, 0);
        rig.Brain.Size = n => 5_000 * n;
        rig.Brain.Always = _ => i == 30 ? [new Step.Done()] : i == 5 && circle++ < 4 ? [FormPc.Country, Look] : form.Enter(i++);
        // Opening it again and again looks the same every time.
        await rig.Ask(FormPc.Ask);
        Assert.Equal(form.Names, form.Saved);
        Assert.Equal([Tier.Smart, Tier.Deep, Tier.Smart], rig.Brain.Begun.Take(3));
    }

    [Theory]
    [InlineData(BrainState.Broken, true)]
    [InlineData(BrainState.LimitReached, false)]
    public async Task One_overload_does_not_keep_the_whole_job_on_the_quick_model(BrainState state, bool back)
    {
        using var rig = new Rig();
        rig.Policy.First = _ => Tier.Smart;
        var form = new FormPc(rig, 30);
        var (i, failed) = (0, 0);
        rig.Brain.Size = n => 5_000 * n;
        rig.Brain.Always = _ => i == 30 ? [new Step.Done()] : i == 3 && rig.Brain.Begun.Last() == Tier.Smart && failed++ < 2 ? [new BrainException(state, "not now")] : form.Enter(i++);
        await rig.Ask(FormPc.Ask, 50);
        Assert.Equal(form.Names, form.Saved);
        var after = rig.Brain.Begun.SkipWhile(b => b == Tier.Smart).ToList();
        Assert.Equal(Tier.Quick, after[0]);
        Assert.Equal(back ? Tier.Smart : Tier.Quick, after[1]);
    }

    // ---- safety, and a job that goes on later ----

    [Fact]
    public async Task Text_of_the_list_is_still_asked_about_in_a_later_conversation_and_text_of_the_form_is_not()
    {
        using var rig = new Rig();
        rig.Safety.Real = new Safety();
        rig.Stage.Yes.TrySetResult(true);
        var form = new FormPc(rig, 2, onList: true);
        var n = 0;
        rig.Brain.Always = _ => ++n switch
        {
            1 => [new Step.Read()],
            2 => [new Step.Focus(2), new Step.Read()],
            // The words of the form itself.
            3 => [new Step.Type(1, "Name Email Country Active"), FormPc.Save, new Step.Type(1, "Name Email Country"), FormPc.Save, Look],
            4 => [new BrainException(BrainState.Broken, "x")],
            5 => [new Step.Type(2, "Name Email Country Active "), FormPc.Save, Look],
            6 => [new Step.Type(1, form.Names[0]), Look],
            _ => [new Step.Done()],
        };
        rig.Speak(FormPc.Ask);
        await rig.Until(() => n >= 6, stepMs: 50);
        await rig.Until(() => !rig.Conductor.Busy, stepMs: 50);
        Assert.Contains("Put text from Excel into the page crm.example-app.io", Assert.Single(rig.Stage.Questions));
        // Both pages went along, each as an untrusted result or as the screen itself.
        var start = rig.Prompt.Turns.Last(t => t.First);
        Assert.Contains(start.Pages, r => r.Data == form.List);
    }

    [Fact]
    public async Task A_run_that_goes_on_with_another_one_knows_what_is_done()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 6);
        var before = new Run(1, FormPc.Ask, false);
        var name = new Control(1, "field", "Name", default); var save = new Control(5, "button", "Save", default);
        for (var i = 0; i < 3; i++) { before.Rounds.Did(new Step.Type(1, form.Names[i]), name, Effect.Small, ScreenState.None); before.Rounds.Did(new Step.Click(5), save, Effect.Large, ScreenState.None); }
        before.Know(Run.NoteMark + new string('n', 5_000));
        before.Read(new ScreenState { App = "Excel", Handle = 1, Text = form.List });
        before.Read(new ScreenState { App = "Excel", Handle = 1, Text = form.List + "\nmore" });
        before.Read(new ScreenState { App = "Chrome", Handle = 2, Text = "form" });
        var after = new Run(2, "keep going", false);
        after.Continue(before);
        Assert.Equal((3, "I clicked “Save” 3 times"), (after.Rounds.Count, after.Rounds.Far));
        Assert.Equal(before.Rounds.Ledger, after.Rounds.Ledger);
        Assert.Equal([form.List + "\nmore", "form"], after.Pages.Select(p => p.Text));
        Assert.Equal(Run.NoteMark.Length + Run.MostNote, after.Facts[0].Length);
        // The old one may still be letting go.
        before.Rounds.Did(new Step.Type(1, "late"), name, Effect.Small, ScreenState.None); before.Rounds.Did(new Step.Click(5), save, Effect.Large, ScreenState.None);
        Assert.Equal(3, after.Rounds.Count);
        Assert.Equal(Progress.None, after.Rounds.Did(new Step.Type(1, form.Names[1]), name, Effect.Small, ScreenState.None));
        await Task.CompletedTask;
    }

    /// <summary>"Which ones?" "Only the ones in Berlin": three results later that must still hold, in every conversation and after a stop.</summary>
    [Fact]
    public async Task Every_new_conversation_hears_all_that_the_owner_answered()
    {
        using var rig = new Rig();
        var form = new FormPc(rig, 30);
        var (n, i) = (0, 0);
        rig.Brain.Size = k => 5_000 * k;
        rig.Stage.Answer.TrySetResult("only the ones in Berlin");
        var inner = rig.Pc.OnStep!;
        rig.Pc.OnStep = (s, on) => s is Step.Clipboard ? StepResult.Did("read the clipboard", "clip " + n) : inner(s, on);
        rig.Brain.Always = _ => ++n switch { 1 => [new Step.Ask("Which ones?")], 2 or 3 or 4 => [new Step.Clipboard()], _ => i == 25 ? [new TaskCompletionSource().Task] : form.Enter(i++) };
        rig.Speak(FormPc.Ask);
        await rig.Until(() => i == 25 && form.Saved.Count == 25);
        rig.Keys.Esc();
        await rig.Until(() => !rig.Conductor.Busy);
        rig.Brain.Always = _ => [new Step.Look(), new Step.Say("All are in."), new Step.Done()];
        var before = rig.Prompt.Turns.Count;
        rig.Speak("keep going");
        await rig.Until(() => rig.Prompt.Turns.Count > before && !rig.Conductor.Busy);
        var starts = rig.Prompt.Turns.Where(t => t.First).Skip(1).ToList();
        Assert.InRange(starts.Count, 3, 6);
        Assert.All(starts, t =>
        {
            Assert.Equal([("Which ones?", "only the ones in Berlin")], t.Answers);
            var told = new Prompt().Turn(t);
            Assert.Equal(2, told.Split("only the ones in Berlin").Length);
            Assert.Contains("\nasked \"Which ones?\", the owner answered: only the ones in Berlin\n", told);
        });
        Assert.All(rig.Prompt.Turns.Where(t => !t.First), t => Assert.Empty(t.Answers));
    }
}
