using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Cue.Core.Tests.Api;

/// <summary>What the client sent.</summary>
internal sealed record Asked(string Method, string Path, IReadOnlyDictionary<string, string> Headers, string Body, int Line)
{
    public JsonElement Json => JsonDocument.Parse(Body).RootElement;
}

/// <summary>
/// The API as far as Cue uses it, on a port of this PC. A plain socket, so that a connection can break in the middle of an answer and
/// a test can see the moment at which the client hangs up. The events have the shapes of the documentation
/// (platform.claude.com/docs/en/build-with-claude/streaming and .../tool-use/web-search-tool), read in December 2026.
/// </summary>
internal sealed class FakeApi : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentQueue<Func<Reply, Task>> answers = new();
    private int lines;

    public FakeApi()
    {
        listener.Start();
        _ = Task.Run(AcceptAsync);
    }

    public string Address => $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
    /// <summary>Requests for an answer, in the order in which they came.</summary>
    public ConcurrentQueue<Asked> Messages { get; } = new();
    /// <summary>The free calls that ask about a model.</summary>
    public ConcurrentQueue<Asked> Checks { get; } = new();
    public Func<Reply, Task> OnCheck { get; set; } = r => r.Json(200, """{"type":"model","id":"claude-haiku-5-5","display_name":"Claude Haiku 5.5","created_at":"2026-10-01T00:00:00Z","max_input_tokens":1000000,"max_tokens":64000}""");
    /// <summary>How many connections were opened.</summary>
    public int Lines => lines;

    public FakeApi Then(Func<Reply, Task> answer) { answers.Enqueue(answer); return this; }
    public FakeApi Then(params string[] events) => Then(r => r.Stream(events));
    public FakeApi Error(int status, string type, string? headers = null, string details = "") =>
        Then(r => r.Json(status, $$$"""{"type":"error","error":{"type":"{{{type}}}","message":"words of the server"{{{details}}}},"request_id":"req_1"}""", headers));

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await listener.AcceptTcpClientAsync(stop.Token);
                var line = Interlocked.Increment(ref lines);
                _ = Task.Run(() => ServeAsync(client, line));
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }

    private async Task ServeAsync(TcpClient client, int line)
    {
        using var _ = client;
        client.NoDelay = true;
        try
        {
            var net = client.GetStream();
            while (await ReadAsync(net, line) is { } asked)
            {
                var reply = new Reply(net, stop.Token);
                if (asked.Path.StartsWith("/v1/models", StringComparison.Ordinal)) { Checks.Enqueue(asked); await OnCheck(reply); }
                else
                {
                    Messages.Enqueue(asked);
                    if (!answers.TryDequeue(out var answer)) answer = r => r.Json(500, """{"type":"error","error":{"type":"api_error","message":"the test has no more answers"}}""");
                    await answer(reply);
                }
                if (reply.Broken) return;
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
    }

    private async Task<Asked?> ReadAsync(NetworkStream net, int line)
    {
        var head = new StringBuilder();
        var one = new byte[1];
        while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            if (await net.ReadAsync(one, stop.Token) == 0) return null;
            head.Append((char)one[0]);
        }
        var rows = head.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var headers = rows.Skip(1).Select(r => r.Split(':', 2)).ToDictionary(p => p[0].Trim(), p => p[1].Trim(), StringComparer.OrdinalIgnoreCase);
        byte[] body;
        if (headers.TryGetValue("Content-Length", out var length)) await net.ReadExactlyAsync(body = new byte[int.Parse(length)], stop.Token);
        else if (headers.ContainsKey("Transfer-Encoding")) body = await ChunksAsync(net);
        else body = [];
        var first = rows[0].Split(' ');
        return new(first[0], first[1], headers, Encoding.UTF8.GetString(body), line);
    }

    private async Task<byte[]> ChunksAsync(NetworkStream net)
    {
        var all = new MemoryStream();
        while (true)
        {
            var size = Convert.ToInt32(await RowAsync(net), 16);
            var part = new byte[size + 2];
            await net.ReadExactlyAsync(part, stop.Token);
            if (size == 0) return all.ToArray();
            all.Write(part, 0, size);
        }
    }

    private async Task<string> RowAsync(NetworkStream net)
    {
        var row = new StringBuilder();
        var one = new byte[1];
        while (!row.ToString().EndsWith("\r\n", StringComparison.Ordinal)) { await net.ReadExactlyAsync(one, stop.Token); row.Append((char)one[0]); }
        return row.ToString().Trim();
    }

    public void Dispose() { stop.Cancel(); listener.Dispose(); }

    // ---- The events of a stream ----

    public static string Start(int input = 25, int read = 0, int write = 0, int output = 1) =>
        $$$$"""{"type":"message_start","message":{"id":"msg_1nZdL29xx5MUA1yADyHTEsnR8uuvGzszyY","type":"message","role":"assistant","content":[],"model":"claude-haiku-5-5","stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":{{{{input}}}},"cache_creation_input_tokens":{{{{write}}}},"cache_read_input_tokens":{{{{read}}}},"output_tokens":{{{{output}}}}}}}""";
    public static string Open(int index, string block) => $$$"""{"type":"content_block_start","index":{{{index}}},"content_block":{{{block}}}}""";
    public static string OpenText(int index = 0) => Open(index, """{"type":"text","text":""}""");
    public static string Delta(int index, string delta) => $$$"""{"type":"content_block_delta","index":{{{index}}},"delta":{{{delta}}}}""";
    public static string Text(string text, int index = 0) => Delta(index, $$$"""{"type":"text_delta","text":{{{JsonSerializer.Serialize(text)}}}}""");
    public static string Shut(int index = 0) => $$$"""{"type":"content_block_stop","index":{{{index}}}}""";
    public static string End(string why = "end_turn", int output = 15, string usage = "", string details = "null") =>
        $$$"""{"type":"message_delta","delta":{"stop_reason":"{{{why}}}","stop_sequence":null,"stop_details":{{{details}}}},"usage":{"output_tokens":{{{output}}}{{{usage}}}}}""";
    public const string Stop = """{"type":"message_stop"}""", Ping = """{"type": "ping"}""", Overloaded = """{"type": "error", "error": {"type": "overloaded_error", "message": "Overloaded"}}""";
    /// <summary>Thinking comes without its words, only signed.</summary>
    public static string[] Thought(string signature, int index = 0) =>
        [Open(index, """{"type":"thinking","thinking":"","signature":""}"""), Delta(index, """{"type":"thinking_delta","thinking":""}"""), Delta(index, $$$"""{"type":"signature_delta","signature":"{{{signature}}}"}"""), Shut(index)];
    /// <summary>A whole small answer.</summary>
    public static string[] Says(params string[] pieces) => [Start(), OpenText(), Ping, .. pieces.Select(p => Text(p)), Shut(), End(), Stop];
}

