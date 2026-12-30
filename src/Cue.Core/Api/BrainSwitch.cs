namespace Cue.Core.Api;

/// <summary>
/// The two ways to reach Claude as one. Which it is, is read from the settings each time a request begins, so a change needs no
/// restart, and a request that is under way ends the way it began. Neither brain is owned here.
/// </summary>
public sealed class BrainSwitch : IBrain, IWebSearch, IBrainActivity
{
    private readonly Func<Settings> settings;
    private readonly IBrain claudeCode, api;
    private readonly Lock gate = new();
    private IBrain? told;

    /// <summary>Both brains must be able to search as well.</summary>
    public BrainSwitch(Func<Settings> settings, IBrain claudeCode, IBrain api)
    {
        (this.settings, this.claudeCode, this.api) = (settings, claudeCode, api);
        told = Chosen;
        foreach (var brain in (IBrain[])[claudeCode, api])
        {
            brain.HealthChanged += h => { if (Chosen == brain) HealthChanged?.Invoke(h); };
            brain.Used += u => Used?.Invoke(u);
            if (brain is IBrainActivity busy) busy.Activity += a => Activity?.Invoke(a);
        }
    }

    public event Action<BrainHealth>? HealthChanged;
    public event Action<TurnUsage>? Used;
    public event Action<BrainActivity>? Activity;

    public bool ThroughApi => settings().ThroughApi;
    private IBrain Chosen => ThroughApi ? api : claudeCode;

    /// <summary>Of the chosen one. What is wrong with the other does not matter now.</summary>
    public BrainHealth Health => Chosen.Health;

    public IBrainTalk Begin(Tier tier) => Chosen.Begin(tier);
    public void Warm(Tier tier) => Chosen.Warm(tier);
    public Task<string> SearchAsync(string words, CancellationToken ct) => ((IWebSearch)Chosen).SearchAsync(words, ct);
    public void WarmSearch() => ((IWebSearch)Chosen).WarmSearch();

    /// <summary>To call when the settings changed: if the owner chose the other way, it is made ready and everybody hears how it is.</summary>
    public void SettingsChanged()
    {
        var now = Chosen;
        lock (gate)
        {
            if (told == now) return;
            told = now;
        }
        Log.Info("brain", ThroughApi ? "now through the API" : "now through Claude Code");
        now.Warm(Tier.Quick);
        HealthChanged?.Invoke(now.Health);
    }
}
