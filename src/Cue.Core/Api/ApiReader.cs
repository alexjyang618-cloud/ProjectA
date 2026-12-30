using System.Text;
using Anthropic.Core;
using Anthropic.Models.Messages;
using Cue.Core.Claude;

namespace Cue.Core.Api;

/// <summary>Turns the events of one answer into whole lines, what Claude is doing, and the bill. The counterpart of TurnReader.</summary>
internal sealed class ApiReader(Action<BrainActivity>? activity)
{
    private readonly Queue<string> lines = [];
    private readonly StringBuilder tail = new(), said = new();
    private BrainActivity? doing;
    private long input, cacheRead, cacheWrite, output, searches, written;

    /// <summary>The server has taken the request: from here on it costs something.</summary>
    public bool Started { get; private set; }
    public bool AnyText { get; private set; }
    public bool AnyLine { get; private set; }
    public bool UsingTool { get; private set; }
    /// <summary>The answer is complete, whatever the reason.</summary>
    public bool Over { get; private set; }
    public StopReason? Why { get; private set; }
    /// <summary>What was given out, line by line.</summary>
    public string Said => said.ToString();

    public bool Next(out string? line) => lines.TryDequeue(out line);

    public void Read(RawMessageStreamEvent e)
    {
        if (e.TryPickStart(out var start))
        {
            Started = true;
            var u = start.Message.Usage;
            if (u is null) return;
            (input, cacheRead, cacheWrite, output) = (u.InputTokens, u.CacheReadInputTokens ?? 0, u.CacheCreationInputTokens ?? 0, u.OutputTokens);
        }
        else if (e.TryPickContentBlockStart(out var block))
        {
            if (tail.Length > 0 && !UsingTool) Flush();
            var kind = block.ContentBlock;
            UsingTool = kind.TryPickServerToolUse(out _);
            if (UsingTool) Busy(BrainActivity.Searching);
            else if (kind.TryPickThinking(out _) || kind.TryPickRedactedThinking(out _)) Busy(BrainActivity.Thinking);
        }
        else if (e.TryPickContentBlockDelta(out var delta))
        {
            if (delta.Delta.TryPickText(out var text)) Write(text.Text);
            else if (delta.Delta.TryPickInputJson(out var json)) written += json.PartialJson.Length;
        }
        else if (e.TryPickDelta(out var end)) Close(end);
        else if (e.TryPickStop(out _)) Over = true;
    }

    private void Write(string text)
    {
        if (text.Length == 0) return;
        AnyText = true;
        written += text.Length;
        Busy(BrainActivity.Writing);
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
        said.Append(whole).Append('\n');
        AnyLine = true;
        lines.Enqueue(whole);
    }

    private void Close(RawMessageDeltaEvent end)
    {
        // These count the whole answer so far, not what is new.
        if (end.Usage is { } u)
            (input, cacheRead, cacheWrite, output, searches) = (u.InputTokens ?? input, u.CacheReadInputTokens ?? cacheRead, u.CacheCreationInputTokens ?? cacheWrite, Math.Max(output, u.OutputTokens), u.ServerToolUse?.WebSearchRequests ?? searches);
        if (end.Delta.StopReason is not { } why) return;
        Why = why.Value();
        // Cut short, the last line is not whole. Half a step must not be carried out.
        if (Why is StopReason.MaxTokens or StopReason.ModelContextWindowExceeded or StopReason.Refusal) tail.Clear();
        else if (tail.Length > 0) Flush();
    }

    private void Busy(BrainActivity what)
    {
        if (doing == what) return;
        doing = what;
        activity?.Invoke(what);
    }

    /// <summary>
    /// Null when the server never took the request. An answer that was stopped halfway has no final count, and is billed for what was
    /// written: about four letters are a token. What it thought until then is not in here.
    /// </summary>
    public TurnUsage? Bill(string model, double firstText, double total)
    {
        if (!Started) return null;
        var wrote = Why is null ? Math.Max(output, written / 4) : output;
        return new(model, (int)input, (int)cacheRead, (int)cacheWrite, (int)wrote, Prices.Dollars(model, input, cacheRead, cacheWrite, wrote, searches), firstText, total) { Billed = true };
    }
}
