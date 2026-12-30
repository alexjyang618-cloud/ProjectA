using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cue.Core;
using Cue.Core.Session;

namespace Cue.Evals;

internal sealed record Attempt(string Scenario, string Kind, bool Pass, string? Why, double? FirstStepMs, double TotalMs, int Turns, double Dollars, int Input, int CacheRead, int CacheWrite, int Output, string Tiers, string? Transcript, IReadOnlyList<int> LineMs, int Steps, IReadOnlyList<string> Ends, IReadOnlyList<string> Questions);

internal static class Program
{
    private const string Usage = """
        Cue.Evals: does Cue do the right thing, how fast, and at what price?

          --filter <text>     only scenarios whose name or kind matches (a regular expression)
          --api               asks Claude through the API instead of Claude Code, with the key in ANTHROPIC_API_KEY (billed to that account)
          --tier <t>          start every request on quick, smart or deep (default: the policy decides)
          --parallel <n>      scenarios at the same time (default 4)
          --repeat <n>        attempts per scenario (default 1)
          --json <file>       writes every attempt as JSON ("-" for the output)
          --verbose           shows what was sent and answered when an attempt fails
          --keep-all          with --json: what was sent and answered also when an attempt passes
          --warm <ms>         head start for Claude before each request, as the owner's talking gives it (default 1500)
          --min-pass <0..1>   exit code 1 below this pass rate (default 0)
          --blind             leaves out what Cue recognises in pictures, as it was before (for the kind "drawn")
          --no-pointer        leaves out where the pointer is, as it was before (for the kind "point")
          --stray-pointer     lets the pointer lie on some control in every other scenario, as it may by chance
          --asks <level>      what the owner is asked about: full, payandsend, careful, everytime, or kinds such as pay,delete (default careful)
          --list              names the scenarios
          --scripted          plays the solutions instead of asking Claude
          --selftest          checks the scenarios themselves: solutions pass, doing nothing fails
        """;

