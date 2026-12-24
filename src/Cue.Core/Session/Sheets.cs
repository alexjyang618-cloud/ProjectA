using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>
/// Compares what was copied from a spreadsheet with what its window showed. Ctrl+A takes the block of cells around the chosen one, and an
/// empty row ends that block: half a list looks like a whole one, and every count after it is true. So the rows that were on screen are
/// remembered by their numbers, and those that are in no copy are named.
/// </summary>
internal sealed partial class Sheets
{
    /// <summary>Rows of the largest sheet there is: a read says in percent of them how far it is scrolled.</summary>
    private const double AllRows = 1_048_576;
    private const int MostRows = 2_000;

    private sealed class Seen
    {
        /// <summary>The filled cells that were on screen, by row and column.</summary>
        public readonly SortedDictionary<int, SortedDictionary<int, string>> Rows = [];
        public readonly List<Table> Copies = [];
        /// <summary>What Cue itself typed into this sheet. Such a row is new, and not one that was left out.</summary>
        public readonly HashSet<string> Typed = [];
        /// <summary>The most rows on one screen, and the first and the last row that a screen reached, empty ones too.</summary>
        public int Tall, Top = int.MaxValue, Bottom;
        /// <summary>A screen that showed the end: the last two rows on it were empty, so far below the last filled one.</summary>
        public int Ended;
    }

    private readonly Dictionary<(long, string), Seen> sheets = [];

    public Sheets() { }
    public Sheets(Sheets before) { foreach (var (key, seen) in before.sheets) sheets[key] = seen; }

    /// <summary>A sheet of a workbook: its window, and the tab that is chosen at its lower edge.</summary>
    private static (long, string) Key(ScreenState s) => (s.Handle, s.Title.TrimStart('*') + "\n" + (s.Controls.Where(c => c is { Role: "tab", On: true }).MaxBy(c => c.Box.Y)?.Label ?? ""));

    private static List<(int Row, int Column, string Value)> Cells(ScreenState s) =>
        [.. s.Controls.Where(c => c.Role is "row" or "field" && c.Value is { Length: > 0 }).Select(c => (Name: Address().Match(c.Label), c.Value)).Where(c => c.Name.Success)
            .Select(c => (int.Parse(c.Name.Groups[2].Value, CultureInfo.InvariantCulture), c.Name.Groups[1].Value.Aggregate(0, (n, x) => n * 26 + (x - 'A' + 1)), c.Value!))];

    /// <summary>This was on screen.</summary>
    public void Saw(ScreenState s)
    {
        if (s.Url is { Length: > 0 }) return;
        var cells = Cells(s);
        var key = Key(s);
        if (!sheets.TryGetValue(key, out var seen))
        {
            if (cells.Count < 4) return;
            if (sheets.Count == 20) sheets.Clear();
            sheets[key] = seen = new();
        }
        var rows = cells.Select(c => c.Row).Distinct().Order().ToList();
        if (rows.Count > 0)
        {
            // What stood there before is gone, also when the cell is empty now. Columns that were out of sight stay.
            var (left, right) = (cells.Min(c => c.Column), cells.Max(c => c.Column));
            foreach (var row in rows)
            {
                if (!seen.Rows.TryGetValue(row, out var line)) { if (seen.Rows.Count >= MostRows) continue; seen.Rows[row] = line = []; }
                foreach (var gone in line.Keys.Where(c => c >= left && c <= right).ToList()) line.Remove(gone);
            }
            foreach (var (row, column, value) in cells) if (seen.Rows.TryGetValue(row, out var line)) line[column] = value;
            seen.Tall = Math.Max(seen.Tall, rows.Count);
            seen.Bottom = Math.Max(seen.Bottom, rows[^1]);
            if (s.MoreBelow == false) seen.Ended = Math.Max(seen.Ended, rows[^1]);
        }
        var moving = Moving(rows);
        if (moving.Count > 0) seen.Top = Math.Min(seen.Top, moving[0]);
        if (s.ScrolledTo is not { } at) return;
        // Where a sheet is scrolled to tells which rows are on screen although nothing stands in them. The rest of a crowded screen has a place of its own, which is no row.
        var above = (int)Math.Round(at / 100 * AllRows);
        if (moving.Count > 3 && moving[0] <= above) return;
        seen.Top = Math.Min(seen.Top, above + 1);
        seen.Bottom = Math.Max(seen.Bottom, above + seen.Tall);
    }

    /// <summary>Without the headings that are frozen at the top.</summary>
    private static List<int> Moving(List<int> rows)
    {
        if (rows.Count == 0 || rows[0] != 1) return rows;
        for (var i = 1; i < rows.Count; i++) if (rows[i] > rows[i - 1] + 2) return [.. rows.Skip(i)];
        return rows;
    }

