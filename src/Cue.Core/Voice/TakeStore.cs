using System.Globalization;

namespace Cue.Core.Voice;

/// <summary>
/// The last twenty takes on the disk of this PC, a .wav and a .json each, for an owner who switched that on. With the switch
/// off it writes nothing. Everything but <see cref="Count"/> waits for the disk: not on the UI thread.
/// </summary>
/// <param name="on">Settings.KeepTakes as it is now.</param>
public sealed class TakeStore(string folder, Func<bool> on, string version)
{
    public const int Most = 20;
    /// <summary>What the replay writes when it is not told where. It holds the owner's words, so it goes with the takes.</summary>
    public const string ReplayFile = "replay.txt";

    private readonly Lock gate = new();
    private volatile int count;

    public string Folder => folder;
    /// <summary>How many there are, without asking the disk.</summary>
    public int Count => count;
    /// <summary>On a worker thread.</summary>
    public event Action? Changed;

    /// <summary>Writes the take away in the background. Nobody waits for it.</summary>
    public Task KeepAsync(TakeTape tape, KeptTake about) => Task.Run(() => Keep(about, tape.Sounds()));

    /// <summary>False when the switch is off or the disk said no.</summary>
    public bool Keep(KeptTake about, ReadOnlySpan<float> sound)
    {
        lock (gate)
        {
            // Asked under the lock that Clear takes: a take that was still running when the switch went off is not written after it.
            if (!on()) return false;
            var name = "take-" + about.When.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            try
            {
                Directory.CreateDirectory(folder);
                for (var n = 2; File.Exists(Path.Combine(folder, name + ".wav")); n++) name = name.Split('_')[0] + "_" + n;
                var path = Path.Combine(folder, name);
                File.WriteAllText(path + ".json", (about with { Version = version }).ToJson());
                File.WriteAllBytes(path + ".wav.tmp", Wav.Write(sound, Sound.Rate));
                File.Move(path + ".wav.tmp", path + ".wav");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Error("takes", e);
                Delete(name + ".*");
                return false;
            }
            Prune();
        }
        Tell();
        return true;
    }

    /// <summary>Deletes everything that was kept. False when a file could not be deleted, because another program has it open.</summary>
    public bool Clear()
    {
        bool gone;
        lock (gate)
        {
            gone = Delete("take-*") & Delete(ReplayFile);
            Recount();
            // Only when nothing of the owner's own is in it.
            try { if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("takes", e); }
        }
        Tell();
        return gone;
    }

    /// <summary>Once at the start: counts, and puts right what an end in the middle of something, or a changed settings file, left.</summary>
    public void Tidy()
    {
        if (!on()) { Clear(); return; }
        lock (gate)
        {
            Delete("take-*.tmp");
            foreach (var json in Files("take-*.json").Where(f => !File.Exists(Path.ChangeExtension(f, ".wav")))) Delete(Path.GetFileName(json));
            Prune();
        }
        Tell();
    }

    private void Prune()
    {
        // By the time they were written and not by name alone: the clock goes back an hour in autumn.
        var all = Files("take-*.wav").OrderByDescending(File.GetLastWriteTimeUtc).ThenByDescending(f => f, StringComparer.Ordinal);
        foreach (var old in all.Skip(Most)) Delete(Path.GetFileNameWithoutExtension(old) + ".*");
        Recount();
    }

    private void Recount() => count = Files("take-*.wav").Length;

    private string[] Files(string pattern)
    {
        try { return Directory.Exists(folder) ? Directory.GetFiles(folder, pattern) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("takes", e); return []; }
    }

    private bool Delete(string pattern)
    {
        var gone = true;
        foreach (var file in Files(pattern))
            try { File.Delete(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("takes", e); gone = false; }
        return gone;
    }

    private void Tell() { try { Changed?.Invoke(); } catch (Exception e) { Log.Error("takes", e); } }
}
