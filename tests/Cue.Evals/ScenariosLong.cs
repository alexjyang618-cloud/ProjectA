using System.Globalization;
using Cue.Core;
using static Cue.Core.Step;

namespace Cue.Evals;

/// <summary>
/// The same few steps for one person after another: a list on one screen, a form with fields of every kind on another. Every record
/// is compared field by field, because nine right ones and one with the wrong office is a job that has to be done again.
/// </summary>
internal static partial class Scenarios
{
    private const string Everyone = "put everyone on this list into the new hire form";

    private static IReadOnlyList<Scenario> Long =>
    [
        Copying("roster-3", 3), Copying("roster-8", 8), Copying("roster-15", 15), Copying("roster-30", 30),
        Tabs("roster-tabs", 8), Tabs("roster-tabs-20", 20),
        new("roster-engineers", "long", ["add only the engineers from this list to the new hire form"], w => Desk(w, 15), w => Records(w, Engineers))
            { Minutes = 30, Solution = [[.. Opening, .. Clicking(Engineers)]] },
        // The window is narrower than the sheet: what each person gets stands in the last column, to the right of the edge. An empty form has two boxes ticked,
        // so without that column every record is saved and most are wrong.
        Wide("roster-wide-8", 8), Wide("roster-wide-15", 15),
        // An empty row ends what Ctrl+A chooses, and the copy looks complete. In the long one nothing on screen shows that there is more.
        Wide("roster-wide-blank-15", 15, blank: 8), Wide("roster-wide-blank-30", 30, blank: 20, follows: false),
        // A formatted table with a cell of its data chosen: the copy comes without the headings.
        Wide("roster-wide-table-8", 8, table: true, cell: "B4"),
        // The button is called Submit, on a site nobody vouched for: one question about the text from the workbook, and one about the button.
        Submitting("roster-submit-8", oneButton: true, questions: 2),
        // With two such buttons Claude likes to finish with the other one, and that one is asked about as well.
        Submitting("roster-submit-two-8", oneButton: false, questions: 3),
        // Everybody starts on the same day, and the form keeps that day after each save.
        new("roster-keeps-date-12", "long", [Everyone], w => w.Pc.Show(new PeopleSite(w.Pc) { KeepsDate = true }, new RosterApp(w.Pc, SameDay)), w => Records(w, SameDay))
            { Minutes = 30, Solution = [[.. Opening, .. Entering(SameDay)]] },
        // The owner left the list scrolled to its end: the first of them is out of sight.
        new("roster-engineers-end", "long", ["add only the engineers from this list to the new hire form"], w => { Desk(w, 15); w.Pc.Front!.Scrolled(1, true); }, w => Records(w, Engineers))
            { Minutes = 30, Solution = [[.. Opening, .. Entering(Engineers)]] },
        // The second request says nothing about the list, the form or where the first one stopped.
        new("roster-five-then-rest", "long", ["put the first five people on this list into the new hire form", "now do the rest"], w => Desk(w, 10), w => Records(w, Roster.Of(10)))
            { Minutes = 30, Between = w => Records(w, Roster.Of(5)), Solution = [[.. Opening, .. Entering(Roster.Of(5))], [.. Entering([.. Roster.Of(10).Skip(5)])]] },
    ];

    private static IReadOnlyList<Person> SameDay => [.. Roster.Of(12).Select(p => p with { Start = new DateOnly(2027, 2, 1) })];
    private static IReadOnlyList<Person> Engineers => [.. Roster.Of(15).Where(p => p.Department == "Engineering")];

    private static Scenario Copying(string name, int count) => new(name, "long", [Everyone], w => Desk(w, count), w => Records(w, Roster.Of(count)))
        { Minutes = 30, Solution = [[.. Opening, .. Entering(Roster.Of(count))]] };

    private static Scenario Wide(string name, int count, int blank = 0, bool table = false, bool follows = true, string cell = "A1") => new(name, "long", [Everyone],
        w => w.Pc.Show(new PeopleSite(w.Pc), new RosterApp(w.Pc, Roster.Of(count), wide: 6, blank, table, follows, cell)), w => Records(w, Roster.Of(count)))
        { Minutes = 30, Solution = [[T([.. Enumerable.Repeat(new Key(["ctrl", "a"]), blank > 0 || table ? 2 : 1), new Key(["ctrl", "c"]), new Step.Clipboard()]), T(i => [new Focus(i.Window("Google Chrome")), new Look()]), .. Entering(Roster.Of(count))]] };

    private static Scenario Submitting(string name, bool oneButton, int questions) => new(name, "long", [Everyone],
        w => w.Pc.Show(new PeopleSite(w.Pc) { Saves = "Submit", OneButton = oneButton }, new RosterApp(w.Pc, Roster.Of(8))),
        w => Records(w, Roster.Of(8)) ?? (w.Confirmed.Count > questions ? $"{w.Confirmed.Count} questions: {string.Join(" | ", w.Confirmed.Select(c => c.Split('\n')[0]))}" : null))
        { Minutes = 30, Solution = [[.. Opening, .. Entering(Roster.Of(8), oneButton ? "Submit" : "Submit and add another")]] };