    /// <summary>Cue typed this while that window was in front.</summary>
    public void Typed(ScreenState on, string text)
    {
        if (!sheets.TryGetValue(Key(on), out var seen) || seen.Typed.Count > 20_000) return;
        foreach (var cell in text.Split('\t', '\n', '\r').Where(Wordy)) seen.Typed.Add(Short(Fold(cell)));
    }

    /// <summary>This was copied while that window was in front. False: it is no spreadsheet, or none whose cells are known.</summary>
    public bool Copied(ScreenState from, string table)
    {
        if (!sheets.TryGetValue(Key(from), out var seen)) return false;
        if (seen.Copies.Count == 12) seen.Copies.RemoveAt(0);
        seen.Copies.Add(new(table));
        return true;
    }

    /// <summary>One page further has to be seen to know whether the list goes on beyond what was copied: 1 below, -1 above, 0 when it is known, or cannot be.</summary>
    public int Unsure(ScreenState on)
    {
        if (!sheets.TryGetValue(Key(on), out var seen) || seen.Copies.Count == 0 || seen.Copies[^1].Gaps || Place(seen) is not var (first, last)) return 0;
        // One empty row is the usual gap, so the second one after the block has to be seen.
        if (seen.Bottom < last + 2 && seen.Ended < last) return 1;
        return first > 2 && seen.Top > first - 2 ? -1 : 0;
    }

    /// <summary>What Claude has to know about the copy, beside a screen of that sheet. Null: nothing was copied there. Empty: all that was on screen is in it.</summary>
    public string? Note(ScreenState on)
    {
        if (!sheets.TryGetValue(Key(on), out var seen) || seen.Copies.Count == 0) return null;
        var missing = Missing(seen);
        if (missing.Count == 0) return "";
        const string then = ", then key ctrl+c and clipboard)";
        if (Place(seen) is var (first, _) && missing.Contains(first - 1))
        {
            var others = missing.Count > 1;
            var names = string.Join(" | ", seen.Rows[first - 1].Values.Select(v => Language.Clean.Line(v, 40)).Where(v => v.Length > 0).Take(20));
            return $"(the copy has no header row: the columns are, as far as the screen shows, {names}. key ctrl+a once more takes the headers too{(others ? $", and once again the whole sheet, because it also shows rows that are not in the copy, such as row {missing.First(r => r != first - 1)}" : "")}{then}";
        }
        return $"(the sheet shows rows that are not in what was copied, such as row {missing[0]}: an empty row ends the block. key ctrl+a once more takes the whole sheet{then}";
    }

    /// <summary>For the owner, when the job is over: rows were seen that no copy brought and that were not entered either.</summary>
    /// <param name="entered">What went into the form, in any words.</param>
    public string Doubt(IEnumerable<string> entered)
    {
        var all = "";
        foreach (var seen in sheets.Values.Where(s => s.Copies.Count > 0))
        {
            var missing = Missing(seen);
            var place = Place(seen);
            // The headings are no item of the list.
            if (place is var (first, _)) missing.Remove(first - 1);
            if (missing.Count == 0) continue;
            if (all.Length == 0) all = " " + string.Join(' ', entered.Select(Fold)) + " ";
            missing.RemoveAll(r => Telling(seen.Rows[r], null) is [var name, ..] && all.Contains(name, StringComparison.Ordinal));
            if (missing.Count == 0) continue;
            var side = place is var (from, to) ? missing[0] > to + 1 ? " below a blank row" : missing[^1] < from - 1 ? " above a blank row" : "" : "";
            return $"The sheet showed more rows{side} that I did not copy.";
        }
        return "";
    }

    /// <summary>Rows with two cells or more: a title over the list, or a word beside it, is no part of a table.</summary>
    private static List<int> Missing(Seen seen)
    {
        var place = Place(seen);
        var copies = seen.Copies.Select(c => (Table: c, Columns: Columns(seen, c))).ToList();
        return [.. seen.Rows.Where(r => r.Value.Count > 1 && !(place is var (first, last) && r.Key >= first && r.Key <= last) && Out(r.Value)).Select(r => r.Key)];

        bool Out(SortedDictionary<int, string> row)
        {
            var all = Telling(row, null);
            if (all.Count == 0 || 2 * all.Count(w => seen.Typed.Contains(Short(w))) >= all.Count) return false;
            // Without a word in the columns that were copied nobody can say whether it is in there.
            return copies.All(c => Telling(row, c.Columns) is { Count: > 0 } words && c.Table.Like(words).Count == 0);
        }
    }

