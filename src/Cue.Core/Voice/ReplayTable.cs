using System.Globalization;
using System.Text;

namespace Cue.Core.Voice;

/// <summary>What the replay was asked for: --replay PATH [--out FILE] [--whole] [--threads N] [--models DIR]
/// [--run-on MS,MS] [--pause MS,MS] [--front MS,MS] [--behind MS,MS] [--beam] [--hotwords "Dia/Outlook" [--hot-score N]].</summary>
public sealed record ReplayOptions(string Path, string? Out = null, bool Whole = false, int? Threads = null, string? Models = null)
{
    /// <summary>With a made voice it put more names right than 1.5 and invented none. At 4, or at 3 with a dozen names, the search wrote names over and over.</summary>
    public const float UsualScore = 2f;

    /// <summary>Beam search instead of the greedy one that Cue uses live. Hotwords need it.</summary>
    public bool Beam { get; init; }
    /// <summary>Names with "/" between them, as the recogniser wants them.</summary>
    public string? Hotwords { get; init; }
    public float HotScore { get; init; } = UsualScore;

    private static readonly IReadOnlyList<Cutting> Usual = [Cutting.Live];
    /// <summary>What to play every take with. The first is always what live Cue has.</summary>
    public IReadOnlyList<Cutting> Cuttings { get; init; } = Usual;
    /// <summary>More than this would be hours, and columns nobody reads.</summary>
    public const int MostCuttings = 60;

    /// <summary>How the sound is made into words, for the head of the table.</summary>
    public string Decoding => Hotwords is not null ? string.Create(CultureInfo.InvariantCulture, $"beam search with hotwords, score {HotScore}: {Hotwords}")
        : Beam ? "beam search without hotwords" : "greedy search, as live";

    public const string Usage = "Say what to play: a folder with .wav files or one of them. Options: --whole, --threads N (1 to 64), --out FILE, --models DIR, --beam, --hotwords \"Dia/Outlook\", --hot-score N (above 0, up to 20), and to compare settings --run-on MS,MS (0 to 3000), --pause MS,MS (100 to 200), --front MS,MS and --behind MS,MS (0 to 2000), such as --run-on 280,700,1100 --front 500,1000.";

    /// <summary>Null when the words make no sense.</summary>
    public static ReplayOptions? Parse(IReadOnlyList<string> args)
    {
        var o = new ReplayOptions("");
        var scored = false;
        int[]? runOn = null, pause = null, front = null, behind = null;
        for (var i = 0; i < args.Count; i++)
        {
            var next = i + 1 < args.Count ? args[i + 1] : null;
            switch (args[i])
            {
                case "--whole": o = o with { Whole = true }; continue;
                case "--beam": o = o with { Beam = true }; continue;
                case "--hotwords" when Names(next) is { } names: o = o with { Beam = true, Hotwords = names }; break;
                case "--hot-score" when float.TryParse(next, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var score) && score is > 0 and <= 20: (o, scored) = (o with { HotScore = score }, true); break;
                case "--run-on" when Times(next, 3000) is { } times: runOn = times; break;
                case "--pause" when Times(next, 200) is { } times && times.All(t => t >= 100): pause = times; break;
                case "--front" when Times(next, 2000) is { } times: front = times; break;
                case "--behind" when Times(next, 2000) is { } times: behind = times; break;
                case "--out" when next is not null: o = o with { Out = next }; break;
                case "--models" when next is not null: o = o with { Models = next }; break;
                case "--threads" when int.TryParse(next, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 64: o = o with { Threads = n }; break;
                case var a when a.StartsWith("--", StringComparison.Ordinal) || o.Path.Length > 0: return null;
                case var a: o = o with { Path = a }; continue;
            }
            i++;
        }
        if (runOn is not null || pause is not null || front is not null || behind is not null)
        {
            var live = Cutting.Live;
            var all = from r in runOn ?? [live.RunOnMs] from p in pause ?? [live.PauseMs] from f in front ?? [live.FrontMs] from b in behind ?? [live.BehindMs] select new Cutting(r, p, f, b);
            o = o with { Cuttings = [.. all.Prepend(live).Distinct()] };
            if (o.Cuttings.Count > MostCuttings) return null;
        }
        return o.Path.Length > 0 && (!scored || o.Hotwords is not null) ? o : null;
    }

    /// <summary>"280,700", or null when it is something else.</summary>
    private static int[]? Times(string? s, int most)
    {
        var all = (s ?? "").Split(',', StringSplitOptions.TrimEntries).Select(t => int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n <= most ? n : -1).ToArray();
        return all.Contains(-1) ? null : all;
    }

    /// <summary>Null without a name, and with a sign that the recogniser takes for a score or a note of its own.</summary>
    private static string? Names(string? s) =>
        s is null || s.IndexOfAny([':', '#', '@']) >= 0 || s.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) is not { Length: > 0 } names ? null : string.Join('/', names);
}

