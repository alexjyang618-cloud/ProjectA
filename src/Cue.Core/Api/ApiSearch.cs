using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;
using Cue.Core.Claude;

namespace Cue.Core.Api;

/// <summary>
/// A web search by the API: a request of its own on the quick model that has only this one tool. Unlike Claude Code the API does not
/// show what the pages say, so what comes back is what the searching model wrote about them, and their addresses.
/// </summary>
internal static class ApiSearch
{
    private const int MostSearches = 2, MostParts = 3, MostPages = 6;
    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>One try. Every part of it is billed through 'bill'.</summary>
    public static async Task<string> RunAsync(AnthropicClient client, ApiModel model, string words, TurnLimits limits, ApiConnection.Note note, Action<BrainActivity> activity, Action<TurnUsage> bill, CancellationToken ct)
    {
        var today = DateTime.Now.ToString("dddd yyyy-MM-dd", CultureInfo.InvariantCulture);
        var messages = new List<MessageParam> { new UserMessageParam { Content = $"Today is {today}. Look up: {words}" } };
        var blocks = new List<ContentBlock>();
        var began = Stopwatch.GetTimestamp();
        for (var part = 1; ; part++)
        {
            var ask = new MessageCreateParams
            {
                Model = model.Id, MaxTokens = model.MostOutput, System = Found.Prompt, Messages = [.. messages],
                // "direct": the pages go straight to the model. Otherwise it writes a program first that filters them, which takes seconds.
                Tools = [new ToolUnion(new WebSearchTool20260318 { MaxUses = MostSearches, AllowedCallers = [WebSearchTool20260318AllowedCaller.Direct] })],
            };
            if (model.Effort is { } effort) ask = ask with { OutputConfig = new OutputConfig { Effort = effort } };
            await using var live = new ApiTurn(client, ask, model.Id, limits, began, activity, ct);
            try { while (await live.NextAsync().ConfigureAwait(false) is not null) { } }
            finally
            {
                note.RetryAfter = live.RetryAfter;
                if (live.Bill() is { } usage) bill(usage);
            }
            var answer = live.Answer;
            blocks.AddRange(answer.Content);
            // A long search stops for breath. It goes on when it gets its own words back unchanged.
            if (live.Why != StopReason.PauseTurn || part == MostParts) return Found.Tidy(Raw(blocks));
            messages.Add(new AssistantMessageParam { Content = answer.Content.Select(b => new ContentBlockParam(b.Json)).ToList() });
        }
    }

    /// <summary>In the shape in which Claude Code hands over a find, so that one tidying does for both.</summary>
    private static string Raw(List<ContentBlock> blocks)
    {
        var said = new StringBuilder();
        List<(string Title, string Url)> cited = [], seen = [];
        foreach (var block in blocks)
        {
            if (block.TryPickText(out var text))
            {
                said.Append(text.Text);
                foreach (var c in text.Citations ?? [])
                    if (c.TryPickCitationsWebSearchResultLocation(out var at)) cited.Add((at.Title ?? "", at.Url));
            }
            else if (block.TryPickServerToolUse(out _)) said.Clear();   // "I'll look that up": not a find.
            else if (block.TryPickWebSearchToolResult(out var found) && found.Content.TryPickWebSearchResultBlocks(out var pages))
                seen.AddRange(pages.Select(p => (p.Title, p.Url)));
        }
        // What it drew on first, then what else came up.
        var links = cited.Concat(seen).Where(p => p.Url.Length > 0).DistinctBy(p => p.Url).Take(MostPages)
            .Select(p => new { title = OneLine(p.Title), url = OneLine(p.Url) }).ToList();
        return links.Count == 0 ? said.ToString() : $"{said}\nLinks: {JsonSerializer.Serialize(links, Plain)}";
    }

    private static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
