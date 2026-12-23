// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Cue.Core;
using Cue.Core.Voice;
using SharpCompress.Compressors.BZip2;

namespace Cue.App.Voice;

// No Windows calls in this file: it is linked into a console program to test real downloads anywhere.

public enum ModelStage { Downloading, Checking, Unpacking, Ready, Failed, Cancelled }

/// <summary>Where an install is. Fraction is 0 to 1 over the whole install. Text is a line for the owner.</summary>
public sealed record ModelProgress(ModelKind Kind, ModelStage Stage, double Fraction, long Done, long Total, string Text);

/// <summary>
/// The speech models on this PC: fetches them, checks them and says whether they are there. A download goes on where it
/// stopped, also after a restart. A folder only counts once every file in it has the right SHA-256.
/// Events come on worker threads.
/// </summary>
public sealed class SpeechModels : IDisposable
{
    private sealed class Job { public required Task Task; public required CancellationTokenSource Cancel; public ModelProgress? Now; }

    private readonly DataFolders folders;
    private readonly Lock gate = new();
    private readonly Dictionary<ModelKind, Job> jobs = [];
    private readonly Dictionary<ModelKind, bool> installed = [];
    private readonly Dictionary<ModelKind, string> problems = [];
    private readonly HttpClient http;

    public event Action<ModelProgress>? Progress;
    /// <summary>A model was installed or removed, or an install started, failed or stopped.</summary>
    public event Action? Changed;

