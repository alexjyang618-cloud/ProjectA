using Cue.App.Start;
using Cue.Core;
using Cue.Core.Pc;

namespace Cue.WindowsCheck;

/// <summary>What Windows says about files that are held, about versions and about its startup list. Only reads, apart from a folder of its own.</summary>
public static class KeptChecks
{
    public static Task<(bool Ok, string Note)> VersionsAndTheStartupList(string outDir)
    {
        var exe = Path.GetFullPath(Environment.GetEnvironmentVariable("CUE_EXE") ?? "out/Cue/Cue.exe");
        var there = !File.Exists(exe) || Builds.Compare("999.0.0", Place.VersionOf(exe)) == Standing.Newer && Builds.Compare("0.0.1", Place.VersionOf(exe)) == Standing.Older;
        var none = Place.VersionOf(exe + ".gone") is null;
        var on = Autostart.On();
        return Task.FromResult((there && none && on is not null, $"the version of Cue.exe is {Place.VersionOf(exe) ?? "not known"}; a missing one has none: {none}; starts with Windows: {on?.ToString() ?? "not known"}"));
    }

    /// <summary>As a virus scanner does it: open for nobody else.</summary>
    public static Task<(bool Ok, string Note)> AHeldFileIsNotWrittenOver(string outDir)
    {
        var folder = Path.Combine(Path.GetTempPath(), "cue-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            new Settings { OwnerName = "Sam", Onboarded = true }.Save(folder);
            var path = Path.Combine(folder, "settings.json");
            SettingsKeeper keeper;
            bool held;
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) { keeper = new(folder); keeper.Change(s => s with { Speak = "never" }); held = !keeper.Save() && keeper.Trouble is not null; }
            var saved = keeper.Save() && Settings.Load(folder) is { OwnerName: "Sam", Speak: "never" };
            // Somebody who only reads it stops the replacing for as long, and the save has to wait a moment.
            var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            _ = Task.Delay(60).ContinueWith(_ => reader.Dispose(), TaskScheduler.Default);
            keeper.Change(s => s with { Speak = "tapped" });
            var waited = keeper.Save() && Settings.Load(folder).Speak == "tapped";
            return Task.FromResult((held && saved && waited, $"held: {held}; read and joined afterwards: {saved}; waited for a reader: {waited}"));
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }
}
