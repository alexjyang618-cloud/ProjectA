using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Cue.Core.Claude;

namespace Cue.Core.Tests.Claude;

/// <summary>A pretend claude process in memory. It speaks the same stream as the real one and does what each test tells it.</summary>
internal sealed class FakeClaude : IChild
{
    private readonly Pipe stdin = new(), stdout = new(), stderr = new();
    private readonly SemaphoreSlim writing = new(1, 1);
    private readonly World world;
    private TaskCompletionSource? interrupt;
    private int exited;

    public FakeClaude(World world, LaunchSpec spec)
    {
        (this.world, Spec) = (world, spec);
        (Input, Output, Errors) = (stdin.Writer.AsStream(), stdout.Reader.AsStream(), stderr.Reader.AsStream());
        _ = Task.Run(ListenAsync);
    }

    public LaunchSpec Spec { get; }
    public Stream Input { get; }
    public Stream Output { get; }
    public Stream Errors { get; }
    public bool HasExited => Volatile.Read(ref exited) != 0;
    public ConcurrentQueue<string> Seen { get; } = new();
    public int Clears, Interrupts, Turns;
    public double Total;

    public void Kill() => Exit();
    public void Dispose() => Exit();

    public void Exit(string? error = null)
    {
        if (Interlocked.Exchange(ref exited, 1) != 0) return;
        if (error is not null) stderr.Writer.WriteAsync(Encoding.UTF8.GetBytes(error + "\n")).AsTask().Wait(1000);
        stderr.Writer.Complete();
        stdout.Writer.Complete();
        stdin.Reader.Complete();
        interrupt?.TrySetResult();
    }

    private async Task ListenAsync()
    {
        using var reader = new StreamReader(stdin.Reader.AsStream(), new UTF8Encoding(false));
        if (world.LoadMs > 0) await Task.Delay(world.LoadMs);
        try
        {
            while (await reader.ReadLineAsync() is { } line)
            {
                using var doc = JsonDocument.Parse(line);
                var e = doc.RootElement;
                if (e.Str("type") == "control_request")
                {
                    var what = e.Obj("request").Str("subtype");
                    if (what == "initialize" && world.DieAtStart is { } last) { Exit(last); return; }
                    if (what == "interrupt")
                    {
                        Interlocked.Increment(ref Interrupts);
                        if (world.IgnoresInterrupt) continue;
                        await Send(Answer(e.Str("request_id")!));
                        interrupt?.TrySetResult();
                        continue;
                    }
                    await Send(Answer(e.Str("request_id")!, what == "initialize" ? world.Version : null));
                    continue;
                }
                var content = e.Obj("message").List("content").ToList();
                var text = content.Single(c => c.Str("type") == "text").Str("text")!;
                if (text == "/clear")
                {
                    if (world.CannotClear) { await Send("""{"type":"result","subtype":"success","is_error":false,"result":"Unknown command: /clear","total_cost_usd":0}"""); continue; }
                    Interlocked.Increment(ref Clears);
                    Total = 0;
                    await Send("""{"type":"conversation_reset","trigger":"clear"}""", """{"type":"result","subtype":"success","is_error":false,"num_turns":0,"total_cost_usd":0,"usage":{}}""");
                    continue;
                }
                Seen.Enqueue(text);
                Interlocked.Increment(ref Turns);
                interrupt = new(TaskCreationOptions.RunContinuationsAsynchronously);
                var turn = world.Turns.TryDequeue(out var t) ? t : f => world.Otherwise(f, text);
                _ = Task.Run(async () =>
                {
                    try { await turn(this); }
                    catch (Exception x) when (x is InvalidOperationException or OperationCanceledException or IOException) { }
                });
            }
        }
        catch (Exception x) when (x is InvalidOperationException or IOException or OperationCanceledException) { }
        Exit();
    }

    private static string Answer(string id, string? version = null) =>
        $$$$$"""{"type":"control_response","response":{"subtype":"success","request_id":"{{{{{id}}}}}","response":{{{{{(version is null ? "{}" : $$"""{"claude_code_version":"{{version}}"}""")}}}}}}}""";

    // ---- What a turn can do ----

    public bool Interrupted => interrupt?.Task.IsCompleted == true;

    public async Task Send(params string[] lines)
    {
        foreach (var l in lines) await Raw(Encoding.UTF8.GetBytes(l + "\n"));
    }

    public async Task Raw(byte[] bytes)
    {
        await writing.WaitAsync();
        try { await stdout.Writer.WriteAsync(bytes); }
        finally { writing.Release(); }
    }

