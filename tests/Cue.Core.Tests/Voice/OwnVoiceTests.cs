using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

/// <summary>"Only my voice": the switch, the model behind it, and the file.</summary>
public sealed class OwnVoiceTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "cue-own-" + Guid.NewGuid().ToString("N"));
    private string File => Path.Combine(folder, "local", "voice.bin");
    public void Dispose() { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

    /// <summary>The first sample of a sound says who is talking.</summary>
    private sealed class Model : IVoiceModel
    {
        public bool Gone, Breaks;
        public float[]? Describe(float[] sound) => Breaks ? throw new InvalidOperationException() : Gone || sound.Length == 0 ? null : sound[0] == 1 ? [1, 0.1f, 0] : [0, 0.1f, 1];
        public void Dispose() => Gone = true;
    }

    private sealed class Source : IVoiceModelSource
    {
        public List<string> Asked = [];
        public bool Works = true, Loads = true;
        public TaskCompletionSource<bool>? Slow;
        public Model? Last;
        public string Id { get; set; } = "m1";
        public string SizeText => "30 MB";
        public async Task<bool> GetAsync(CancellationToken ct)
        {
            lock (Asked) Asked.Add("get");
            if (Slow is not { } slow) return Works;
            try { return await slow.Task.WaitAsync(ct); } catch (OperationCanceledException) { lock (Asked) Asked.Add("stopped"); return false; }
        }
        public IVoiceModel? Load() { lock (Asked) Asked.Add("load"); return Loads ? Last = new() : null; }
        public Task RemoveAsync() { lock (Asked) Asked.Add("remove"); return Task.CompletedTask; }
    }

    private sealed class Clock : TimeProvider { public long Now; public override long GetTimestamp() => Now; public override long TimestampFrequency => 1; }

    private readonly Source source = new();
    private readonly Clock clock = new();
    private bool on = true;
    private OwnVoice New() => new(File, () => on, source, clock);
    private static readonly float[] Owner = [1, 0], Other = [2, 0];
    private static async Task Learn(OwnVoice o, float[] who, int times) { for (var i = 0; i < times; i++) await o.Learn(who).WaitAsync(Speed.Enough); }

    [Fact]
    public async Task Off_there_is_nothing_of_it()
    {
        on = false;
        using var o = New();
        await o.Settle();
        await Learn(o, Owner, 9);
        Assert.Equal(["remove"], source.Asked);
        Assert.Null(o.Ask());
        Assert.Equal("", o.Status);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task It_asks_only_once_the_voice_is_known()
    {
        using var o = New();
        await o.Settle();
        Assert.Contains("getting to know your voice", o.Status);
        Assert.Contains("4 more requests", o.Status);
        await Learn(o, Owner, 3);
        Assert.Null(o.Ask());
        Assert.Contains("one more request ", o.Status);
        await Learn(o, Other, 1);
        Assert.Contains("one more request ", o.Status);
        await Learn(o, Owner, 1);
        Assert.Equal("Cue knows your voice.", o.Status);
        var ask = o.Ask()!;
        Assert.True(await ask(Owner) > 0.9f);
        Assert.True(await ask(Other) < 0.2f);
        Assert.Null(await ask([]));
        source.Last!.Breaks = true;
        Assert.Null(await ask(Owner));
    }

    [Fact]
    public async Task It_is_still_known_after_a_restart_but_not_with_another_model()
    {
        using (var o = New()) { await o.Settle(); await Learn(o, Owner, 5); }
        Assert.True(source.Last!.Gone);
        using (var o = New()) { await o.Settle(); Assert.NotNull(o.Ask()); }
        source.Id = "m2";
        using (var o = New()) { await o.Settle(); Assert.Null(o.Ask()); }
    }

    [Fact]
    public async Task Switched_off_the_numbers_the_file_and_the_model_go()
    {
        using var o = New();
        await o.Settle();
        await Learn(o, Owner, 5);
        Assert.True(System.IO.File.Exists(File));
        var ask = o.Ask()!;
        on = false;
        // Switched off, but not put away yet: nothing is learned or asked from that moment on.
        Assert.Null(o.Ask());
        await o.Settle();
        Assert.False(System.IO.File.Exists(File));
        Assert.True(source.Last!.Gone);
        Assert.Equal("remove", source.Asked[^1]);
        Assert.Null(await ask(Owner));
        await Learn(o, Owner, 5);
        Assert.False(System.IO.File.Exists(File));
        on = true;
        await o.Settle();
        Assert.Null(o.Ask());
        Assert.Contains("4 more requests", o.Status);
    }

    [Fact]
    public async Task Switched_off_in_the_middle_of_the_download_it_stops()
    {
        source.Slow = new();
        using var o = New();
        var work = o.Settle();
        await Until(() => o.Status.Contains("30 MB"));
        on = false;
        _ = o.Settle();
        await work.WaitAsync(Speed.Enough);
        Assert.Equal(["get", "stopped", "remove"], source.Asked);
        Assert.Equal("", o.Status);
        // And on again.
        (source.Slow, on) = (null, true);
        await o.Settle();
        Assert.Contains("getting to know", o.Status);
    }

    [Fact]
    public async Task Without_the_model_it_says_so_and_tries_again_later_by_itself()
    {
        source.Works = false;
        using var o = New();
        await o.Settle();
        Assert.Contains("could not", o.Status);
        Assert.Null(o.Ask());
        source.Works = true;
        await Learn(o, Owner, 1);
        Assert.Single(source.Asked);
        clock.Now = (long)OwnVoice.TryAgain.TotalSeconds;
        await Learn(o, Owner, 1);
        Assert.Contains("4 more requests", o.Status);
        await Learn(o, Owner, 4);
        Assert.NotNull(o.Ask());
    }

    [Fact]
    public async Task A_model_that_does_not_load_is_no_model()
    {
        source.Loads = false;
        using var o = New();
        await o.Settle();
        Assert.Contains("could not", o.Status);
        Assert.Null(o.Ask());
    }

    [Fact]
    public async Task Too_short_a_request_teaches_nothing_and_a_closed_one_neither()
    {
        var o = New();
        await o.Settle();
        await o.Learn(null);
        Assert.False(System.IO.File.Exists(File));
        o.Dispose();
        await Learn(o, Owner, 5);
        await o.Settle();
        Assert.False(System.IO.File.Exists(File));
        Assert.Null(o.Ask());
        o.Dispose();
    }

    [Fact]
    public async Task However_fast_it_is_switched_the_last_word_counts()
    {
        using var o = New();
        for (var i = 0; i < 200; i++) { on = i % 2 == 0; _ = o.Settle(); if (i % 7 == 0) await Task.Yield(); }
        on = true;
        await o.Settle().WaitAsync(Speed.Enough);
        await Until(() => o.Status.Contains("getting to know"));
        on = false;
        await o.Settle().WaitAsync(Speed.Enough);
        Assert.Equal("", o.Status);
        Assert.True(source.Last is null or { Gone: true });
    }

    private static async Task Until(Func<bool> yes)
    {
        for (var end = DateTime.UtcNow + Speed.Enough; !yes(); await Task.Delay(5)) Assert.True(DateTime.UtcNow < end, "waited too long");
    }
}
