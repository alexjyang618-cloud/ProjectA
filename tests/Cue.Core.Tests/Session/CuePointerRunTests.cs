using System.Collections.Concurrent;
using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>Cue's own pointer is told when a request begins and how it ends.</summary>
public class CuePointerRunTests
{
    private sealed class Told : IPointer
    {
        public readonly ConcurrentQueue<string> Calls = new();
        public void Begin() => Calls.Enqueue("begin");
        public void FlyTo(int x, int y) => Calls.Enqueue("fly");
        public void Follow(int x, int y, int ms) => Calls.Enqueue("follow");
        public void Click() => Calls.Enqueue("click");
        public void Rest(Box place) => Calls.Enqueue("rest");
        public void End() => Calls.Enqueue("end");
        public void Hide() => Calls.Enqueue("hide");
    }

    private static (Rig, Told) With() { var (rig, told) = (new Rig(), new Told()); rig.Conductor.Pointer = told; return (rig, told); }

    [Fact]
    public async Task A_request_that_is_done_ends_it()
    {
        var (rig, told) = With();
        using var _ = rig;
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask("save this and tell nobody");
        Assert.Equal(["begin", "end"], told.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Esc_and_the_owners_own_hand_put_it_away_at_once(bool esc)
    {
        var (rig, told) = With();
        using var _ = rig;
        rig.Pc.Hold = new();
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        rig.Speak("save this and tell nobody");
        await rig.Until(() => !rig.Pc.Started.IsEmpty);
        if (esc) rig.Keys.Esc(); else rig.Keys.Touch();
        await rig.Until(() => !rig.Conductor.Busy);
        Assert.Equal(["begin", "hide"], told.Calls);
    }

    [Fact]
    public async Task Without_one_everything_goes_on()
    {
        using var rig = new Rig();
        rig.Brain.Then(new Step.Click(1, "Save"), new Step.Done());
        await rig.Ask("save this and tell nobody");
        Assert.Single(rig.Pc.Steps);
    }
}
