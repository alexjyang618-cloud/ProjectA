namespace Cue.Core.Api;

/// <summary>
/// What the API bills, in dollars per million tokens, as of December 2026 (platform.claude.com/docs/en/about-claude/pricing).
/// Reading from the cache is not a tenth of the input price for every model: for Sonnet and Opus it is a twentieth.
/// </summary>
internal static class Prices
{
    private readonly record struct Price(double Input, double CacheRead, double CacheWrite, double Output);

    /// <summary>One web search, whatever it finds. The tokens of what it finds are billed on top.</summary>
    public const double Search = 0.01;

    /// <summary>A longer request to Haiku costs five times as much, all of it. Pictures and long pages can get there.</summary>
    private const int LongHaiku = 100_000;

    private static Price? Of(string model, long prompt)
    {
        // An id may end in a date.
        bool Is(string id) => model == id || model.StartsWith(id + "-", StringComparison.Ordinal);
        if (Is(ApiModel.Haiku)) return prompt > LongHaiku ? new(0.50, 0.05, 0.625, 2.50) : new(0.10, 0.01, 0.125, 0.50);
        if (Is(ApiModel.Sonnet)) return new(2, 0.10, 2.50, 10);
        if (Is(ApiModel.Opus)) return new(4, 0.20, 5, 20);
        return null;
    }

    /// <summary>0 for a model that is not in the table, with a line in the log: better no number than a wrong one.</summary>
    public static double Dollars(string model, long input, long cacheRead, long cacheWrite, long output, long searches = 0)
    {
        if (Of(model, input + cacheRead + cacheWrite) is not { } p)
        {
            Log.Info("api", "no price is known for this model, so its use counts as $0");
            return 0;
        }
        return (input * p.Input + cacheRead * p.CacheRead + cacheWrite * p.CacheWrite + output * p.Output) / 1_000_000 + searches * Search;
    }
}