    public SpeechModels(DataFolders folders)
    {
        this.folders = folders;
        http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = true, AutomaticDecompression = DecompressionMethods.None, ConnectTimeout = TimeSpan.FromSeconds(15), PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        }) { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Cue");
        _ = Task.Run(Tidy);
    }

    public string FolderOf(ModelKind kind) => Path.Combine(folders.Models, ModelFiles.For(kind).Id);
    public string HearingFolder => FolderOf(ModelKind.Hearing);
    public string VoiceFolder => FolderOf(ModelKind.Voice);

    /// <summary>Speech recognition is ready to load. Cheap: the disk is only looked at once.</summary>
    public bool Installed => Has(ModelKind.Hearing);
    public bool VoiceInstalled => Has(ModelKind.Voice);

    public bool Has(ModelKind kind)
    {
        lock (gate) return installed.TryGetValue(kind, out var yes) ? yes : installed[kind] = Look(kind);
    }

    /// <summary>The size of the download, "663 MB".</summary>
    public static string SizeText(ModelKind kind) => ModelFiles.For(kind).SizeText;

    /// <summary>The running install's newest progress, or null when none runs.</summary>
    public ModelProgress? Running(ModelKind kind) { lock (gate) return jobs.TryGetValue(kind, out var j) && !j.Task.IsCompleted ? j.Now : null; }

    /// <summary>Why the last install failed, as a sentence for the owner, or null.</summary>
    public string? Problem(ModelKind kind) { lock (gate) return problems.GetValueOrDefault(kind); }

    /// <summary>
    /// Downloads and checks a model; gives the running install when there is one. True when it is there afterwards. Never
    /// throws: see <see cref="Problem"/> for why it is not. Cancelling keeps what is there for the next time.
    /// </summary>
    public Task<bool> InstallAsync(ModelKind kind, CancellationToken ct = default)
    {
        lock (gate)
        {
            if (jobs.TryGetValue(kind, out var running) && running.Task is Task<bool> { IsCompleted: false } task) return task;
            problems.Remove(kind);
            var cancel = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var made = Task.Run(() => Install(ModelFiles.For(kind), cancel.Token), CancellationToken.None);
            // Until the server answers, which can take a while: what was started must not look as if it had not been.
            jobs[kind] = new Job { Task = made, Cancel = cancel, Now = new(kind, ModelStage.Downloading, 0, 0, ModelFiles.For(kind).Size, "Starting the download") };
            return made;
        }
    }

    public void Cancel(ModelKind kind) { lock (gate) if (jobs.TryGetValue(kind, out var j)) j.Cancel.Cancel(); }

    /// <summary>
    /// Deletes a model and anything half downloaded. Whoever has it loaded hears of it through <see cref="Changed"/> and
    /// lets go first. False when a file is still in use after a few seconds; it no longer counts as installed then.
    /// </summary>
    public async Task<bool> RemoveAsync(ModelKind kind)
    {
        lock (gate) installed[kind] = false;
        Tell();
        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(200);
            if (Remove(kind)) return true;
        }
        return false;
    }

    private bool Remove(ModelKind kind)
    {
        Cancel(kind);
        var gone = true;
        foreach (var folder in new[] { FolderOf(kind), Partial(kind) })
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("models", e); gone = false; }
        Forget(kind);
        return gone;
    }

    /// <summary>
    /// The model would not load. Reads every file again; if one is damaged the model is removed, so it can be downloaded
    /// again. True when all files are as they should be.
    /// </summary>
    public bool Verify(ModelKind kind)
    {
        try
        {
            foreach (var f in ModelFiles.For(kind).Files)
            {
                using var input = File.OpenRead(Path.Combine(FolderOf(kind), f.Name));
                if (!Convert.ToHexString(SHA256.HashData(input)).Equals(f.Sha256, StringComparison.OrdinalIgnoreCase)) throw new IOException("damaged");
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("models", e);
            Remove(kind);
            return false;
        }
    }

    // ---- inside ---------------------------------------------------------------------------------------------------

    private string Partial(ModelKind kind) => FolderOf(kind) + ".part";

    private bool Look(ModelKind kind)
    {
        var folder = FolderOf(kind);
        try
        {
            return ModelFiles.Installed(ModelFiles.For(kind),
                name => new FileInfo(Path.Combine(folder, name)) is { Exists: true } f ? f.Length : null,
                name => File.Exists(Path.Combine(folder, name)) ? File.ReadAllText(Path.Combine(folder, name)) : null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("models", e); return false; }
    }

    private void Forget(ModelKind kind)
    {
        lock (gate) installed.Remove(kind);
        Tell();
    }

    private void Tell() { try { Changed?.Invoke(); } catch (Exception e) { Log.Error("models", e); } }

    private void Report(ModelPack m, ModelStage stage, double fraction, long done, string text)
    {
        var p = new ModelProgress(m.Kind, stage, Math.Clamp(fraction, 0, 1), done, m.Size, text);
        lock (gate) if (jobs.TryGetValue(m.Kind, out var j)) j.Now = p;
        try { Progress?.Invoke(p); } catch (Exception e) { Log.Error("models", e); }
    }

    /// <summary>A failure whose message is already a sentence for the owner.</summary>
    private sealed class ModelProblem(string message) : Exception(message);

    private async Task<bool> Install(ModelPack m, CancellationToken ct)
    {
        await Task.Yield();         // the job must be on the list before it reports
        Tell();
        var clock = Stopwatch.StartNew();
        try
        {
            lock (gate) installed.Remove(m.Kind);
            if (!Has(m.Kind))
            {
                var part = Partial(m.Kind);
                Directory.CreateDirectory(part);
                CheckSpace(m, part);
                try { await Fetch(m, part, ct); }
                catch (Exception e) when (m.Archive is not null && e is HttpRequestException or InvalidDataException)
                {
                    Log.Error("models", e);
                    Log.Info("models", "the files are out of reach, trying the archive");
                    await FetchArchive(m, m.Archive!, part, ct);
                }
                await File.WriteAllTextAsync(Path.Combine(part, ModelFiles.Marker), ModelFiles.Stamp(m), ct);
                await MoveIn(part, FolderOf(m.Kind), ct);
                lock (gate) installed.Remove(m.Kind);
                if (!Has(m.Kind)) throw new ModelProblem($"{m.Title} could not be installed. Try again.");
                Log.Info("models", $"{m.Id} installed in {clock.Elapsed.TotalSeconds:0} s");
            }
            Report(m, ModelStage.Ready, 1, m.Size, $"{m.Title} is ready.");
            return true;
        }
        catch (OperationCanceledException)
        {
            Report(m, ModelStage.Cancelled, 0, 0, "Stopped. The download goes on where it stopped next time.");
            return false;
        }
        catch (Exception e)
        {
            Log.Error("models", e);
            var why = e switch
            {
                ModelProblem p => p.Message,
                IOException when (e.HResult & 0xFFFF) is 0x70 or 0x27 => $"The disk is full. Free about {m.Size / 1_000_000} MB and try again.",
                HttpRequestException or InvalidDataException => $"{m.Title} could not be downloaded. Check the internet connection and try again: it goes on where it stopped.",
                UnauthorizedAccessException or IOException => $"{m.Title} could not be saved. Another program, such as a virus scanner, may be holding the files. Try again.",
                _ => $"{m.Title} could not be installed. Try again.",
            };
            lock (gate) problems[m.Kind] = why;
            Report(m, ModelStage.Failed, 0, 0, why);
            return false;
        }
        finally { _ = Task.Run(async () => { await Task.Delay(20, CancellationToken.None); Tell(); }, CancellationToken.None); }
    }

    private static void CheckSpace(ModelPack m, string part)
    {
        long have = Directory.EnumerateFiles(part).Sum(f => new FileInfo(f).Length), free;
        try { free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(part))!).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return; }
        var need = m.Size - Math.Min(have, m.Size) + 300_000_000;     // and some air for Windows
        if (free < need) throw new ModelProblem($"There is not enough free disk space. {m.Title} needs {(need - free) / 1_000_000 + 1} MB more.");
    }

    // ---- single files ----------------------------------------------------------------------------------------------

    private async Task Fetch(ModelPack m, string part, CancellationToken ct)
    {
        long before = 0;
        foreach (var f in m.Files)
        {
            var start = before;
            await FetchFile(f.Urls, Path.Combine(part, f.Name), f.Size, f.Sha256, got =>
                Report(m, ModelStage.Downloading, (double)(start + got) / m.Size, start + got, $"Downloading {ModelFiles.Progress(start + got, m.Size)}"), ct,
                elsewhere: m.Archive is not null && start == 0);
            before += f.Size;
        }
    }

    /// <summary>
    /// One file to 'path'. Works in path + ".part" and goes on from its end. The hash is made on the way, so nothing is read
    /// twice. Tries again on a bad connection for as long as it makes progress.
    /// </summary>
    /// <param name="elsewhere">There is a second source. Then a server that keeps silent, 30 seconds each time it is asked, is given up sooner.</param>
    private async Task FetchFile(IReadOnlyList<string> urls, string path, long size, string sha, Action<long> report, CancellationToken ct, bool elsewhere = false)
    {
        if (new FileInfo(path) is { Exists: true } there)
        {
            if (there.Length == size && await HashOf(path, ct) == sha) { report(size); return; }
            File.Delete(path);
        }
        var temp = path + ".part";
        var failures = 0;
        var clock = Stopwatch.StartNew();
        while (true)
        {
            var url = urls[failures % urls.Count];
            var had = Length(temp);
            try
            {
                var got = await Download(url, temp, size, report, ct);
                if (got == sha) { File.Move(temp, path, true); return; }
                File.Delete(temp);
                throw new InvalidDataException("The download was damaged.");
            }
            catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException && !ct.IsCancellationRequested)
            {
                if (DiskProblem(e)) throw;      // asking the server again does not help
                failures = Length(temp) > had + 1_000_000 ? 1 : failures + 1;
                Log.Info("models", $"download interrupted ({e.GetType().Name}), try {failures}");
                if (failures >= 6 || elsewhere && Length(temp) == 0 && clock.Elapsed.TotalSeconds > 40 || e is HttpRequestException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized or HttpStatusCode.Gone } && failures >= urls.Count)
                    throw e is InvalidDataException ? e : new HttpRequestException("download failed", e);
                await Task.Delay(TimeSpan.FromSeconds(ModelFiles.Wait(failures)), ct);
            }
        }
    }

    /// <summary>Downloads the rest of a file and gives the SHA-256 of all of it, in small letters.</summary>
    private async Task<string> Download(string url, string temp, long size, Action<long> report, CancellationToken ct)
    {
        var have = Length(temp);
        if (have > size) { File.Delete(temp); have = 0; }
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (have < size)
        {
            using var ask = new HttpRequestMessage(HttpMethod.Get, url);
            if (have > 0) ask.Headers.Range = new RangeHeaderValue(have, null);
            limit.CancelAfter(TimeSpan.FromSeconds(30));
            using var answer = await Quick(http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, limit.Token), ct);
            switch (ModelFiles.After((int)answer.StatusCode, have, answer.Content.Headers.ContentRange?.From, size))
            {
                case ModelFiles.Next.Fail: throw new HttpRequestException($"The server answered {(int)answer.StatusCode}.", null, answer.StatusCode);
                case ModelFiles.Next.Restart: have = 0; break;
                case ModelFiles.Next.Complete: return await HashOf(temp, ct);
            }
            if (have > 0) await Feed(hash, temp, ct);
            await using var output = new FileStream(temp, have == 0 ? FileMode.Create : FileMode.Append, FileAccess.Write, FileShare.Read, 1 << 16, true);
            await using var input = await answer.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[1 << 18];
            var shown = Stopwatch.StartNew();
            while (true)
            {
                // A connection that went dead fails after 30 seconds instead of hanging.
                limit.CancelAfter(TimeSpan.FromSeconds(30));
                var read = await Quick(input.ReadAsync(buffer, limit.Token).AsTask(), ct);
                if (read == 0) break;
                hash.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
                have += read;
                if (have > size) throw new InvalidDataException("The download is larger than expected.");
                if (shown.ElapsedMilliseconds > 120) { report(have); shown.Restart(); }
            }
            await output.FlushAsync(ct);
            if (have < size) throw new HttpRequestException("The connection ended early.");
            report(have);
            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }
        return await HashOf(temp, ct);
    }

    /// <summary>Windows says the disk is full, or that another program holds the file.</summary>
    private static bool DiskProblem(Exception e) => e is IOException && (e.HResult & 0xFFFF) is 0x70 or 0x27 or 0x20 or 0x21;

    /// <summary>A time-out is a failed connection, not the owner's wish to stop.</summary>
    private static async Task<T> Quick<T>(Task<T> work, CancellationToken ct)
    {
        try { return await work; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new HttpRequestException("The server did not answer in time."); }
    }

    private static long Length(string path) => new FileInfo(path) is { Exists: true } f ? f.Length : 0;

    private static async Task<string> HashOf(string path, CancellationToken ct)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 18, true);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(input, ct));
    }

    private static async Task Feed(IncrementalHash hash, string path, CancellationToken ct)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 18, true);
        var buffer = new byte[1 << 18];
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0) hash.AppendData(buffer, 0, read);
    }

    // ---- the archive -----------------------------------------------------------------------------------------------

    private async Task FetchArchive(ModelPack m, ModelArchive a, string part, CancellationToken ct)
    {
        var packed = Path.Combine(part, "archive.tar.bz2");
        await FetchFile([a.Url], packed, a.Size, a.Sha256, got => Report(m, ModelStage.Downloading, 0.7 * got / a.Size, got, $"Downloading {ModelFiles.Progress(got, a.Size)}"), ct);
        // The unpacked files are twice as large and the archive stays until they are done.
        await Task.Run(() => Unpack(m, packed, part, ct), ct);
        File.Delete(packed);
        // What the archive does not hold (the small voice model) comes on its own; what it does is checked file by file.
        long done = 0;
        foreach (var f in m.Files)
        {
            Report(m, ModelStage.Checking, 0.95 + 0.05 * done / m.Size, done, "Checking the files");
            await FetchFile(f.Urls, Path.Combine(part, f.Name), f.Size, f.Sha256, _ => { }, ct);
            done += f.Size;
        }
    }

    private void Unpack(ModelPack m, string packed, string part, CancellationToken ct)
    {
        using var file = new FileStream(packed, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        // true: archives made by parallel bzip2 tools are several bzip2 streams in a row.
        using var bz = new BZip2Stream(file, SharpCompress.Compressors.CompressionMode.Decompress, true);
        using var tar = new TarReader(bz);
        var buffer = new byte[1 << 20];
        var shown = Stopwatch.StartNew();
        while (tar.GetNextEntry() is { } entry)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || entry.DataStream is null) continue;
            if (ModelFiles.Entry(m, entry.Name) is not { } name) continue;
            using var output = File.Create(Path.Combine(part, name));
            int read;
            while ((read = entry.DataStream.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                output.Write(buffer, 0, read);
                if (shown.ElapsedMilliseconds < 200) continue;
                shown.Restart();
                var share = (double)file.Position / Math.Max(1, file.Length);
                Report(m, ModelStage.Unpacking, 0.7 + 0.25 * share, (long)(m.Size * share), $"Unpacking, {share:P0} done");
            }
        }
    }

    // ---- folders ---------------------------------------------------------------------------------------------------

    /// <summary>Puts the finished folder in its place in one step. Virus scanners look at new files right away, so it tries for a while.</summary>
    private static async Task MoveIn(string from, string to, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (Directory.Exists(to)) Directory.Delete(to, true);
                Directory.Move(from, to);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 8) { await Task.Delay(500, ct); }
        }
    }

    /// <summary>Half downloads that nobody came back to for two weeks are deleted.</summary>
    private void Tidy()
    {
        try
        {
            if (!Directory.Exists(folders.Models)) return;
            foreach (var folder in Directory.EnumerateDirectories(folders.Models, "*.part"))
            {
                var newest = Directory.EnumerateFiles(folder).Select(File.GetLastWriteTimeUtc).DefaultIfEmpty(Directory.GetLastWriteTimeUtc(folder)).Max();
                lock (gate) if (DateTime.UtcNow - newest > TimeSpan.FromDays(14) && jobs.Values.All(j => j.Task.IsCompleted)) Directory.Delete(folder, true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("models", e); }
    }

    public void Dispose()
    {
        lock (gate) foreach (var j in jobs.Values) j.Cancel.Cancel();
        http.Dispose();
    }
}
