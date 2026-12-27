using System.Text;
using System.Text.Json;

namespace Cue.Core.Claude;

/// <summary>What a turn used, over all the requests Claude Code made for it, web searches included.</summary>
internal readonly record struct Spent(string Model, int Input, int CacheRead, int CacheWrite, int Output, double Dollars);

/// <summary>
/// Turns the events of one turn into whole lines. No clock, no process: tests feed it recorded streams.
///
/// Claude Code tries again by itself when a stream breaks, and then writes the answer from the start. Its first lines may already
/// have run, so lines that repeat what was given are skipped, and an answer that goes another way the second time ends in BrokeOff.
/// </summary>
/// <param name="found">Gets what a web search found, as Claude Code gives it to Claude.</param>
internal sealed class TurnReader(Action<string> line, Action<BrainActivity> activity, Action<string>? found = null)
{
    private readonly StringBuilder tail = new();
    /// <summary>The lines of the message being written that went out, over all its tries.</summary>
    private readonly List<string> given = [];
    private int at;
    private bool open, declined;
    private string streamed = "", said = "";
    private (string Error, string Api, int? Status, string Words, DateTimeOffset? Resets, string Limit)? error;
    private (DateTimeOffset? Resets, string Limit) rejected;

    public bool AnyText { get; private set; }
    public bool AnyLine { get; private set; }
    /// <summary>Claude wrote its last word; only the bill is still to come.</summary>
    public bool Answered { get; private set; }
    /// <summary>The turn is over: nothing more comes for it.</summary>
    public bool Over { get; private set; }
    public bool UsingTool { get; private set; }
    public bool Started { get; private set; }
    /// <summary>Text came while Claude was writing it, not all at once at the end.</summary>
    public bool Streamed { get; private set; }
    /// <summary>Claude had a tool in reach, or used one.</summary>
    public bool AnyTool { get; private set; }
    /// <summary>A try failed because nothing could be reached at all.</summary>
    public bool Unreachable { get; private set; }
    public Failure? Failure { get; private set; }
    public Spent? Spent { get; private set; }
    /// <summary>Tokens in the conversation after the newest message.</summary>
    public int Context { get; private set; }
    public string Model { get; private set; } = "";

    /// <summary>Everything given, for a fresh process that has to be told.</summary>
    public string Said => said;

    public void Read(JsonElement e)
    {
        if (Over || e.Str("parent_tool_use_id") is not null) return;
        switch (e.Str("type"))
        {
            case "stream_event": Stream(e.Obj("event")); break;
            case "assistant": Assistant(e); break;
            case "user":
                UsingTool = false;
                if (!Answered) activity(BrainActivity.Thinking);
                if (found is not null && Failure is null && ToolText(e) is { Length: > 0 } text) found(text);
                break;
            case "rate_limit_event":
                var info = e.Obj("rate_limit_info");
                if (info.Str("status") == "rejected") rejected = (info.Time("resetsAt"), info.Str("rateLimitType") ?? "");
                break;
            case "system":
                if (e.Str("subtype") == "init") { Model = e.Str("model") ?? Model; AnyTool |= e.List("tools").Any(); }
                else if (e.Str("subtype") == "api_retry")
                {
                    Unreachable = e.Num("error_status") is null && !AnyText;
                    activity(BrainActivity.Retrying);
                }
                break;
            case "result": Result(e); break;
        }
    }

    /// <summary>The text of a tool's result, or null when there is none or the tool failed: then Claude says what it has.</summary>
    private static string? ToolText(JsonElement e)
    {
        var result = e.Obj("message").List("content").FirstOrDefault(c => c.Str("type") == "tool_result");
        if (result.ValueKind != JsonValueKind.Object || result.Is("is_error")) return null;
        return result.Str("content") ?? string.Join('\n', result.List("content").Select(c => c.Str("text")).Where(t => t is not null));
    }

    private void Stream(JsonElement e)
    {
        switch (e.Str("type"))
        {
            case "message_start":
                Begin(e.Obj("message").Str("id") ?? "");
                Note(e.Obj("message").Obj("usage"));
                break;
            case "content_block_start":
                if (tail.Length > 0) Flush();
                var block = e.Obj("content_block");
                if (block.Str("type") is "thinking" or "redacted_thinking") activity(BrainActivity.Thinking);
                else if (block.Str("type") is "tool_use" or "server_tool_use")
                {
                    UsingTool = AnyTool = true;
                    activity((block.Str("name") ?? "").Contains("fetch", StringComparison.OrdinalIgnoreCase) ? BrainActivity.ReadingPage : BrainActivity.Searching);
                }
                break;
            case "content_block_delta":
                if (e.Obj("delta").Str("type") == "text_delta") { Streamed = true; Write(e.Obj("delta").Str("text") ?? ""); }
                break;
            case "message_delta":
                Note(e.Obj("usage"));
                if (e.Obj("delta").Str("stop_reason") is { } why) Close(why);
                break;
        }
    }

