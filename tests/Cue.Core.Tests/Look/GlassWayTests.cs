using Cue.Core.Look;

namespace Cue.Core.Tests.Look;

public class GlassWayTests
{
    private static readonly GlassFacts Fine = new(Effects: true, Fast: true, NoCard: false, Remote: false, Saving: false);

    [Fact]
    public void On_a_usual_pc_windows_blurs_the_glass() => Assert.Null(GlassWay.Against(Fine));

    public static TheoryData<GlassFacts, string> Others => new()
    {
        { Fine with { Remote = true }, "remote connection" },
        { Fine with { Saving = true }, "saves energy" },
        { Fine with { NoCard = true }, "graphics card" },
        { Fine with { Effects = false }, "no effects" },
        { Fine with { Fast = false }, "slow" },
        { Fine with { Effects = null }, "does not say" },
        { Fine with { Fast = null }, "does not say" },
    };

    [Theory, MemberData(nameof(Others))]
    public void One_thing_against_it_is_enough_and_the_log_can_say_which(GlassFacts now, string says) => Assert.Contains(says, GlassWay.Against(now), StringComparison.Ordinal);

    [Fact]
    public void Windows_word_alone_is_not_enough_without_a_graphics_card_or_from_afar()
    {
        // A server without a card once gave black for the blur. What it says of its effects there is not known, so its word is not needed.
        foreach (bool? word in new bool?[] { true, false, null })
        {
            Assert.NotNull(GlassWay.Against(Fine with { NoCard = true, Effects = word, Fast = word }));
            Assert.NotNull(GlassWay.Against(Fine with { Remote = true, Effects = word, Fast = word }));
        }
    }

    [Theory]
    [InlineData(0x8086u, 0u, false)]        // Intel
    [InlineData(0x10DEu, 0u, false)]        // NVIDIA
    [InlineData(0x1002u, 0u, false)]        // AMD
    [InlineData(0x5143u, 0u, false)]        // Qualcomm
    [InlineData(0x1414u, 2u, true)]         // the stand-in that every Windows has beside its cards
    [InlineData(0x1414u, 0u, true)]         // the same one where it has the screen: it does not call itself software there
    [InlineData(0x8086u, 2u, true)]
    public void Windows_own_stand_in_is_no_graphics_card(uint maker, uint flags, bool standIn) => Assert.Equal(standIn, GlassWay.StandIn(maker, flags));
}
