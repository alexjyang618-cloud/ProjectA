using System.IO;
using Cue.Core;
using Cue.Core.Voice;

namespace Cue.App.Voice;

/// <summary>The small model of <see cref="WakeWord"/>, fetched and kept like the other models.</summary>
internal sealed class WakeSource(SpeechModels models) : IPhraseSource
{
    public string SizeText => ModelFiles.Wake.SizeText;

    public Task<bool> GetAsync(CancellationToken ct) => models.InstallAsync(ModelKind.Wake, ct);

    public IPhraseModel? Load()
    {
        // As for the ears: the native library ends the program over a damaged file, and this note tells the next start.
        var folder = models.FolderOf(ModelKind.Wake);
        var note = Path.Combine(folder, "loading.txt");
        PhraseSpotter? made = null;
        try
        {
            var before = File.Exists(note) ? File.ReadAllText(note).Length : 0;
            // Three times on good files: it does not work on this PC.
            if (before >= 3 || before > 0 && !models.Verify(ModelKind.Wake)) return null;
            File.WriteAllText(note, new string('x', before + 1));
            made = new PhraseSpotter(folder);
            // The first run is slow, so now.
            using var ear = made.Listen();
            ear.Hear(new float[Sound.Rate]);
        }
        catch (Exception e) { Log.Error("wake", e); made?.Dispose(); made = null; }
        try { File.Delete(note); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("wake", e); }
        return made;
    }

    public async Task RemoveAsync()
    {
        var folder = models.FolderOf(ModelKind.Wake);
        // Most of the time the switch is off and there is nothing.
        if (Directory.Exists(folder) || Directory.Exists(folder + ".part")) await models.RemoveAsync(ModelKind.Wake);
    }
}
