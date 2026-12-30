using System.Text;
using Cue.Core.Api;
using Cue.Core.Claude;

namespace Cue.Core.Tests.Api;

public sealed class ApiPartsTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

    // ---- Models ----

    [Theory]
    [InlineData("haiku", "claude-haiku-5-5")]
    [InlineData(" Sonnet ", "claude-sonnet-5-6")]
    [InlineData("opus", "claude-opus-5-6")]
    [InlineData("sonnet[1m]", "claude-sonnet-5-6")]
    [InlineData("claude-opus-5-5", "claude-opus-5-5")]
    public void Short_names_become_full_ids(string name, string id) => Assert.Equal(id, ApiModel.FullId(name));

    [Fact]
    public void Each_tier_has_its_model_and_effort()
    {
        var s = new Settings();
        Assert.Equal((ApiModel.Haiku, "medium"), (ApiModel.For(Tier.Quick, s).Id, ApiModel.For(Tier.Quick, s).Effort));
        Assert.Equal((ApiModel.Sonnet, "low"), (ApiModel.For(Tier.Smart, s).Id, ApiModel.For(Tier.Smart, s).Effort));
        Assert.Equal((ApiModel.Opus, "medium"), (ApiModel.For(Tier.Deep, s).Id, ApiModel.For(Tier.Deep, s).Effort));
        // This one refuses a request that names an effort.
        Assert.Null(ApiModel.For(Tier.Quick, s with { QuickModel = "claude-haiku-4-5" }).Effort);
    }

    // ---- Prices ----

    [Theory]
    [InlineData("claude-haiku-5-5", 10_000, 10_000, 10_000, 0.001 + 0.0001 + 0.00125 + 0.005)]
    [InlineData("claude-haiku-5-5", 60_000, 30_000, 10_001, 0.03 + 0.0015 + 0.00625 + 0.025)]
    [InlineData("claude-sonnet-5-6", 10_000, 10_000, 10_000, 0.02 + 0.001 + 0.025 + 0.1)]
    [InlineData("claude-opus-5-6", 10_000, 10_000, 10_000, 0.04 + 0.002 + 0.05 + 0.2)]
    [InlineData("claude-opus-5-6-20261201", 10_000, 0, 0, 0.04 + 0.2)]
    [InlineData("claude-opus-5-60", 10_000, 0, 0, 0)]
    [InlineData("something-else", 10_000, 0, 0, 0)]
    public void Prices_are_those_of_the_list(string model, long input, long read, long write, double dollars) =>
        Assert.Equal(dollars, Prices.Dollars(model, input, read, write, 10_000), 4);

    [Fact]
    public void A_search_is_a_cent_and_a_short_request_a_twentieth_of_one()
    {
        Assert.Equal(0.02, Prices.Dollars("claude-haiku-5-5", 0, 0, 0, 0, 2), 9);
        // What Settings tells the owner: the rules from the cache, a screen of 1,500 tokens, an answer of 500.
        Assert.InRange(Prices.Dollars("claude-haiku-5-5", 100, 2_600, 1_500, 500), 0.0003, 0.0007);
    }

    // ---- The key's file ----

    private static byte[] Turned(byte[] b) => [.. b.Select(x => (byte)(x ^ 0x5A))];

    [Fact]
    public void The_key_is_kept_unreadable_and_read_again_only_when_it_changed()
    {
        var path = Path.Combine(folder, "sub", "api.key");
        var opened = 0;
        var file = new ApiKeyFile(path, Turned, b => { opened++; return Turned(b); });
        Assert.Null(file.Read());
        Assert.False(file.Exists);
        file.Write(" sk-ant-one\r\n");
        Assert.True(file.Exists);
        Assert.Equal(("sk-ant-one", "sk-ant-one", 1), (file.Read(), file.Read(), opened));
        Assert.DoesNotContain("sk-ant", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(Path.GetDirectoryName(path)!));

        // Another Cue, or the owner, put another one there.
        File.WriteAllBytes(path, Turned(Encoding.UTF8.GetBytes("sk-ant-number-two")));
        Assert.Equal("sk-ant-number-two", file.Read());
        file.Write("sk-ant-333");
        Assert.Equal("sk-ant-333", file.Read());
        file.Remove();
        Assert.Null(file.Read());
        file.Remove();
    }

    [Fact]
    public void A_file_of_another_user_is_no_key_and_no_crash()
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "api.key");
        File.WriteAllText(path, "?");
        var file = new ApiKeyFile(path, Turned, _ => throw new InvalidOperationException());
        Assert.Null(file.Read());
        Assert.True(file.Exists);
    }

    [Theory]
    [InlineData("sk-ant-api03-a_B", true)]
    [InlineData("", false)]
    [InlineData("two words", false)]
    [InlineData("sk-ant\u200B", false)]
    public void A_key_is_letters_digits_and_signs(string key, bool sound) => Assert.Equal(sound, ApiKeyFile.Sound(key));

    // ---- The switch ----

    private sealed class Pretend(string name) : IBrain, IWebSearch, IBrainActivity
    {
        public List<string> Asked { get; } = [];
        public BrainHealth Health { get; private set; } = new(BrainState.Ready, name);
        public event Action<BrainHealth>? HealthChanged;
        public event Action<TurnUsage>? Used;
        public event Action<BrainActivity>? Activity;
        public IBrainTalk Begin(Tier tier) { Asked.Add($"begin {tier}"); return null!; }
        public void Warm(Tier tier) => Asked.Add($"warm {tier}");
        public Task<string> SearchAsync(string words, CancellationToken ct) => Task.FromResult($"{name}: {words}");
        public void WarmSearch() => Asked.Add("warm search");
        public void Say(BrainState state) => HealthChanged?.Invoke(Health = new(state, name));
        public void Bill() { Used?.Invoke(new(name, 1, 0, 0, 1, 0, 0, 0)); Activity?.Invoke(BrainActivity.Thinking); }
    }

    [Fact]
    public async Task The_switch_follows_the_settings_from_one_request_to_the_next()
    {
        var settings = new Settings();
        Pretend code = new("code"), api = new("api");
        var brain = new BrainSwitch(() => settings, code, api);
        List<string> heard = [];
        brain.HealthChanged += h => heard.Add($"{h.Message} {h.State}");
        brain.Used += u => heard.Add($"{u.Model} used");
        brain.Activity += a => heard.Add($"{a}");

        brain.Begin(Tier.Smart);
        Assert.Equal(("code", "code: x"), (brain.Health.Message, await brain.SearchAsync("x", default)));
        // What is wrong with the one that is not chosen is nobody's trouble, but what it costs is.
        api.Say(BrainState.SignedOut);
        code.Say(BrainState.Offline);
        api.Bill();
        Assert.Equal(["code Offline", "api used", "Thinking"], heard);
        heard.Clear();

        settings = settings with { Brain = "api" };
        brain.SettingsChanged();
        brain.SettingsChanged();
        Assert.Equal(["api SignedOut"], heard);
        brain.Begin(Tier.Quick);
        brain.WarmSearch();
        Assert.Equal("api: y", await brain.SearchAsync("y", default));
        Assert.Equal(["begin Smart"], code.Asked);
        Assert.Equal(["warm Quick", "begin Quick", "warm search"], api.Asked);
    }

    // ---- The plan does not matter for an API key ----

    private sealed class Clock : IClock { public DateTime Now { get; set; } = DateTime.Now; }

    [Fact]
    public void A_used_up_plan_holds_back_only_what_runs_on_the_plan()
    {
        const string hard = "compare these two laptops for me";
        var settings = new Settings();
        var ledger = new UsageLedger(new(Path.Combine(folder, "r"), Path.Combine(folder, "l")), new Clock());
        var policy = new TierPolicy(() => settings, ledger);
        ledger.NotePlan([new("five_hour", 0.99, null)], paysExtra: true);
        ledger.NoteLimit(Tier.Smart, null);
        Assert.Equal((Tier.Quick, null, Tier.Quick), (policy.Start(hard, ScreenState.None), policy.Escalate(Tier.Quick), policy.GoOn(Tier.Smart)));
        settings = settings with { Brain = "api" };
        Assert.Equal((Tier.Smart, Tier.Smart, Tier.Smart), (policy.Start(hard, ScreenState.None), policy.Escalate(Tier.Quick), policy.GoOn(Tier.Smart)));
        // The owner's own limit counts for both.
        ledger.Add(Tier.Quick, new("claude-haiku-5-5", 1, 0, 0, 1, 3.5, 100, 200) { Billed = true }, true);
        Assert.Equal(Tier.Quick, policy.Start(hard, ScreenState.None));
    }

    [Fact]
    public void What_is_billed_is_counted_apart_and_survives_a_restart()
    {
        DataFolders folders = new(Path.Combine(folder, "r"), Path.Combine(folder, "l"));
        var clock = new Clock();
        var ledger = new UsageLedger(folders, clock);
        TurnUsage use = new("claude-haiku-5-5", 1, 0, 0, 1, 0.03, 100, 200);
        ledger.Add(Tier.Quick, use, true);
        ledger.Add(Tier.Quick, use with { ApiDollars = 0.02, Billed = true }, true);
        Assert.Equal("Today: 2 requests, 0.1 s to the first word, about $0.05 at API prices. About $0.02 of it is billed to your API account.", ledger.Summary());
        ledger.Flush();
        var day = new UsageLedger(folders, clock).Today;
        Assert.Equal((2, 0.05, 0.02), (day.Lines.Count, Math.Round(day.Dollars, 6), Math.Round(day.Billed, 6)));
    }
}
