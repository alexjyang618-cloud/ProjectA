using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Cue.Core.Claude;

/// <summary>
/// One warm claude process. It takes one turn at a time and keeps the conversation until ClearAsync.
/// Two threads of its own read its output and its errors; nothing here is called on the UI thread.
/// </summary>
internal sealed class ClaudeProcess
{
    private static readonly JsonWriterOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static int numbers;
    private readonly Lock gate = new();
    private readonly IChild child;
    private readonly SemaphoreSlim writing = new(1, 1);
    private readonly TaskCompletionSource<Failure?> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<Failure> gone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<string, TaskCompletionSource> asked = [];
    private readonly Queue<string> errors = new();
    private readonly Thread errorThread;
    private LiveTurn? current;
    private double total;
    private int asks, over;
    private bool reset;

    public ClaudeProcess(IChild child, LaunchSpec spec)
    {
        (this.child, Spec) = (child, spec);
        errorThread = new(ReadErrors) { IsBackground = true, Name = "claude errors" };
        errorThread.Start();
        new Thread(ReadOutput) { IsBackground = true, Name = "claude output" }.Start();
        // Answered from Claude Code itself as soon as it is loaded: it costs nothing, and tells that the process is up.
        _ = AskAsync("initialize");
    }

    public LaunchSpec Spec { get; }
    public long Born { get; } = Environment.TickCount64;
    /// <summary>Counts up, so the newest is known even when two start within one tick of the clock.</summary>
    public int Number { get; } = Interlocked.Increment(ref numbers);
    /// <summary>Completes with null when the process is loaded, or with the reason why it never will be.</summary>
    public Task<Failure?> Ready => ready.Task;
    /// <summary>Of Claude Code, such as "2.1.357". Known as soon as it is loaded; null when it does not say.</summary>
    public string? Version { get; private set; }
    public bool Alive => Volatile.Read(ref over) == 0;
    /// <summary>Requests served, and tokens in the conversation now.</summary>
    public int Requests { get; set; }
    public int Context { get; private set; }
    /// <summary>Whether the last conversation is gone. A process goes back to the pool while it is still being cleared.</summary>
    public Task<bool> Clean { get; set; } = Task.FromResult(true);
    /// <summary>A newer one is on its way; use this only when that is not ready.</summary>
    public bool Retiring { get; set; }

    /// <summary>Completes when the process is gone, with the reason.</summary>
    public Task<Failure> Gone => gone.Task;
    /// <summary>The rate_limit_info of each event.</summary>
    public event Action<JsonElement>? PlanSeen;

    // ---- Turns ----

    public LiveTurn Send(BrainTurn turn, TurnLimits limits, Action<BrainActivity>? activity, Action<TurnUsage>? used)
    {
        var live = new LiveTurn(limits, activity, used, Spec.Web);
        Post(live, Message(Guard(turn.Text), turn.Picture));
        return live;
    }

    /// <summary>
    /// Waits until the turn is over; stops it when Claude is still busy with it. False: it had to be ended with its process.
    /// Grace: when the caller has only read enough, Claude is usually at its last word, and finishing is cleaner than being interrupted.
    /// </summary>
    public Task<bool> SettleAsync(LiveTurn live, int graceMs = 0)
    {
        lock (gate) return live.Settling ??= Task.Run(() => SettleOnceAsync(live, graceMs));
    }

    private async Task<bool> SettleOnceAsync(LiveTurn live, int graceMs)
    {
        if (graceMs > 0 && !live.Over.IsCompleted) await Task.WhenAny(live.Over, Task.Delay(graceMs)).ConfigureAwait(false);
        if (live.Over.IsCompleted) return Alive;
        // Normally 5 ms for either: the result follows Claude's last word, and an interrupt is answered at once.
        var limit = Task.Delay(TimeSpan.FromSeconds(live.Answered ? 5 : 1.5));
        // The answer to the interrupt counts too: one that is still on its way could hit the next turn.
        var stopped = live.Answered ? Task.CompletedTask : AskAsync("interrupt");
        if (await Task.WhenAny(Task.WhenAll(live.Over, stopped), limit).ConfigureAwait(false) == limit)
        {
            Log.Info("claude", "did not stop, so it was ended");
            Kill(Failure.Stopped);
        }
        return Alive;
    }

    /// <summary>
    /// Starts a new, empty conversation. Measured: 7 ms, no cost, and nothing of the old one is left, also after an interrupted turn.
    /// False when this Claude Code cannot do it.
    /// </summary>
    public async Task<bool> ClearAsync(TimeSpan most)
    {
        reset = false;
        var live = new LiveTurn(TurnLimits.For(Tier.Quick, false), null, null);
        Post(live, Message("/clear", null));
        await Task.WhenAny(live.Over, Task.Delay(most)).ConfigureAwait(false);
        if (!live.Over.IsCompleted) { Kill(Failure.Stopped); return false; }
        if (!Alive || !reset || live.Failure is not null) return false;
        Context = 0;
        return true;
    }

    private void Post(LiveTurn live, byte[] message)
    {
        lock (gate)
        {
            if (Alive && current is null) current = live;
            else { live.Break(Failure.Stopped); return; }
        }
        _ = DeliverAsync(message);
    }

    /// <summary>In line for the input before this returns: an interrupt that is asked for right behind it must not get there first.</summary>
    private async Task DeliverAsync(byte[] message) { if (!await WriteAsync(message).ConfigureAwait(false)) Kill(Failure.Stopped); }

