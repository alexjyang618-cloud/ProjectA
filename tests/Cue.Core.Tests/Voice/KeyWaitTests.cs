using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class KeyWaitTests
{
    private const uint LCtrl = 0xA2, LAlt = 0xA4, LShift = 0xA0, A = 0x41, D = 0x44, V = 0x56, Esc = 0x1B;

    private static KeyStroke Down(uint vk) => new(vk, 0, true, false);
    private static KeyStroke Up(uint vk) => new(vk, 0, false, false);
    private static string Said(IEnumerable<KeyStroke> keys) => string.Join(' ', keys.Select(k => $"{k.Vk:X2}{(k.Down ? "d" : "u")}"));

    [Fact]
    public void Without_the_type_key_nothing_waits()
    {
        var w = new KeyWait();
        Assert.False(w.Key(Down(A)));
        Assert.False(w.Key(Up(A)));
        Assert.False(w.On);
        Assert.Empty(w.Pass());
        Assert.Empty(w.Tick(100_000));
    }

    [Fact]
    public void What_is_typed_before_the_box_is_there_waits_and_goes_on_in_order()
    {
        var w = new KeyWait();
        w.Begin(1000);
        // The Ctrl and Alt of the type key itself go up as always: Windows must not keep them as held.
        Assert.False(w.Key(Up(LAlt)));
        Assert.False(w.Key(Up(LCtrl)));
        Assert.True(w.Key(Down(LShift)));
        Assert.True(w.Key(Down(A)));
        Assert.True(w.Key(Up(A)));
        Assert.True(w.Key(Up(LShift)));
        Assert.True(w.Key(Down(D)));
        Assert.Equal("A0d 41d 41u A0u 44d", Said(w.Pass()));
        Assert.True(w.On);
        Assert.False(w.Arrived());
        Assert.False(w.On);
        // The D went down in the box. Its up comes when all is over and goes there as any key does.
        Assert.False(w.Key(Up(D)));
    }

    [Fact]
    public void While_cue_has_borrowed_the_front_they_wait_longer_but_not_for_ever()
    {
        var w = new KeyWait();
        w.Begin(1000, 9000);
        Assert.True(w.Key(Down(A)));
        Assert.Empty(w.Tick(1000 + KeyWait.MostMs + 1));
        Assert.True(w.Key(Up(A)));
        Assert.Equal("41d 41u", Said(w.Tick(10_001)));
        Assert.False(w.On);
        // The next time is the typing box again.
        w.Begin(20_000);
        Assert.True(w.Key(Down(D)));
        Assert.Equal("44d", Said(w.Tick(20_001 + KeyWait.MostMs)));
    }

    [Fact]
    public void When_the_sign_behind_them_is_lost_nothing_stays_behind()
    {
        var w = new KeyWait();
        w.Begin(1000, 30_000);
        Assert.True(w.Key(Down(A)));
        Assert.Equal("41d", Said(w.Pass()));
        Assert.True(w.Key(Up(A)));
        Assert.True(w.Key(Down(D)));
        Assert.Empty(w.Tick(2000));
        Assert.Empty(w.Tick(2500));
        Assert.Equal("41u 44d", Said(w.Tick(2700)));
        Assert.False(w.On);
        // And with nothing left it is simply over.
        w.Begin(5000, 30_000);
        Assert.True(w.Key(Down(A)));
        Assert.Equal("41d", Said(w.Pass()));
        Assert.Empty(w.Tick(5100)); Assert.Empty(w.Tick(5800));
        Assert.False(w.On);
    }

    [Fact]
    public void Cue_takes_the_front_again_while_the_last_keys_are_still_on_their_way()
    {
        var w = new KeyWait();
        w.Begin(1000, 30_000);
        Assert.True(w.Key(Down(A)));
        Assert.Equal("41d", Said(w.Pass()));
        w.Begin(1005, 30_000);
        Assert.True(w.Key(Up(A)));
        // The first ones have arrived, and the others still wait: they would go to Cue's window now.
        Assert.False(w.Arrived());
        Assert.True(w.On);
        Assert.True(w.Key(Down(D)));
        Assert.Equal("41u 44d", Said(w.Pass()));
        // Begun and over before the first ones have arrived: everything goes on.
        w.Begin(1010, 30_000);
        Assert.True(w.Key(Up(D)));
        Assert.Empty(w.Pass());
        Assert.True(w.Arrived());
        Assert.Equal("44u", Said(w.Pass()));
        Assert.False(w.Arrived());
        Assert.False(w.On);
    }

    [Fact]
    public void What_is_typed_while_the_first_keys_are_on_their_way_does_not_overtake_them()
    {
        var w = new KeyWait();
        w.Begin(1000);
        Assert.True(w.Key(Down(A)));
        Assert.Equal("41d", Said(w.Pass()));
        Assert.True(w.Key(Up(A)));
        Assert.True(w.Key(Down(D)));
        Assert.Empty(w.Pass());             // asked twice: the first ones are still on their way
        Assert.True(w.Arrived());
        Assert.Equal("41u 44d", Said(w.Pass()));
        Assert.True(w.Key(Up(D)));
        Assert.True(w.Arrived());
        Assert.Equal("44u", Said(w.Pass()));
        Assert.False(w.Arrived());
        Assert.False(w.On);
        Assert.False(w.Key(Down(V)));
    }

    [Fact]
    public void A_box_that_was_there_before_anything_was_typed_ends_the_wait()
    {
        var w = new KeyWait();
        w.Begin(1000);
        Assert.False(w.Key(Up(LCtrl)));
        Assert.Empty(w.Pass());
        Assert.False(w.On);
        Assert.False(w.Key(Down(A)));
    }

    [Fact]
    public void A_box_that_never_comes_does_not_keep_the_keys()
    {
        var w = new KeyWait();
        w.Begin(1000);
        Assert.True(w.Key(Down(Esc)));
        Assert.True(w.Key(Up(Esc)));
        Assert.Empty(w.Tick(1000 + KeyWait.MostMs));
        Assert.True(w.On);
        Assert.Equal("1Bd 1Bu", Said(w.Tick(1001 + KeyWait.MostMs)));
        Assert.False(w.On);
        Assert.False(w.Key(Down(A)));
        Assert.Empty(w.Tick(100_000));
    }

    [Fact]
    public void Keys_that_never_arrive_do_not_hold_up_the_next_ones_for_ever()
    {
        var w = new KeyWait();
        w.Begin(1000);
        Assert.True(w.Key(Down(A)));
        Assert.Equal("41d", Said(w.Pass()));
        Assert.True(w.Key(Up(A)));
        Assert.Equal("41u", Said(w.Tick(1001 + KeyWait.MostMs)));
        Assert.False(w.On);
        // What comes through late changes nothing any more.
        Assert.False(w.Arrived());
        Assert.False(w.On);
    }

    [Fact]
    public void The_type_key_again_starts_the_time_anew_and_keeps_what_waits()
    {
        var w = new KeyWait();
        w.Begin(1000);
        Assert.True(w.Key(Down(A)));
        w.Begin(2000);
        Assert.Empty(w.Tick(2000 + KeyWait.MostMs));
        Assert.Equal("41d", Said(w.GiveUp()));
        Assert.False(w.On);
        Assert.Empty(w.GiveUp());
    }
}
