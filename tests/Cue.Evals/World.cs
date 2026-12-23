using System.Diagnostics;
using Cue.Core;
using Cue.Core.Session;

namespace Cue.Evals;

/// <summary>Everything one scenario can look at when it is over: the PC, what was shown, asked, remembered and put on the stage.</summary>
internal sealed class World : IStage, IAsker, IVoiceOut, IClock
{
    private readonly Stopwatch clock = new();
    private readonly DateTime start = new(2026, 12, 23, 14, 0, 0);
    private readonly object gate = new();

    public World() { Pc = new FakeDesktop(start); Stagehand = new FakeScenes(Pc); }

    public FakeDesktop Pc { get; }
    public FakeScenes Stagehand { get; }
    public Conductor Conductor { get; set; } = null!;

    /// <summary>What the pretend owner does with questions.</summary>
    public Func<string, bool> Yes { get; set; } = _ => true;
    public Func<string, string?> Reply { get; set; } = _ => "the first one";
    /// <summary>What a web search finds, and what was searched for.</summary>
    public Func<string, string> Web { get; set; } = _ => "nothing was found";
    public List<string> Searches { get; } = [];
    /// <summary>Runs before the first request, for facts and timers.</summary>
    public List<string> Known { get; } = [];

    public List<string> Said { get; } = [];
    public List<string> Cards { get; } = [];
    /// <summary>Yes-or-no questions, and how many messages had been sent when each was asked.</summary>
    public List<string> Confirmed { get; } = [];
    public List<string> Asked { get; } = [];
    public string LastLine { get; private set; } = "";
    public bool Failed { get; private set; }
    public double? FirstStepMs { get; private set; }

    /// <summary>All words the owner got: spoken lines and cards.</summary>
    public string Answer { get { lock (gate) return string.Join("\n", Said.Concat(Cards)); } }
    public bool Told(params string[] any) => any.Any(a => Answer.Contains(a, StringComparison.OrdinalIgnoreCase));

    public DateTime Now => start + clock.Elapsed;
    public void Begin() { clock.Start(); mark = Stopwatch.StartNew(); FirstStepMs = null; }
    private Stopwatch mark = new();

    public void Render(Show show)
    {
        lock (gate)
        {
            if (FirstStepMs is null && show.Mode is not (Mode.Listening or Mode.Hidden) && show.Line.Length > 0) FirstStepMs = mark.Elapsed.TotalMilliseconds;
            if (show.Mode == Mode.Error) Failed = true;
            if (show.Line.Length > 0) LastLine = show.Line;
            if (show.Card.Length > 0 && !Cards.Contains(show.Card)) Cards.Add(show.Card);
        }
    }

    void IStage.Level(double level) { }
    void IStage.Title(TitleCard card) { }
    void IStage.Toast(string title, string text) { }
    void IVoiceOut.Say(string text) { lock (gate) Said.Add(text); }
    void IVoiceOut.Stop() { }
    Task<bool> IAsker.ConfirmAsync(string what, string? detail, CancellationToken ct) { lock (gate) Confirmed.Add(what + (detail is null ? "" : "\n" + detail)); return Task.FromResult(Yes(what)); }
    Task<string?> IAsker.AskAsync(string question, CancellationToken ct) { lock (gate) Asked.Add(question); return Task.FromResult(Reply(question)); }
}

/// <summary>Scenes without windows gliding: it only writes down what it was asked.</summary>
internal sealed class FakeScenes(FakeDesktop pc) : ISceneRunner
{
    public List<string> Saved { get; } = ["Thesis", "Cooking"];
    public List<string> Opened { get; } = [];
    public List<string> Wrapped { get; } = [];
    public List<Step.Put> Puts { get; } = [];
    public string? Staged { get; private set; }
    public bool Shown { get; private set; }
    public IReadOnlyList<string> Names => Saved;
    public string? Current { get; set; }

    private string? Known(string name) => Saved.FirstOrDefault(s => s.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
    public Task<StepResult> OpenAsync(string name, CancellationToken ct)
    {
        if (Known(name) is not { } s) return Task.FromResult(StepResult.Miss($"there is no scene called {name}"));
        Opened.Add(s); Current = s;
        return Task.FromResult(StepResult.Did($"opened the scene {s}"));
    }
    public Task<StepResult> SaveAsync(string name, CancellationToken ct) { if (Known(name) is null) Saved.Add(name); Current = name; return Task.FromResult(StepResult.Did($"saved the scene {name} with {pc.Windows.Count} windows")); }
    public Task<StepResult> WrapAsync(string name, CancellationToken ct) { Wrapped.Add(name.Length > 0 ? name : Current ?? ""); Current = null; return Task.FromResult(StepResult.Did("wrapped up")); }
    public Task<StepResult> DeleteAsync(string name, CancellationToken ct) => Task.FromResult(Known(name) is { } s && Saved.Remove(s) ? StepResult.Did("deleted " + s) : StepResult.Miss($"there is no scene called {name}"));
    public void Stage(string name) { Staged = name; Puts.Clear(); Shown = false; }
    public void Put(Step.Put put) => Puts.Add(put);
    public Task<StepResult> CurtainAsync(string text, CancellationToken ct) { Shown = true; Current = Staged; return Task.FromResult(StepResult.Did("the scene is up")); }
    public void Abandon() { Staged = null; Puts.Clear(); }
}

internal sealed class NoKeys : IKeys
{
    public event Action? TalkDown { add { } remove { } }
    public event Action? TalkUp { add { } remove { } }
    public event Action? TalkTapped { add { } remove { } }
    public event Action? TalkAborted { add { } remove { } }
    public event Action? TypeBox { add { } remove { } }
    public event Action? Escape { add { } remove { } }
    public event Action? TookOver { add { } remove { } }
    public bool Acting { get; set; }
}

internal sealed class NoEars : IEars
{
    public bool Ready => false;
    public string? Problem => null;
    public void Start(bool handsFree) { }
    public Task<string> StopAsync() => Task.FromResult("");
    public void Cancel() { }
    public event Action<string>? Partial { add { } remove { } }
    public event Action<double>? Level { add { } remove { } }
    public event Action<string>? Finished { add { } remove { } }
}
