using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cue.Core.Claude;

/// <summary>One model on one tier on one day. Dollars are API prices: a plan is not billed them, but its limits shrink in proportion.</summary>
public sealed record UsageLine
{
    public string Model { get; init; } = "";
    public Tier Tier { get; init; }
    public int Requests { get; init; }
    public int Turns { get; init; }
    public long Input { get; init; }
    public long CacheRead { get; init; }
    public long CacheWrite { get; init; }
    public long Output { get; init; }
    public double Dollars { get; init; }
    /// <summary>The middle time from asking to Claude's first word, in milliseconds.</summary>
    public double FirstTextMs { get; init; }
    [JsonIgnore] public long Tokens => Input + CacheRead + CacheWrite + Output;
}

public sealed record UsageDay(DateOnly Day, IReadOnlyList<UsageLine> Lines)
{
    [JsonIgnore] public double Dollars => Lines.Sum(l => l.Dollars);
    [JsonIgnore] public int Requests => Lines.Sum(l => l.Requests);
    [JsonIgnore] public int Turns => Lines.Sum(l => l.Turns);
}

/// <summary>How much of the plan's own allowance is gone, as Claude reports it. Used runs from 0 to 1.</summary>
public sealed record PlanWindow(string Kind, double Used, DateTimeOffset? Resets)
{
    public string Name => Kind switch { "five_hour" => "5 hours", "seven_day" => "Week", _ when Kind.StartsWith("seven_day_") => "Week, " + Kind[10..], _ => Kind.Replace('_', ' ') };

    internal static IReadOnlyList<PlanWindow> Read(JsonElement info) =>
        [.. info.Obj("unifiedWindows").Fields().Where(w => w.Value.Num("utilization") is not null).Select(w => new PlanWindow(w.Name, w.Value.Num("utilization") ?? 0, w.Value.Time("resetsAt")))];
}