    public Task Start(string id = "m1") => Send($$$$$"""{"type":"stream_event","event":{"type":"message_start","message":{"id":"{{{{{id}}}}}","usage":{"input_tokens":{{{{{world.Context}}}}}}}}}""", """{"type":"stream_event","event":{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}}""");
    public Task Text(string text) => Send($$$$$"""{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":{{{{{JsonSerializer.Serialize(text)}}}}}}}}""");
    public Task Stop(string? why = "end_turn") => Send($$$$$"""{"type":"stream_event","event":{"type":"message_delta","delta":{"stop_reason":{{{{{JsonSerializer.Serialize(why)}}}}}},"usage":{"output_tokens":5}}}""", """{"type":"stream_event","event":{"type":"message_stop"}}""");

    public Task Result(double dollars = 0.001)
    {
        Total += dollars;
        return Send(FormattableString.Invariant($$$$$"""{"type":"result","subtype":"success","is_error":false,"total_cost_usd":{{{{{Total}}}}},"usage":{"input_tokens":7,"output_tokens":5}}"""));
    }

    /// <summary>A whole ordinary answer in small pieces, which can be interrupted between any two.</summary>
    public async Task Say(string text, int pieceMs = 0, int piece = 7)
    {
        await Start();
        for (var i = 0; i < text.Length; i += piece)
        {
            if (pieceMs > 0) await Task.WhenAny(Task.Delay(pieceMs), interrupt!.Task);
            if (Interrupted) { await Cut(); return; }
            await Text(text.Substring(i, Math.Min(piece, text.Length - i)));
        }
        await Stop();
        await Result();
    }

    /// <summary>What the real one sends when a turn is interrupted.</summary>
    public async Task Cut()
    {
        await Stop(null);
        await Send("""{"type":"user","message":{"role":"user","content":[{"type":"text","text":"[Request interrupted by user]"}]}}""", """{"type":"result","subtype":"error_during_execution","is_error":true,"total_cost_usd":0,"usage":{}}""");
    }

    /// <summary>Says nothing until it is interrupted.</summary>
    public async Task Hang()
    {
        await interrupt!.Task;
        if (!HasExited) await Cut();
    }

    public async Task Replay(string name) { foreach (var l in Streams.Lines(name)) await Send(l); }
}

/// <summary>What the pretend processes do, and which were started.</summary>
internal sealed class World
{
    public ConcurrentQueue<Func<FakeClaude, Task>> Turns { get; } = new();
    /// <summary>What a turn does when nothing waits in Turns. It gets what the process was told.</summary>
    public Func<FakeClaude, string, Task> Otherwise { get; set; } = (f, _) => f.Say("say \"ok\"\n");
    public ConcurrentQueue<FakeClaude> Started { get; } = new();
    public string? DieAtStart { get; set; }
    public bool IgnoresInterrupt { get; set; }
    public bool CannotClear { get; set; }
    public bool? SignedIn { get; set; } = true;
    public bool Installed { get; set; } = true;
    public int LoadMs { get; set; }
    /// <summary>What it says about its version when it is loaded. Null: nothing, like the ones before.</summary>
    public string? Version { get; set; }
    /// <summary>What "claude --version" says.</summary>
    public string? VersionAsked { get; set; }
    public int Context { get; set; } = 1000;
    public int Alive => Started.Count(f => !f.HasExited);

    /// <summary>The path must exist, because the brain checks that the program is still there.</summary>
    public BrainWorld ForBrain() => new()
    {
        Find = () => Installed ? typeof(World).Assembly.Location : null,
        Start = spec => { var f = new FakeClaude(this, spec); Started.Enqueue(f); return f; },
        Version = (_, _) => Task.FromResult(VersionAsked),
        Status = (exe, _) => Task.FromResult(new ClaudeStatus(exe, SignedIn)),
    };
}

/// <summary>Streams recorded from the real Claude Code, without ids.</summary>
internal static class Streams
{
    private static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    /// <summary>The reset time in the recordings moves to two hours from now.</summary>
    public static string[] Lines(string name) => [.. File.ReadAllLines(Path.Combine(Here(), "streams", name + ".jsonl"))
        .Select(l => System.Text.RegularExpressions.Regex.Replace(l, "\"resetsAt\":\\d+", $"\"resetsAt\":{DateTimeOffset.Now.AddHours(2).ToUnixTimeSeconds()}"))];

    public static (List<string> Lines, List<BrainActivity> Activity, TurnReader Reader) Read(IEnumerable<string> events)
    {
        List<string> lines = [];
        List<BrainActivity> activity = [];
        var reader = new TurnReader(lines.Add, a => { if (activity.Count == 0 || activity[^1] != a) activity.Add(a); });
        foreach (var e in events)
        {
            using var doc = JsonDocument.Parse(e);
            reader.Read(doc.RootElement);
        }
        return (lines, activity, reader);
    }
}
