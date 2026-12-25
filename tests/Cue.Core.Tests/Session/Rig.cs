using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>A conductor with everything around it pretended, on a clock the test moves.</summary>
internal sealed class Rig : IDisposable
{
    public readonly VirtualTime Time = new();
    public readonly FakeKeys Keys = new();
    public readonly FakeEars Ears = new();
    public readonly FakeRing Ring = new();
    public readonly FakePc Pc = new();
    public readonly FakePrompt Prompt = new();
    public readonly FakeBrain Brain;
    public readonly FakeSafety Safety = new();
    public readonly FakePolicy Policy = new();
    public readonly FakeScenes Scenes = new();
    public readonly FakeStage Stage = new();
    public Settings Settings = new();
    public readonly DataFolders Folders;
    public readonly Conductor Conductor;

    public Rig(bool real) : this(real ? r => r.Safety.Real = new() : null) { }

    public Rig(Action<Rig>? before = null)
    {
        var folder = Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N"));
        Folders = new DataFolders(folder, folder);
        Brain = new FakeBrain(Prompt);
        before?.Invoke(this);
        Conductor = new Conductor(Keys, Ears, Pc, Pc, Pc, Brain, Prompt, new FakeReader(), Safety, Policy, Scenes, Stage, Stage, Stage, Time, () => Settings, Folders, Time) { Ring = Ring };
    }

    /// <summary>Lets the work on other threads go on, moving the clock a little each time, until something is true.</summary>
    public async Task Until(Func<bool> done, string what = "the condition", double stepMs = 5, int realSeconds = 10)
    {
        var limit = Environment.TickCount64 + realSeconds * 1000;
        while (!done())
        {
            if (Environment.TickCount64 > limit)
                throw new TimeoutException($"Waited in vain for {what}. Now: {Stage.Now.Mode} \"{Stage.Now.Line}\"; steps: {string.Join(" | ", Pc.Steps)}; ears: {string.Join(", ", Ears.Calls)}; turns: {Prompt.Turns.Count}; shows: {string.Join(" > ", Stage.Shows.TakeLast(12).Select(s => s.Mode + ":" + s.Line))}; facts: {string.Join(" | ", Prompt.Turns.SelectMany(t => t.Done))}; requests: {string.Join(" | ", Prompt.Turns.Select(t => t.Request))}");
            await Task.Delay(1);
            if (stepMs > 0) Time.Advance(TimeSpan.FromMilliseconds(stepMs));
        }
        await Conductor.SettledAsync();
    }

    /// <summary>Real time for other threads to do something they should not do.</summary>
    public static Task Calm() => Task.Delay(40);

    /// <summary>Holds the key, says it, lets go.</summary>
    public void Speak(string words) { Ears.Words = words; Keys.Down(); Keys.Up(); }

    public async Task Ask(string words, double stepMs = 5, int realSeconds = 10)
    {
        Speak(words);
        await Until(() => !Conductor.Busy && Conductor.Recent.All.LastOrDefault()?.Request == Cue.Core.Language.AddressRules.Masked(words), "the request to end", stepMs, realSeconds);
    }

    public IReadOnlyList<string> FactsOf(int turn) { lock (Prompt.Turns) return Prompt.Turns[turn].Done; }

    public void Dispose()
    {
        Conductor.Dispose();
        try { Directory.Delete(Folders.Roaming, true); } catch (IOException) { }
    }
}
