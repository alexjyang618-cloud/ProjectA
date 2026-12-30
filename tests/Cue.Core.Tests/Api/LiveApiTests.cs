using System.Diagnostics;
using Cue.Core.Api;
using Cue.Core.Claude;
using Cue.Core.Tests.Claude;
using Xunit.Abstractions;

namespace Cue.Core.Tests.Api;

/// <summary>Runs only with CUE_LIVE=api and a key in ANTHROPIC_API_KEY: about 11 turns and one web search, some ten cents, billed to that key's account.</summary>
public sealed class LiveApiFactAttribute : FactAttribute
{
    public static string? Key => Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
    public LiveApiFactAttribute() { if (LiveFactAttribute.Asked != "api" || string.IsNullOrWhiteSpace(Key)) Skip = "Set CUE_LIVE=api and ANTHROPIC_API_KEY to ask the real API."; }
}

/// <summary>
/// The brain against the real API, on any PC: set CUE_LIVE=api and ANTHROPIC_API_KEY, then
/// dotnet test tests/Cue.Core.Tests -c Release --filter LiveApi --logger "console;verbosity=detailed"
/// </summary>
[Collection("claude")]
public class LiveApiTests(ITestOutputHelper output)
{
    [LiveApiFact]
    public async Task Everything_with_the_real_API()
    {
        var root = Path.Combine(Path.GetTempPath(), "cue-live", Guid.NewGuid().ToString("N"));
        var folders = new DataFolders(Path.Combine(root, "r"), Path.Combine(root, "l"));
        var ledger = new UsageLedger(folders, new SystemClock());
        var settings = new Settings { Brain = "api" };
        // The prompt that Cue really sends: a short one would be too short for the cache.
        var rules = new Cue.Core.Language.Prompt().System(settings, ["Google Chrome", "Notepad", "Spotify"]);
        Log.Sink = l => { try { output.WriteLine("    " + l); } catch (InvalidOperationException) { } };
        try
        {
            using var brain = new ApiBrain(() => settings, () => LiveApiFactAttribute.Key, () => rules, ledger);
            var run = new LiveTests.Run(brain, output);
            var screen = LiveTests.Screen();
            Assert.Equal(BrainState.Ready, (await brain.CheckAsync()).State);
            Assert.Equal(BrainState.SignedOut, (await brain.TryKeyAsync("sk-ant-api03-not-a-key")).State);

            output.WriteLine("| tier | what | first text ms | first line ms | end ms | tokens in | from cache | out | $ | lines |");
            foreach (var tier in new[] { Tier.Quick, Tier.Smart, Tier.Deep })
            {
                Assert.Contains(await run.Once(tier, "click", screen + "REQUEST: archive the email from Dana"), l => l.StartsWith("click 9 "));
                await using var talk = brain.Begin(tier);
                Assert.Contains((await run.Ask(talk, "maths", "REQUEST: what's 18 percent of 240")).Lines, l => l.Contains("43.2"));
                // The second turn hands back the first answer as it came, and reads the prompt from the cache.
                Assert.Contains((await run.Ask(talk, "turn 2", "REQUEST: and half of that")).Lines, l => l.Contains("21.6"));
                Assert.True(talk.LastUsage?.CacheRead > 0, "nothing came from the cache");
            }

            var stop = new CancellationTokenSource();
            var clock = new Stopwatch();
            await using (var talk = brain.Begin(Tier.Quick))
            {
                try
                {
                    await foreach (var _ in talk.SendAsync(new("REQUEST: say the numbers from one to eighty as words, each in its own say step"), stop.Token))
                        if (!clock.IsRunning) { clock.Start(); await stop.CancelAsync(); }
                }
                catch (OperationCanceledException) { }
                Assert.InRange(clock.ElapsedMilliseconds, 0, 100);
                // What was cut short must leave a conversation that the API still takes.
                Assert.Contains((await run.Ask(talk, "after a cancel", "REQUEST: what's the capital of Peru")).Lines, l => l.Contains("Lima"));
            }

            Assert.Contains(await run.Once(Tier.Quick, "picture", "REQUEST: how much is due on this invoice?", LiveTests.Invoice()), l => l.Contains("128.40"));

            var search = Stopwatch.StartNew();
            var found = await brain.SearchAsync("newest stable version of Python", default);
            output.WriteLine($"search: {search.ElapsedMilliseconds} ms, {found.Length} characters");
            Assert.InRange(found.Length, 40, 8_000);
            Assert.Contains("https://", found);
            output.WriteLine(ledger.Summary());
        }
        finally
        {
            Log.Sink = null;
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }
}
