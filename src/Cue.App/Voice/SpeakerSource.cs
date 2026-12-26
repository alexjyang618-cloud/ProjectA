using System.IO;
using Cue.Core;
using Cue.Core.Voice;

namespace Cue.App.Voice;

/// <summary>The speaker model of <see cref="OwnVoice"/>, fetched and kept like the other models.</summary>
internal sealed class SpeakerSource(SpeechModels models) : IVoiceModelSource
{
    public string Id => ModelFiles.Speaker.Id;
    public string SizeText => ModelFiles.Speaker.SizeText;

    public Task<bool> GetAsync(CancellationToken ct) => models.InstallAsync(ModelKind.Speaker, ct);

    public IVoiceModel? Load()
    {
        // As for the ears: the native library ends the program over a damaged file, and this note tells the next start.
        var folder = models.FolderOf(ModelKind.Speaker);
        var note = Path.Combine(folder, "loading.txt");
        SpeakerModel? made = null;
        try
        {
            var before = File.Exists(note) ? File.ReadAllText(note).Length : 0;
            // Three times on good files: it does not work on this PC.
            if (before >= 3 || before > 0 && !models.Verify(ModelKind.Speaker)) return null;
            File.WriteAllText(note, new string('x', before + 1));
            // One thread: the recogniser is at work on the same words. And the first run is slow, so now.
            made = new SpeakerModel(Path.Combine(folder, ModelFiles.Speaker.Files[0].Name), 1);
            made.Describe(new float[Sound.Rate]);
        }
        catch (Exception e) { Log.Error("own voice", e); made?.Dispose(); made = null; }
        try { File.Delete(note); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("own voice", e); }
        return made;
    }

    public async Task RemoveAsync()
    {
        var folder = models.FolderOf(ModelKind.Speaker);
        // Most of the time the switch is off and there is nothing.
        if (Directory.Exists(folder) || Directory.Exists(folder + ".part")) await models.RemoveAsync(ModelKind.Speaker);
    }
}