    /// <summary>
    /// The columns that are in a copy: two of their cells are, or all. When only the names were copied, a row is not missing because its mail
    /// address is. Null: none of them, so it was something else that was copied, and every column counts.
    /// </summary>
    private static HashSet<int>? Columns(Seen seen, Table copy)
    {
        HashSet<int> found = [.. seen.Rows.Values.SelectMany(r => r).Where(c => Wordy(c.Value)).GroupBy(c => c.Key, c => Fold(c.Value)).Where(g => g.Distinct().ToList() is var words && words.Count(copy.Has) >= Math.Min(2, words.Count)).Select(g => g.Key)];
        return found.Count > 0 ? found : null;
    }

    /// <summary>The rows of the sheet that the last copy came from, by the rows that stand in both. Null: none is known for certain.</summary>
    private static (int First, int Last)? Place(Seen seen)
    {
        if (seen.Copies.LastOrDefault() is not { } copy) return null;
        var columns = Columns(seen, copy);
        List<int> starts = [];
        foreach (var (row, cells) in seen.Rows) if (Telling(cells, columns) is { Count: > 0 } words && copy.Like(words) is [var one]) starts.Add(row - one);
        // Two rows that agree. With a filter on, or with rows that look alike, they do not.
        return starts.GroupBy(s => s).MaxBy(g => g.Count()) is { } most && most.Count() >= Math.Min(2, copy.Rows) && most.Count() * 2 > starts.Count && most.Key > 0 ? (most.Key, most.Key + copy.Rows - 1) : null;
    }

    /// <summary>Numbers and dates say nothing, because a cell can show them in another way than it gives them away.</summary>
    private static List<string> Telling(SortedDictionary<int, string> row, HashSet<int>? columns) =>
        [.. row.Where(c => columns?.Contains(c.Key) != false && Wordy(c.Value)).Select(c => Fold(c.Value)).Distinct()];

    /// <summary>One table that was copied: how many rows it has, and in which of them each cell stands.</summary>
    private sealed class Table
    {
        private readonly Dictionary<string, List<int>> at = [];
        public int Rows { get; }
        /// <summary>An empty row can only be in it when the whole sheet was taken.</summary>
        public bool Gaps { get; }

        public Table(string text)
        {
            var rows = Parse(text);
            while (rows.Count > 0 && rows[^1].All(c => c.Length == 0)) rows.RemoveAt(rows.Count - 1);
            (Rows, Gaps) = (rows.Count, rows.Any(r => r.All(c => c.Length == 0)));
            for (var i = 0; i < rows.Count; i++)
                foreach (var cell in rows[i].Where(c => c.Length > 0).Select(Fold).Distinct())
                    // A read gives the first eighty characters of a cell.
                    foreach (var key in cell.Length > Long ? [cell, cell[..Long]] : new[] { cell }) (at.TryGetValue(key, out var all) ? all : at[key] = []).Add(i);
        }

        public bool Has(string word) => at.ContainsKey(Short(word));

        /// <summary>The rows in which at least half of these words stand together.</summary>
        public List<int> Like(List<string> words) =>
            [.. words.SelectMany(w => at.GetValueOrDefault(Short(w)) ?? []).GroupBy(r => r).Where(g => 2 * g.Count() >= words.Count).Select(g => g.Key)];
    }

    private const int Long = 60;
    private static string Short(string cell) => cell.Length > Long ? cell[..Long] : cell;

    private static bool Wordy(string cell) => cell.Length > 2 && cell[0] != '=' && cell.Count(char.IsLetter) >= 3;
    private static string Fold(string s) => string.Join(' ', s.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimEnd('…').TrimEnd();

    /// <summary>Rows and cells as a sheet gives them to other programs: tabs between cells, and a cell with a line break in quotes.</summary>
    internal static List<string[]> Parse(string table)
    {
        List<string[]> rows = [];
        List<string> row = [];
        var cell = new StringBuilder();
        for (var i = 0; i < table.Length; i++)
        {
            // Only a cell that needs them has quotes, and then the closing one stands before a tab or a line break.
            if (cell.Length == 0 && table[i] == '"' && End(table, i + 1) is var end and > 0) { cell.Append(table[(i + 1)..end].Replace("\"\"", "\"")); i = end; continue; }
            if (table[i] == '\t') { row.Add(cell.ToString().Trim()); cell.Clear(); }
            else if (table[i] == '\n') { row.Add(cell.ToString().Trim()); cell.Clear(); rows.Add([.. row]); row.Clear(); }
            else if (table[i] != '\r') cell.Append(table[i]);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString().Trim()); rows.Add([.. row]); }
        return rows;

        static int End(string s, int from)
        {
            for (var i = from; i < s.Length && i - from < 32_768; i++)
            {
                if (s[i] != '"') continue;
                if (i + 1 < s.Length && s[i + 1] == '"') { i++; continue; }
                return i + 1 == s.Length || s[i + 1] is '\t' or '\n' or '\r' ? i : -1;
            }
            return -1;
        }
    }

    [GeneratedRegex(@"^([A-Z]{1,3})([1-9]\d{0,6})$")] private static partial Regex Address();
}
