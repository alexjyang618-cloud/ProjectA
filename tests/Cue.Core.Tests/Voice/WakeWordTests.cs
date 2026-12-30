using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

/// <summary>The switch of the wake word and the model behind it.</summary>
public class WakeWordTests
{
    private sealed class Model : IPhraseModel { public bool Gone; public IPhraseEar Listen() => throw new NotSupportedException(); public void Dispose() => Gone = true; }

    private sealed class Source : IPhraseSource
    {
        public List<string> Asked = [];
        public bool Works = true, Loads = true;
        public TaskCompletionSource<bool>? Slow;
        public Model? Last;
        public string SizeText => "5 MB";
        public async Task<bool> GetAsync(CancellationToken ct)
        {
            lock (Asked) Asked.Add("get");
            if (Slow is not { } slow) return Works;
            try { return await slow.Task.WaitAsync(ct); } catch (OperationCanceledException) { lock (Asked) Asked.Add("stopped"); return false; }
        }
        public IPhraseModel? Load() { lock (Asked) Asked.Add("load"); return Loads ? Last = new() : null; }
        public Task RemoveAsync() { lock (Asked) Asked.Add("remove"); return Task.CompletedTask; }
    }

    private sealed class Clock : TimeProvider { public long Now; public override long GetTimestamp() => Now; public override long TimestampFrequency => 1; }

    private readonly Source source = new();
    private readonly Clock clock = new();
    private bool on = true;
    private WakeWord New() => new(() => on, source, clock);

    [Fact]
    public async Task Off_there_is_nothing_of_it()
    {
        on = false;
        using var w = New();
        await w.Settle();
        Assert.Equal(["remove"], source.Asked);
        Assert.Null(w.Model);
        Assert.Equal("", w.Status);
    }

    [Fact]
    public async Task On_it_is_fetched_once_and_off_it_goes()
    {
        source.Slow = new();
        using var w = New();
        var changes = 0;
        w.Changed += () => changes++;
        var first = w.Settle();
        while (changes == 0) await Task.Delay(1);
        Assert.Contains("getting what it needs for this (5 MB)", w.Status);
        source.Slow.SetResult(true);
        await first.WaitAsync(Speed.Enough);
        Assert.NotNull(w.Model);
        Assert.Equal("", w.Status);
        await w.Settle();
        Assert.Equal(["get", "load"], source.Asked);
        on = false;
        await w.Settle();
        Assert.Null(w.Model);
        Assert.True(source.Last!.Gone);
        Assert.Equal("remove", source.Asked[^1]);
    }

    [Fact]
    public async Task Switched_off_in_the_middle_the_download_stops()
    {
        source.Slow = new();
        using var w = New();
        var work = w.Settle();
        while (true) { lock (source.Asked) if (source.Asked.Count > 0) break; await Task.Delay(1); }
        on = false;
        _ = w.Settle();
        await work.WaitAsync(Speed.Enough);
        Assert.Equal(["get", "stopped", "remove"], source.Asked);
        Assert.Null(w.Model);
    }

    [Theory]
    [InlineData(false, true)] [InlineData(true, false)]
    public async Task What_did_not_work_is_tried_again_later(bool works, bool loads)
    {
        (source.Works, source.Loads) = (works, loads);
        using var w = New();
        await w.Settle();
        Assert.Contains("could not get", w.Status);
        var asked = source.Asked.Count;
        w.Retry();
        Assert.Equal(asked, source.Asked.Count);
        (source.Works, source.Loads) = (true, true);
        clock.Now += (long)WakeWord.TryAgain.TotalSeconds;
        w.Retry();
        await w.Settle();
        Assert.NotNull(w.Model);
    }

    [Theory]
    [InlineData(false, false, false)] [InlineData(true, false, true)] [InlineData(false, true, true)]
    public void Only_my_voice_is_for_both_ways_of_listening_without_a_key(bool open, bool wake, bool wanted)
    {
        Assert.Equal(wanted, OwnVoice.Wanted(new Settings { OpenMic = open, WakeWord = wake, OnlyMyVoice = true }));
        Assert.False(OwnVoice.Wanted(new Settings { OpenMic = open, WakeWord = wake }));
    }
}
