using System.Diagnostics;
using System.Text.Json;
using Cue.Core.Api;
using Cue.Core.Claude;
using static Cue.Core.Tests.Api.FakeApi;

namespace Cue.Core.Tests.Api;

/// <summary>The brain against a server on this PC. In the collection of the Claude Code tests, because both change what the network looks like, and the log.</summary>
[Collection("claude")]
public sealed class ApiBrainTests : IDisposable
{
    private sealed class Clock : IClock { public DateTime Now { get; set; } = DateTime.Now; }

    private const string Key = "sk-ant-api03-SECRET-of-the-owner_0123456789";
    private static readonly TimeSpan Ms = TimeSpan.FromMilliseconds(1);

    private readonly DataFolders folders = new(Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N"), "r"), Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N"), "l"));
    private readonly FakeApi api = new();
    private readonly UsageLedger ledger;
    private readonly List<BrainHealth> healths = [];
    private readonly List<BrainActivity> doing = [];
    private readonly List<string> log = [];
    private readonly List<Exception> thrown = [];
    private Settings settings = new() { Brain = "api" };
    private string? key = Key;
    private string prompt = "You control a PC.";
    private ApiBrain? brain;

    public ApiBrainTests()
    {
        Network.Pretend = () => true;
        Log.Sink = l => { lock (log) log.Add(l); };
        ledger = new(folders, new Clock());
    }

    /// <summary>Whatever a test did: the key is in no line of the log, no message and no file.</summary>
    public void Dispose()
    {
        brain?.Dispose();
        api.Dispose();
        Network.Pretend = null;
        Log.Sink = null;
        lock (log) Assert.DoesNotContain(log, l => l.Contains("SECRET", StringComparison.Ordinal));
        lock (healths) Assert.DoesNotContain(healths, h => h.Message.Contains("SECRET", StringComparison.Ordinal));
        Assert.DoesNotContain(thrown, e => e.ToString().Contains("SECRET", StringComparison.Ordinal) || e.ToString().Contains("words of the server", StringComparison.Ordinal));
        foreach (var d in new[] { folders.Roaming, folders.Local })
            if (Directory.Exists(d))
            {
                Assert.DoesNotContain(Directory.GetFiles(d, "*", SearchOption.AllDirectories), f => File.ReadAllText(f).Contains("SECRET", StringComparison.Ordinal));
                Directory.Delete(d, true);
            }
    }

    private static readonly TurnLimits Short = new(TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));

    private ApiBrain Brain(TurnLimits? limits = null, ApiTimes? times = null)
    {
        times ??= new() { Waits = [Ms, Ms, Ms] };
        if (limits is not null) times = times with { Limits = (_, _) => limits };
        brain = new(() => settings, () => key, () => prompt, ledger, api.Address, times);
        brain.HealthChanged += h => { lock (healths) healths.Add(h); };
        brain.Activity += a => { lock (doing) doing.Add(a); };
        return brain;
    }

    private static async Task<List<string>> Ask(IBrainTalk talk, string text, Picture? picture = null, CancellationToken ct = default)
    {
        List<string> lines = [];
        await foreach (var l in talk.SendAsync(new(text, picture), ct)) lines.Add(l);
        return lines;
    }

    /// <summary>What was given out before it failed, and with what.</summary>
    private async Task<(List<string> Lines, BrainException Why)> Fails(IBrainTalk talk, string text = "open it")
    {
        List<string> lines = [];
        var e = await Assert.ThrowsAsync<BrainException>(async () => { await foreach (var l in talk.SendAsync(new(text), CancellationToken.None)) lines.Add(l); });
        thrown.Add(e);
        return (lines, e);
    }

    private static JsonElement[] Said(Asked asked) => [.. asked.Json.GetProperty("messages").EnumerateArray()];
    private static string Words(JsonElement message) => message.GetProperty("content") is { ValueKind: JsonValueKind.String } s ? s.GetString()! : string.Concat(message.GetProperty("content").EnumerateArray().Where(b => b.GetProperty("type").GetString() == "text").Select(b => b.GetProperty("text").GetString()));
    private Asked Request(int i) => api.Messages.ElementAt(i);

    // ---- An answer ----

    [Fact]
    public async Task Lines_come_whole_wherever_the_stream_was_cut_and_the_bill_is_right()
    {
        api.Then(Start(100, 2600, 40), OpenText(), Ping, Text("{\"do\":\"cl"), Text("ick\"}\r"), Text("\n{\"do\":\"say\"}\n"), Text("\nlast"), Text(" one"), Shut(), End(output: 200), Stop);
        await using var talk = Brain().Begin(Tier.Quick);
        Assert.Equal(["{\"do\":\"click\"}", "{\"do\":\"say\"}", "", "last one"], await Ask(talk, "press ok"));

        var asked = Request(0);
        Assert.Equal(("POST", "/v1/messages", $"Bearer {Key}"), (asked.Method, asked.Path, asked.Headers["Authorization"]));
        var body = asked.Json;
        Assert.Equal(("claude-haiku-5-5", true, "medium"), (body.GetProperty("model").GetString(), body.GetProperty("stream").GetBoolean(), body.GetProperty("output_config").GetProperty("effort").GetString()));
        Assert.Equal("You control a PC.", body.GetProperty("system")[0].GetProperty("text").GetString());
        Assert.Equal("ephemeral", body.GetProperty("system")[0].GetProperty("cache_control").GetProperty("type").GetString());
        Assert.Equal("ephemeral", body.GetProperty("cache_control").GetProperty("type").GetString());
        foreach (var never in new[] { "thinking", "tools", "temperature", "top_p" }) Assert.False(body.TryGetProperty(never, out _), never);

        var used = talk.LastUsage!;
        Assert.Equal(("claude-haiku-5-5", 100, 2600, 40, 200, true), (used.Model, used.Input, used.CacheRead, used.CacheWrite, used.Output, used.Billed));
        Assert.Equal((100 * 0.10 + 2600 * 0.01 + 40 * 0.125 + 200 * 0.50) / 1e6, used.ApiDollars, 12);
        Assert.True(used.FirstTextMs > 0 && used.TotalMs >= used.FirstTextMs);
        Assert.Equal((1, 1), (ledger.Today.Requests, ledger.Today.Turns));
        Assert.Equal(ledger.Today.Dollars, ledger.Today.Billed);
        Assert.EndsWith("This is billed to your API account.", ledger.Summary());
        Assert.Equal([BrainState.Ready], healths.Select(h => h.State));
        Assert.Equal([BrainActivity.Writing], doing);
    }

    /// <summary>The same as through Claude Code (Conductor.Ahead.cs).</summary>
    [Fact]
    public async Task A_head_start_counts_as_a_request_only_when_it_becomes_one()
    {
        api.Then(Says("one")).Then(Says("two")).Then(Says("three"));
        var b = Brain();
        await using (var kept = b.Begin(Tier.Quick))
        {
            ((IEarlyTalk)kept).Ahead = true;
            await Ask(kept, "kept");
            Assert.Equal((0, 0), (ledger.Today.Requests, ledger.Today.Turns));
            ((IEarlyTalk)kept).Ahead = false;
            Assert.Equal((1, 1), (ledger.Today.Requests, ledger.Today.Turns));
            await Ask(kept, "its second turn");
        }
        Assert.Equal((1, 2), (ledger.Today.Requests, ledger.Today.Turns));
        await using (var dropped = b.Begin(Tier.Quick))
        {
            ((IEarlyTalk)dropped).Ahead = true;
            await Ask(dropped, "dropped");
        }
        // It was no request, but it is on the bill.
        Assert.Equal((1, 3), (ledger.Today.Requests, ledger.Today.Turns));
        Assert.Equal(ledger.Today.Dollars, ledger.Today.Billed);
    }

    [Fact]
    public async Task A_line_is_given_out_before_the_next_one_is_there()
    {
        var go = new TaskCompletionSource();
        api.Then(async r => { await r.Head(); await r.Send(Start(), OpenText(), Text("first\nsec")); await go.Task; await r.Send(Text("ond"), Shut(), End(), Stop); });
        await using var talk = Brain().Begin(Tier.Quick);
        await using var lines = talk.SendAsync(new("go"), CancellationToken.None).GetAsyncEnumerator();
        Assert.True(await lines.MoveNextAsync());
        Assert.Equal("first", lines.Current);
        go.SetResult();
        Assert.True(await lines.MoveNextAsync());
        Assert.Equal("second", lines.Current);
        Assert.False(await lines.MoveNextAsync());
    }

    [Fact]
    public async Task The_next_turn_carries_the_whole_conversation_and_the_thinking_unchanged()
    {
        api.Then([Start(), .. Thought("EqQBCgIYAhIM1gbcDa9GJwZA2b3hGgxBdjrkzLoky3dl1pkiMOYds"), OpenText(1), Text("one\ntwo", 1), Shut(1), End(), Stop]).Then(Says("three"));
        await using var talk = Brain().Begin(Tier.Quick);
        Assert.Equal(["one", "two"], await Ask(talk, "first question"));
        Assert.Equal([BrainActivity.Thinking, BrainActivity.Writing], doing);
        prompt = "Rules that changed meanwhile.";
        Assert.Equal(["three"], await Ask(talk, "second question"));

        var said = Said(Request(1));
        Assert.Equal(["user", "assistant", "user"], said.Select(m => m.GetProperty("role").GetString()));
        Assert.Equal(("first question", "second question"), (Words(said[0]), Words(said[2])));
        var answer = said[1].GetProperty("content");
        Assert.Equal(("thinking", "", "EqQBCgIYAhIM1gbcDa9GJwZA2b3hGgxBdjrkzLoky3dl1pkiMOYds"), (answer[0].GetProperty("type").GetString(), answer[0].GetProperty("thinking").GetString(), answer[0].GetProperty("signature").GetString()));
        Assert.Equal(("text", "one\ntwo"), (answer[1].GetProperty("type").GetString(), answer[1].GetProperty("text").GetString()));
        // What was sent before is sent again letter by letter, or the cache would not know it.
        Assert.Equal(Said(Request(0))[0].GetRawText(), said[0].GetRawText());
        Assert.Equal(Request(0).Json.GetProperty("system").GetRawText(), Request(1).Json.GetProperty("system").GetRawText());
        Assert.Equal("ephemeral", Request(1).Json.GetProperty("cache_control").GetProperty("type").GetString());
        // One request of the owner, two turns; and one line to the server did for both.
        Assert.Equal((1, 2, 1), (ledger.Today.Requests, ledger.Today.Turns, api.Lines));
    }

    [Fact]
    public async Task A_picture_goes_along_and_stays_in_the_conversation()
    {
        api.Then(Says("seen")).Then(Says("still"));
        await using var talk = Brain().Begin(Tier.Smart);
        byte[] jpeg = [0xFF, 0xD8, 1, 2, 3];
        await Ask(talk, "what is this", new Picture(jpeg, 10, 10, new(0, 0, 10, 10), true));
        await Ask(talk, "and now");
        foreach (var i in new[] { 0, 1 })
        {
            var parts = Said(Request(i))[0].GetProperty("content");
            var source = parts[0].GetProperty("source");
            Assert.Equal(("image", "base64", "image/jpeg", Convert.ToBase64String(jpeg)), (parts[0].GetProperty("type").GetString(), source.GetProperty("type").GetString(), source.GetProperty("media_type").GetString(), source.GetProperty("data").GetString()));
            Assert.Equal("what is this", parts[1].GetProperty("text").GetString());
        }
        Assert.Equal(("claude-sonnet-5-6", "low"), (Request(0).Json.GetProperty("model").GetString(), Request(0).Json.GetProperty("output_config").GetProperty("effort").GetString()));
    }

    [Fact]
    public async Task An_empty_answer_leaves_the_question_and_can_be_followed()
    {
        api.Then([Start(), .. Thought("abc"), End(), Stop]).Then(Says("yes"));
        await using var talk = Brain().Begin(Tier.Quick);
        Assert.Empty(await Ask(talk, "one"));
        Assert.Equal(["yes"], await Ask(talk, "two"));
        Assert.Equal([("user", "one"), ("user", "two")], Said(Request(1)).Select(m => (m.GetProperty("role").GetString()!, Words(m))));
    }

    // ---- Stopping ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancelling_hangs_up_at_once_and_the_talk_can_go_on(bool afterALine)
    {
        var gone = new TaskCompletionSource();
        var sent = new TaskCompletionSource();
        api.Then(async r =>
        {
            await r.Head();
            await r.Send(Start(1000), OpenText(), Text(afterALine ? "{\"do\":1}\nhalf a li" : "half a li"));
            sent.SetResult();
            await r.Gone();
            gone.SetResult();
        }).Then(Says("fine"));
        await using var talk = Brain().Begin(Tier.Quick);
        using var stop = new CancellationTokenSource();
        List<string> lines = [];
        var asking = Task.Run(async () => { await foreach (var l in talk.SendAsync(new("one"), stop.Token)) lines.Add(l); });
        await sent.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(100);
        var clock = Stopwatch.StartNew();
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking);
        var stopped = clock.ElapsedMilliseconds;
        await gone.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(stopped < 100, $"stopped after {stopped} ms");
        Assert.True(clock.ElapsedMilliseconds < 400, $"hung up after {clock.ElapsedMilliseconds} ms");
        Assert.Equal(afterALine ? ["{\"do\":1}"] : [], lines);
        // What was read and written until then is billed.
        Assert.Equal((1000, true), (talk.LastUsage!.Input, talk.LastUsage.ApiDollars > 0));

        Assert.Equal(["fine"], await Ask(talk, "two"));
        Assert.Equal(afterALine ? ["one", "{\"do\":1}", "two"] : ["two"], Said(Request(1)).Select(Words));
        Assert.DoesNotContain(healths, h => h.State != BrainState.Ready);
    }

    [Fact]
    public async Task A_silent_server_is_given_up_after_one_more_try()
    {
        Func<Reply, Task> silent = r => r.Gone();
        api.Then(silent).Then(silent);
        await using var talk = Brain(Short).Begin(Tier.Quick);
        var clock = Stopwatch.StartNew();
        var (_, why) = await Fails(talk);
        Assert.Equal((BrainState.Broken, Failure.Silent.Message), (why.State, why.Message));
        Assert.True(clock.ElapsedMilliseconds < 4000);
        Assert.Equal(2, api.Messages.Count);
    }

    // ---- What goes wrong ----

    [Theory]
    [InlineData(401, "authentication_error")]
    [InlineData(403, "permission_error")]
    public async Task A_refused_key_is_said_at_once_and_a_new_one_works_without_a_restart(int status, string type)
    {
        api.Error(status, type).Then(Says("hello"));
        await using var talk = Brain().Begin(Tier.Quick);
        var (_, why) = await Fails(talk);
        Assert.Equal((BrainState.SignedOut, "The API key was refused. Check it in Settings, This PC."), (why.State, why.Message));
        Assert.Equal(BrainState.SignedOut, brain!.Health.State);
        Assert.Single(api.Messages);
        key = "sk-ant-api03-SECRET-new";
        Assert.Equal(["hello"], await Ask(talk, "again"));
        Assert.Equal("Bearer sk-ant-api03-SECRET-new", Request(1).Headers["Authorization"]);
        Assert.Equal(BrainState.Ready, brain.Health.State);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("SECRET two\nlines")]
    public async Task Without_a_usable_key_nothing_is_sent(string? none)
    {
        key = none;
        await using var talk = Brain().Begin(Tier.Quick);
        var (_, why) = await Fails(talk);
        Assert.Equal(BrainState.SignedOut, why.State);
        Assert.Contains("Settings, This PC", why.Message);
        Assert.Equal(BrainState.SignedOut, (await brain!.CheckAsync()).State);
        Assert.Empty(api.Messages);
        Assert.Empty(api.Checks);
    }

    [Fact]
    public async Task A_limit_says_when_it_ends_and_ends_then()
    {
        api.Error(429, "rate_limit_error", "retry-after: 3");
        await using var talk = Brain().Begin(Tier.Quick);
        var (_, why) = await Fails(talk);
        Assert.Equal((BrainState.LimitReached, "Your API account takes no more requests right now. Try again in 3 seconds."), (why.State, why.Message));
        Assert.InRange((brain!.Health.LimitResets!.Value - DateTimeOffset.Now).TotalSeconds, 1, 3.1);
        Assert.Single(api.Messages);
        // It is about the key, not about a plan.
        Assert.False(ledger.Limited(Tier.Quick));
        for (var i = 0; i < 80 && brain.Health.State != BrainState.Ready; i++) await Task.Delay(100);
        Assert.Equal(BrainState.Ready, brain.Health.State);
    }

    [Fact]
    public async Task A_short_pause_that_is_asked_for_is_taken()
    {
        api.Error(429, "rate_limit_error", "retry-after: 1").Then(Says("ok"));
        await using var talk = Brain().Begin(Tier.Quick);
        Assert.Equal(["ok"], await Ask(talk, "go"));
        Assert.Contains(BrainActivity.Retrying, doing);
    }

    [Fact]
    public async Task The_spending_limit_and_an_empty_account_have_words_of_their_own()
    {
        api.Error(429, "rate_limit_error", null, ",\"details\":{\"error_code\":\"enforced_spend_limit_reached\"}").Error(402, "billing_error").Error(404, "not_found_error").Error(400, "invalid_request_error").Error(413, "request_too_large");
        settings = settings with { QuickModel = "claude-new-9" };
        await using var talk = Brain().Begin(Tier.Quick);
        var (_, spent) = await Fails(talk);
        Assert.Equal((BrainState.LimitReached, ApiFailure.SpendLimit.Message), (spent.State, spent.Message));
        Assert.Equal(ApiFailure.NoCredit.Message, (await Fails(talk)).Why.Message);
        Assert.Contains("\"claude-new-9\"", (await Fails(talk)).Why.Message);
        var before = brain!.Health;
        Assert.Equal(ApiFailure.Odd.Message, (await Fails(talk)).Why.Message);
        Assert.Equal(Failure.TooLong.Message, (await Fails(talk)).Why.Message);
        Assert.Equal(before, brain.Health);
        Assert.Equal(5, api.Messages.Count);
    }

    [Fact]
    public async Task An_overloaded_server_is_tried_again_and_the_owner_sees_it()
    {
        api.Error(529, "overloaded_error").Error(500, "api_error").Then(r => r.Stream([Overloaded])).Then(Says("at last"));
        await using var talk = Brain().Begin(Tier.Quick);
        Assert.Equal(["at last"], await Ask(talk, "go"));
        Assert.Equal((4, 1), (api.Messages.Count, ledger.Today.Turns));
        Assert.Contains(BrainActivity.Retrying, doing);
        Assert.Single(Said(Request(3)));
        Assert.Equal([BrainState.Ready], healths.Select(h => h.State));
    }

    [Fact]
    public async Task And_given_up_after_about_four_seconds()
    {
        for (var i = 0; i < 9; i++) api.Error(529, "overloaded_error");
        await using var talk = Brain(times: new()).Begin(Tier.Quick);
        var clock = Stopwatch.StartNew();
        var (_, why) = await Fails(talk);
        Assert.Equal((BrainState.Broken, Failure.Busy.Message), (why.State, why.Message));
        Assert.InRange(clock.Elapsed.TotalSeconds, 3.3, 5.5);
        Assert.Equal(4, api.Messages.Count);
    }

    [Fact]
    public async Task A_connection_that_drops_before_a_line_is_made_again()
    {
        api.Then(async r => { await r.Head(); await r.Send(Start(), OpenText(), Text("half a l")); await Task.Delay(100); r.Drop(); }).Then(Says("whole"));
        await using var talk = Brain().Begin(Tier.Quick);
        Assert.Equal(["whole"], await Ask(talk, "go"));
        Assert.Single(Said(Request(1)));
        // The half answer costs as well.
        Assert.Equal((1, 2), (ledger.Today.Requests, ledger.Today.Turns));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task After_a_line_it_is_not_since_that_may_have_been_done(int how)
    {
        api.Then(async r =>
        {
            await r.Head();
            await r.Send(Start(), OpenText(), Text("{\"do\":1}\n{\"do\""));
            // Cut off; ended politely in the middle; or an error of the server's own.
            if (how == 0) { await Task.Delay(100); r.Drop(); } else if (how == 1) await r.End(); else { await r.Send(Overloaded); await r.End(); }
        }).Then(Says("next"));
        await using var talk = Brain().Begin(Tier.Quick);
        var (lines, why) = await Fails(talk, "one");
        Assert.Equal(["{\"do\":1}"], lines);
        Assert.Equal((BrainState.Broken, Failure.BrokeOff.Message), (why.State, why.Message));
        Assert.Single(api.Messages);
        Assert.Equal(["next"], await Ask(talk, "two"));
        Assert.Equal([("user", "one"), ("assistant", "{\"do\":1}"), ("user", "two")], Said(Request(1)).Select(m => (m.GetProperty("role").GetString()!, Words(m))));
    }

    [Fact]
    public async Task Without_a_network_it_says_so_and_notices_when_it_is_back()
    {
        api.Dispose();
        Network.Pretend = () => false;
        var closed = Brain(times: new() { Waits = [Ms], Look = TimeSpan.FromMilliseconds(100) });
        await using var talk = closed.Begin(Tier.Quick);
        var (_, why) = await Fails(talk);
        Assert.Equal((BrainState.Offline, Failure.Offline.Message), (why.State, why.Message));
        Assert.Equal(BrainState.Offline, closed.Health.State);
    }

    [Fact]
    public async Task Offline_ends_by_itself()
    {
        var down = true;
        api.OnCheck = async r => { if (down) r.Drop(); else await r.Json(200, """{"type":"model","id":"claude-haiku-5-5"}"""); };
        var b = Brain(times: new() { Look = TimeSpan.FromMilliseconds(100) });
        Assert.Equal(BrainState.Offline, (await b.CheckAsync()).State);
        down = false;
        for (var i = 0; i < 100 && b.Health.State != BrainState.Ready; i++) await Task.Delay(50);
        Assert.Equal(BrainState.Ready, b.Health.State);
    }

    [Fact]
    public async Task What_Claude_declines_is_said_and_not_sent_again()
    {
        api.Then(Start(), OpenText(), Text("I can"), Shut(), End("refusal", details: """{"type":"refusal","category":"cyber","explanation":"no"}"""), Stop).Then(Says("sure"));
        await using var talk = Brain().Begin(Tier.Quick);
        var (lines, why) = await Fails(talk, "bad");
        Assert.Empty(lines);
        Assert.Equal((BrainState.Broken, Failure.Declined.Message), (why.State, why.Message));
        Assert.Equal(BrainState.Starting, brain!.Health.State);
        Assert.Equal(["sure"], await Ask(talk, "good"));
        Assert.Equal("good", Words(Assert.Single(Said(Request(1)))));
    }

    [Fact]
    public async Task An_answer_that_is_too_long_gives_its_whole_lines_and_not_the_half_one()
    {
        api.Then(Start(), OpenText(), Text("{\"do\":1}\n{\"do\":\"del"), Shut(), End("max_tokens"), Stop);
        await using var talk = Brain().Begin(Tier.Quick);
        var (lines, why) = await Fails(talk);
        Assert.Equal(["{\"do\":1}"], lines);
        Assert.Equal((BrainState.Broken, Failure.TooLong.Message), (why.State, why.Message));
        Assert.Equal(15, talk.LastUsage!.Output);
        Assert.DoesNotContain(healths, h => h.State == BrainState.Broken);
    }

    // ---- Looking things up ----

    private static string[] Search(string why = "end_turn") =>
    [
        Start(2679), OpenText(), Text("I'll look that up."), Shut(),
        Open(1, """{"type":"server_tool_use","id":"srvtoolu_014hJH82Qum7Td6UV8gDXThB","name":"web_search","input":{},"caller":{"type":"direct"}}"""),
        Delta(1, """{"type":"input_json_delta","partial_json":""}"""), Delta(1, """{"type":"input_json_delta","partial_json":"{\"query\": \"weather NYC today\"}"}"""), Shut(1),
        Open(2, """{"type":"web_search_tool_result","tool_use_id":"srvtoolu_014hJH82Qum7Td6UV8gDXThB","caller":{"type":"direct"},"content":[{"type":"web_search_result","title":"Weather \"now\"\n in New York","url":"https://world-weather.info/a/","encrypted_content":"Ev0D","page_age":null},{"type":"web_search_result","title":"Wetter für morgen","url":"https://example.com/b","encrypted_content":"Ev0E","page_age":"2 days ago"}]}"""), Shut(2),
        OpenText(3), Text("It is ", 3), Shut(3),
        Open(4, """{"type":"text","text":"","citations":[]}"""), Delta(4, """{"type":"citations_delta","citation":{"type":"web_search_result_location","cited_text":"18 degrees","url":"https://example.com/b","title":"Wetter für morgen","encrypted_index":"Eo8B"}}"""),
        Text("18 degrees in New York.", 4), Shut(4),
        End(why, 510, ""","input_tokens":10682,"cache_creation_input_tokens":0,"cache_read_input_tokens":0,"server_tool_use":{"web_search_requests":1}"""), Stop,
    ];

    [Fact]
    public async Task A_search_is_a_request_of_its_own_and_comes_back_tidied()
    {
        api.Then(Search());
        Assert.Equal("It is 18 degrees in New York.\nPages:\n- Wetter für morgen: https://example.com/b\n- Weather 'now' in New York: https://world-weather.info/a/", await Brain().SearchAsync("weather nyc", default));
        var body = Request(0).Json;
        var tool = Assert.Single(body.GetProperty("tools").EnumerateArray());
        Assert.Equal(("web_search_20260318", "web_search", 2, "direct"), (tool.GetProperty("type").GetString(), tool.GetProperty("name").GetString(), tool.GetProperty("max_uses").GetInt32(), tool.GetProperty("allowed_callers")[0].GetString()));
        Assert.Equal(("claude-haiku-5-5", Found.Prompt), (body.GetProperty("model").GetString(), body.GetProperty("system").GetString()));
        Assert.EndsWith("Look up: weather nyc", Words(Said(Request(0))[0]));
        // The final count is the one that holds; the search itself costs a cent; and it is no request of the owner's.
        var line = Assert.Single(ledger.Today.Lines);
        Assert.Equal((0, 1, 10682L, 510L), (line.Requests, line.Turns, line.Input, line.Output));
        Assert.Equal(10682 * 0.10 / 1e6 + 510 * 0.50 / 1e6 + 0.01, line.Dollars, 12);
        Assert.Contains(BrainActivity.Searching, doing);
    }

    [Fact]
    public async Task A_search_that_pauses_goes_on_with_its_own_words()
    {
        api.Then(Search("pause_turn")).Then(Says("More: rain later."));
        Assert.StartsWith("It is 18 degrees in New York.More: rain later.", await Brain().SearchAsync("weather nyc", default));
        var said = Said(Request(1));
        Assert.Equal(["user", "assistant"], said.Select(m => m.GetProperty("role").GetString()));
        Assert.Equal("Ev0D", said[1].GetProperty("content")[2].GetProperty("content")[0].GetProperty("encrypted_content").GetString());
        Assert.Equal((0, 2), (ledger.Today.Requests, ledger.Today.Turns));
    }

    [Fact]
    public async Task A_search_that_may_not_be_made_is_an_error_and_can_be_cancelled()
    {
        api.Error(400, "invalid_request_error").Then(async r => { await r.Head(); await r.Send(Start()); await r.Gone(); });
        var b = Brain();
        thrown.Add(await Assert.ThrowsAsync<BrainException>(() => b.SearchAsync("x", default)));
        Assert.Equal(BrainState.Starting, b.Health.State);
        using var stop = new CancellationTokenSource(200);
        var clock = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => b.SearchAsync("x", stop.Token));
        Assert.True(clock.ElapsedMilliseconds < 700);
    }

    // ---- The line and the key ----

    [Fact]
    public async Task Warming_is_free_opens_the_line_and_shows_that_the_key_works()
    {
        api.Then(Says("ok"));
        var b = Brain();
        b.Warm(Tier.Quick);
        for (var i = 0; i < 100 && b.Health.State != BrainState.Ready; i++) await Task.Delay(20);
        Assert.Equal(BrainState.Ready, b.Health.State);
        b.Warm(Tier.Smart);
        b.WarmSearch();
        await Task.Delay(150);
        Assert.Equal(("GET", "/v1/models/claude-haiku-5-5"), (Assert.Single(api.Checks).Method, api.Checks.First().Path));
        await using var talk = b.Begin(Tier.Quick);
        await Ask(talk, "go");
        // The same connection, and nothing was billed for warming.
        Assert.Equal((1, 1), (api.Lines, ledger.Today.Turns));
    }

    [Fact]
    public async Task A_new_key_is_tried_without_harm_to_the_one_that_works()
    {
        var b = Brain();
        Assert.Equal(BrainState.Ready, (await b.CheckAsync()).State);
        var ok = api.OnCheck;
        api.OnCheck = r => r.Json(401, """{"type":"error","error":{"type":"authentication_error","message":"words of the server"}}""");
        Assert.Equal(new BrainHealth(BrainState.SignedOut, ApiFailure.Refused.Message), await b.TryKeyAsync("sk-SECRET-typo"));
        Assert.Equal(BrainState.SignedOut, (await b.TryKeyAsync("no key at all")).State);
        Assert.Equal(BrainState.SignedOut, (await b.TryKeyAsync("")).State);
        Assert.Equal(BrainState.Ready, b.Health.State);
        api.OnCheck = ok;
        Assert.Equal(BrainState.Ready, (await b.TryKeyAsync("  sk-SECRET-good\r\n")).State);
        Assert.Equal("Bearer sk-SECRET-good", api.Checks.Last().Headers["Authorization"]);
    }
}