    /// <summary>A text that starts with a slash would be taken as a command of Claude Code.</summary>
    internal static string Guard(string text) => text.AsSpan().TrimStart().StartsWith("/") ? "Text: " + text : text;

    internal static byte[] Message(string text, Picture? picture)
    {
        // A character cut in half (some apps give such text) is not valid in JSON.
        text = Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text));
        var buffer = new ArrayBufferWriter<byte>(text.Length + (picture?.Jpeg.Length ?? 0) * 4 / 3 + 512);
        using (var w = new Utf8JsonWriter(buffer, Plain))
        {
            w.WriteStartObject();
            w.WriteString("type", "user");
            w.WriteStartObject("message");
            w.WriteString("role", "user");
            w.WriteStartArray("content");
            if (picture is not null)
            {
                w.WriteStartObject();
                w.WriteString("type", "image");
                w.WriteStartObject("source");
                w.WriteString("type", "base64");
                w.WriteString("media_type", "image/jpeg");
                w.WriteBase64String("data", picture.Jpeg);
                w.WriteEndObject();
                w.WriteEndObject();
            }
            w.WriteStartObject();
            w.WriteString("type", "text");
            w.WriteString("text", text);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return buffer.WrittenSpan.ToArray();
    }

    private Task AskAsync(string what)
    {
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string id;
        lock (gate) asked[id = $"cue-{++asks}"] = answer;
        if (!Alive) return Task.CompletedTask;
        _ = WriteAsync(Encoding.UTF8.GetBytes($$$"""{"type":"control_request","request_id":"{{{id}}}","request":{"subtype":"{{{what}}}"}}"""));
        return answer.Task;
    }

    /// <summary>A process that does not read its input would block us, so every write has a limit.</summary>
    private async Task<bool> WriteAsync(byte[] message)
    {
        if (!await writing.WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false)) return false;
        var write = Task.Run(() =>
        {
            try
            {
                child.Input.Write(message);
                child.Input.WriteByte((byte)'\n');
                child.Input.Flush();
                return true;
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException or NotSupportedException) { return false; }
            finally { writing.Release(); }
        });
        return await Task.WhenAny(write, Task.Delay(TimeSpan.FromSeconds(20))).ConfigureAwait(false) == write && await write.ConfigureAwait(false);
    }

    // ---- Reading ----

    private void ReadOutput()
    {
        LineBytes.Pump(child.Output, line =>
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                Read(doc.RootElement);
            }
            catch (JsonException) { }
            catch (Exception e) { Log.Error("claude output", e); }
        });
        if (!Alive) return;
        errorThread.Join(500);
        List<string> last;
        lock (errors) last = [.. errors];
        Kill(Failure.FromExit(last));
    }

    private void Read(JsonElement e)
    {
        LiveTurn? turn;
        switch (e.Str("type"))
        {
            case "control_response":
                TaskCompletionSource? answer;
                lock (gate) asked.Remove(e.Obj("response").Str("request_id") ?? "", out answer);
                answer?.TrySetResult();
                Version ??= e.Obj("response").Obj("response").Str("claude_code_version");
                ready.TrySetResult(null);
                return;
            case "conversation_reset": reset = true; return;
            case "rate_limit_event": PlanSeen?.Invoke(e.Obj("rate_limit_info")); break;
        }
        lock (gate) turn = current;
        if (turn is null) return;
        // Free before the caller hears of it: the next turn may come at once.
        var end = e.Str("type") == "result";
        if (end) lock (gate) current = null;
        var before = total;
        if (end && e.Num("total_cost_usd") is { } t) total = t;
        // Counts up over the life of the process, and starts again at 0 after a clear.
        turn.Read(e, () => total >= before ? total - before : total);
        if (turn.Context > 0) Context = turn.Context;
    }

    private void ReadErrors()
    {
        LineBytes.Pump(child.Errors, line =>
        {
            var text = Encoding.UTF8.GetString(line.Span[..Math.Min(line.Length, 400)]).Trim();
            if (text.Length == 0) return;
            lock (errors)
            {
                errors.Enqueue(text);
                while (errors.Count > 10) errors.Dequeue();
            }
        }, 1024 * 1024);
    }

    // ---- The end ----

    /// <summary>Lets it leave by itself (it does within 20 ms when its input ends) and makes sure that it does.</summary>
    public void Close()
    {
        if (!Finish(Failure.Stopped)) return;
        _ = Task.Run(async () =>
        {
            try { child.Input.Close(); } catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
            for (var i = 0; i < 20 && !child.HasExited; i++) await Task.Delay(100).ConfigureAwait(false);
            Bury();
        });
    }

    /// <summary>Returns at once; Windows may need a moment to end it.</summary>
    public void Kill(Failure why)
    {
        if (Finish(why)) _ = Task.Run(Bury);
    }

    /// <summary>For when Cue itself is closing.</summary>
    public void KillNow()
    {
        Finish(Failure.Stopped);
        child.Kill();
    }

    private void Bury()
    {
        child.Kill();
        // The reading threads see the end of their streams before those go away.
        Thread.Sleep(50);
        try { child.Dispose(); } catch (Exception e) when (e is IOException or InvalidOperationException) { }
    }

    private bool Finish(Failure why)
    {
        if (Interlocked.Exchange(ref over, 1) != 0) return false;
        LiveTurn? turn;
        List<TaskCompletionSource> open;
        lock (gate) { (turn, current) = (current, null); open = [.. asked.Values]; asked.Clear(); }
        turn?.Break(why);
        foreach (var o in open) o.TrySetResult();
        ready.TrySetResult(why);
        gone.TrySetResult(why);
        return true;
    }
}
