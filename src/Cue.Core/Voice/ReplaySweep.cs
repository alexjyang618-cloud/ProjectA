using System.Globalization;
using System.Text;

namespace Cue.Core.Voice;

/// <summary>The same takes with several settings of the listener: a line of numbers for each setting, then for each take what every setting made of it.</summary>
public static class ReplaySweep
{
    private static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    /// <summary>A to Z, then AA: the settings are named in front of the words, so the names have to be short.</summary>
    internal static string Name(int i) => i < 26 ? ((char)('A' + i)).ToString() : Name(i / 26 - 1) + (char)('A' + i % 26);

    /// <param name="all">For each setting, all takes in the same order. The first setting is that of live Cue.</param>
    public static string Settings(string decoding, IReadOnlyList<Cutting> cuttings, IReadOnlyList<IReadOnlyList<Replayed>> all)
    {
        var s = new StringBuilder($"Decoding: {decoding}.\n"
            + "Run-on: how long a take goes on at most when the key came up in the middle of a word, and pause: the dip that ends it. 280 is without it. Front and behind: silence around each clip. All in ms.\n"
            + "\"as live\": takes with the same words as setting A. \"as then\": with the words that Cue wrote down when it recorded them. \"wrong\": words that differ from the .txt beside a take.\n"
            + "\"after key\": how much sound was taken after the end, in ms, in the middle and at most.\n");
        s.Append(F($"\n{"",-4}{"run-on",7}{"pause",7}{"front",7}{"behind",7}{"as live",10}{"as then",10}{"wrong",12}{"after key",14}{"last ms",9}\n"));
        for (var i = 0; i < cuttings.Count; i++)
        {
            var played = all[i].Where(r => r.Take.Trouble is null).ToList();
            var same = all[i].Zip(all[0]).Count(p => p.First.Take.Trouble is null && ReplayTable.WrongWords(p.Second.Heard, p.First.Heard) == 0);
            var known = played.Where(r => ReplayTable.Compare(r) != "").ToList();
            var then = known.Count == 0 ? "" : F($"{known.Count(r => ReplayTable.Compare(r) != "different")} of {known.Count}");
            var said = played.Where(r => r.Take.Said is not null).ToList();
            var wrong = said.Count == 0 ? "" : F($"{said.Sum(r => ReplayTable.WrongWords(r.Take.Said!, r.Heard))} of {said.Sum(r => ReplayTable.CountWords(r.Take.Said!))}");
            var after = played.Select(r => Ms(r.After)).Order().ToList();
            var tail = after.Count == 0 ? "" : F($"{after[after.Count / 2]} / {after[^1]}");
            var last = played.Count == 0 ? 0 : played.Select(r => r.LastMs).Order().ElementAt(played.Count / 2);
            var c = cuttings[i];
            s.Append(F($"{Name(i),-4}{c.RunOnMs,7}{c.PauseMs,7}{c.FrontMs,7}{c.BehindMs,7}{same,7}{$" of {played.Count}",-6}{then,7}{wrong,12}{tail,14}{last,9:0}{(i == 0 ? "  live" : "")}\n"));
        }
        return s.ToString();
    }

    /// <summary>The words of one take, with the settings that gave them.</summary>
    /// <param name="one">What each setting made of it.</param>
    public static string Words(IReadOnlyList<Replayed> one)
    {
        var take = one[0].Take;
        if (take.Trouble is { } why) return $"\n{take.Name}: {why}\n";
        var s = new StringBuilder($"\n{take.Name}\n");
        if (take.Said is { } said) s.Append("    said   ").Append(said).Append('\n');
        if (take.About is { End: not TakeEnd.Cancelled } then) s.Append("    then   ").Append(Shown(then.Heard)).Append('\n');
        if (one[0].Whole is { } whole) s.Append("    whole  ").Append(Shown(whole)).Append('\n');
        foreach (var same in one.Index().GroupBy(p => p.Item.Heard)) s.Append("    ").Append(string.Join(' ', same.Select(p => Name(p.Index)))).Append("  ").Append(Shown(same.Key)).Append('\n');
        return s.ToString();
    }

    private static string Shown(string s) => s.Length == 0 ? "(nothing)" : s;
    private static int Ms(int samples) => (int)(samples * 1000L / Sound.Rate);
}
