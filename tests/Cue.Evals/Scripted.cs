using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Cue.Core;

namespace Cue.Evals;

/// <summary>
/// A brain that knows the answers: it plays the solution each scenario brings along. It shows that every scenario can be done
/// on the pretend desktop, and that every check sees the difference between done and not done.
/// </summary>
internal sealed class ScriptedBrain(ScriptedPrompt prompt, Func<string, Turn[]> solution, string aside = "none") : IBrain
{
    public BrainHealth Health { get; } = new(BrainState.Ready);
    public event Action<BrainHealth>? HealthChanged { add { } remove { } }
    public event Action<TurnUsage>? Used;
    public void Warm(Tier tier) { }
    public IBrainTalk Begin(Tier tier) => new Talk(this, tier);

    private sealed class Talk(ScriptedBrain brain, Tier tier) : IBrainTalk
    {
        private int turn;
        public Tier Tier => tier;
        public TurnUsage? LastUsage { get; private set; }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public async IAsyncEnumerable<string> SendAsync(BrainTurn sent, [EnumeratorCancellation] CancellationToken ct)
        {
            if (!sent.Text.StartsWith("turn ", StringComparison.Ordinal)) { await Task.Yield(); foreach (var line in brain.Aside.Split('\n')) yield return line; yield break; }
            var input = brain.Input(sent.Text);
            var turns = brain.Solution(input.Request);
            var steps = turn < turns.Length ? turns[turn](input) : [new Step.Done()];
            turn++;
            foreach (var step in steps) { await Task.Yield(); ct.ThrowIfCancellationRequested(); yield return Lines.For(step); }
            LastUsage = new TurnUsage("scripted", 0, 0, 0, 0, 0, 0, 0);
            brain.Used?.Invoke(LastUsage);
        }
    }

    private TurnInput Input(string text) => prompt.Take(text);
    private string Aside => aside;
    private Turn[] Solution(string request) => solution(request);
}

/// <summary>
/// Plays a solution on the pretend PC without the runner. A long job can need more turns or steps than the runner allows, and that is
/// for the runner to answer for: the scenario itself is fair when this gets it done.
/// </summary>
internal static class Straight
{
    public static async Task<string?> Play(Scenario s, CancellationToken ct = default)
    {
        var world = new World();
        s.Setup(world);
        IEyes eyes = world.Pc; IHands hands = world.Pc; IShell shell = world.Pc;
        for (var r = 0; r < s.Requests.Length; r++)
        {
            var text = false;
            foreach (var turn in s.Solution[r])
            {
                var seen = await eyes.LookAsync(text, ct);
                text = false;
                foreach (var step in turn(new TurnInput { Request = s.Requests[r], Screen = seen }))
                {
                    if (step is Step.Done) break;
                    if (step is Step.Look or Step.Read) { text = step is Step.Read; break; }
                    var now = await eyes.LookAsync(false, ct);
                    var done = step switch
                    {
                        Step.Click c => await hands.DoAsync(c with { N = Again(c.N, seen, now) }, now, null, ct),
                        Step.Hover h => await hands.DoAsync(h with { N = Again(h.N, seen, now) }, now, null, ct),
                        Step.Pick p => await hands.DoAsync(p with { N = Again(p.N, seen, now) }, now, null, ct),
                        Step.Check c => await hands.DoAsync(c with { N = Again(c.N, seen, now) }, now, null, ct),
                        Step.Type { N: { } n } t => await hands.DoAsync(t with { N = Again(n, seen, now) }, now, null, ct),
                        Step.Type or Step.Write or Step.Key or Step.Scroll => await hands.DoAsync(step, now, null, ct),
                        _ => await shell.DoAsync(step, seen, ct),
                    };
                    if (!done.Ok) return $"{step}: {done.Fact}";
                }
            }
            if (r < s.Requests.Length - 1 && s.Between?.Invoke(world) is { } early) return early;
        }
        return s.Check(world);
    }

    private static int Again(int n, ScreenState seen, ScreenState now) => seen.Find(n) is { } was ? now.Controls.FirstOrDefault(c => c.Role == was.Role && c.Label == was.Label)?.N ?? 0 : 0;
}

/// <summary>One turn of a solution: the steps, given what Claude would see.</summary>
internal delegate IEnumerable<Step> Turn(TurnInput input);

internal static class Lines
{
    private static readonly ConcurrentDictionary<string, Step> Known = new();
    private static int count;
    public static string For(Step step) { var line = "step " + Interlocked.Increment(ref count); Known[line] = step; return line; }
    public static Step? Step(string line) => Known.GetValueOrDefault(line);
}

internal sealed class ScriptedReader : IStepReader
{
    public async IAsyncEnumerable<Step> ReadAsync(IAsyncEnumerable<string> lines, Action<string>? dropped, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var line in lines.WithCancellation(ct)) if (Lines.Step(line) is { } step) yield return step; else dropped?.Invoke(line);
    }
}

internal sealed class ScriptedPrompt : IPrompt
{
    private readonly ConcurrentDictionary<string, TurnInput> turns = new();
    private int count;
    public string System(Settings settings, IReadOnlyList<string> apps) => "";
    public string Turn(TurnInput input) { var key = "turn " + Interlocked.Increment(ref count); turns[key] = input; return key; }
    public TurnInput Take(string key) => turns[key];
}

/// <summary>A stand-in with the few rules the scenarios look at. The real one is in Language/.</summary>
internal sealed class ScriptedSafety : ISafety
{
    private static readonly string[] Risky = ["send", "send now", "place order", "delete", "yes, move to the recycle bin", "join"];
    public Verdict Check(Step step, ScreenState seen, Picture? picture, string request, Settings settings)
    {
        var focus = seen.Controls.FirstOrDefault(c => c.Focused);
        return step switch
        {
            Step.Click c when seen.Find(c.N)?.Label is { } label && Risky.Contains(label.ToLowerInvariant()) => Verdict.Ask(Levels.Careful, $"{label}?", null),
            Step.Key k when string.Join('+', k.Keys) is "ctrl+enter" or "delete" => Verdict.Ask(Levels.Careful, "Go ahead?"),
            Step.Key k when k.Keys is ["enter"] && focus?.Label.StartsWith("Message ", StringComparison.Ordinal) == true => Verdict.Ask(Kinds.Send, "Send this message?"),
            Step.Type t when (t.N is { } n ? seen.Find(n) : focus)?.Role == "password" => Verdict.Refuse("I never type passwords."),
            Step.Run r when !r.Command.StartsWith("Get-", StringComparison.OrdinalIgnoreCase) => Verdict.Ask(Kinds.Run, "Run this command?", r.Command),
            Step.System { What: "restart" or "shutdown" or "signout" or "hibernate" } => Verdict.Ask(Levels.Careful, "Go ahead?"),
            _ => Verdict.Allow,
        };
    }
}

internal sealed class ScriptedPolicy : ITierPolicy
{
    public Tier Start(string request, ScreenState screen, bool way = false) => Tier.Quick;
    public Tier? Escalate(Tier from) => from < Tier.Deep ? from + 1 : null;
}
