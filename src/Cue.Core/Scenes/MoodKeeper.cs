using System.Text.Json;

namespace Cue.Core.Scenes;

/// <summary>
/// Sets the mood of a scene and puts back what the one before had changed. What was there before is in a small file, so it also
/// comes back after a restart of Cue. The file is written before anything is changed.
/// </summary>
internal sealed class MoodKeeper(IMoodHost host, string file)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
    private readonly SemaphoreSlim one = new(1, 1);

    /// <param name="mood">Nothing wanted: only puts back.</param>
    /// <param name="still">Asked when it is this change's turn. False: another scene came meanwhile, and the change is out of date.</param>
    public async Task ChangeAsync(SceneMood mood, CancellationToken ct, Func<bool>? still = null)
    {
        await one.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (still?.Invoke() == false) return;
            var kept = Read();
            for (int n = 0; kept is null && n < 5; n++) { await Task.Delay(40, ct).ConfigureAwait(false); kept = Read(); }
            // Somebody holds the file. Changing anything now would write over what was there before; the next change puts it back.
            if (kept is null) return;
            if (kept.Nothing && mood.Volume is null && mood.Dark is null) return;
            var now = await host.ReadMoodAsync(null, ct).ConfigureAwait(false);
            MoodKept? waits = null;
            // The owner plugged in headphones since: the speakers, which nobody hears now, get their own volume back.
            if (kept.Sound && kept.Output != now.Output)
            {
                var other = await host.ReadMoodAsync(kept.Output, ct).ConfigureAwait(false);
                var (back, _) = MoodChange.To(new(), kept with { AppsDark = null, WindowsDark = null }, other with { AppsDark = null, WindowsDark = null });
                if (!back.Nothing) await host.PutMoodAsync(back with { Output = kept.Output }, CancellationToken.None).ConfigureAwait(false);
                // Out of reach now, but the headphones may come back. Only a scene that sets the sound itself needs their place in the file.
                waits = other.Volume is null && (mood.Volume is null || now.Volume is null) ? kept : null;
                kept = kept with { Volume = null, Muted = null };
            }
            var (put, keep) = MoodChange.To(mood, kept, now);
            if (waits is not null) keep = keep with { Output = waits.Output, Volume = waits.Volume, Muted = waits.Muted };
            // From here on it is done to the end, also when the owner presses Esc: half of it could not be put back.
            // Without the file nothing would ever put it back. Then the scene opens without its mood.
            if (!Write(keep) && !keep.Nothing) return;
            if (!put.Nothing) await host.PutMoodAsync(put, CancellationToken.None).ConfigureAwait(false);
        }
        finally { one.Release(); }
    }

    /// <summary>Null when the file is there and cannot be read just now.</summary>
    private MoodKept? Read()
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<MoodKept>(File.ReadAllText(file), Options) ?? new() : new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("scenes mood", e); return null; }
        catch (Exception e) when (e is JsonException or NotSupportedException) { Log.Error("scenes mood", e); return new(); }
    }

    private bool Write(MoodKept keep)
    {
        try
        {
            if (keep.Nothing) { if (File.Exists(file)) File.Delete(file); return true; }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(keep, Options));
            File.Move(file + ".tmp", file, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("scenes mood", e); return false; }
    }

}