/// <summary>
/// What Cue used, per day, model and tier, for 60 days: usage.json in the local data folder. Counts and times only, never words.
/// Safe from any thread; the file is written a moment after a change and on Flush().
/// </summary>
public sealed class UsageLedger
{
    private const int DaysKept = 60, TimesKept = 200;
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter() } };

    private readonly Lock gate = new(), writing = new();
    private readonly IClock clock;
    private readonly string path;
    private readonly SortedDictionary<DateOnly, List<UsageLine>> days = [];
    /// <summary>Today's first-text times; older days keep only their middle.</summary>
    private readonly Dictionary<(string, Tier), Queue<double>> times = [];
    private readonly Dictionary<Tier, DateTimeOffset> limits = [];
    private IReadOnlyList<PlanWindow> plan = [];
    private DateOnly timesDay;
    private bool dirty, saving, extra;

    public UsageLedger(DataFolders folders, IClock clock)
    {
        this.clock = clock;
        path = Path.Combine(folders.Local, "usage.json");
        Load();
    }

    /// <summary>On a background thread, after a turn was added or the plan's numbers changed.</summary>
    public event Action? Changed;

    public void Add(Tier tier, TurnUsage usage, bool newRequest)
    {
        lock (gate)
        {
            var day = DateOnly.FromDateTime(clock.Now);
            if (!days.TryGetValue(day, out var lines)) days[day] = lines = [];
            if (timesDay != day) { times.Clear(); timesDay = day; }
            var i = lines.FindIndex(l => l.Model == usage.Model && l.Tier == tier);
            var was = i < 0 ? new UsageLine { Model = usage.Model, Tier = tier } : lines[i];
            var line = was with
            {
                Requests = was.Requests + (newRequest ? 1 : 0), Turns = was.Turns + 1,
                Input = was.Input + usage.Input, CacheRead = was.CacheRead + usage.CacheRead, CacheWrite = was.CacheWrite + usage.CacheWrite, Output = was.Output + usage.Output,
                Dollars = was.Dollars + Math.Max(0, usage.ApiDollars), FirstTextMs = Middle(tier, usage, was.FirstTextMs),
            };
            if (i < 0) lines.Add(line); else lines[i] = line;
            while (days.Count > 0 && days.Keys.First() <= day.AddDays(-DaysKept)) days.Remove(days.Keys.First());
        }
        Touch();
    }

    private double Middle(Tier tier, TurnUsage usage, double was)
    {
        // Stopped before the first word: nothing to measure.
        if (usage.FirstTextMs <= 0) return was;
        if (!times.TryGetValue((usage.Model, tier), out var list))
        {
            times[(usage.Model, tier)] = list = new();
            // After a restart the middle so far stands in for the times it came from.
            if (was > 0) list.Enqueue(was);
        }
        list.Enqueue(usage.FirstTextMs);
        while (list.Count > TimesKept) list.Dequeue();
        var sorted = list.Order().ToArray();
        return Math.Round(sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2);
    }

    // ---- Reading, for the settings page and the tier policy ----

    public UsageDay Today { get { lock (gate) return Copy(DateOnly.FromDateTime(clock.Now)); } }

    /// <summary>The newest day first; days without any use are left out.</summary>
    public IReadOnlyList<UsageDay> Days(int last = DaysKept)
    {
        lock (gate)
        {
            var from = DateOnly.FromDateTime(clock.Now).AddDays(1 - last);
            return [.. days.Keys.Where(d => d >= from).Reverse().Select(Copy)];
        }
    }

    /// <summary>Requests and API-price dollars over the last days, today included.</summary>
    public (int Requests, double Dollars) Total(int last)
    {
        var some = Days(last);
        return (some.Sum(d => d.Requests), some.Sum(d => d.Dollars));
    }

    /// <summary>One sentence: "Today: 14 requests, 0.9 s to the first word, about $0.04 at API prices. Your plan is not billed this."</summary>
    public string Summary()
    {
        var day = Today;
        if (day.Requests == 0) return "Nothing used today.";
        var timed = day.Lines.Where(l => l.FirstTextMs > 0).ToList();
        var first = timed.Count == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $" {timed.Sum(l => l.FirstTextMs * l.Turns) / timed.Sum(l => l.Turns) / 1000:0.0} s to the first word,");
        var money = day.Dollars < 0.01 ? "less than $0.01" : string.Create(CultureInfo.InvariantCulture, $"about ${day.Dollars:0.00}");
        var billed = PaysExtra ? "Your plan is used up, so Claude bills this as extra usage." : "Your plan is not billed this.";
        return $"Today: {day.Requests} request{(day.Requests == 1 ? "" : "s")},{first} {money} at API prices. {billed}";
    }

    /// <summary>The plan's own windows as of the newest turn; empty until the first one, or when Claude does not tell.</summary>
    public IReadOnlyList<PlanWindow> Plan
    {
        get { lock (gate) return [.. plan.Where(w => w.Resets is null || w.Resets > Now)]; }
    }

    /// <summary>True when today's use passed the limit (in API-price dollars). 0 means there is no limit.</summary>
    public bool OverSoftLimit(double limit) => limit > 0 && Today.Dollars >= limit;

    internal bool PlanNearlyUsed(double from) => Plan.Any(w => w.Kind is "five_hour" or "seven_day" && w.Used >= from);

    /// <summary>The plan is used up and Claude bills extra usage, which the owner has turned on there, with real money. Cue then stays on the quick model.</summary>
    public bool PaysExtra { get { lock (gate) return extra; } }

    internal void NotePlan(IReadOnlyList<PlanWindow> windows, bool paysExtra = false)
    {
        lock (gate)
        {
            if (windows.Count == 0) windows = plan;
            if (extra == paysExtra && plan.SequenceEqual(windows)) return;
            (plan, extra) = (windows, paysExtra);
        }
        Raise();
    }

    /// <summary>This tier's model has a limit of its own that is used up.</summary>
    internal void NoteLimit(Tier tier, DateTimeOffset? until) { lock (gate) limits[tier] = until ?? Now.AddHours(1); }

    internal bool Limited(Tier tier) { lock (gate) return limits.TryGetValue(tier, out var until) && until > Now; }

    private DateTimeOffset Now => new(clock.Now);

    private UsageDay Copy(DateOnly day) => new(day, days.TryGetValue(day, out var lines) ? [.. lines.OrderBy(l => l.Tier).ThenBy(l => l.Model)] : []);

    // ---- The file ----

    private sealed record Saved(int Version, List<UsageDay> Days);

    private void Load()
    {
        try
        {
            if (!File.Exists(path)) return;
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllBytes(path), Options);
            foreach (var d in saved?.Days ?? []) days[d.Day] = [.. d.Lines];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException) { Log.Error("usage load", e); }
    }

    private void Touch()
    {
        lock (gate)
        {
            dirty = true;
            if (!saving) { saving = true; _ = Task.Run(SaveSoon); }
        }
        Raise();
    }

    private async Task SaveSoon()
    {
        await Task.Delay(1500).ConfigureAwait(false);
        lock (gate) saving = false;
        Flush();
    }

    private void Raise() => _ = Task.Run(() => { try { Changed?.Invoke(); } catch (Exception e) { Log.Error("usage changed", e); } });

    /// <summary>Writes now what is not on disk yet. The old file stays whole until the new one is complete.</summary>
    public void Flush()
    {
        lock (writing)
        {
            byte[] bytes;
            lock (gate)
            {
                if (!dirty) return;
                dirty = false;
                bytes = JsonSerializer.SerializeToUtf8Bytes(new Saved(1, [.. days.Keys.Select(Copy)]), Options);
            }
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllBytes(path + ".tmp", bytes);
                    File.Move(path + ".tmp", path, true);
                    return;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // A virus scanner or a backup may hold the file for a moment.
                    if (attempt == 3) { Log.Error("usage save", e); lock (gate) dirty = true; return; }
                    Thread.Sleep(80 * attempt);
                }
            }
        }
    }
}
