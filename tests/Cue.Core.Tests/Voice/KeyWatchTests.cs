using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class KeyWatchTests
{
    private const uint LCtrl = 0xA2, RCtrl = 0xA3, LShift = 0xA0, LAlt = 0xA4, RAlt = 0xA5, Win = 0x5B, Caps = 0x14, C = 0x43, Space = 0x20, Esc = 0x1B, F23 = 0x86, F13 = 0x7C, D = 0x44;

    /// <summary>A keyboard and the rest of Windows: what the watch lets through counts as pressed.</summary>
    private sealed class Board
    {
        public readonly HashSet<uint> Windows = [];
        public readonly List<KeySignal> Signals = [];
        public readonly List<uint> Passed = [];
        public readonly KeyWatch Watch;
        public long Now = 1000;
        public bool Acting;
        /// <summary>The owner is in another window than the one Cue works in.</summary>
        public bool Away;
        /// <summary>The last key was kept from other programs.</summary>
        public bool Kept;

        public Board(string[]? talk = null, string type = "ctrl+alt+space", string[]? dictate = null)
        {
            Watch = new KeyWatch(Windows.Contains);
            Watch.Configure(talk ?? ["rightctrl", "ctrl+win"], type, Signals, dictateKeys: dictate);
        }

        public Board Down(uint vk, int after = 10, uint scan = 0)
        {
            Now += after;
            if (!(Kept = Watch.Key(vk, scan, true, Now, Acting, Signals, Away))) { Windows.Add(vk); Passed.Add(vk); }
            return this;
        }

        public Board Up(uint vk, int after = 10, uint scan = 0)
        {
            Now += after;
            if (!(Kept = Watch.Key(vk, scan, false, Now, Acting, Signals, Away))) { Windows.Remove(vk); Passed.Add(vk); }
            return this;
        }

        /// <summary>Cue lets go of the key for Windows, as before each click of its own.</summary>
        public Board Lift(uint vk) { Windows.Remove(vk); Watch.Lifted(vk); return this; }

        public Board Also(params uint[] keys) { foreach (var k in keys) Down(k, 1); return this; }

        public Board Tick(int after) { Now += after; Watch.Tick(Now, Signals); return this; }
        public string Got { get { var s = string.Join(' ', Signals); Signals.Clear(); return s; } }
    }

    [Fact]
    public void Hold_is_talk_and_a_short_press_is_a_tap()
    {
        var b = new Board();
        Assert.Equal("TalkDown TalkUp", b.Down(RCtrl).Up(RCtrl, 600).Got);
        Assert.Equal("TalkDown TalkTapped", b.Down(RCtrl).Up(RCtrl, 120).Got);
        Assert.Equal(4, b.Passed.Count);        // right Ctrl still works as Ctrl
    }

    /// <summary>"Pause" in the menu passed an empty list, which means "right Ctrl, so that nobody is locked out".</summary>
    [Fact]
    public void Paused_no_key_means_anything_and_every_key_reaches_the_other_programs()
    {
        var b = new Board();
        b.Watch.Configure(["rightctrl", "ctrl+win"], "ctrl+alt+space", b.Signals, off: true);
        b.Down(RCtrl).Up(RCtrl, 600).Down(LCtrl).Down(Win).Up(Win, 600).Up(LCtrl).Down(LCtrl).Down(LAlt).Down(Space).Up(Space).Up(LAlt).Up(LCtrl);
        Assert.Equal("", b.Got);
        Assert.Equal(12, b.Passed.Count);
        b.Watch.Configure([], "", b.Signals);
        Assert.Equal("TalkDown TalkUp", b.Down(RCtrl).Up(RCtrl, 600).Got);
        Assert.Equal("TalkDown TalkUp", new Board(["no such key"]).Down(RCtrl).Up(RCtrl, 600).Got);
    }

    [Fact]
    public void Auto_repeat_is_one_press()
    {
        var b = new Board();
        b.Down(RCtrl);
        for (var i = 0; i < 40; i++) b.Down(RCtrl, 33);
        Assert.Equal("TalkDown TalkUp", b.Up(RCtrl).Got);
    }

    [Fact]
    public void Another_key_makes_it_a_shortcut()
    {
        var b = new Board();
        Assert.Equal("TalkDown TalkAborted", b.Down(RCtrl).Down(C, 90).Up(C).Up(RCtrl, 500).Got);
        Assert.Contains(C, b.Passed);
        Assert.Equal("TalkDown TalkUp", b.Down(RCtrl).Up(RCtrl, 600).Got);
    }

    [Fact]
    public void Right_ctrl_after_another_key_is_not_talk()
    {
        var b = new Board();
        Assert.Equal("", b.Down(LShift).Down(RCtrl).Up(RCtrl, 600).Up(LShift).Got);
        Assert.Equal("", b.Down(C).Down(RCtrl).Up(RCtrl, 600).Up(C).Got);
    }

    [Theory]
    [InlineData(LCtrl, Win)]
    [InlineData(Win, LCtrl)]
    [InlineData(Win, RCtrl)]
    public void Ctrl_and_win_together_talk_in_either_order(uint first, uint second)
    {
        var b = new Board();
        Assert.Equal("TalkDown Mask TalkUp", b.Down(first).Down(second).Up(second, 700).Up(first).Got);
        Assert.Equal("TalkDown Mask TalkTapped", b.Down(first).Down(second).Up(first, 80).Up(second).Got);
    }

    [Fact]
    public void Ctrl_win_with_a_third_key_stays_a_windows_shortcut()
    {
        var b = new Board();
        Assert.Equal("TalkDown Mask TalkAborted", b.Down(LCtrl).Down(Win).Down(D, 60).Up(D).Up(Win).Up(LCtrl).Got);
        Assert.Contains(D, b.Passed);
        Assert.Equal("", b.Down(LShift).Down(LCtrl).Down(Win).Up(Win, 600).Up(LCtrl).Up(LShift).Got);
    }

    [Fact]
    public void Right_ctrl_then_win_changes_into_the_chord()
    {
        // The first key is a talk key of its own; adding Win aborts that talk and starts the chord's.
        var b = new Board();
        Assert.Equal("TalkDown TalkAborted TalkDown Mask TalkUp", b.Down(RCtrl).Down(Win, 40).Up(Win, 700).Up(RCtrl).Got);
    }

    [Fact]
    public void Repeats_of_a_held_win_key_do_not_reach_windows()
    {
        var b = new Board();
        b.Down(LCtrl).Down(Win);
        for (var i = 0; i < 20; i++) b.Down(Win, i == 0 ? 500 : 33);
        Assert.Equal("TalkDown Mask TalkUp", b.Up(Win).Up(LCtrl).Got);
        Assert.Equal([LCtrl, Win, Win, LCtrl], b.Passed);       // each once down and once up
        Assert.Empty(b.Windows);
    }

    [Fact]
    public void Escape_while_holding_or_acting_is_for_cue_alone()
    {
        // Ctrl+Esc opens the Start menu, and an Esc to stop Cue must not also close what it was writing.
        var b = new Board();
        Assert.Equal("TalkDown Escape", b.Down(RCtrl).Down(Esc, 900).Down(Esc, 500).Up(Esc).Up(RCtrl, 100).Got);
        Assert.DoesNotContain(Esc, b.Passed);
        b.Acting = true;
        Assert.Equal("Escape", b.Down(Esc).Up(Esc).Got);
        Assert.DoesNotContain(Esc, b.Passed);
        b.Acting = false;
        Assert.Equal("Escape", b.Down(Esc).Up(Esc).Got);
        Assert.Equal(2, b.Passed.Count(k => k == Esc));
        Assert.Equal("TalkDown TalkUp", b.Down(RCtrl).Up(RCtrl, 600).Got);
    }

    [Fact]
    public void A_lost_key_up_of_the_copilot_key_is_noticed_by_the_keys_it_presses()
    {
        var b = new Board(["copilot"]);
        b.Down(Win).Down(LShift, 1).Down(F23, 1).Tick(200).Tick(100);
        Assert.Equal("TalkDown Mask", b.Got);
        b.Windows.Clear();                      // let go while Windows asked for an administrator's consent
        Assert.Equal("TalkUp", b.Tick(100).Got);
        // A keyboard that lets go of Win and Shift at once and holds only F23 goes on.
        b = new Board(["copilot"]);
        b.Down(Win).Down(LShift, 1).Down(F23, 1).Up(LShift, 1).Up(Win, 1).Tick(200).Tick(3000);
        Assert.Equal("TalkDown Mask", b.Got);
        Assert.Equal("TalkUp", b.Up(F23, 100).Got);
    }

    [Fact]
    public void Copilot_key_is_kept_from_windows()
    {
        var b = new Board(["copilot"]);
        b.Down(Win).Down(LShift, 1).Down(F23, 1).Up(F23, 700).Up(LShift, 1).Up(Win, 1);
        Assert.Equal("TalkDown Mask TalkUp", b.Got);
        Assert.DoesNotContain(F23, b.Passed);
    }

    [Fact]
    public void A_copilot_key_made_into_a_right_ctrl_talks_too()
    {
        var b = new Board();
        Assert.Equal("TalkDown TalkUp", b.Down(Win).Down(LShift, 1).Down(RCtrl, 1).Down(RCtrl, 500).Up(RCtrl, 700).Up(LShift, 1).Up(Win, 1).Got);
        Assert.Equal("TalkDown TalkUp", b.Down(Win).Down(LShift, 1).Up(LShift, 1).Up(Win, 1).Down(RCtrl, 1).Up(RCtrl, 700).Got);
        // By hand it is some shortcut.
        Assert.Equal("", b.Down(Win).Down(LShift, 90).Down(RCtrl, 90).Up(RCtrl, 700).Up(LShift).Up(Win).Got);
    }

    [Fact]
    public void Caps_lock_never_reaches_windows_and_its_repeats_do_not_either()
    {
        var b = new Board(["capslock"]);
        b.Down(Caps).Down(Caps, 500).Down(Caps, 33).Tick(400).Up(Caps);
        Assert.Equal("TalkDown TalkUp", b.Got);
        Assert.Empty(b.Passed);
    }

    [Fact]
    public void A_combination_can_be_held_to_talk()
    {
        var b = new Board(["ctrl+alt+f13"], "ctrl+shift+space");
        Assert.Equal("TalkDown Mask TalkUp", b.Down(LCtrl).Down(LAlt).Down(F13).Up(LAlt, 900).Up(F13).Up(LCtrl).Got);
        Assert.DoesNotContain(F13, b.Passed);
        Assert.Equal("", b.Down(F13).Up(F13, 900).Got);     // without the modifiers it is an ordinary key
        Assert.Contains(F13, b.Passed);
    }

    [Fact]
    public void Type_key_opens_the_box_once_and_is_kept()
    {
        var b = new Board();
        Assert.Equal("TypeBox Mask", b.Down(LCtrl).Down(LAlt).Down(Space).Down(Space, 500).Up(Space).Up(LAlt).Up(LCtrl).Got);
        Assert.DoesNotContain(Space, b.Passed);
        Assert.Equal("", b.Down(Space).Up(Space).Got);
        Assert.Contains(Space, b.Passed);
    }

    [Fact]
    public void Type_key_works_from_the_right_ctrl_too()
    {
        var b = new Board();
        Assert.Equal("TalkDown TalkAborted TypeBox Mask", b.Down(RCtrl).Down(LAlt, 40).Down(Space).Up(Space).Up(LAlt).Up(RCtrl).Got);
    }

    [Fact]
    public void AltGr_is_not_ctrl_and_alt()
    {
        var b = new Board(["rightalt"], "ctrl+alt+space");
        Assert.Equal("TalkDown Mask TalkUp", b.Down(LCtrl, scan: 0x21D).Down(RAlt, 0).Up(LCtrl, 600, scan: 0x21D).Up(RAlt, 0).Got);
    }

    [Fact]
    public void A_lost_key_up_ends_the_talk()
    {
        var b = new Board();
        b.Down(RCtrl).Tick(100);
        Assert.Equal("TalkDown", b.Got);
        b.Windows.Remove(RCtrl);                // let go behind an administrator's window
        Assert.Equal("TalkUp", b.Tick(300).Got);
        Assert.Equal("TalkDown TalkUp", b.Down(RCtrl).Up(RCtrl, 600).Got);
    }

    [Fact]
    public void A_press_long_after_the_last_one_is_a_new_press()
    {
        var b = new Board(["f13"]);
        Assert.Equal("TalkDown", b.Down(F13).Got);
        Assert.Equal("TalkUp TalkDown", b.Down(F13, 5000).Got);
        Assert.Equal("TalkUp", b.Up(F13, 900).Got);
    }

    [Fact]
    public void A_forgotten_key_does_not_block_the_talk_key()
    {
        var b = new Board();
        b.Down(D);
        b.Windows.Remove(D);                    // its up went to the lock screen
        Assert.Equal("TalkDown TalkUp", b.Down(RCtrl, 3000).Up(RCtrl, 600).Got);
    }

    [Fact]
    public void Nothing_is_held_for_ever()
    {
        var b = new Board(["f13"]);
        Assert.Equal("TalkDown", b.Down(F13).Tick(120_000).Got);
        Assert.Equal("TalkUp", b.Tick(6000).Got);
    }

    [Fact]
    public void Only_keys_and_clicks_while_acting_take_over()
    {
        var b = new Board();
        Assert.Equal("", b.Down(C).Up(C).Got);
        b.Acting = true;
        Assert.Equal("TookOver", b.Down(C).Up(C).Got);
        Assert.Equal("", b.Down(LShift).Up(LShift).Got);
        Assert.Equal("Escape", b.Down(Esc).Up(Esc).Got);
        Assert.Equal("TalkDown TalkTapped", b.Down(RCtrl).Up(RCtrl, 100).Got);
        b.Watch.Mouse(false, b.Now, true, b.Signals);
        b.Watch.Mouse(true, b.Now, true, b.Signals);
        Assert.Equal("TookOver", b.Got);
    }

    [Fact]
    public void In_another_window_than_cues_the_owner_can_type_and_only_escape_stops_it()
    {
        var b = new Board { Acting = true, Away = true };
        Assert.Equal("", b.Down(C).Up(C).Down(0x0D).Up(0x0D).Got);
        // Ctrl+C with the talk key over there is a shortcut of theirs. It ends the talk and takes nothing over.
        Assert.Equal("TalkDown TalkAborted", b.Down(RCtrl).Down(C, 100).Up(C).Up(RCtrl).Got);
        Assert.Equal("Escape", b.Down(Esc).Up(Esc).Got);
        Assert.True(b.Kept);
        b.Away = false;
        Assert.Equal("TookOver", b.Down(C).Up(C).Got);
    }

    [Fact]
    public void A_shortcut_in_cues_window_says_that_the_owner_took_over_before_the_talk_ends()
    {
        var b = new Board { Acting = true };
        Assert.Equal("TalkDown TookOver TalkAborted", b.Down(RCtrl).Down(C, 100).Up(C).Up(RCtrl).Got);
        b.Down(RCtrl);
        b.Watch.Mouse(false, b.Now + 200, true, b.Signals);
        Assert.Equal("TalkDown TookOver TalkAborted", b.Up(RCtrl, 700).Got);
        // The wheel makes the page larger, and that is all.
        b.Down(RCtrl);
        b.Watch.Mouse(true, b.Now + 200, true, b.Signals);
        Assert.Equal("TalkDown TalkAborted", b.Up(RCtrl, 700).Got);
    }

    [Fact]
    public void Ctrl_click_is_a_shortcut_but_pointing_while_talking_is_not()
    {
        var b = new Board();
        b.Down(RCtrl);
        b.Watch.Mouse(false, b.Now + 200, false, b.Signals);
        Assert.Equal("TalkDown TalkAborted", b.Up(RCtrl, 700).Got);
        b.Down(RCtrl);
        b.Watch.Mouse(false, b.Now + 2500, false, b.Signals);
        Assert.Equal("TalkDown TalkUp", b.Up(RCtrl, 3000).Got);
    }

    [Fact]
    public void Locking_the_screen_drops_the_talk()
    {
        var b = new Board();
        b.Down(LCtrl).Down(Win);
        b.Watch.Reset(b.Signals);
        Assert.Equal("TalkDown Mask TalkAborted", b.Got);
    }

    [Theory]
    [InlineData("rightctrl", new uint[] { RCtrl })]
    [InlineData("ctrl+win", new uint[] { LCtrl, Win })]
    [InlineData("copilot", new uint[] { Win, LShift, F23 })]
    [InlineData("ctrl+alt+space", new uint[] { LCtrl, LAlt, Space })]
    [InlineData("f13", new uint[] { F13 })]
    [InlineData("capslock", new uint[] { Caps })]
    public void Records_what_is_pressed(string id, uint[] keys)
    {
        var b = new Board();
        b.Watch.Record(true);
        foreach (var k in keys) b.Down(k);
        foreach (var k in keys.Reverse()) b.Up(k, 50);
        Assert.Equal("Recorded", b.Got);
        Assert.Equal(id, b.Watch.Recorded);
        Assert.Empty(b.Passed);
    }

    [Fact]
    public void Recording_waits_past_keys_that_cannot_serve_and_escape_stops_it()
    {
        var b = new Board();
        b.Watch.Record(true);
        b.Down(C).Up(C).Down(LCtrl).Up(LCtrl).Down(LShift).Down(C).Up(C).Up(LShift);
        Assert.Equal("", b.Got);
        b.Down(Esc).Up(Esc);
        Assert.Equal("Recorded", b.Got);
        Assert.Null(b.Watch.Recorded);
        Assert.Equal("TalkDown TalkUp", b.Down(RCtrl).Up(RCtrl, 600).Got);
    }

    [Theory]
    [InlineData("rightctrl", "Right Ctrl", true)]
    [InlineData("Win + Ctrl", "Ctrl + Win", true)]
    [InlineData("copilot", "Copilot key", true)]
    [InlineData("ctrl+alt+space", "Ctrl + Alt + Space", true)]
    [InlineData("f13", "F13", true)]
    [InlineData("a", "A", false)]
    [InlineData("shift+a", "Shift + A", false)]
    [InlineData("leftctrl", "Left Ctrl", false)]
    public void Names(string id, string label, bool sensible)
    {
        var key = KeySpec.Parse(id)!;
        Assert.Equal(label, key.Label);
        Assert.Equal(sensible, key.Sensible);
        Assert.Equal(key, KeySpec.Parse(key.Id));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("ctrl")]
    [InlineData("win")]
    [InlineData("banana")]
    [InlineData("ctrl+banana")]
    [InlineData("a+b")]
    public void Nonsense_is_no_key(string? id) => Assert.Null(KeySpec.Parse(id));

    [Fact]
    public void With_no_usable_talk_key_right_ctrl_still_works() =>
        Assert.Equal("TalkDown TalkUp", new Board(["banana", ""]).Down(RCtrl).Up(RCtrl, 600).Got);

    // ---- while Cue acts ----

    [Theory]
    [InlineData("rightctrl", new uint[] { RCtrl })]
    [InlineData("ctrl+win", new uint[] { LCtrl, Win })]
    [InlineData("copilot", new uint[] { Win, LShift, F23 })]
    public void A_click_of_cues_own_does_not_end_the_talk_of_a_key_that_is_still_held(string key, uint[] keys)
    {
        var b = new Board([key]);
        foreach (var k in keys) b.Down(k);
        b.Tick(200);
        foreach (var k in keys) if (KeySpec.ModOf(k) != Mods.None) b.Lift(k);
        Assert.Equal("TalkDown", b.Tick(100).Tick(100).Tick(100).Got.Replace(" Mask", ""));
        b.Up(keys[^1], 100);
        Assert.Equal("TalkUp", b.Got);
    }

    [Theory]
    [InlineData(0xAEu)]     // quieter
    [InlineData(0xB3u)]     // play, pause
    [InlineData(0xFFu)]     // brightness, on many laptops
    public void The_volume_keys_are_no_takeover_and_no_shortcut(uint vk)
    {
        var b = new Board { Acting = true };
        Assert.Equal("", b.Down(vk).Up(vk).Got);
        Assert.Equal("TalkDown TalkUp", b.Down(RCtrl).Down(vk, 200).Up(vk).Up(RCtrl, 400).Got);
        Assert.Equal("TookOver", b.Down(C).Got);
    }

    /// <summary>
    /// Cue types in groups and lets go of Ctrl before each. The key's auto-repeat goes on all the time and Windows never gets it: that
    /// ended the take after half a second, in the middle of "no, wait".
    /// </summary>
    [Theory]
    [InlineData("rightctrl", new uint[] { RCtrl })]
    [InlineData("rightalt", new uint[] { RAlt })]
    [InlineData("ctrl+win", new uint[] { LCtrl, Win })]
    [InlineData("ctrl+win", new uint[] { Win, RCtrl })]
    [InlineData("copilot", new uint[] { Win, LShift, F23 })]
    [InlineData("ctrl+alt+f13", new uint[] { LCtrl, LAlt, F13 })]
    [InlineData("ctrl+alt+f13", new uint[] { LCtrl, LAlt, F13, LAlt })]     // a keyboard that repeats a modifier
    [InlineData("f13", new uint[] { F13 })]
    [InlineData("capslock", new uint[] { Caps })]
    public void The_repeats_of_a_held_key_do_not_end_the_talk_after_cue_lifted_it(string key, uint[] keys)
    {
        var b = new Board([key], "") { Acting = true };
        var pressed = keys.Distinct().ToArray();
        foreach (var k in pressed) b.Down(k, 1);
        for (var i = 0; i < 100; i++)
        {
            if (i % 20 == 0) foreach (var k in pressed) if (KeySpec.ModOf(k) != Mods.None) b.Lift(k);
            b.Down(keys[^1], i == 0 ? 500 : 33);
            if (i % 3 == 0) b.Tick(1);
        }
        Assert.Equal("TalkDown", b.Got.Replace(" Mask", ""));
        Assert.Empty(b.Windows);                // and what Cue types does not become Ctrl+letter
        b.Up(keys[^1], 100);
        Assert.Equal("TalkUp", b.Got);
        foreach (var k in pressed) b.Up(k);
        Assert.Equal("TalkDown TalkUp", b.Down(pressed[0], 1).Also(pressed[1..]).Up(pressed[^1], 700).Got.Replace(" Mask", ""));
    }

    [Theory]
    [InlineData("rightctrl", new uint[] { RCtrl })]
    [InlineData("ctrl+win", new uint[] { LCtrl, Win })]
    public void A_lifted_key_whose_up_got_lost_does_not_keep_the_microphone_open(string key, uint[] keys)
    {
        var b = new Board([key]) { Acting = true };
        foreach (var k in keys) b.Down(k);
        foreach (var k in keys) b.Lift(k);
        for (var i = 0; i < 20; i++) b.Down(keys[^1], i == 0 ? 500 : 33);
        Assert.Equal("TalkDown", b.Tick(2000).Got.Replace(" Mask", ""));
        Assert.Equal("TalkUp", b.Tick(1000).Got);
    }

    /// <summary>Another key ends the auto-repeat of a held one, so silence says nothing then.</summary>
    [Fact]
    public void A_volume_key_during_a_talk_over_a_working_cue_does_not_end_it()
    {
        var b = new Board { Acting = true };
        b.Down(RCtrl).Lift(RCtrl).Down(RCtrl, 500).Down(RCtrl, 33).Down(0xAE, 100).Up(0xAE);
        Assert.Equal("TalkDown", b.Tick(5000).Tick(5000).Got);
        Assert.Equal("TalkUp", b.Up(RCtrl).Got);
    }

    [Fact]
    public void A_repeat_that_windows_gets_makes_the_key_pressed_there_again()
    {
        var b = new Board();
        b.Down(LShift).Lift(LShift).Down(LShift, 500);
        Assert.Contains(LShift, b.Windows);
        b.Windows.Remove(LShift);               // its up went to an administrator's window
        Assert.Equal("TalkDown TalkUp", b.Down(RCtrl, 300).Up(RCtrl, 600).Got);
    }

    /// <summary>Cue lets go of the first key of the combination before the owner has pressed the second.</summary>
    [Fact]
    public void A_combination_starts_a_talk_although_cue_lifted_its_first_key()
    {
        var b = new Board { Acting = true };
        Assert.Equal("TalkDown Mask TalkUp", b.Down(LCtrl).Lift(LCtrl).Tick(100).Down(Win, 200).Up(Win, 700).Up(LCtrl).Got);
    }

    // ---- key-ups that never came ----

    [Theory]
    [InlineData("capslock", Caps)]
    [InlineData("f13", F13)]
    [InlineData("copilot", F23)]
    public void A_kept_talk_key_whose_up_got_lost_blocks_no_other_key(string key, uint vk)
    {
        var b = new Board([key, "rightctrl"]);
        b.Down(vk);
        b.Tick(130_000);                        // the talk itself ends by its longest time
        Assert.Equal("TalkDown TalkUp", b.Got.Replace(" Mask", ""));
        Assert.Equal("TalkDown TalkUp", b.Down(RCtrl, 10).Up(RCtrl, 600).Got);
        Assert.Equal("TypeBox Mask", b.Down(LCtrl).Down(LAlt).Down(Space).Up(Space).Up(LAlt).Up(LCtrl).Got);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_kept_escape_whose_up_got_lost_blocks_neither_talk_nor_typing(bool ticks)
    {
        foreach (var type in new[] { false, true })
        {
            var b = new Board { Acting = true };
            Assert.Equal("Escape", b.Down(Esc).Got);
            b.Acting = false;                   // a prompt for an administrator's consent got the up
            if (ticks) b.Tick(1000).Tick(1000); else b.Now += 2000;
            if (type) Assert.Equal("TypeBox Mask", b.Down(LCtrl).Down(LAlt).Down(Space).Got);
            else Assert.Equal("TalkDown TalkUp", b.Down(RCtrl).Up(RCtrl, 600).Got);
        }
    }

    [Fact]
    public void The_kept_space_of_a_combination_whose_up_got_lost_does_not_block_talk()
    {
        var b = new Board();
        b.Down(LCtrl).Down(LAlt).Down(Space).Up(LAlt).Up(LCtrl);
        Assert.Equal("TypeBox Mask", b.Got);
        Assert.Equal("TalkDown TalkUp", b.Down(RCtrl, 2000).Up(RCtrl, 600).Got);
    }

    /// <summary>Else Windows would have Esc as pressed until the owner presses it once more.</summary>
    [Fact]
    public void After_a_lost_up_the_next_press_reaches_windows_whole()
    {
        var b = new Board { Acting = true };
        b.Down(Esc);
        b.Acting = false;
        b.Down(Esc, 5000);
        Assert.Contains(Esc, b.Windows);
        b.Up(Esc, 100);
        Assert.Empty(b.Windows);
        Assert.Equal([Esc, Esc], b.Passed);
    }

    [Fact]
    public void A_kept_key_that_is_really_held_stays_kept_to_its_end()
    {
        var b = new Board { Acting = true };
        b.Down(Esc);
        for (var i = 0; i < 100; i++) b.Down(Esc, i == 0 ? 1000 : 33).Tick(1);
        Assert.Equal("Escape", b.Got);
        // It no longer repeats once another key went down, and its up is still not for the others.
        b.Down(LShift).Tick(3000).Up(LShift).Up(Esc);
        Assert.DoesNotContain(Esc, b.Passed);
    }

    /// <summary>Enter on "Change the key" is still down when the recording begins.</summary>
    [Fact]
    public void A_key_that_was_down_before_the_recording_goes_up_for_windows_too()
    {
        const uint enter = 0x0D;
        var b = new Board();
        b.Down(enter);
        b.Watch.Record(true);
        b.Down(enter, 500).Down(enter, 33).Up(enter);
        Assert.Empty(b.Windows);
        Assert.Equal("Recorded", b.Down(RCtrl).Up(RCtrl).Got);
        Assert.Equal("rightctrl", b.Watch.Recorded);
    }

    // ---- the dictation key -----------------------------------------------------------------------------------------

    private static Board Dictating(params string[] keys) => new(dictate: keys.Length > 0 ? keys : [.. new Settings().DictateKeys]);

    [Theory]
    [InlineData(LAlt, Win)]
    [InlineData(Win, LAlt)]
    [InlineData(RAlt, Win)]
    public void Alt_and_win_dictate_in_either_order_and_open_no_menu(uint first, uint second)
    {
        var b = Dictating();
        Assert.Equal("DictateDown Mask DictateUp", b.Down(first).Down(second).Up(second, 700).Up(first).Got);
        Assert.Equal("DictateDown Mask DictateTapped", b.Down(first).Down(second).Up(first, 80).Up(second).Got);
        Assert.Empty(b.Windows);
    }

    [Fact]
    public void The_talk_keys_and_the_typing_key_work_beside_it_as_ever()
    {
        var b = Dictating();
        Assert.Equal("TalkDown TalkUp", b.Down(RCtrl).Up(RCtrl, 600).Got);
        Assert.Equal("TalkDown Mask TalkUp", b.Down(LCtrl).Down(Win).Up(Win, 700).Up(LCtrl).Got);
        Assert.Equal("TypeBox Mask", b.Down(LCtrl).Down(LAlt).Down(Space).Up(Space).Up(LAlt).Up(LCtrl).Got);
        Assert.Equal("", b.Down(LCtrl).Down(LAlt).Up(LAlt, 600).Up(LCtrl).Got);
    }

    [Fact]
    public void A_third_key_makes_it_a_windows_shortcut()
    {
        var b = Dictating();
        Assert.Equal("DictateDown Mask DictateAborted", b.Down(Win).Down(LAlt).Down(D, 60).Up(D).Up(LAlt).Up(Win).Got);
        Assert.Contains(D, b.Passed);
        // The Copilot key is Win+Shift, and AltGr on many keyboards a left Ctrl and an Alt.
        Assert.Equal("", b.Down(Win).Down(LShift).Down(F23).Up(F23).Up(LShift).Up(Win).Got);
        Assert.Equal("", b.Down(LCtrl, scan: 0x21D).Down(RAlt).Down(C).Up(C).Up(RAlt).Up(LCtrl, scan: 0x21D).Got);
    }

    [Fact]
    public void Adding_ctrl_to_a_dictation_does_not_talk()
    {
        var b = Dictating();
        Assert.Equal("DictateDown Mask DictateAborted", b.Down(LAlt).Down(Win).Down(LCtrl, 100).Up(LCtrl).Up(Win).Up(LAlt).Got);
    }

    [Fact]
    public void What_is_still_held_of_the_chord_does_not_repeat_into_windows()
    {
        var b = Dictating();
        b.Down(LAlt).Down(Win);
        for (var i = 0; i < 20; i++) b.Down(Win, 33);
        b.Up(LAlt);
        var passed = b.Passed.Count;
        for (var i = 0; i < 5; i++) b.Down(Win, 33);
        Assert.Equal(passed, b.Passed.Count);
        b.Up(Win);
        Assert.Equal(passed + 1, b.Passed.Count);              // its up does
        Assert.Equal("DictateDown Mask DictateUp", b.Got);
        b.Down(Win, 40).Up(Win);                               // and the next press of Win is the owner's own
        Assert.Equal(passed + 3, b.Passed.Count);
        Assert.Equal("DictateDown Mask DictateTapped", b.Down(LAlt).Down(Win).Up(Win, 50).Up(LAlt).Got);
    }

    [Fact]
    public void Escape_a_click_the_lock_screen_and_a_lost_key_end_it()
    {
        var b = Dictating();
        Assert.Equal("DictateDown Mask Escape", b.Down(LAlt).Down(Win).Down(Esc, 500).Up(Esc).Up(Win).Up(LAlt).Got);
        Assert.DoesNotContain(Esc, b.Passed);
        b.Down(LAlt).Down(Win);
        b.Watch.Mouse(false, b.Now += 100, false, b.Signals);
        Assert.Equal("DictateDown Mask DictateAborted", b.Up(Win).Up(LAlt).Got);
        b.Down(LAlt).Down(Win);
        b.Watch.Reset(b.Signals);
        Assert.Equal("DictateDown Mask DictateAborted", b.Got);
        b.Windows.Clear();
        b.Down(LAlt).Down(Win).Tick(400);
        b.Windows.Clear();
        Assert.Equal("DictateDown Mask DictateUp", b.Tick(100).Got);
        Assert.False(b.Watch.Holding);
    }

    [Fact]
    public void A_single_dictation_key_is_kept_from_windows()
    {
        var b = Dictating("f13");
        Assert.Equal("DictateDown DictateUp", b.Down(F13).Down(F13, 500).Down(F13, 33).Up(F13, 100).Got);
        Assert.Equal("DictateDown DictateTapped", b.Down(F13).Up(F13, 100).Got);
        Assert.Empty(b.Passed);
    }

    [Fact]
    public void A_key_does_one_thing_only_and_paused_nothing()
    {
        Assert.Equal("TalkDown TalkUp", Dictating("rightctrl").Down(RCtrl).Up(RCtrl, 600).Got);
        Assert.Equal("TypeBox Mask", Dictating("alt+ctrl+space").Down(LCtrl).Down(LAlt).Down(Space).Up(Space).Up(LAlt).Up(LCtrl).Got);
        Assert.Equal("", new Board(dictate: []).Down(LAlt).Down(Win).Up(Win, 600).Up(LAlt).Got);
        var b = Dictating();
        b.Watch.Configure(["rightctrl"], "", b.Signals, off: true, dictateKeys: ["alt+win"]);
        Assert.Equal("", b.Down(LAlt).Down(Win).Up(Win, 600).Up(LAlt).Got);
    }

    [Fact]
    public void Changing_the_keys_in_the_middle_ends_the_dictation_as_one()
    {
        var b = Dictating();
        b.Down(LAlt).Down(Win);
        b.Watch.Configure(["rightctrl"], "", b.Signals);
        Assert.Equal("DictateDown Mask DictateAborted", b.Got);
    }

    [Fact]
    public void Which_key_is_taken()
    {
        var s = new Settings();
        Assert.Equal(KeyRole.Talk, KeyRoles.Other(s, "win+ctrl", KeyRole.Dictate));
        Assert.Equal(KeyRole.Dictate, KeyRoles.Other(s, "alt+win", KeyRole.Talk));
        Assert.Equal(KeyRole.Dictate, KeyRoles.Other(s, "win+alt", KeyRole.Type));
        Assert.Equal(KeyRole.Type, KeyRoles.Other(s, "ctrl+alt+space", KeyRole.Talk));
        Assert.Null(KeyRoles.Other(s, "alt+win", KeyRole.Dictate));
        Assert.Null(KeyRoles.Other(s, "rightctrl", KeyRole.Talk));
        Assert.Null(KeyRoles.Other(s, "f13", KeyRole.Dictate));
        Assert.Equal(["alt+win", "f13"], KeyRoles.With(s, "f13", KeyRole.Dictate).DictateKeys);
        Assert.Equal(["alt+win"], KeyRoles.With(s, "alt+win", KeyRole.Dictate).DictateKeys);
        Assert.Equal("f14", KeyRoles.With(s, "f14", KeyRole.Type).TypeKey);
        Assert.Equal("f14", KeyRoles.With(s, "f14", KeyRole.Talk).TalkKeys[^1]);
    }
}
