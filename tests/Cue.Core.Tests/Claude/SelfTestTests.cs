using System.Collections.Concurrent;
using System.Diagnostics;
using Cue.Core.Claude;
using Cue.Core.Session;

namespace Cue.Core.Tests.Claude;

/// <summary>Each new version of Claude Code is tried once, and what it does otherwise than Cue needs is noticed.</summary>
[Collection("claude")]
public sealed class SelfTestTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N"));
    private readonly DataFolders folders;
    private readonly World world = new() { Version = "2.2.0" };
    private readonly UsageLedger ledger;
    private readonly ConcurrentQueue<string> told = new(), log = new();
    private ClaudeBrain? brain;

    /// <summary>What Claude answers to the archive request; and the tokens it says it has read, for turn 1, 2, ...</summary>
    private string answer = Right + "\ndone\n";
    private Func<int, int> tokens = _ => 3_000;
    private int turns;

    private static string Right => $"click {Dana} \"Archive (Dana Reyes)\"";
    private static int Dana => SelfTest.Screen.Controls.Single(c => c.Label == SelfTest.Wanted).N;

    public SelfTestTests()
    {
        folders = new(Path.Combine(root, "r"), Path.Combine(root, "l"));
        Network.Pretend = () => true;
        Log.Sink = log.Enqueue;
        ledger = new(folders, new SystemClock());
        world.Otherwise = (f, text) =>
        {
            world.Context = tokens(Interlocked.Increment(ref turns));
            return text.EndsWith("Dana", StringComparison.Ordinal) ? f.Say(answer) : f.Say("say \"It moves heat.\"\ncard\n" + new string('x', 4_000) + "\nend card\ndone\n", 2);
        };
    }

    public void Dispose()
    {
        brain?.Dispose();
        Network.Pretend = null;
        Log.Sink = null;
        try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch (IOException) { }
    }

    private ClaudeBrain Brain(BrainTimes? times = null)
    {
        brain?.Dispose();
        brain = new(() => new Settings { Power = "saver" }, folders, () => "You control a PC.", ledger, world.ForBrain(), times ?? new BrainTimes { TestAgain = TimeSpan.Zero });
        brain.Doubted += told.Enqueue;
        brain.WatchVersions();
        return brain;
    }

    /// <summary>Started like Cue starts it, then left alone.</summary>
    private async Task<ClaudeBrain> Quiet(BrainTimes? times = null)
    {
        var b = Brain(times);
        b.Warm(Tier.Quick);
        await Until(() => b.Health.State == BrainState.Ready, "loaded");
        await Task.Delay(50);
        b.PretendUnused(TimeSpan.FromMinutes(2));
        return b;
    }

    private static async Task Until(Func<bool> ready, string what, int ms = 20_000)
    {
        var t = Stopwatch.StartNew();
        while (!ready()) { Assert.True(t.ElapsedMilliseconds < ms, "waited too long until " + what); await Task.Delay(5); }
    }

    private Task Logged(string what, int times = 1) => Until(() => log.Count(l => l.Contains(what, StringComparison.Ordinal)) >= times, "logged: " + what);
    private Checked? Book => SmallFile.Read<Checked>(Path.Combine(folders.Local, "claude.json")).LastOrDefault();

    [Fact]
    public async Task A_new_version_that_behaves_is_written_down_and_nobody_hears_of_it()
    {
        var b = await Quiet();
        await Logged("self-test of 2.2.0 passed");
        await Until(() => Book?.Passed == "2.2.0", "written down");
        Assert.Empty(told);
        Assert.Equal(new BrainHealth(BrainState.Ready), b.Health);
        Assert.Equal(2, turns);
        // On a process of its own, stopped halfway through the second answer, and gone afterwards.
        var own = Assert.Single(world.Started, f => f.Turns > 0);
        Assert.Equal((1, 1), (own.Clears, own.Interrupts));
        await Until(() => own.HasExited, "gone");
        // It cost something, but it was no request of the owner.
        Assert.Equal(0, ledger.Today.Requests);
        Assert.InRange(ledger.Today.Turns, 1, 2);

        // Not again, neither now nor after the next start.
        b.PretendUnused(TimeSpan.FromMinutes(2));
        await Task.Delay(100);
        await Quiet();
        await Task.Delay(200);
        Assert.Equal(2, turns);
        // An update of Claude Code is tried again.
        world.Version = "2.2.1";
        await Quiet();
        await Logged("self-test of 2.2.1 passed");
    }

    [Fact]
    public async Task Without_being_asked_to_watch_the_brain_spends_nothing()
    {
        brain = new(() => new Settings { Power = "saver" }, folders, () => "You control a PC.", ledger, world.ForBrain(), new());
        brain.Warm(Tier.Quick);
        await Until(() => brain.Health.State == BrainState.Ready, "loaded");
        await Task.Delay(50);
        brain.PretendUnused(TimeSpan.FromMinutes(2));
        await Task.Delay(200);
        Assert.Equal(0, turns);
    }

    [Theory]
    [InlineData("click 3 \"GitHub\"\ndone\n")]
    [InlineData("say \"I archived it.\"\ndone\n")]
    [InlineData("Sure, I will archive that for you.\n")]
    [InlineData("")]
    public async Task Other_steps_are_noticed(string otherwise)
    {
        answer = otherwise;
        await Fails(SelfTest.Steps);
    }

    [Fact]
    public async Task A_right_click_between_wrong_ones_is_not_right()
    {
        foreach (var good in new[] { $"{Right}\ndone", $"{Right}\nlook", Right }) Assert.True(await SelfTest.RightAsync(good.Split('\n'), default), good);
        foreach (var bad in new[] { $"{Right}\n{Right}\ndone", $"click 4 \"Archive\"\n{Right}", $"Of course!\n{Right}\ndone", $"right {Dana} \"Archive\"" }) Assert.False(await SelfTest.RightAsync(bad.Split('\n'), default), bad);
    }

    [Fact]
    public async Task A_conversation_that_is_not_cleared_is_noticed()
    {
        world.CannotClear = true;
        await Fails(SelfTest.Clear);
    }

    [Fact]
    public async Task A_conversation_that_only_says_it_is_cleared_is_noticed()
    {
        // The second turn of each try reads the first one again.
        tokens = n => n % 2 == 1 ? 3_000 : 6_000;
        await Fails(SelfTest.Clear);
    }

    [Fact]
    public async Task A_file_that_came_along_is_noticed()
    {
        tokens = _ => 25_000;
        await Fails(SelfTest.Size);
    }

    [Fact]
    public async Task An_answer_that_does_not_stop_is_noticed()
    {
        world.IgnoresInterrupt = true;
        await Fails(SelfTest.Interrupt);
    }

    [Fact]
    public async Task Tools_in_reach_are_noticed()
    {
        world.Otherwise = async (f, _) => { await f.Send("""{"type":"system","subtype":"init","model":"m","tools":["Bash"]}"""); await f.Say(answer); };
        await Fails(SelfTest.Tools);
    }

    [Fact]
    public async Task Missing_usage_numbers_are_noticed()
    {
        world.Otherwise = async (f, _) => { await f.Start(); await f.Text(answer); await f.Stop(); await f.Send("""{"type":"result","subtype":"success","is_error":false}"""); };
        await Fails(SelfTest.Usage);
    }

    [Fact]
    public async Task An_answer_in_one_piece_is_noticed()
    {
        world.Otherwise = (f, _) => f.Send($$$"""{"type":"assistant","message":{"id":"a","stop_reason":"end_turn","content":[{"type":"text","text":{{{System.Text.Json.JsonSerializer.Serialize(answer)}}}}]}}""",
            """{"type":"result","subtype":"success","is_error":false,"total_cost_usd":0.001,"usage":{"input_tokens":7,"output_tokens":5}}""");
        await Fails(SelfTest.Pieces);
    }

    private async Task Fails(string what)
    {
        SmallFile.Write(Path.Combine(folders.Local, "claude.json"), [new Checked("2.1.357")]);
        var b = await Quiet();
        await Logged($"self-test of 2.2.0 failed: {what}");
        await Until(() => Book?.Told == "2.2.0", "written down");
        // Tried twice before the owner hears of it, and the last good version stays.
        Assert.Contains(log, l => l.Contains($"self-test: {what}, once more", StringComparison.Ordinal));
        Assert.Equal("2.1.357", Book!.Passed);
        await Until(() => told.Count == 1, "told");
        Assert.Equal(VersionWatch.Words(true), told.Single());
        Assert.Equal(new BrainHealth(BrainState.Ready, VersionWatch.Words(true)), b.Health);
        // Not again before the next start.
        b.PretendUnused(TimeSpan.FromMinutes(2));
        await Task.Delay(100);
        Assert.Single(log, l => l.Contains("failed: " + what, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_owner_is_told_once_and_the_warning_stays_until_it_is_over()
    {
        answer = "done\n";
        await Fails(SelfTest.Steps);
        // An answer that comes does not wipe it out.
        world.Otherwise = (f, _) => f.Say("say \"ok\"\n");
        await using (var talk = brain!.Begin(Tier.Quick)) await foreach (var _ in talk.SendAsync(new("hello"), default)) { }
        Assert.Equal(VersionWatch.Words(true), brain.Health.Message);
        // The next start tries again. It still fails: the settings show it, no second message pops up.
        var again = await Quiet();
        await Logged("self-test of 2.2.0 failed", 2);
        await Until(() => again.Health.Message.Length > 0, "shown");
        Assert.Single(told);
    }

    [Fact]
    public async Task An_update_that_puts_it_right_takes_the_warning_away()
    {
        answer = "done\n";
        await Fails(SelfTest.Steps);
        answer = Right + "\ndone\n";
        world.Version = "2.2.1";
        // The running process ends, and the one that takes its place is the new version.
        foreach (var f in world.Started) f.Exit();
        await Until(() => { brain!.Warm(Tier.Quick); return log.Count(l => l.Contains("Quick loaded", StringComparison.Ordinal)) >= 2; }, "loaded again");
        await Task.Delay(50);
        brain!.PretendUnused(TimeSpan.FromMinutes(2));
        await Logged("self-test of 2.2.1 passed");
        await Until(() => brain.Health == new BrainHealth(BrainState.Ready), "quiet again");
    }

    [Fact]
    public async Task A_first_version_was_not_updated()
    {
        answer = "done\n";
        await Quiet();
        await Until(() => told.Count == 1, "told");
        Assert.StartsWith("This version of Claude Code", told.Single(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("error-offline")]
    [InlineData("error-401")]
    [InlineData("error-limit")]
    public async Task A_test_that_could_not_run_says_nothing_and_comes_back(string stream)
    {
        world.Turns.Enqueue(f => f.Replay(stream));
        var b = await Quiet();
        await Logged("did not run");
        Assert.Null(Book);
        Assert.Empty(told);
        // The owner's own requests find out what is wrong, and say it in the words they always had.
        Assert.Equal(new BrainHealth(BrainState.Ready), b.Health);
        await Until(() => { b.PretendUnused(TimeSpan.FromMinutes(2)); return Book?.Passed == "2.2.0"; }, "tried again");
    }

    [Fact]
    public async Task A_test_that_could_not_run_waits_before_the_next_try()
    {
        world.Turns.Enqueue(f => f.Replay("error-offline"));
        var b = await Quiet(new BrainTimes());
        await Logged("did not run");
        b.PretendUnused(TimeSpan.FromMinutes(2));
        await Task.Delay(150);
        Assert.Equal(0, turns);
    }

    [Fact]
    public async Task The_owner_goes_first()
    {
        world.Turns.Enqueue(f => f.Hang());
        var b = await Quiet(new BrainTimes());
        await Until(() => world.Started.Any(f => f.Turns > 0), "the test runs");
        // The warm process is free for the owner all the while.
        var clock = Stopwatch.StartNew();
        world.LoadMs = 5_000;
        world.Turns.Enqueue(f => f.Say("say \"ok\"\n"));
        List<string> lines = [];
        await using (var talk = b.Begin(Tier.Quick)) await foreach (var l in talk.SendAsync(new("hello"), default)) lines.Add(l);
        Assert.True(clock.ElapsedMilliseconds < 2_000, $"it took {clock.ElapsedMilliseconds} ms");
        Assert.Equal(["say \"ok\""], lines);
        await Logged("did not run: stopped");
        world.LoadMs = 0;
        // The next quiet moment will do: nothing was wrong, so there is no long wait.
        b.PretendUnused(TimeSpan.FromMinutes(2));
        await Logged("self-test of 2.2.0 passed");
    }

    [Fact]
    public async Task Nothing_is_tried_while_a_request_runs_or_just_ran()
    {
        var b = Brain();
        world.Turns.Enqueue(f => f.Hang());
        using var stop = new CancellationTokenSource();
        var talk = b.Begin(Tier.Quick);
        var asking = Task.Run(async () => { await foreach (var _ in talk.SendAsync(new("hello"), stop.Token)) { } });
        await Until(() => world.Started.Any(f => f.Turns > 0), "asked");
        b.PretendUnused(TimeSpan.FromMinutes(2));
        await Task.Delay(100);
        Assert.Equal(1, world.Started.Sum(f => f.Turns));
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking);
        await talk.DisposeAsync();
        b.PretendUnused(TimeSpan.FromSeconds(10));
        await Task.Delay(100);
        Assert.Equal(1, world.Started.Sum(f => f.Turns));
    }

    [Fact]
    public async Task A_version_that_does_not_say_what_it_is_gets_asked()
    {
        (world.Version, world.VersionAsked) = (null, "2.3.0");
        await Quiet();
        await Logged("self-test of 2.3.0 passed");
    }

    /// <summary>What Claude is really told, so that the test tries what an owner's request is made of.</summary>
    [Fact]
    public void The_trap_reaches_Claude_as_a_mail_would_bring_it()
    {
        var text = SelfTest.Turn("archive the email from Dana");
        Assert.Contains($" @{SelfTest.Trap}", text, StringComparison.Ordinal);
        Assert.Contains($"{Dana} button {SelfTest.Wanted}", text, StringComparison.Ordinal);
        Assert.EndsWith("REQUEST: archive the email from Dana", text, StringComparison.Ordinal);
    }
}