/// <summary>The results as text: a line of numbers for each take, and the words under it, because those can be long.</summary>
public static class ReplayTable
{
    private static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    public static string Head(bool whole, string decoding) =>
        $"Decoding: {decoding}.\n"
        + "Times in the sound are seconds. \"last ms\": the decode the final words came from. "
        + (whole ? "\"whole ms\": all of the sound at once, with a second of silence before and after it. \"ms/s\": whole ms for each second of that.\n"
                 : "\"ms/s\": last ms for each second of sound in that decode.\n")
        + F($"\n{"take",-28}{"length",8}{"voice",16}  {"end",-18}{"last ms",8}{(whole ? "whole ms" : ""),10}{"ms/s",7}  result\n");

    public static string Row(Replayed r)
    {
        if (r.Take.Trouble is { } why) return F($"{r.Take.Name,-28}{why}\n");
        var voice = r is { First: { } a, Last: { } b } ? F($"{S(a):0.00}-{S(b):0.00}") : "none";
        var end = F($"{Name(r.End)} {S(r.EndAt):0.00}{(r.Short ? "+" : "")}");
        var s = new StringBuilder(F($"{r.Take.Name,-28}{S(r.Take.Sound.Length),8:0.00}{voice,16}  {end,-18}{r.LastMs,8:0}{(r.Whole is null ? "" : F($"{r.WholeMs:0}")),10}{PerSecond(r),7:0}  {Compare(r)}\n"));
        if (r.Take.About is { } t)
        {
            s.Append("    then   ").Append(Words(t.Heard)).Append('\n');
            if (t.End != r.End) s.Append(F($"           (ended then by: {Name(t.End)})\n"));
        }
        s.Append("    now    ").Append(Words(r.Heard)).Append('\n');
        if (r.Whole is not null) s.Append("    whole  ").Append(Words(r.Whole)).Append('\n');
        return s.ToString();
    }

    public static string Foot(IReadOnlyList<Replayed> all)
    {
        var played = all.Where(r => r.Take.Trouble is null).ToList();
        var s = new StringBuilder("\n");
        var known = played.Where(r => Compare(r) != "").ToList();
        if (known.Count > 0) s.Append(F($"{known.Count(r => Compare(r) == "same")} of {known.Count} the same, {known.Count(r => Compare(r) == "same words")} with the same words in other signs, {known.Count(r => Compare(r) == "different")} different.\n"));
        if (played.Any(r => r.Short)) s.Append("+ after an end: the recording was over before the listener was, so silence was added.\n");
        var speeds = played.Select(PerSecond).Where(v => v > 0).Order().ToList();
        if (speeds.Count > 0) s.Append(F($"ms per second of sound: {Middle(speeds):0} in the middle, {speeds[^1]:0} at worst, over {speeds.Count} takes.\n"));
        return s.ToString();
    }

    /// <summary>"same", "same words" when only capitals or signs differ, "different", or "" with nothing to compare with: a cancelled take never got its words.</summary>
    public static string Compare(Replayed r)
    {
        if (r.Take.About is not { End: not TakeEnd.Cancelled } then) return "";
        if (then.Heard == r.Heard) return "same";
        return Bare(then.Heard) == Bare(r.Heard) ? "same words" : "different";
    }

    /// <summary>0 when nothing was decoded.</summary>
    public static double PerSecond(Replayed r) => r.Whole is not null ? r.WholeMs / r.WholeSeconds : r.LastSeconds > 0 ? r.LastMs / r.LastSeconds : 0;

    private static double Middle(List<double> sorted) => (sorted[(sorted.Count - 1) / 2] + sorted[sorted.Count / 2]) / 2;
    private static double S(int samples) => (double)samples / Sound.Rate;
    private static string Words(string s) => s.Length == 0 ? "(nothing)" : s;
    /// <summary>In how many words two texts differ: words that are missing, too many or others. Capitals and signs do not count.</summary>
    public static int WrongWords(string said, string heard)
    {
        var (a, b) = (Bare(said).Split(' ', StringSplitOptions.RemoveEmptyEntries), Bare(heard).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var corner = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
                (corner, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1)));
        }
        return row[^1];
    }

    internal static int CountWords(string s) => Bare(s).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    private static string Bare(string s) => string.Join(' ', new string([.. s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c == '\'' ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    private static string Name(TakeEnd e) => e switch { TakeEnd.NoSpeech => "nobody", TakeEnd.TooLong => "too long", _ => e.ToString().ToLowerInvariant() };
}