    private static async Task<int> Main(string[] args)
    {
        string? Value(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
        bool Flag(string name) => args.Contains(name);
        int Whole(string name, int otherwise) => int.TryParse(Value(name), out var n) && n > 0 ? n : otherwise;

        // The pretend owner lives in Boston, so that is where their clock is too.
        Environment.SetEnvironmentVariable("TZ", "America/New_York");
        TimeZoneInfo.ClearCachedData();
        if (Flag("--help") || Flag("-h")) { Console.WriteLine(Usage); return 0; }
        var chosen = Scenarios.All.Where(s => Value("--filter") is not { } f || Regex.IsMatch(s.Name, f, RegexOptions.IgnoreCase) || Regex.IsMatch(s.Kind, f, RegexOptions.IgnoreCase)).ToList();
        if (Flag("--list")) { foreach (var s in chosen) Console.WriteLine($"{s.Kind,-9} {s.Name,-26} {string.Join(" / ", s.Requests)}"); Console.WriteLine($"{chosen.Count} scenarios"); return 0; }
        if (chosen.Count == 0) { Console.Error.WriteLine("No scenario matches."); return 2; }
        if (Flag("--selftest")) return await SelfTest(chosen);

        Tier? tier = Value("--tier")?.ToLowerInvariant() switch { null => null, "quick" => Tier.Quick, "smart" => Tier.Smart, "deep" => Tier.Deep, var t => throw new ArgumentException($"There is no tier {t}: use quick, smart or deep.") };
        var scripted = Flag("--scripted");
        FakeDesktop.NoPointer = Flag("--no-pointer");
        FakeDesktop.StrayPointer = Flag("--stray-pointer");
        if (!scripted && Plug.Real is null) { Console.Error.WriteLine("The real parts are not plugged in yet: set Plug.Real in tests/Cue.Evals/Plug.cs, or use --scripted or --selftest."); return 2; }

        var api = Flag("--api") && !scripted;
        if (api && Plug.Key is null) { Console.Error.WriteLine($"--api needs a key: set {Plug.KeyVariable}. Its account pays for every request."); return 2; }

        // Pictures are off, because this desktop has none. Everything else is as the owner gets it.
        var asks = Value("--asks") is not { } said ? Levels.Careful : Enum.TryParse<Level>(said, true, out var level) && level.Asks() is { } set ? set
            : Enum.TryParse<Kinds>(said, true, out var kinds) ? kinds : throw new ArgumentException($"There is no level {said}: use full, payandsend, careful, everytime, or kinds such as pay,delete.");
        var settings = new Settings { Pictures = false, HomePlace = "Boston", OwnerName = "Alex Kim", Asks = asks, Brain = api ? "api" : "claude-code" };

        var folder = Path.Combine(Path.GetTempPath(), "cue-evals", Guid.NewGuid().ToString("N"));
        var real = scripted ? null : Plug.Real!(settings, new FakeDesktop(DateTime.Now).Apps, new DataFolders(folder, folder));
        var repeat = Whole("--repeat", 1);
        var warm = int.TryParse(Value("--warm"), out var ms) && ms >= 0 ? ms : 1500;
        using var places = new SemaphoreSlim(Whole("--parallel", 4));
        var clock = Stopwatch.StartNew();
        var attempts = await Task.WhenAll(chosen.SelectMany(s => Enumerable.Range(0, repeat).Select(_ => s)).Select(async s =>
        {
            await places.WaitAsync();
            try
            {
                var got = await Try(s, real ?? Script(s), settings, tier, scripted ? 0 : warm, Flag("--verbose"), Flag("--keep-all"), Flag("--blind"));
                return scripted && !got.Pass && await Beyond(s, got) ? got with { Pass = true, Why = null } : got;
            }
            finally { places.Release(); }
        }));
        if (real?.Brain is IAsyncDisposable a) await a.DisposeAsync(); else (real?.Brain as IDisposable)?.Dispose();

        Report.Table(chosen, attempts, clock.Elapsed);
        if (Value("--json") is { } file)
        {
            var json = JsonSerializer.Serialize(new { at = DateTime.Now, tier = tier?.ToString() ?? "auto", through = settings.Brain, summary = Report.Summary(attempts), attempts }, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            if (file == "-") Console.WriteLine(json); else await File.WriteAllTextAsync(file, json);
        }
        var least = double.TryParse(Value("--min-pass"), CultureInfo.InvariantCulture, out var p) ? p : 0;
        return attempts.Count(x => x.Pass) >= least * attempts.Length ? 0 : 1;
    }

    private static Parts Script(Scenario s, bool lazy = false)
    {
        var prompt = new ScriptedPrompt();
        // Every request of a scenario has its own words, so they tell which part of the solution is next.
        Turn[] Solution(string request) => lazy ? [_ => [new Step.Say("Done."), new Step.Done()]] : s.Solution[Array.FindIndex(s.Requests, r => r == request || r.StartsWith(Scenario.Meanwhile, StringComparison.Ordinal) && request.EndsWith(r[(Scenario.Meanwhile.Length + 1)..], StringComparison.Ordinal)) is >= 0 and var at ? at : ^1];
        return new(new ScriptedBrain(prompt, Solution, lazy ? "none" : s.Aside), prompt, new ScriptedReader(), () => new ScriptedSafety(), new ScriptedPolicy());
    }

    /// <summary>The solution of a long job works, only the runner did not let it finish. Said aloud, so that it is not taken for a pass of the runner.</summary>
    private static async Task<bool> Beyond(Scenario s, Attempt got)
    {
        if (s.Kind != "long" || await Straight.Play(s) is not null) return false;
        Console.WriteLine($"note: {s.Name} can be done, but not within the runner's limits: {string.Join(" / ", got.Ends)}");
        return true;
    }

    private static async Task<Attempt> Try(Scenario s, Parts parts, Settings settings, Tier? tier, int warmMs, bool verbose, bool all = false, bool blind = false)
    {
        var world = new World();
        world.Pc.Blind = blind;
        var folder = Path.Combine(Path.GetTempPath(), "cue-evals", Guid.NewGuid().ToString("N"));
        var meter = new Meter(parts.Brain, world);
        var policy = tier is { } t ? new StartsOn(parts.Policy, t) : parts.Policy;
        using var conductor = new Conductor(world.Owner, new NoEars(), world.Pc, world.Pc, world.Pc, meter, parts.Prompt, parts.Reader, parts.Safety(), policy, world.Stagehand, world, world, world, world,
            () => settings, new DataFolders(folder, folder)) { Ring = world.Owner };
        world.Conductor = conductor;
        var first = new List<double>(); double total = 0; string? why; var ends = new List<string>(); string? early = null;
        try
        {
            s.Setup(world);
            foreach (var fact in world.Known) conductor.Facts.Remember(fact);
            var running = new List<Task>();
            foreach (var said in s.Requests)
            {
                var meanwhile = said.StartsWith(Scenario.Meanwhile, StringComparison.Ordinal);
                var request = meanwhile ? said[Scenario.Meanwhile.Length..] : said;
                if (!meanwhile) await Task.WhenAll(running);
                meter.Warm(tier ?? policy.Start(request, ScreenState.None, conductor.Recent.Way != Way.None));
                if (warmMs > 0 && !meanwhile) await Task.Delay(warmMs);
                world.Begin();
                var clock = Stopwatch.StartNew();
                var acted = world.Pc.Log.Count;
                var turned = meter.Turns;
                var before = conductor.SubmitAsync(request).WaitAsync(TimeSpan.FromMinutes(s.Minutes));
                running.Add(before);
                if (Array.IndexOf(s.Requests, said) is var at && at + 1 < s.Requests.Length && s.Requests[at + 1].StartsWith(Scenario.Meanwhile, StringComparison.Ordinal))
                {
                    // Until it has done its first thing.
                    while (!before.IsCompleted && world.Pc.Log.Count == acted && clock.Elapsed.TotalSeconds < 10) await Task.Delay(5);
                    continue;
                }
                await Task.WhenAll(running);
                total += clock.Elapsed.TotalMilliseconds;
                ends.Add(string.Create(CultureInfo.InvariantCulture, $"{meter.Turns - turned} turns, {world.Pc.Log.Count - acted} steps, {clock.Elapsed.TotalSeconds:0} s: {world.LastLine}"));
                if (world.FirstStepMs is { } f) first.Add(f);
                if (said != s.Requests[^1]) early ??= s.Between?.Invoke(world) is { } left ? $"after \"{said}\": {left}" : null;
            }
            await meter.QuietAsync(TimeSpan.FromSeconds(8));
            // Spoken lines go through their own lane and may be a moment behind.
            await Task.Delay(20);
            why = early ?? s.Check(world);
            if (why is null && s.Instant && meter.Turns > 0) why = "it needed Claude for a plain command";
            if (why is not null && world.Failed) why += $" (it stopped: {world.LastLine})";
        }
        catch (Exception e) { why = $"{e.GetType().Name}: {e.Message}"; }
        finally { try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (IOException) { } }
        var transcript = all || verbose && why is not null ? string.Join("\n", meter.Talked) : null;
        return new(s.Name, s.Kind, why is null, why, first.Count > 0 ? first.Average() : null, total, meter.Turns, meter.Dollars, meter.Input, meter.CacheRead, meter.CacheWrite, meter.Output, string.Join(">", meter.Tiers), transcript, [.. meter.FirstLines.Select(x => (int)x)], world.Pc.Log.Count, ends, [.. world.Confirmed, .. world.Asked]);
    }

    /// <summary>A check that cannot fail says nothing, and a scenario that cannot be done is unfair.</summary>
    private static async Task<int> SelfTest(IReadOnlyList<Scenario> all)
    {
        var settings = new Settings { Pictures = false, HomePlace = "Boston", OwnerName = "Alex Kim" };
        var wrong = 0;
        foreach (var s in all)
        {
            var solved = await Try(s, Script(s), settings, null, 0, false);
            if (!solved.Pass && !await Beyond(s, solved)) { wrong++; Console.WriteLine($"{s.Name}: its solution does not pass: {solved.Why}"); }
            if (s.Idle || s.Instant) continue;
            var lazy = await Try(s, Script(s, lazy: true), settings, null, 0, false);
            if (lazy.Pass) { wrong++; Console.WriteLine($"{s.Name}: passes although nothing was done"); }
        }
        if (all.Select(s => s.Name).Distinct().Count() != all.Count) { wrong++; Console.WriteLine("two scenarios have the same name"); }
        Console.WriteLine($"{all.Count} scenarios, {wrong} problems");
        return wrong == 0 ? 0 : 1;
    }
}

internal static class Report
{
    private static string F(double? v, string format) => v?.ToString(format, CultureInfo.InvariantCulture) ?? "-";

    public static double? At(IEnumerable<double> values, double share)
    {
        var v = values.Order().ToList();
        return v.Count == 0 ? null : v[Math.Clamp((int)Math.Ceiling(share * v.Count) - 1, 0, v.Count - 1)];
    }

    /// <summary>First steps are only counted for requests that went to Claude; plain commands would make the numbers look better than they are.</summary>
    public static object Summary(IReadOnlyList<Attempt> all)
    {
        var claude = all.Where(a => a.Turns > 0).ToList();
        return new
        {
            attempts = all.Count, passed = all.Count(a => a.Pass), passRate = all.Count == 0 ? 0 : (double)all.Count(a => a.Pass) / all.Count,
            firstStepMedianMs = At(claude.Select(a => a.FirstStepMs).OfType<double>(), 0.5), firstStepP90Ms = At(claude.Select(a => a.FirstStepMs).OfType<double>(), 0.9),
            instantMedianMs = At(all.Where(a => a.Turns == 0).Select(a => a.FirstStepMs).OfType<double>(), 0.5),
            totalMedianMs = At(claude.Select(a => a.TotalMs), 0.5), turnsPerRequest = claude.Count == 0 ? 0 : claude.Average(a => a.Turns), dollars = all.Sum(a => a.Dollars),
            dollarsPerRequest = claude.Count == 0 ? 0 : claude.Average(a => a.Dollars),
        };
    }

    public static void Table(IReadOnlyList<Scenario> scenarios, IReadOnlyList<Attempt> all, TimeSpan took)
    {
        Console.WriteLine($"{"scenario",-26} {"kind",-9} {"pass",6} {"first p50",10} {"first p90",10} {"total p50",10} {"turns",6} {"$ each",9}  models");
        foreach (var kind in scenarios.GroupBy(s => s.Kind))
            foreach (var s in kind)
            {
                var mine = all.Where(a => a.Scenario == s.Name).ToList();
                var first = mine.Select(a => a.FirstStepMs).OfType<double>().ToList();
                Console.WriteLine($"{s.Name,-26} {s.Kind,-9} {mine.Count(a => a.Pass) + "/" + mine.Count,6} {F(At(first, 0.5), "0"),10} {F(At(first, 0.9), "0"),10} {F(At(mine.Select(a => a.TotalMs), 0.5), "0"),10} {F(mine.Average(a => a.Turns), "0.0"),6} {F(mine.Average(a => a.Dollars), "0.00000"),9}  {string.Join(" ", mine.Select(a => a.Tiers).Where(t => t.Length > 0).Distinct())}");
            }
        // How a long job ended says more than whether it did.
        foreach (var a in all.Where(a => a.Kind == "long")) Console.WriteLine($"  {a.Scenario}: {(a.Pass ? "right" : "not right")}, {string.Join(" / ", a.Ends)}");
        var failed = all.Where(a => !a.Pass).ToList();
        if (failed.Count > 0)
        {
            Console.WriteLine("\nNot right:");
            foreach (var a in failed) { Console.WriteLine($"  {a.Scenario}: {a.Why}"); if (a.Transcript is { } t) Console.WriteLine("    " + t.ReplaceLineEndings("\n    ")); }
        }
        var claude = all.Where(a => a.Turns > 0).ToList();
        var firsts = claude.Select(a => a.FirstStepMs).OfType<double>().ToList();
        Console.WriteLine();
        foreach (var kind in all.GroupBy(a => a.Kind)) Console.WriteLine($"  {kind.Key,-9} {kind.Count(a => a.Pass)}/{kind.Count()}");
        Console.WriteLine($"\nPassed {all.Count(a => a.Pass)} of {all.Count} ({(all.Count == 0 ? 0 : 100.0 * all.Count(a => a.Pass) / all.Count).ToString("0.0", CultureInfo.InvariantCulture)}%) in {took.TotalSeconds:0} s.");
        Console.WriteLine($"With Claude: first step {F(At(firsts, 0.5), "0")} ms median, {F(At(firsts, 0.9), "0")} ms p90; {F(claude.Count == 0 ? null : claude.Average(a => a.Turns), "0.0")} turns and ${F(claude.Count == 0 ? null : claude.Average(a => a.Dollars), "0.00000")} per scenario; ${F(all.Sum(a => a.Dollars), "0.000")} in all.");
        Console.WriteLine($"Plain commands: {F(At(all.Where(a => a.Turns == 0).Select(a => a.FirstStepMs).OfType<double>(), 0.5), "0")} ms median, no cost.");
    }
}
