using Cue.Core.Pc;

namespace Cue.Core.Tests.KeptFiles;

public class BuildsTests
{
    [Theory]
    [InlineData("0.2.66", "0.2.65.0", Standing.Newer)]
    [InlineData("0.10.0", "0.9.9.0", Standing.Newer)]
    [InlineData("0.2.65", "0.2.65.0", Standing.Same)]
    [InlineData("0.2.65", "0.2.65+446ecc0", Standing.Same)]
    [InlineData("0.2.0", "0.2.65.0", Standing.Older)]
    [InlineData("0.2.65", null, Standing.Newer)]
    [InlineData("0.2.65", "", Standing.Newer)]
    [InlineData("0.2.65", "0.0.0.0", Standing.Newer)]
    [InlineData("0.2.65", "what", Standing.Newer)]
    [InlineData("", "0.2.65.0", Standing.Older)]
    public void Which_one_is_newer(string? mine, string? installed, Standing standing) => Assert.Equal(standing, Builds.Compare(mine, installed));

    [Theory]
    [InlineData(true, true, false, Standing.Older, Arrival.Start)]
    [InlineData(true, false, false, Standing.Same, Arrival.Start)]
    [InlineData(false, false, false, Standing.Same, Arrival.Knock)]        // the pinned icon
    [InlineData(false, true, false, Standing.Newer, Arrival.Replace)]
    [InlineData(false, true, false, Standing.Same, Arrival.Knock)]
    [InlineData(false, true, false, Standing.Older, Arrival.KnockAsOlder)]
    [InlineData(false, true, true, Standing.Newer, Arrival.Knock)]
    [InlineData(false, false, false, Standing.Newer, Arrival.Knock)]
    public void Only_a_newer_one_takes_the_place(bool first, bool passing, bool ownData, Standing standing, Arrival arrival) => Assert.Equal(arrival, Builds.Arrive(first, passing, ownData, standing));

    [Theory]
    [InlineData("\"C:\\Programs\\Cue\\Cue.exe\" --startup", null, true)]
    [InlineData("C:\\Programs\\Cue\\Cue.exe --startup", null, true)]
    [InlineData("\"C:\\Programs\\Cue\\Cue.exe\" --startup", new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, true)]
    [InlineData("\"C:\\Programs\\Cue\\Cue.exe\" --startup", new byte[] { 6, 0 }, true)]
    [InlineData("\"C:\\Programs\\Cue\\Cue.exe\" --startup", new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }, false)]
    [InlineData("\"C:\\Programs\\Cue\\Cue.exe\" --startup", new byte[0], true)]
    [InlineData("\"C:\\Gone\\Cue.exe\" --startup", null, false)]
    [InlineData(null, null, false)]
    [InlineData("", new byte[] { 2 }, false)]
    [InlineData("\"", null, false)]
    public void The_switch_says_what_Windows_does(string? line, byte[]? approved, bool on) =>
        Assert.Equal(on, StartupEntry.Works(line, approved, exe => exe == @"C:\Programs\Cue\Cue.exe"));
}
