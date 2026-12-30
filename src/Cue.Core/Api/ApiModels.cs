namespace Cue.Core.Api;

/// <summary>What one request asks for: which model, how hard it thinks and how much it may write.</summary>
internal readonly record struct ApiModel(string Id, string? Effort, int MostOutput)
{
    public const string Haiku = "claude-haiku-5-5", Sonnet = "claude-sonnet-5-6", Opus = "claude-opus-5-6";

    /// <summary>The one place where a tier becomes a model and an effort. The efforts are those of the Claude Code path (ClaudeBrain.Spec).</summary>
    public static ApiModel For(Tier tier, Settings s) => tier switch
    {
        Tier.Quick => Of(s.QuickModel, "medium", 16_000),
        Tier.Smart => Of(s.SmartModel, "low", 32_000),
        _ => Of(s.DeepModel, "medium", 32_000),
    };

    /// <summary>It only has to choose search words and say in 80 words what was found.</summary>
    public static ApiModel ForSearch(Settings s) => Of(s.QuickModel, "low", 4_000);

    private static ApiModel Of(string name, string effort, int most)
    {
        var id = FullId(name);
        return new(id, TakesEffort(id) ? effort : null, most);
    }

    /// <summary>The settings hold Claude Code's short names or a full id. The API knows only full ids.</summary>
    public static string FullId(string name)
    {
        var said = name.Trim();
        // Claude Code's mark for the long context, which these models have anyway.
        if (said.EndsWith("[1m]", StringComparison.OrdinalIgnoreCase)) said = said[..^4];
        return said.ToLowerInvariant() switch { "haiku" => Haiku, "sonnet" => Sonnet, "opus" => Opus, _ => said };
    }

    /// <summary>The older small models refuse a request that names an effort.</summary>
    private static bool TakesEffort(string id) =>
        !id.StartsWith("claude-haiku-4", StringComparison.Ordinal) && !id.StartsWith("claude-sonnet-4-5", StringComparison.Ordinal) && !id.StartsWith("claude-3", StringComparison.Ordinal);
}
