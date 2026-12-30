using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class ModelFilesTests
{
    public static TheoryData<ModelKind> Kinds => [ModelKind.Hearing, ModelKind.Voice, ModelKind.Speaker, ModelKind.Wake];

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Every_file_is_pinned(ModelKind kind)
    {
        var m = ModelFiles.For(kind);
        Assert.All(m.Files, f =>
        {
            Assert.True(f.Size > 0);
            Assert.Matches("^[0-9a-f]{64}$", f.Sha256);
            Assert.All(f.Urls, u => Assert.StartsWith("https://", u));
            // A branch name such as "main" could change under us; the hash would then refuse every download.
            Assert.All(f.Urls, u => Assert.DoesNotContain("/resolve/main/", u));
        });
        Assert.Equal(kind, m.Kind);
        // One small file needs no second source in an archive; it has two addresses.
        if (m.Archive is { } a) Assert.Matches("^[0-9a-f]{64}$", a.Sha256); else Assert.All(m.Files, f => Assert.True(f.Urls.Length > 1));
        Assert.Equal(m.Files.Count, m.Files.Select(f => f.Name).Distinct().Count());
    }

    [Fact]
    public void Installed_needs_every_file_whole_and_the_marker()
    {
        var m = ModelFiles.Voice;
        var sizes = m.Files.ToDictionary(f => f.Name, f => (long?)f.Size);
        long? Size(string n) => sizes.GetValueOrDefault(n);
        Assert.True(ModelFiles.Installed(m, Size, _ => ModelFiles.Stamp(m) + "\r\n"));
        Assert.False(ModelFiles.Installed(m, Size, _ => null));
        Assert.False(ModelFiles.Installed(m, Size, _ => "an older list"));
        sizes["voice.bin"]--;
        Assert.False(ModelFiles.Installed(m, Size, _ => ModelFiles.Stamp(m)));
        sizes.Remove("voice.bin");
        Assert.False(ModelFiles.Installed(m, Size, _ => ModelFiles.Stamp(m)));
    }

    [Theory]
    [InlineData(200, 0L, null, ModelFiles.Next.Restart)]
    [InlineData(200, 500L, null, ModelFiles.Next.Restart)]
    [InlineData(206, 500L, 500L, ModelFiles.Next.Append)]
    [InlineData(206, 500L, 0L, ModelFiles.Next.Fail)]
    [InlineData(416, 1000L, null, ModelFiles.Next.Complete)]
    [InlineData(416, 500L, null, ModelFiles.Next.Restart)]
    [InlineData(403, 0L, null, ModelFiles.Next.Fail)]
    [InlineData(503, 500L, null, ModelFiles.Next.Fail)]
    public void Knows_how_to_go_on(int status, long asked, long? starts, ModelFiles.Next next) => Assert.Equal(next, ModelFiles.After(status, asked, starts, 1000));

    [Theory]
    [InlineData("sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8/tokens.txt", "tokens.txt")]
    [InlineData("./sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8/encoder.int8.onnx", "encoder.int8.onnx")]
    [InlineData("sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8/README.md", null)]
    [InlineData("sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8/test_wavs/0.wav", null)]
    [InlineData("../tokens.txt", null)]
    [InlineData("sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8/../tokens.txt", null)]
    [InlineData("/etc/tokens.txt", null)]
    [InlineData("C:\\Windows\\tokens.txt", null)]
    public void Unpacks_only_what_it_knows(string entry, string? name) => Assert.Equal(name, ModelFiles.Entry(ModelFiles.Hearing, entry));

    [Fact]
    public void Waits_longer_each_time_but_not_for_ever() => Assert.Equal([1, 2, 4, 8, 15, 15], Enumerable.Range(1, 6).Select(ModelFiles.Wait));
}