/// <summary>One answer, written piece by piece.</summary>
internal sealed class Reply(NetworkStream net, CancellationToken stop)
{
    public bool Broken { get; private set; }

    public async Task Json(int status, string body, string? headers = null) =>
        await Raw($"HTTP/1.1 {status} X\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n{(headers is null ? "" : headers + "\r\n")}\r\n{body}");

    public Task Head() => Raw("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream; charset=utf-8\r\nTransfer-Encoding: chunked\r\n\r\n");

    public async Task Send(params string[] events)
    {
        foreach (var e in events)
        {
            var text = $"event: {JsonDocument.Parse(e).RootElement.GetProperty("type").GetString()}\ndata: {e}\n\n";
            await Raw($"{Encoding.UTF8.GetByteCount(text):x}\r\n{text}\r\n");
        }
    }

    public async Task Stream(string[] events) { await Head(); await Send(events); await End(); }

    public Task End() => Raw("0\r\n\r\n");

    /// <summary>The connection is gone, without a goodbye.</summary>
    public void Drop() { Broken = true; net.Socket.LingerState = new(true, 0); net.Socket.Close(); }

    /// <summary>Completes when the client hangs up.</summary>
    public async Task Gone()
    {
        Broken = true;
        try { while (await net.ReadAsync(new byte[64], stop) > 0) { } } catch (IOException) { }
    }

    private Task Raw(string text) => net.WriteAsync(Encoding.UTF8.GetBytes(text), stop).AsTask();
}