    private void Begin(string id)
    {
        Started = open = true;
        streamed = id;
        tail.Clear();
        at = 0;
    }

    private void Write(string text)
    {
        if (text.Length == 0) return;
        AnyText = true;
        activity(BrainActivity.Writing);
        while (text.IndexOf('\n') is >= 0 and var cut)
        {
            tail.Append(text, 0, cut);
            Flush();
            text = text[(cut + 1)..];
        }
        tail.Append(text);
    }

    private void Flush()
    {
        if (tail is [.., '\r']) tail.Length--;
        var whole = tail.ToString();
        tail.Clear();
        if (Failure is not null) return;
        if (at < given.Count)
        {
            if (given[at] == whole) at++;
            else Failure = Failure.BrokeOff;
            return;
        }
        given.Add(whole);
        at++;
        said += whole + "\n";
        AnyLine = true;
        line(whole);
    }

    private void Close(string why)
    {
        // Cut short by its size limit, the last line is not whole.
        if (why is "max_tokens" or "model_context_window_exceeded") tail.Clear();
        else if (tail.Length > 0) Flush();
        open = false;
        given.Clear();
        at = 0;
        if (why == "refusal") declined = true;
        else if (why is not ("tool_use" or "pause_turn")) Answered = true;
    }

    private void Assistant(JsonElement e)
    {
        var message = e.Obj("message");
        var text = string.Concat(message.List("content").Where(c => c.Str("type") == "text").Select(c => c.Str("text")));
        if (e.Str("error") is { } kind)
        {
            var info = e.Obj("api_error_params").Obj("rate_limit_info");
            error = (kind, e.Str("api_error") ?? "", (int?)e.Num("api_error_status"), text, info.Time("resetsAt"), info.Str("rateLimitType") ?? "");
            return;
        }
        // Normally a repeat of what was streamed. After a broken stream Claude Code may fetch the answer in one piece instead.
        if (text.Length == 0 || Answered || e.Is("aborted") || message.Str("id") == streamed && streamed.Length > 0) return;
        Begin(message.Str("id") ?? "");
        Write(text);
        Close(message.Str("stop_reason") ?? (message.List("content").Any(c => c.Str("type") == "tool_use") ? "tool_use" : "end_turn"));
    }

    private void Result(JsonElement e)
    {
        if (declined && Failure is null && !AnyLine) Failure = Failure.Declined;
        else if (e.Is("is_error") && Failure is null)
        {
            var x = error ?? ("", "", (int?)e.Num("api_error_status"), e.Str("result") ?? "", null, "");
            Failure = Failure.From(x.Error, x.Api, x.Status, x.Words, Model, x.Resets ?? rejected.Resets, x.Limit.Length > 0 ? x.Limit : rejected.Limit, DateTimeOffset.Now);
        }
        // Without a stop reason but without an error either: what is there is the answer.
        else if (open && !Answered && tail.Length > 0) Flush();
        Spent = Bill(e);
        Answered = Over = true;
    }

    private Spent Bill(JsonElement e)
    {
        var models = e.Obj("model_usage_since_last_result").Fields().ToList();
        if (models.Count > 0)
        {
            var main = models.FirstOrDefault(m => m.Name == Model) is { Value.ValueKind: JsonValueKind.Object } own ? own : models.MaxBy(m => m.Value.Num("costUSD") ?? 0);
            int Sum(string name) => models.Sum(m => m.Value.Int(name));
            // The number of input tokens here counts the ones a web search read as well.
            return new(main.Name, Sum("inputTokens"), Sum("cacheReadInputTokens"), Sum("cacheCreationInputTokens"), Sum("outputTokens"), models.Sum(m => m.Value.Num("costUSD") ?? 0));
        }
        var u = e.Obj("usage");
        return new(Model, u.Int("input_tokens"), u.Int("cache_read_input_tokens"), u.Int("cache_creation_input_tokens"), u.Int("output_tokens"), -1);
    }

    private void Note(JsonElement usage)
    {
        var all = usage.Int("input_tokens") + usage.Int("cache_read_input_tokens") + usage.Int("cache_creation_input_tokens");
        if (all > 0) Context = all + usage.Int("output_tokens");
    }
}
