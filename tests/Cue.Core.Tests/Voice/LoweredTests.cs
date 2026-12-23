using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class LoweredTests
{
    [Fact]
    public void Gives_back_exactly_what_it_took()
    {
        var l = new Lowered();
        var now = l.Lower("spotify", 0.8f);
        Assert.Equal(0.8f * Lowered.WhileListening, now!.Value, 3);
        Assert.Equal(0.8f, l.Raise("spotify", now.Value));
        l.Settled(new HashSet<string> { "spotify" });
        Assert.False(l.Any);
        Assert.Equal("", l.Text);
    }

    [Fact]
    public void A_program_whose_volume_the_owner_changed_is_left_alone()
    {
        var l = new Lowered();
        l.Lower("spotify", 0.8f);
        Assert.Null(l.Raise("spotify", 0.5f));
        Assert.Null(l.Raise("chrome", 0.8f * Lowered.WhileListening));
    }

    [Fact]
    public void Silent_programs_and_those_still_low_are_not_lowered_again()
    {
        var l = new Lowered();
        Assert.Null(l.Lower("game", 0.01f));
        var once = l.Lower("spotify", 1)!.Value;
        Assert.Null(l.Lower("spotify", once));          // a second pass must not lower what is low
        Assert.Equal(1f, l.Raise("spotify", once));
    }

    [Fact]
    public void After_a_crash_the_next_cue_knows_what_to_put_right()
    {
        var before = new Lowered();
        var spotify = before.Lower(@"{0.0.0.00000000}.{abc}|\Device\HarddiskVolume3\Program Files\Spotify x.exe%b{0}", 0.73f)!.Value;
        var chrome = before.Lower("chrome", 1)!.Value;
        var after = Lowered.Read(before.Text);
        Assert.Equal(0.73f, after.Raise(@"{0.0.0.00000000}.{abc}|\Device\HarddiskVolume3\Program Files\Spotify x.exe%b{0}", spotify)!.Value, 3);
        // Chrome is not running now. Windows starts it with the low volume, and then its turn has come.
        after.Settled(new HashSet<string> { @"{0.0.0.00000000}.{abc}|\Device\HarddiskVolume3\Program Files\Spotify x.exe%b{0}" });
        Assert.True(after.Any);
        Assert.Equal(1f, Lowered.Read(after.Text).Raise("chrome", chrome)!.Value, 3);
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("0.8 0.16")]
    [InlineData("8 1.6 spotify")]
    [InlineData("x y z\n\n\r\n")]
    public void A_damaged_file_is_no_file(string text) => Assert.False(Lowered.Read(text).Any);
}
