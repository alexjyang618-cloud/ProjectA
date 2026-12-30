using System.Net.Http.Headers;
using Anthropic;
using Anthropic.Core;

namespace Cue.Core.Api;

/// <summary>
/// The one line to the API, kept open between requests: opening it takes about 100 ms. The address is always given: otherwise a
/// variable of the owner's environment (ANTHROPIC_BASE_URL) could send the key somewhere else.
/// </summary>
internal sealed class ApiConnection : IDisposable
{
    public const string Address = "https://api.anthropic.com";

    /// <summary>The library does not hand on what the server says about waiting. The task that asks puts a note here, and it is filled in.</summary>
    private static readonly AsyncLocal<Note?> asking = new();
    public sealed class Note { public TimeSpan? RetryAfter { get; set; } }

    private readonly Lock gate = new();
    private readonly string address;
    private readonly HttpClient http;
    private (string Key, AnthropicClient Client)? made;

    public ApiConnection(string address = Address)
    {
        this.address = address;
        http = new(new Listener(new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(4),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(5),
            PooledConnectionLifetime = TimeSpan.FromMinutes(30),
            // A stopped answer is not read to its end.
            ResponseDrainTimeout = TimeSpan.FromMilliseconds(100),
        }))
        { Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <summary>A new key gives a new client on the same line.</summary>
    public AnthropicClient With(string key)
    {
        lock (gate)
        {
            if (made is { } m && m.Key == key) return m.Client;
            // Its own retries are off: they could wait for minutes when the server asks for it, and nobody would see that they do.
            var client = new AnthropicClient(new ClientOptions { ApiKey = key, BaseUrl = address, HttpClient = http, MaxRetries = 0, Timeout = TimeSpan.FromMinutes(10), OpenTelemetry = false });
            made = (key, client);
            return client;
        }
    }

    public static void Listen(Note note) => asking.Value = note;

    public void Dispose() => http.Dispose();

    private sealed class Listener(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var note = asking.Value;
            var answer = await base.SendAsync(request, ct).ConfigureAwait(false);
            if (note is not null && !answer.IsSuccessStatusCode) note.RetryAfter = Wait(answer.Headers.RetryAfter);
            return answer;
        }

        private static TimeSpan? Wait(RetryConditionHeaderValue? said) => said?.Delta ?? (said?.Date is { } at ? at - DateTimeOffset.UtcNow : null);
    }
}
