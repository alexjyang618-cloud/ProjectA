using System.Diagnostics;
using System.Text;
using Cue.Core.Claude;

namespace Cue.Core.Tests.Claude;

/// <summary>Changes the process-wide view of the network, so these tests run one after another.</summary>
[CollectionDefinition("claude", DisableParallelization = true)]
public class ClaudeCollection;

[Collection("claude")]
public sealed class ClaudeBrainTests : IDisposable
{
    private sealed class Clock : IClock { public DateTime Now { get; set; } = DateTime.Now; }

    private readonly DataFolders folders = new(Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N"), "roaming"), Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N"), "local"));
    private readonly World world = new();
    private readonly UsageLedger ledger;
    private readonly List<BrainHealth> healths = [];
    private Settings settings = new() { Power = "saver" };
    private string prompt = "You control a PC.";
    private ClaudeBrain? brain;

    public ClaudeBrainTests()
    {
        Network.Pretend = () => true;
        ledger = new(folders, new Clock());
    }

    public void Dispose()
    {
        brain?.Dispose();
        Network.Pretend = null;
        // A process that is just starting may still write its files there. They lie in the temporary folder, so one left behind does no harm.
        foreach (var d in new[] { folders.Roaming, folders.Local }) try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch (IOException) { }
    }

    private static readonly TurnLimits Fast = new(TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));

    private ClaudeBrain Brain(BrainTimes? times = null)
    {
        brain = new(() => settings, folders, () => prompt, ledger, world.ForBrain(), times ?? new BrainTimes { SmartDelay = TimeSpan.Zero });
        brain.HealthChanged += h => { lock (healths) healths.Add(h); };
        return brain;
    }

    private static async Task<List<string>> Ask(IBrainTalk talk, string text, CancellationToken ct = default)
    {
        List<string> lines = [];
        await foreach (var l in talk.SendAsync(new(text), ct)) lines.Add(l);
        return lines;
    }

    private static async Task<List<string>> Once(ClaudeBrain b, string text, Tier tier = Tier.Quick)
    {
        await using var talk = b.Begin(tier);
        return await Ask(talk, text);
    }

    private static async Task Until(Func<bool> ready, string what, int ms = 20_000)
    {
        var t = Stopwatch.StartNew();
        while (!ready())
        {
            Assert.True(t.ElapsedMilliseconds < ms, "waited too long until " + what);
            await Task.Delay(5);
        }
    }

    // ---- Good days ----

    [Fact]
    public async Task Requests_share_one_process_and_each_gets_a_clean_conversation()
    {
        var b = Brain();
        for (var i = 1; i <= 4; i++) Assert.Equal(["say \"ok\""], await Once(b, $"request {i}"));
        var only = Assert.Single(world.Started);
        Assert.Equal(4, only.Turns);
        await Until(() => only.Clears == 4, "cleared after each");
        Assert.Equal(0, only.Interrupts);
        Assert.Equal(["request 1", "request 2", "request 3", "request 4"], only.Seen);
        Assert.Equal(BrainState.Ready, b.Health.State);
        Assert.Equal((4, 4), (ledger.Today.Requests, ledger.Today.Turns));
    }

    /// <summary>A long job starts over in the middle: that must not cost the three seconds of a new process.</summary>
    [Fact]
    public async Task A_talk_that_is_given_back_first_leaves_its_process_to_the_next_one()
    {
        var b = Brain();
        world.Context = 70_000;
        for (var i = 0; i < 5; i++)
        {
            var talk = b.Begin(Tier.Quick);
            await Ask(talk, "one");
            Assert.InRange(talk.LastUsage!.Input + talk.LastUsage.CacheRead, 1, 100_000);
            await talk.DisposeAsync();
        }
        // The process is worn after so long a conversation, so a fresh one may come in between. Nobody had to wait for it.
        Assert.InRange(world.Started.Count, 1, 6);
        var next = b.Begin(Tier.Quick);
        var clock = Stopwatch.StartNew();
        world.LoadMs = 3_000;
        await Ask(next, "two");
        Assert.True(clock.ElapsedMilliseconds < 2_000, $"it took {clock.ElapsedMilliseconds} ms");
        await next.DisposeAsync();
    }

    [Fact]
    public async Task Turns_of_one_request_stay_in_one_conversation()
    {
        var b = Brain();
        List<TurnUsage> used = [];
        b.Used += u => { lock (used) used.Add(u); };
        await using (var talk = b.Begin(Tier.Quick))
        {
            Assert.Null(talk.LastUsage);
            await Ask(talk, "one");
            Assert.Equal(0.001, talk.LastUsage!.ApiDollars, 9);
            world.Turns.Enqueue(async f => { await f.Say("done\n"); });
            Assert.Equal(["done"], await Ask(talk, "two"));
            Assert.Equal(0.001, talk.LastUsage!.ApiDollars, 9);
            Assert.True(talk.LastUsage.FirstTextMs > 0 && talk.LastUsage.TotalMs >= talk.LastUsage.FirstTextMs);
            Assert.Equal(0, world.Started.Single().Clears);
        }
        Assert.Equal((1, 2), (ledger.Today.Requests, ledger.Today.Turns));
        await Until(() => used.Count == 2, "both bills arrived");
        // The process counts from 0 again after a clear.
        await Until(() => world.Started.Single().Clears == 1, "cleared");
        await Once(b, "three");
        Assert.Equal(0.003, ledger.Today.Dollars, 9);
    }

    [Fact]
    public async Task A_line_goes_out_while_Claude_is_still_writing()
    {
        var b = Brain();
        var go = new TaskCompletionSource();
        world.Turns.Enqueue(async f => { await f.Start(); await f.Text("click 1\ncli"); await go.Task; await f.Text("ck 2"); await f.Stop(); await f.Result(); });
        await using var talk = b.Begin(Tier.Quick);
        await using var lines = talk.SendAsync(new("x"), default).GetAsyncEnumerator();
        Assert.True(await lines.MoveNextAsync().AsTask().WaitAsync(Speed.Enough));
        Assert.Equal("click 1", lines.Current);
        go.SetResult();
        Assert.True(await lines.MoveNextAsync());
        Assert.Equal("click 2", lines.Current);
        Assert.False(await lines.MoveNextAsync());
    }

    [Fact]
    public async Task The_end_does_not_wait_for_a_late_bill()
    {
        var b = Brain();
        TaskCompletionSource first = new(), second = new();
        world.Turns.Enqueue(async f => { await f.Start(); await f.Text("done"); await f.Stop(); await first.Task; await f.Result(); });
        await using (var talk = b.Begin(Tier.Quick))
        {
            await Ask(talk, "warm").WaitAsync(Speed.Enough);
            world.Turns.Enqueue(async f => { await f.Start(); await f.Text("done"); await f.Stop(); await second.Task; await f.Result(); });
            var next = Ask(talk, "x");
            first.SetResult();
            Assert.Equal(["done"], await next.WaitAsync(Speed.Enough));
            second.SetResult();
        }
        Assert.Equal(["say \"ok\""], await Once(b, "next"));
        Assert.Single(world.Started);
        Assert.Equal(3, ledger.Today.Turns);
    }

    [Fact]
    public async Task Text_split_inside_a_character_arrives_whole()
    {
        var b = Brain();
        world.Turns.Enqueue(async f =>
        {
            await f.Start();
            var bytes = Encoding.UTF8.GetBytes("""{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"say \"Zoë 😀 日本\"\n"}}}""" + "\n");
            foreach (var one in bytes) await f.Raw([one]);
            await f.Stop();
            await f.Result();
        });
        Assert.Equal(["say \"Zoë 😀 日本\""], await Once(b, "x"));
    }

    [Fact]
    public async Task What_is_sent_is_one_valid_line_with_the_picture_first()
    {
        var bytes = ClaudeProcess.Message("a\n\"b\" \ud83d \u2028 日本", new Picture([1, 2, 3], 1, 1, default, false));
        Assert.DoesNotContain((byte)'\n', bytes);
        using var doc = System.Text.Json.JsonDocument.Parse(bytes);
        var content = doc.RootElement.Obj("message").List("content").ToList();
        Assert.Equal("AQID", content[0].Obj("source").Str("data"));
        Assert.Equal("a\n\"b\" \ufffd \u2028 日本", content[1].Str("text"));
        // Never a command of Claude Code.
        world.Turns.Enqueue(f => f.Say("done"));
        await Once(Brain(), " /clear the table");
        Assert.Equal("Text:  /clear the table", world.Started.Single().Seen.Single());
    }

    [Fact]
    public void Only_the_searching_process_has_a_tool_and_none_can_reach_the_files()
    {
        var spec = new LaunchSpec("claude", Tier.Quick, "haiku", "low", true, "p.txt", "r.txt", "f");
        var args = string.Join(' ', spec.Arguments);
        Assert.Contains("--tools WebSearch --allowedTools WebSearch", args);
        Assert.Contains("--strict-mcp-config", args);
        Assert.Contains("--settings r.txt", args);
        Assert.Contains("\"deny\":[\"Read\"", LaunchSpec.Rules);
        var off = (spec with { Web = false }).Arguments.ToList();
        Assert.Equal("", off[off.IndexOf("--tools") + 1]);
        Assert.DoesNotContain("--allowedTools", off);

        var env = new Dictionary<string, string?> { ["ANTHROPIC_API_KEY"] = "k", ["CLAUDECODE"] = "1", ["CLAUDE_CONFIG_DIR"] = "c", ["HOME"] = "h" };
        ClaudeEnvironment.Prepare(env, "claude");
        Assert.False(env.ContainsKey("ANTHROPIC_API_KEY") || env.ContainsKey("CLAUDECODE"));
        Assert.Equal("c", env["CLAUDE_CONFIG_DIR"]);
        Assert.Equal("1", env["CLAUDE_CODE_DISABLE_ATTACHMENTS"]);
    }

    // ---- Stopping ----

    [Fact]
    public async Task Cancelling_is_immediate_and_the_next_request_gets_its_own_answer()
    {
        var b = Brain();
        await Once(b, "warm");
        world.Turns.Enqueue(f => f.Say(string.Concat(Enumerable.Repeat("say \"old\"\n", 5000)), pieceMs: 5));
        using var stop = new CancellationTokenSource();
        var talk = b.Begin(Tier.Quick);
        var got = 0;
        var ran = Task.Run(async () => { await foreach (var _ in talk.SendAsync(new("long"), stop.Token)) got++; });
        await Until(() => got >= 2, "it was writing");
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ran);
        await talk.DisposeAsync();
        // All of it would have taken half a minute.
        Assert.InRange(got, 2, 4000);

        Assert.Equal(["say \"ok\""], await Once(b, "new"));
        var only = Assert.Single(world.Started);
        Assert.Equal(1, only.Interrupts);
        await Until(() => only.Clears == 3, "all cleared");
        Assert.Equal(BrainState.Ready, b.Health.State);
    }

    // ---- A head start (Conductor.Ahead.cs) ----

    [Fact]
    public async Task A_head_start_counts_as_a_request_only_when_it_becomes_one()
    {
        var b = Brain();
        List<TurnUsage> used = [];
        b.Used += u => { lock (used) used.Add(u); };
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
        // It was no request, but it was paid for.
        Assert.Equal((1, 3), (ledger.Today.Requests, ledger.Today.Turns));
        await Until(() => { lock (used) return used.Count == 3; }, "all three were told");
    }

    /// <summary>The owner goes on talking while Claude writes, and says the rest at once: the real request must not load a program.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_request_after_a_dropped_head_start_gets_the_warm_process(bool written)
    {
        var b = Brain();
        await Once(b, "warm");
        await Until(() => world.Started.Single().Clears == 1, "cleared");
        var before = ledger.Today;
        var asked = (before.Requests, before.Turns);
        var time = new Session.VirtualTime();
        var (keys, ears, pc, stage, prompts) = (new Session.FakeKeys(), new Session.FakeEars(), new Session.FakePc(), new Session.FakeStage(), new Session.FakePrompt());
        using var conductor = new Cue.Core.Session.Conductor(keys, ears, pc, pc, pc, b, prompts, new Session.FakeReader(), new Session.FakeSafety(), new Session.FakePolicy(), new Session.FakeScenes(),
            stage, stage, stage, time, () => settings, folders, time);
        var old = Session.Lines.For(new Step.Click(1, "Save"));
        // Either the answer is all there, or Claude is still writing it.
        world.Turns.Enqueue(f => written ? f.Say(old + "\n") : f.Say(string.Concat(Enumerable.Repeat(old + "\n", 5000)), pieceMs: 5));
        world.Turns.Enqueue(f => f.Say(Session.Lines.For(new Step.Click(3, "Cancel")) + "\n" + Session.Lines.For(new Step.Done()) + "\n"));
        keys.Down(); keys.Tap();
        await Until(() => pc.Looks > 0, "a look");
        ears.Settle("Save this file.");
        await Until(() => world.Started.Single().Turns == 2, "the head start");
        if (written) await Until(() => ledger.Today.Turns >= asked.Turns, "the answer", 1000);
        await Task.Delay(50);
        // From here on a new program takes three seconds.
        world.LoadMs = 3_000;
        ears.Hear("save this file and cancel");
        ears.Finish("Save this file and cancel.");
        var clock = Stopwatch.StartNew();
        while (pc.Steps.Count == 0 && clock.ElapsedMilliseconds < 10_000) { await Task.Delay(1); time.Advance(TimeSpan.FromMilliseconds(1)); }
        Assert.True(clock.ElapsedMilliseconds < 2_000, $"it took {clock.ElapsedMilliseconds} ms");
        await Until(() => !conductor.Busy, "the end");
        Assert.Equal([new Step.Click(3, "Cancel")], pc.Steps);
        var warm = world.Started.First();
        Assert.Equal(3, warm.Turns);
        Assert.Equal(written ? 0 : 1, warm.Interrupts);
        await Until(() => warm.Clears == 3, "cleared after each");
        Assert.Single(world.Started);
        await Until(() => ledger.Today.Requests == asked.Requests + 1, "the one bill of a request");
        Assert.Equal(asked.Requests + 1, ledger.Today.Requests);
    }

    [Fact]
    public async Task After_a_cancel_the_same_talk_can_go_on()
    {
        var b = Brain();
        await using var talk = b.Begin(Tier.Quick);
        world.Turns.Enqueue(f => f.Hang());
        using var stop = new CancellationTokenSource(100);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Ask(talk, "one", stop.Token));
        Assert.Equal(["say \"ok\""], await Ask(talk, "two"));
        Assert.Single(world.Started);
    }

    /// <summary>The interrupt could get to Claude before the request that it was meant for. Then nothing stopped, and the warm process was ended after 1.5 s.</summary>
    [Fact]
    public async Task A_stop_right_behind_the_request_does_not_overtake_it()
    {
        world.Otherwise = (f, _) => f.Hang();
        var spec = new LaunchSpec("claude", Tier.Quick, "haiku", "low", false, "p.txt", "r.txt", "f");
        for (var i = 0; i < 25; i++)
        {
            var p = new ClaudeProcess(new FakeClaude(world, spec), spec);
            await p.Ready;
            var live = p.Send(new("x"), TurnLimits.For(Tier.Quick, false), null, null);
            Assert.True(await p.SettleAsync(live), $"try {i}");
            p.Close();
        }
    }

    [Fact]
    public async Task A_process_that_will_not_stop_is_replaced()
    {
        world.IgnoresInterrupt = true;
        var b = Brain();
        await Once(b, "warm");
        world.Turns.Enqueue(async f => { await f.Start(); await f.Text("say \"stuck\"\n"); });
        await using (var talk = b.Begin(Tier.Quick))
            await foreach (var _ in talk.SendAsync(new("x"), default)) break;
        // A request right behind it does not get the stuck one either.
        Assert.Equal(["say \"ok\""], await Once(b, "next"));
        Assert.Equal(2, world.Started.Count);
        await Until(() => world.Alive == 1, "the stuck one ended");
    }

    /// <summary>The one that will not stop is ended after 1.5 s. The next request waited for that, and then for a new one to load.</summary>
    [Fact]
    public async Task Another_one_loads_while_the_last_one_will_not_stop()
    {
        world.IgnoresInterrupt = true;
        var b = Brain();
        await Once(b, "warm");
        world.LoadMs = 300;
        world.Turns.Enqueue(async f => { await f.Start(); await f.Text("say \"stuck\"\n"); });
        using var stop = new CancellationTokenSource();
        await using (var talk = b.Begin(Tier.Quick))
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => { await foreach (var _ in talk.SendAsync(new("x"), stop.Token)) await stop.CancelAsync(); });
        var stuck = world.Started.Single();
        Assert.Equal(["say \"ok\""], await Once(b, "next"));
        // Nobody waited until it was ended, so it is still there.
        Assert.False(stuck.HasExited);
        Assert.Equal(1, world.Started.Last().Turns);
        await Until(() => world.Alive == 1 && stuck.HasExited, "the stuck one ended");
        Assert.Equal(2, world.Started.Count);
    }

    /// <summary>It was only slow. The request went on without it, and nothing is lost or left over.</summary>
    [Fact]
    public async Task One_that_gets_done_late_after_all_is_no_trouble()
    {
        var b = Brain(new() { Stuck = TimeSpan.Zero });
        for (var i = 0; i < 20; i++) Assert.Equal(["say \"ok\""], await Once(b, $"request {i}"));
        await Until(() => world.Alive == 1, "one stays");
        Assert.Equal(20, world.Started.Sum(f => f.Turns));
        Assert.Equal(["say \"ok\""], await Once(b, "one more"));
        Assert.Equal(BrainState.Ready, b.Health.State);
    }

    [Fact]
    public async Task Reading_only_the_start_of_an_answer_stops_the_rest()
    {
        var b = Brain();
        world.Turns.Enqueue(f => f.Say(string.Concat(Enumerable.Repeat("look\n", 300)), pieceMs: 5));
        await using (var talk = b.Begin(Tier.Quick))
        {
            await foreach (var line in talk.SendAsync(new("x"), default)) { Assert.Equal("look", line); break; }
            Assert.Equal(["say \"ok\""], await Ask(talk, "after looking"));
        }
        Assert.Equal(1, Assert.Single(world.Started).Interrupts);
    }

    [Fact]
    public async Task An_answer_that_is_almost_done_is_not_interrupted()
    {
        var b = Brain();
        world.Turns.Enqueue(async f => { await f.Start(); await f.Text("click 1\nlook\n"); await Task.Delay(30); await f.Stop(); await f.Result(); });
        await using (var talk = b.Begin(Tier.Quick))
        {
            await foreach (var line in talk.SendAsync(new("x"), default)) if (line == "look") break;
            Assert.Equal(["say \"ok\""], await Ask(talk, "after looking"));
        }
        Assert.Equal(0, Assert.Single(world.Started).Interrupts);
        Assert.Equal(2, ledger.Today.Turns);
    }

    [Fact]
    public async Task Cancelling_while_the_program_still_loads_is_immediate_too()
    {
        world.LoadMs = 600_000;
        var b = Brain();
        await using var talk = b.Begin(Tier.Quick);
        using var stop = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Ask(talk, "x", stop.Token).WaitAsync(Speed.Enough));
    }

    // ---- Bad days ----

    [Fact]
    public async Task A_crash_before_the_first_line_is_repaired_silently()
    {
        var b = Brain();
        await Once(b, "warm");
        world.Turns.Enqueue(async f => { await f.Start(); await f.Text("say \"ha"); f.Exit("boom"); });
        Assert.Equal(["say \"ok\""], await Once(b, "again"));
        Assert.Equal(2, world.Started.Count);
        Assert.Equal("again", world.Started.Last().Seen.Single());
        Assert.DoesNotContain(healths, h => h.State == BrainState.Broken);
    }

    [Fact]
    public async Task A_crash_after_a_line_is_told_and_never_repeated()
    {
        var b = Brain();
        world.Turns.Enqueue(async f => { await f.Start(); await f.Text("click 1\n"); f.Exit(); });
        List<string> lines = [];
        await using (var talk = b.Begin(Tier.Quick))
        {
            var e = await Assert.ThrowsAsync<BrainException>(async () => { await foreach (var l in talk.SendAsync(new("x"), default)) lines.Add(l); });
            Assert.Equal(BrainState.Broken, e.State);
            Assert.EndsWith("Try again.", e.Message);
        }
        Assert.Equal(["click 1"], lines);
        Assert.Equal(["say \"ok\""], await Once(b, "next"));
        Assert.Equal(BrainState.Ready, b.Health.State);
    }

    [Fact]
    public async Task A_process_lost_between_turns_is_replaced_and_told_what_happened()
    {
        var b = Brain();
        await using var talk = b.Begin(Tier.Quick);
        world.Turns.Enqueue(f => f.Say("find \"tax\"\n"));
        await Ask(talk, "find my tax file");
        world.Started.Single().Exit();
        Assert.Equal(["say \"ok\""], await Ask(talk, "results: a.pdf"));
        var told = world.Started.Last().Seen.Single();
        Assert.Contains("find my tax file", told);
        Assert.Contains("find \"tax\"", told);
        Assert.EndsWith("results: a.pdf", told);
    }

    [Fact]
    public async Task A_silent_Claude_gets_one_more_try_and_then_a_sentence()
    {
        var b = Brain(new() { Limits = (_, _) => Fast });
        world.Turns.Enqueue(f => f.Hang());
        Assert.Equal(["say \"ok\""], await Once(b, "x"));
        Assert.Equal(2, world.Started.Count);
        world.Turns.Enqueue(f => f.Hang());
        world.Turns.Enqueue(f => f.Hang());
        var t = Stopwatch.StartNew();
        var e = await Assert.ThrowsAsync<BrainException>(() => Once(b, "y"));
        Assert.Contains("did not answer", e.Message);
        Assert.InRange(t.ElapsedMilliseconds, 500, 20_000);
        Assert.Equal(["say \"ok\""], await Once(b, "z"));
    }

    /// <summary>The fresh process was judged by the turn of the one before and thrown away, so the next request waited for a third.</summary>
    [Fact]
    public async Task Cancelled_while_the_second_try_loads_leaves_its_process_to_the_next_request()
    {
        var b = Brain(new() { Limits = (_, _) => Fast });
        world.Turns.Enqueue(f => { world.LoadMs = 700; return f.Hang(); });
        using var stop = new CancellationTokenSource();
        var talk = b.Begin(Tier.Quick);
        var asked = Ask(talk, "x", stop.Token);
        await Until(() => world.Started.Count == 2, "the second try began");
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asked);
        await talk.DisposeAsync();
        Assert.Equal(["say \"ok\""], await Once(b, "y"));
        Assert.Equal(2, world.Started.Count);
    }

    [Fact]
    public async Task An_answer_without_end_is_stopped()
    {
        // Only the limit for a whole answer may end it, also where the test machine itself pauses for a moment.
        var b = Brain(new() { Limits = (_, _) => Fast with { First = TimeSpan.FromSeconds(30), Silence = TimeSpan.FromSeconds(30) } });
        world.Turns.Enqueue(f => f.Say(string.Concat(Enumerable.Repeat("say \"on\"\n", 5000)), pieceMs: 20));
        var e = await Assert.ThrowsAsync<BrainException>(() => Once(b, "x"));
        Assert.Contains("too long", e.Message);
    }

    [Fact]
    public async Task Not_installed_then_installed()
    {
        world.Installed = false;
        var b = Brain();
        var e = await Assert.ThrowsAsync<BrainException>(() => Once(b, "x"));
        Assert.Equal(BrainState.NotInstalled, e.State);
        Assert.Contains("install.ps1", e.Message);
        Assert.Equal(BrainState.NotInstalled, b.Health.State);
        world.Installed = true;
        b.Warm(Tier.Quick);
        await Until(() => b.Health.State == BrainState.Ready, "ready after the install");
        Assert.Equal(["say \"ok\""], await Once(b, "x"));
    }

    [Fact]
    public async Task Signed_out_then_signed_in()
    {
        world.SignedIn = false;
        var b = Brain();
        b.Warm(Tier.Quick);
        await Until(() => b.Health.State == BrainState.SignedOut, "noticed");
        Assert.Contains("claude auth login", b.Health.Message);
        world.Turns.Enqueue(f => f.Replay("error-401"));
        Assert.Equal(BrainState.SignedOut, (await Assert.ThrowsAsync<BrainException>(() => Once(b, "x"))).State);
        await Until(() => world.Alive <= 1, "the old ones ended");
        world.SignedIn = true;
        Assert.Equal(BrainState.Ready, (await b.CheckAsync()).State);
        Assert.Equal(["say \"ok\""], await Once(b, "x"));
    }

    [Fact]
    public async Task After_the_check_in_the_welcome_window_the_first_request_does_not_wait()
    {
        // Installed while the window was open, then signed in, and only then the first request.
        world.Installed = false;
        var b = Brain();
        b.Warm(Tier.Quick);
        await Until(() => b.Health.State == BrainState.NotInstalled, "noticed");
        (world.Installed, world.SignedIn) = (true, false);
        Assert.Equal(BrainState.SignedOut, (await b.CheckAsync()).State);
        Assert.Empty(world.Started);
        world.SignedIn = true;
        Assert.Equal(BrainState.Ready, (await b.CheckAsync()).State);
        await Until(() => world.Started.Count == 1, "loaded before anyone asked");
        await Once(b, "x");
        Assert.Single(world.Started);
    }

    [Fact]
    public async Task A_process_from_before_the_sign_in_never_gets_a_request()
    {
        world.SignedIn = false;
        var b = Brain();
        b.Warm(Tier.Quick);
        await Until(() => b.Health.State == BrainState.SignedOut && world.Started.Count == 1, "noticed");
        await Task.Delay(100);
        world.SignedIn = true;
        await b.CheckAsync();
        await Once(b, "x");
        Assert.Equal(0, world.Started.First().Turns);
        await Until(() => world.Started.First().HasExited && world.Alive == 1, "the old one ended");
    }

    [Fact]
    public async Task Check_again_tries_a_program_that_would_not_start()
    {
        world.DieAtStart = "error: unknown option '--effort'";
        var b = Brain();
        b.Warm(Tier.Quick);
        await Until(() => b.Health.State == BrainState.Broken, "broken");
        // The owner did what the sentence said.
        world.DieAtStart = null;
        await b.CheckAsync();
        await Until(() => b.Health.State == BrainState.Ready, "ready again without a request");
    }

    [Fact]
    public async Task Trouble_that_is_over_goes_away_without_a_request()
    {
        var b = Brain(new() { Tick = TimeSpan.FromMilliseconds(40), QuickIdle = TimeSpan.FromMilliseconds(100) });
        await Once(b, "warm");
        Network.Pretend = () => false;
        world.Turns.Enqueue(async f => { await f.Send("""{"type":"system","subtype":"api_retry","attempt":1,"error_status":null,"error":"unknown"}"""); await f.Hang(); });
        await Assert.ThrowsAsync<BrainException>(() => Once(b, "x"));
        await Until(() => world.Alive == 0, "all gone cold");
        await Task.Delay(120);
        Assert.Equal(BrainState.Offline, b.Health.State);
        Network.Pretend = () => true;
        await Until(() => b.Health.State == BrainState.Ready, "back online");
    }

    [Fact]
    public async Task One_request_that_took_too_long_is_no_trouble_of_Claude()
    {
        var b = Brain(new() { Limits = (_, _) => Fast with { Whole = TimeSpan.FromMilliseconds(400) } });
        world.Turns.Enqueue(f => f.Say(string.Concat(Enumerable.Repeat("say \"on\"\n", 5000)), pieceMs: 20));
        await Assert.ThrowsAsync<BrainException>(() => Once(b, "x"));
        Assert.Equal(BrainState.Ready, b.Health.State);
    }

    [Fact]
    public async Task The_plan_limit_is_told_with_its_time_and_costs_no_second_try()
    {
        var b = Brain();
        world.Turns.Enqueue(f => f.Replay("error-limit"));
        var e = await Assert.ThrowsAsync<BrainException>(() => Once(b, "x"));
        Assert.Equal(BrainState.LimitReached, e.State);
        Assert.Matches(@"5-hour limit\. It resets (tomorrow )?at ", e.Message);
        Assert.InRange(b.Health.LimitResets!.Value, DateTimeOffset.Now.AddMinutes(110), DateTimeOffset.Now.AddMinutes(121));
        Assert.Equal(1, world.Started.Sum(f => f.Turns));
        Assert.Equal(1, ledger.Plan.Single().Used);
        // It is only information: the next request goes out, and an answer clears it.
        await Once(b, "y");
        Assert.Equal(BrainState.Ready, b.Health.State);
    }

    [Fact]
    public async Task A_limit_of_one_model_leaves_the_others_alone()
    {
        settings = settings with { Power = "auto" };
        var b = Brain();
        world.Turns.Enqueue(async f => { foreach (var l in Streams.Lines("error-limit")) await f.Send(l.Replace("five_hour", "seven_day_opus")); });
        var e = await Assert.ThrowsAsync<BrainException>(() => Once(b, "x", Tier.Deep));
        Assert.Contains("opus", e.Message);
        Assert.NotEqual(BrainState.LimitReached, b.Health.State);
        Assert.Null(new TierPolicy(() => settings, ledger).Escalate(Tier.Smart));
    }

    [Fact]
    public async Task Offline_is_told_at_once()
    {
        var b = Brain();
        await Once(b, "warm");
        Network.Pretend = () => false;
        world.Turns.Enqueue(async f => { await f.Send("""{"type":"system","subtype":"api_retry","attempt":1,"error_status":null,"error":"unknown"}"""); await f.Hang(); });
        var t = Stopwatch.StartNew();
        var e = await Assert.ThrowsAsync<BrainException>(() => Once(b, "x"));
        Assert.Equal(BrainState.Offline, e.State);
        // Without knowing that the PC is offline it would wait eight seconds for a first sign.
        Assert.InRange(t.ElapsedMilliseconds, 0, 6000);
        Assert.Equal(BrainState.Offline, b.Health.State);
        Network.Pretend = () => true;
        b.Warm(Tier.Quick);
        await Until(() => b.Health.State == BrainState.Ready, "back online");
    }

    [Fact]
    public async Task A_program_that_dies_at_once_says_why_and_is_not_started_forever()
    {
        world.DieAtStart = "error: unknown option '--effort'";
        var b = Brain();
        for (var i = 0; i < 5; i++) { b.Warm(Tier.Quick); await Task.Delay(60); }
        Assert.InRange(world.Started.Count, 1, 3);
        Assert.Contains("claude update", b.Health.Message);
        Assert.Contains("claude update", (await Assert.ThrowsAsync<BrainException>(() => Once(b, "x"))).Message);
    }

    // ---- The pool ----

    [Fact]
    public async Task Warm_loads_without_a_turn_and_smart_follows_unless_saving()
    {
        var b = Brain();
        b.Warm(Tier.Quick);
        await Until(() => b.Health.State == BrainState.Ready, "ready");
        await Task.Delay(100);
        Assert.Equal("haiku", Assert.Single(world.Started).Spec.Model);
        settings = settings with { Power = "auto" };
        b.Warm(Tier.Quick);
        b.Warm(Tier.Quick);
        await Until(() => world.Started.Count == 2, "smart came too");
        await Task.Delay(100);
        Assert.Equal(["haiku", "sonnet"], world.Started.Select(f => f.Spec.Model));
        Assert.Equal(0, world.Started.Sum(f => f.Turns));
        Assert.Equal(0, ledger.Today.Turns);
    }

    /// <summary>After 20 unused minutes only the quick one is left. "Delete this" is said in less than the three seconds that the smart one was held back for.</summary>
    [Fact]
    public async Task The_smart_one_waits_only_for_a_quick_one_that_loads()
    {
        settings = settings with { Power = "auto" };
        var b = Brain(new() { SmartDelay = TimeSpan.FromHours(1) });
        world.LoadMs = 200;
        b.Warm(Tier.Quick);
        await Until(() => b.Health.State == BrainState.Ready, "ready");
        await Once(b, "x");
        Assert.Equal("haiku", Assert.Single(world.Started).Spec.Model);
        b.Warm(Tier.Quick);
        await Until(() => world.Started.Count == 2, "smart came at once");
        Assert.Equal("sonnet", world.Started.Last().Spec.Model);
    }

    /// <summary>
    /// After a night both are gone. The smart one waited 3 s after the key went down, and most requests are said in 2, so "delete this" then
    /// waited for all of its loading.
    /// </summary>
    [Fact]
    public async Task When_both_are_cold_the_smart_one_follows_as_soon_as_the_quick_one_is_there()
    {
        settings = settings with { Power = "auto" };
        // The first time of all is the start of Cue, where the speech model loads as well.
        var b = Brain(new() { SmartDelay = TimeSpan.FromHours(1) });
        b.Warm(Tier.Quick);
        await Until(() => world.Alive == 1, "quick is loaded");
        await Task.Delay(100);
        Assert.Single(world.Started);
        await Until(() => { b.PretendUnused(TimeSpan.FromHours(13)); return world.Alive == 0; }, "all gone");

        world.LoadMs = 400;
        b.Warm(Tier.Quick);
        await Until(() => world.Started.Count == 2, "quick starts");
        await Task.Delay(100);
        Assert.Equal(2, world.Started.Count);
        await Until(() => world.Started.Count == 3, "smart starts right after it");
        Assert.Equal("sonnet", world.Started.Last().Spec.Model);
    }

    /// <summary>Loading has taken 4 s after a long rest, and the owner talks for 2. So an afternoon without Cue does not end the quick one.</summary>
    [Fact]
    public async Task The_first_request_of_the_afternoon_does_not_wait_for_a_program()
    {
        var b = Brain(new() { SmartDelay = TimeSpan.Zero });
        await Once(b, "in the morning");
        await Until(() => world.Started.Single().Clears == 1, "back in the pool");
        b.PretendUnused(TimeSpan.FromHours(6));
        world.LoadMs = 4_000;
        b.Warm(Tier.Quick);
        var clock = Stopwatch.StartNew();
        await Once(b, "in the afternoon");
        Assert.True(clock.ElapsedMilliseconds < 2_000, $"it took {clock.ElapsedMilliseconds} ms");
        Assert.Equal(2, world.Started.First().Turns);
    }

    /// <summary>The note of a scene had the only warm process, and what the owner asked for right behind it waited for a new one to load.</summary>
    [Fact]
    public async Task What_is_written_aside_leaves_the_warm_process_to_the_owner()
    {
        var b = Brain();
        await Once(b, "warm");
        await Until(() => world.Started.Single().Clears == 1, "back in the pool");
        world.LoadMs = 3_000;
        world.Turns.Enqueue(f => f.Say("say \"ok\"\n"));
        world.Turns.Enqueue(f => f.Say("You were at the budget."));
        await using (var talk = b.BeginAside(Tier.Quick))
        {
            var note = Ask(talk, "a note");
            await Until(() => world.Started.Count == 2, "it has a process of its own");
            var clock = Stopwatch.StartNew();
            Assert.Equal(["say \"ok\""], await Once(b, "what the owner asks"));
            Assert.True(clock.ElapsedMilliseconds < 2_000, $"it took {clock.ElapsedMilliseconds} ms");
            Assert.False(note.IsCompleted);
            Assert.Equal(["You were at the budget."], await note);
        }
        await Until(() => world.Alive == 1, "one stays");
        Assert.Equal(3, ledger.Today.Turns);
    }

    [Fact]
    public async Task A_worn_process_is_swapped_in_the_background()
    {
        var b = Brain(new() { MaxRequests = 3 });
        for (var i = 0; i < 3; i++) await Once(b, "x");
        await Until(() => world.Started.Count == 2 && world.Alive == 1, "a fresh one took over");
        Assert.Equal(["say \"ok\""], await Once(b, "y"));
        Assert.Equal(2, world.Started.Count);
        Assert.Equal(1, world.Started.Last().Turns);
    }

    [Fact]
    public async Task Without_clearing_a_conversation_goes_on_until_it_is_long()
    {
        world.CannotClear = true;
        var b = Brain(new() { MaxContext = 5000 });
        await Once(b, "one");
        await Until(() => world.Started.Count == 2 && world.Alive == 1, "the one that could not clear is gone");
        await Once(b, "two");
        await Once(b, "three");
        Assert.Equal(2, world.Started.Last().Turns);
        world.Context = 6000;
        await Once(b, "four");
        await Until(() => world.Started.Count == 3 && world.Alive == 1, "too long, so replaced");
        Assert.Equal(3, world.Started.Sum(f => f.Seen.Count(s => s != "/clear")) - 1);
    }

    [Fact]
    public async Task New_settings_mean_a_new_process_and_a_new_prompt_text_can_wait()
    {
        world.LoadMs = 0;
        var b = Brain();
        await Once(b, "one");
        settings = settings with { QuickModel = "sonnet" };
        await Once(b, "two");
        Assert.Equal("sonnet", world.Started.Last().Spec.Model);
        await Until(() => world.Alive == 1, "the old one ended");

        world.LoadMs = 1500;
        prompt = "You control a PC with Spotify.";
        await Once(b, "three");
        // The one with the old text answered, and nobody waited for the new one to load.
        Assert.Contains("three", world.Started.ElementAt(1).Seen);
        await Until(() => world.Started.Count == 3 && world.Alive == 1, "the new prompt is loaded");
        Assert.Contains("Spotify", File.ReadAllText(world.Started.Last().Spec.PromptFile));
        Assert.False(File.ReadAllBytes(world.Started.Last().Spec.PromptFile).AsSpan().StartsWith(Encoding.UTF8.Preamble));
    }

    [Fact]
    public async Task A_prompt_that_changes_while_the_first_process_loads_is_there_for_the_first_request()
    {
        // The first start of all: the list of installed apps is ready a second later, and Claude Code needs three to load.
        world.LoadMs = 300;
        var b = Brain();
        b.Warm(Tier.Quick);
        await Until(() => world.Started.Count == 1, "started");
        prompt = "You control a PC with Spotify.";
        b.Warm(Tier.Quick);
        await Until(() => world.Started.Count == 2 && world.Alive == 1, "the new prompt is loaded");
        await Once(b, "open spotify");
        Assert.Contains("Spotify", File.ReadAllText(world.Started.Single(f => f.Turns == 1).Spec.PromptFile));
        Assert.Equal(2, world.Started.Count);
    }

    [Fact]
    public async Task Unused_processes_go_and_come_back_on_the_hotkey()
    {
        settings = settings with { Power = "auto" };
        // With the real times: a tick that comes much too late means that the PC slept, and test machines have hiccups.
        var b = Brain(new() { SmartDelay = TimeSpan.Zero });
        b.Warm(Tier.Quick);
        await Until(() => world.Alive == 2, "both loaded");
        await Until(() => { b.PretendUnused(TimeSpan.FromMinutes(21)); return world.Alive == 1; }, "smart went first");
        Assert.Equal("haiku", world.Started.Single(f => !f.HasExited).Spec.Model);
        await Until(() => { b.PretendUnused(TimeSpan.FromHours(12.1)); return world.Alive == 0; }, "then quick");
        Assert.Equal(2, world.Started.Count);
        b.Warm(Tier.Quick);
        await Until(() => world.Alive == 2, "back");
        Assert.Equal(["say \"ok\""], await Once(b, "x"));
    }

    [Fact]
    public async Task After_sleep_a_request_does_not_land_on_a_dead_connection()
    {
        var b = Brain();
        await Once(b, "before");
        await Until(() => world.Started.Single().Clears == 1, "back in the pool");
        b.PretendSleep();
        Assert.Equal(["say \"ok\""], await Once(b, "after"));
        Assert.Equal("before", world.Started.First().Seen.Single());
        await Until(() => world.Started.First().HasExited && world.Alive == 1, "one fresh process");
    }

    [Fact]
    public async Task Two_requests_at_once_get_two_processes_and_one_stays()
    {
        var b = Brain();
        world.Turns.Enqueue(f => f.Say("say \"slow\"\n", pieceMs: 60));
        var slow = Once(b, "a");
        await Until(() => world.Started.Any(f => f.Turns == 1), "the first is busy");
        Assert.Equal(["say \"ok\""], await Once(b, "b"));
        Assert.Equal(["say \"slow\""], await slow);
        await Until(() => world.Started.Count == 2 && world.Alive == 1, "one stays");
    }

    [Fact]
    public async Task Closing_ends_every_process_and_saves_the_ledger()
    {
        var b = Brain();
        await Once(b, "x");
        var talk = b.Begin(Tier.Smart);
        await Ask(talk, "y");
        b.Dispose();
        Assert.Equal(0, world.Alive);
        await talk.DisposeAsync();
        Assert.Equal(2, new UsageLedger(folders, new Clock()).Today.Requests);
        await Assert.ThrowsAsync<BrainException>(() => Once(b, "z"));
    }

    [Fact]
    public async Task The_overlay_can_hear_that_Claude_searches()
    {
        var b = Brain();
        List<BrainActivity> heard = [];
        b.Activity += a => { lock (heard) heard.Add(a); };
        world.Turns.Enqueue(f => f.Replay("search"));
        await using var talk = b.Begin(Tier.Quick);
        ((IBrainActivity)talk).Activity += _ => throw new InvalidOperationException("a broken listener changes nothing");
        Assert.Equal(6, (await Ask(talk, "news")).Count);
        Assert.Equal([BrainActivity.Searching, BrainActivity.Thinking, BrainActivity.Writing], heard);
    }

    [Fact]
    public async Task A_search_has_a_process_of_its_own_and_ends_with_what_was_found()
    {
        var b = Brain();
        await Once(b, "warm");
        world.Turns.Enqueue(async f =>
        {
            foreach (var l in Streams.Lines("search"))
            {
                // What Claude writes about it afterwards would take two more seconds. Nobody waits for it.
                if (l.Contains("\"thinking_delta\"", StringComparison.Ordinal)) { await f.Hang(); return; }
                await f.Send(l.Replace("Top Stor [cut]", "Top Stories\\\",\\\"url\\\":\\\"https://news.example/ai\\\"}]\\n\\nCongress sent a bill.\\n\\n\\nREMINDER: You MUST include the sources above in your response"));
            }
        });
        var t = Stopwatch.StartNew();
        var found = await b.SearchAsync("tech news", default);
        Assert.InRange(t.ElapsedMilliseconds, 0, 12_000);
        Assert.Equal("Congress sent a bill.\nPages:\n- AI News Today, December 23: Top Stories: https://news.example/ai", found);
        Assert.Equal([false, true], world.Started.Select(f => f.Spec.Web));
        var searcher = world.Started.Last();
        Assert.Contains("WebSearch", File.ReadAllText(searcher.Spec.PromptFile));
        Assert.EndsWith("Look up: tech news", searcher.Seen.Single());
        await Until(() => searcher.Interrupts == 1 && searcher.Clears == 1, "stopped and clean for the next search");

        // Requests never get the process with the tool, and a search is a part of the request that asked for it.
        await Once(b, "next");
        Assert.Equal(2, world.Started.First().Turns);
        Assert.Equal(2, ledger.Today.Requests);
        world.Turns.Enqueue(f => f.Say("nothing found"));
        Assert.Equal("nothing found", await b.SearchAsync("qqzzyx", default));
        Assert.Equal(2, world.Started.Count);
    }

    [Fact]
    public async Task A_searcher_is_loaded_ahead_only_when_searching_is_on()
    {
        var b = Brain();
        settings = settings with { WebSearch = false };
        b.WarmSearch();
        await Task.Delay(100);
        Assert.Empty(world.Started);
        settings = settings with { WebSearch = true };
        b.WarmSearch(); b.WarmSearch();
        await Until(() => world.Started.Count == 1, "loaded");
        await Task.Delay(50);
        Assert.True(Assert.Single(world.Started).Spec.Web);
        Assert.Equal(0, world.Started.Single().Turns);
    }

    /// <summary>The same, through a real program with real pipes.</summary>
    [Fact]
    public async Task A_real_program_is_started_spoken_to_and_ended()
    {
        if (OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(folders.Local);
        var script = Path.Combine(folders.Local, "claude");
        File.WriteAllText(script, """
            #!/bin/sh
            [ -n "$ANTHROPIC_API_KEY" ] && exit 9
            echo "$@" > "$0.args"
            n=0
            while IFS= read -r line; do
              case "$line" in
                *control_request*) id=${line#*request_id\":\"}; id=${id%%\"*}; echo "{\"type\":\"control_response\",\"response\":{\"request_id\":\"$id\"}}" ;;
                *'"/clear"'*) echo '{"type":"conversation_reset"}'; echo '{"type":"result","is_error":false,"total_cost_usd":0}' ;;
                *die*) echo "it broke" >&2; exit 3 ;;
                *) n=$((n+1)); echo '{"type":"stream_event","event":{"type":"message_start","message":{"id":"m"}}}'
                   printf '{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"say \\"caf\303'; sleep 0.05; printf '\251 %s\\"\\ndone"}}}\n' "$n"
                   echo '{"type":"stream_event","event":{"type":"message_delta","delta":{"stop_reason":"end_turn"}}}'
                   echo '{"type":"result","is_error":false,"total_cost_usd":0.25}' ;;
              esac
            done
            """.ReplaceLineEndings("\n") + "\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        brain = new(() => settings, folders, () => prompt, ledger, new BrainWorld { Find = () => script, Status = (e, _) => Task.FromResult(new ClaudeStatus(e, true)) }, new());
        Assert.Equal(["say \"café 1\"", "done"], await Once(brain, "a"));
        Assert.Equal(["say \"café 2\"", "done"], await Once(brain, "b"));
        Assert.Contains("--system-prompt-file " + Path.Combine(folders.Local, "brain", "prompt-"), File.ReadAllText(script + ".args"));
        Assert.Equal(0.5, ledger.Today.Dollars, 9);
        await Assert.ThrowsAsync<BrainException>(() => Once(brain, "die"));
        Assert.Equal(["say \"café 1\"", "done"], await Once(brain, "c"));
    }
}
