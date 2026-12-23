// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Cue.Core.Claude;

/// <summary>A running program, as far as the brain cares. Tests put a pretend one here.</summary>
internal interface IChild : IDisposable
{
    Stream Input { get; }
    Stream Output { get; }
    Stream Errors { get; }
    bool HasExited { get; }
    /// <summary>Ends it at once. Never throws. May take a while on Windows, so not for a thread somebody waits for.</summary>
    void Kill();
}

/// <summary>
/// How to start one claude process. Two processes with the same Kind are interchangeable; with the same PromptFile too, they are equal.
/// Web: it only searches. A process that acts has no tools at all: with them the quick model thinks before two answers out of three
/// instead of one out of ten, and now and then calls a tool for nothing (docs/MEASUREMENTS.md).
/// </summary>
internal sealed record LaunchSpec(string Exe, Tier Tier, string Model, string Effort, bool Web, string PromptFile, string RulesFile, string Folder)
{
    public (string, string, bool) Kind => (Model, Effort, Web);
    public Lane Lane => new(Tier, Web);

    /// <summary>
    /// Denies everything that could touch the PC. The tools list already leaves these out, but Claude Code's own @file mentions
    /// only listen to rules.
    /// </summary>
    public const string Rules = """{"permissions":{"deny":["Read","Glob","Grep","Edit","Write","Bash","PowerShell"]}}""";

    public IReadOnlyList<string> Arguments
    {
        get
        {
            // Not WebFetch: it loads any address from inside Claude Code, where no rule of Cue sees it. A page could have it send
            // the owner's mail away as part of an address. A page is opened in the browser instead, where Safety judges it.
            var tools = Web ? "WebSearch" : "";
            List<string> list =
            [
                "-p", "--model", Model, "--effort", Effort,
                "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--include-partial-messages",
                "--tools", tools,
            ];
            if (Web) list.AddRange(["--allowedTools", tools]);
            // Not --disable-slash-commands: "/clear" is what gives each request a clean conversation in the same warm process.
            list.AddRange(["--strict-mcp-config", "--setting-sources", "", "--settings", RulesFile, "--no-session-persistence", "--system-prompt-file", PromptFile]);
            return list;
        }
    }
}

internal sealed class RealChild : IChild
{
    private readonly Process process;

    private RealChild(Process process) => this.process = process;

    public Stream Input => process.StandardInput.BaseStream;
    public Stream Output => process.StandardOutput.BaseStream;
    public Stream Errors => process.StandardError.BaseStream;

    public bool HasExited
    {
        get { try { return process.HasExited; } catch (InvalidOperationException) { return true; } }
    }

    /// <summary>Slow on Windows (a virus scanner reads the program first), so call it on a worker thread.</summary>
    public static IChild Start(LaunchSpec spec)
    {
        Directory.CreateDirectory(spec.Folder);
        var info = new ProcessStartInfo(spec.Exe)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = spec.Folder,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            // Bytes are read and written as they are; this only stops .NET from sending a byte order mark first.
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var a in spec.Arguments) info.ArgumentList.Add(a);
        ClaudeEnvironment.Prepare(info.Environment, spec.Exe);
        return new RealChild(Process.Start(info) ?? throw new Win32Exception("did not start"));
    }

    public void Kill()
    {
        try { if (!process.HasExited) process.Kill(true); }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or AggregateException or NotSupportedException) { }
    }

    public void Dispose() => process.Dispose();
}

/// <summary>The system prompt and the rules go in files: command lines have a length limit, and some launchers spoil quotes in them.</summary>
internal static class SmallFiles
{
    private static readonly Lock Gate = new();

    /// <summary>One file per text, so a process that is starting never sees it change. Files unused for a week are removed.</summary>
    public static string Write(string folder, string kind, string text)
    {
        var bytes = new UTF8Encoding(false).GetBytes(text);
        var path = Path.Combine(folder, $"{kind}-{Convert.ToHexStringLower(SHA256.HashData(bytes))[..16]}.txt");
        lock (Gate)
        {
            if (File.Exists(path) && new FileInfo(path).Length == bytes.Length)
            {
                try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                return path;
            }
            Directory.CreateDirectory(folder);
            foreach (var old in Directory.GetFiles(folder, kind + "-*"))
            {
                try { if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-7)) File.Delete(old); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            var temp = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, true);
            return path;
        }
    }
}

/// <summary>Cuts a byte stream into lines. Only the byte 10 ends a line, so a character split between two reads stays whole.</summary>
internal static class LineBytes
{
    /// <summary>Reads until the stream ends. A line longer than 'most' bytes is skipped, not kept.</summary>
    public static void Pump(Stream from, Action<ReadOnlyMemory<byte>> line, int most = 64 * 1024 * 1024)
    {
        const int normal = 64 * 1024;
        var buffer = new byte[normal];
        var (have, seen) = (0, 0);
        var skipping = false;
        while (true)
        {
            int read;
            try { read = from.Read(buffer, have, buffer.Length - have); }
            catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException) { return; }
            if (read <= 0)
            {
                if (have > 0 && !skipping) line(buffer.AsMemory(0, have));
                return;
            }
            have += read;
            var start = 0;
            while (Array.IndexOf(buffer, (byte)'\n', seen, have - seen) is >= 0 and var end)
            {
                if (!skipping && end > start) line(buffer.AsMemory(start, end - start));
                skipping = false;
                start = seen = end + 1;
            }
            if (start > 0) Buffer.BlockCopy(buffer, start, buffer, 0, have - start);
            have -= start;
            seen = have;
            if (have >= most) { skipping = true; have = seen = 0; }
            if (have == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
            else if (have == 0 && buffer.Length > normal * 16) buffer = new byte[normal];
        }
    }
}
