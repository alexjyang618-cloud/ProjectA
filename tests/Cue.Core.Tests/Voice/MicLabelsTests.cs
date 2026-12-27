using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

/// <summary>The devices are those of the owner's PC, as Windows labels them there.</summary>
public class MicLabelsTests
{
    private static readonly Guid Pc = new("00000000-0000-0000-ffff-ffffffffffff"), Other = new("a88e7097-a9d5-5acb-9ac4-4f5ac1ce7eaf");

    [Theory]
    [InlineData("INTELAUDIO", "Intel® Smart Sound Technology for Bluetooth® Audio")]    // the microphone of AirPods, on Intel's sound chip
    [InlineData("BTHENUM", "AirPods Pro")]
    [InlineData("BTHHFENUM", "")]
    public void A_headset_is_known_by_its_bus_or_its_driver(string bus, string adapter)
    {
        Assert.True(new MicLabels(bus, adapter, Other).Bluetooth);
        // Some drivers say that the headset is a part of the PC.
        Assert.False(new MicLabels(bus, adapter, Pc).BuiltIn);
    }

    [Fact]
    public void The_microphone_of_the_laptop_is_built_in_although_it_is_on_the_same_bus()
    {
        var own = new MicLabels("INTELAUDIO", "Intel® Smart Sound Technology for Digital Microphones", Pc);
        Assert.True(own.BuiltIn);
        Assert.False(own.Bluetooth);
    }

    [Fact]
    public void What_is_plugged_in_or_says_nothing_is_neither()
    {
        foreach (var l in new[] { new MicLabels("USB", "Blue Yeti", Other), new MicLabels("INTELAUDIO", "Realtek(R) Audio", Other), new MicLabels() })
            Assert.False(l.Bluetooth || l.BuiltIn);
    }
}