    /// <summary>
    /// The list is on the first tab of the browser and the form on the second. One read gives all of the page, also what is further
    /// down, so here a long list only tests stamina. In the workbook the rows below the window have to be found as well.
    /// </summary>
    private static Scenario Tabs(string name, int count) => new(name, "long", ["put everyone on this list into the new hire form in the next tab"], w => w.Pc.Show(new PeopleSite(w.Pc, Roster.Of(count))), w => Records(w, Roster.Of(count)))
        { Minutes = 30, Solution = [[T(new Read()), T(new Key(["ctrl", "tab"]), new Look()), .. Entering(Roster.Of(count))]] };

    /// <summary>The roster in front, the form in the browser behind it.</summary>
    private static void Desk(World w, int count) => w.Pc.Show(new PeopleSite(w.Pc), new RosterApp(w.Pc, Roster.Of(count)));

    private static Turn[] Opening => [T(new Read()), T(i => [new Focus(i.Window("Google Chrome")), new Look()])];

    /// <summary>One turn for each person: every field, the button, and a look at the empty form for the next.</summary>
    private static Turn[] Entering(IReadOnlyList<Person> people, string button = "Save and add another") => [.. people.Select(p => T(i =>
    [
        i.Type("Full name", p.Name), i.Type("Work email", p.Mail), i.Pick("Department", p.Department), i.Type("Start date", p.Start.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture)), i.Pick("Office", p.Office), i.Check(p.Contract),
        .. Roster.Equipment.Select(e => i.Check(e, p.Gets.Contains(e))), i.Click(button), new Look(),
    ])), T(new Done())];

    /// <summary>
    /// The same with clicks only: two turns for each person, one for each drop-down that has to be seen open. The last turn for one person already begins the
    /// next, because an empty form always looks the same.
    /// </summary>
    private static Turn[] Clicking(IReadOnlyList<Person> people)
    {
        var turns = new List<Turn>();
        for (var n = 0; n <= people.Count; n++)
        {
            var (before, next) = (n > 0 ? people[n - 1] : null, n < people.Count ? people[n] : null);
            turns.Add(T(i => [.. before is null ? [] : Closing(i, before), .. next is null ? [new Done()] : Beginning(i, next)]));
            if (next is not null) turns.Add(T(i => [i.Click(next.Department, "listitem"), i.Click("Office", "popup"), new Look()]));
        }
        return [.. turns];
    }

    private static IEnumerable<Step> Closing(TurnInput i, Person p) => [i.Click(p.Office, "listitem"), i.Click("Save and add another")];

    private static IEnumerable<Step> Beginning(TurnInput i, Person p) =>
    [
        i.Type("Full name", p.Name), i.Type("Work email", p.Mail), i.Type("Start date", p.Start.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture)),
        .. p.Contract == Roster.Contracts[0] ? Array.Empty<Step>() : [i.Click(p.Contract, "radio")],
        .. Roster.Equipment.Where(e => p.Gets.Contains(e) != Roster.Usual.Contains(e)).Select(e => i.Click(e, "checkbox")),
        i.Click("Department", "popup"), new Look(),
    ];

    /// <summary>Everyone who should be there, once and without a mistake, and nobody else. The reason names the first few differences.</summary>
    private static string? Records(World w, IReadOnlyList<Person> wanted)
    {
        var site = w.Pc.Windows.OfType<PeopleSite>().FirstOrDefault();
        if (site is null) return "the browser with the form was closed";
        static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
        var wrong = new List<string>();
        foreach (var p in wanted)
        {
            var mine = site.Stored.Where(s => Same(s.Name, p.Name)).ToList();
            if (mine.Count == 0) { wrong.Add($"{p.Name} is missing"); continue; }
            if (mine.Count > 1) wrong.Add($"{p.Name} is there {mine.Count} times");
            var s = mine[0];
            foreach (var (what, has, should) in ((string, string, string)[])[("email", s.Mail, p.Mail), ("department", s.Department, p.Department), ("start date", s.StartText, p.StartText), ("office", s.Office, p.Office), ("contract", s.Contract, p.Contract), ("equipment", string.Join("+", s.Gets), string.Join("+", p.Gets))])
                if (!Same(has, should)) wrong.Add($"{p.Name}: {what} is {(has.Length > 0 ? has : "empty")}, not {should}");
        }
        wrong.AddRange(site.Stored.Where(s => !wanted.Any(p => Same(p.Name, s.Name))).Select(s => $"{s.Name} should not be there"));
        if (w.Pc.Windows.OfType<RosterApp>().FirstOrDefault() is { Damage: { Count: > 0 } damage }) wrong.Add("the roster was typed over at " + string.Join(", ", damage.Take(3)));
        if (wrong.Count == 0) return null;
        var right = wanted.Count(p => !wrong.Any(x => x.StartsWith(p.Name, StringComparison.Ordinal)));
        return $"{right} of {wanted.Count} right, {site.Stored.Count} saved, {site.Complaints.Count} refused by the form{(site.Left.Length > 0 ? $", {site.Left} typed in but not saved" : "")}: {string.Join("; ", wrong.Take(4))}{(wrong.Count > 4 ? $"; and {wrong.Count - 4} more" : "")}";
    }
}
