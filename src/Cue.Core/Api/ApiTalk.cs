using System.Diagnostics;
using System.Runtime.CompilerServices;
using Anthropic.Models.Messages;
using Cue.Core.Claude;

namespace Cue.Core.Api;

/// <summary>
/// One request's conversation. The API remembers nothing, so each turn sends all earlier ones again; they are read from its cache.
///
/// What is kept after a turn: a whole answer exactly as it came, thinking included. Of one that was cut short, the lines that were given
/// out, because they may have been carried out. Of one without a line, nothing, not even the question. So the next turn is always sound.
/// </summary>
internal sealed class ApiTalk(ApiBrain brain, Tier tier, Task<string> prompt) : IBrainTalk, IBrainActivity, IEarlyTalk
{
    /// <summary>Only ever added to: the API checks that what was thought still stands in the conversation it came from.</summary>
    private readonly List<MessageParam> past = [];
    private bool counted;
    private volatile bool disposed;
    private readonly Lock billing = new();
    private bool ahead;
    /// <summary>The bills that came while nobody knew whether this is a request.</summary>
    private List<TurnUsage> unsure = [];

    public Tier Tier => tier;
    public TurnUsage? LastUsage { get; private set; }
    public event Action<BrainActivity>? Activity;

    public async IAsyncEnumerable<string> SendAsync(BrainTurn turn, [EnumeratorCancellation] CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ct.ThrowIfCancellationRequested();
        LastUsage = null;
        // Reading the key and packing a picture take a moment, and the caller may be on the window's thread.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        var rules = await prompt.WaitAsync(ct).ConfigureAwait(false);
        var question = Question(turn);
        var patience = brain.Times.Patience();
        var began = Stopwatch.GetTimestamp();
        while (true)
        {
            var why = brain.Client(out var client);
            TimeSpan? wait = null;
            if (client is not null)
            {
                var model = brain.Model(tier);
                await using var live = new ApiTurn(client, Ask(model, rules, question), model.Id, brain.Times.Limits(tier, turn.Picture is not null), began, Busy, ct);
                var whole = false;
                try
                {
                    while (true)
                    {
                        string? line = null;
                        try { line = await live.NextAsync().ConfigureAwait(false); }
                        catch (TurnFailed e) { why = e.Why; }
                        if (line is null) break;
                        yield return line;
                    }
                    whole = why is null;
                }
                finally
                {
                    // Also when the caller was cancelled or read enough.
                    Keep(question, live, whole, why);
                    if (live.Bill() is { } usage) Bill(usage);
                }
                if (why is not null && !live.AnyLine) wait = patience.Next(why, live.RetryAfter);
            }
            if (why is null)
            {
                brain.Worked();
                yield break;
            }
            if (wait is not { } pause)
            {
                brain.Failed(tier, why);
                throw why.ToException();
            }
            Log.Info("api", $"{tier}: {why.State}, trying again");
            Busy(BrainActivity.Retrying);
            await Task.Delay(pause, ct).ConfigureAwait(false);
        }
    }

    private static MessageParam Question(BrainTurn turn)
    {
        var parts = new List<ContentBlockParam>();
        // A picture first: Claude reads it better before the words about it.
        if (turn.Picture is { } p) parts.Add(new ImageBlockParam { Source = new Base64ImageSource { Data = Convert.ToBase64String(p.Jpeg), MediaType = MediaType.ImageJpeg } });
        parts.Add(new TextBlockParam { Text = turn.Text });
        return new UserMessageParam { Content = parts };
    }

    /// <summary>
    /// Two places are kept in the API's cache: the end of the rules, which every request of the next five minutes shares, and the end
    /// of the conversation, so that the next turn pays in full only for what is new.
    /// </summary>
    private MessageCreateParams Ask(ApiModel model, string rules, MessageParam question)
    {
        var ask = new MessageCreateParams
        {
            Model = model.Id, MaxTokens = model.MostOutput, Messages = [.. past, question], CacheControl = new CacheControlEphemeral(),
            System = new List<TextBlockParam> { new() { Text = rules, CacheControl = new CacheControlEphemeral() } },
        };
        return model.Effort is { } effort ? ask with { OutputConfig = new OutputConfig { Effort = effort } } : ask;
    }

    private void Keep(MessageParam question, ApiTurn live, bool whole, Failure? why)
    {
        // What Claude would not go on with must not be sent again.
        if (why == Failure.Declined) return;
        if (whole)
        {
            past.Add(question);
            // An empty answer cannot be sent back. Two questions in a row can.
            if (live.Said.Trim().Length > 0) past.Add(new AssistantMessageParam { Content = live.Answer.Content.Select(b => new ContentBlockParam(b.Json)).ToList() });
        }
        else if (live.Said.Trim() is { Length: > 0 } said)
        {
            past.Add(question);
            past.Add(new AssistantMessageParam { Content = said });
        }
    }

    private void Busy(BrainActivity what)
    {
        try { Activity?.Invoke(what); } catch (Exception e) { Log.Error("api activity", e); }
        brain.Busy(what);
    }

    public bool Ahead
    {
        get { lock (billing) return ahead; }
        set { lock (billing) ahead = value; if (!value) Settle(); }
    }

    private void Bill(TurnUsage usage)
    {
        LastUsage = usage;
        bool asked;
        lock (billing)
        {
            if (ahead && !disposed) { unsure.Add(usage); return; }
            // A head start that was dropped was no request, but it is on the owner's bill.
            asked = !counted && !ahead;
            counted = true;
        }
        brain.Bill(tier, usage, asked);
    }

    /// <summary>It is known now what those turns were for.</summary>
    private void Settle()
    {
        List<TurnUsage> had;
        lock (billing) (had, unsure) = (unsure, []);
        foreach (var usage in had) Bill(usage);
    }

    public ValueTask DisposeAsync()
    {
        lock (billing) disposed = true;
        Settle();
        return ValueTask.CompletedTask;
    }
}
