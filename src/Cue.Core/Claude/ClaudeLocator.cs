// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Cue.Core.Claude;

/// <summary>What the welcome and settings pages need to know. SignedIn is null when Claude Code did not say.</summary>
/// <param name="Plan">Such as "pro" or "max", when Claude Code tells.</param>
/// <param name="PaysPerUse">Signed in with an API account, which is billed for every request, instead of a plan.</param>
public sealed record ClaudeStatus(string? Exe, bool? SignedIn, string? Plan = null, bool PaysPerUse = false)
{
    public bool Usable => Exe is not null && SignedIn != false;
}

/// <summary>
/// Finds the native Claude Code and asks it whether the owner is signed in. Never a .cmd: that goes through cmd.exe,
/// which cuts long command lines and reads quotes its own way. Never opens a credential file.
/// </summary>
public static class ClaudeLocator
{
    /// <summary>For the owner to paste into PowerShell.</summary>
    public const string InstallCommand = "irm https://claude.ai/install.ps1 | iex";
    public const string SignInCommand = "claude auth login";

    /// <summary>The full path of claude.exe, or null. Checks the disk, so not for the UI thread.</summary>
    public static string? Find()
    {
        if (!OperatingSystem.IsWindows())
            return PathFolders(Environment.GetEnvironmentVariable("PATH"), ':', null)
                .Prepend(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"))
                .Select(d => Path.Combine(d, "claude")).FirstOrDefault(File.Exists);
        return Find(Places.Current(), File.Exists, FoldersIn);
    }

    /// <summary>True when only npm's claude.cmd is there, so the message can say what is wrong.</summary>
    public static bool OnlyScript() => OperatingSystem.IsWindows() && Find() is null && Shims(Places.Current()).Any(File.Exists);

    /// <summary>Is the owner signed in? Null when Claude Code is missing or did not answer.</summary>
    public static async Task<bool?> IsSignedIn(CancellationToken ct = default) => (await StatusAsync(ct).ConfigureAwait(false)).SignedIn;

    /// <summary>Finds Claude Code and runs "claude auth status". Takes a tenth of a second here, perhaps a second on Windows. Never throws, except when cancelled.</summary>
    public static Task<ClaudeStatus> StatusAsync(CancellationToken ct = default) => StatusAsync(null, ct);

    internal static async Task<ClaudeStatus> StatusAsync(string? exe, CancellationToken ct)
    {
        exe ??= await Task.Run(Find, ct).ConfigureAwait(false);
        if (exe is null) return new(null, null);
        try { return ReadStatus(exe, await RunAsync(exe, ["auth", "status"], TimeSpan.FromSeconds(12), ct).ConfigureAwait(false)); }
        catch (Exception e) when (e is not OperationCanceledException) { Log.Error("claude status", e); return new(exe, null); }
    }

    /// <summary>"2.1.357" from "claude --version", which starts the program for a moment. Null when it did not say.</summary>
    internal static async Task<string?> VersionAsync(string exe, CancellationToken ct)
    {
        try { return (await RunAsync(exe, ["--version"], TimeSpan.FromSeconds(12), ct).ConfigureAwait(false)).Split(' ', '\n')[0].Trim() is { Length: > 0 and < 40 } v && char.IsAsciiDigit(v[0]) ? v : null; }
        catch (Exception e) when (e is not OperationCanceledException) { Log.Error("claude version", e); return null; }
    }

    /// <summary>The answer is JSON with loggedIn, authMethod and, for a plan, subscriptionType.</summary>
    internal static ClaudeStatus ReadStatus(string exe, string output)
    {
        var from = output.IndexOf('{');
        var to = output.LastIndexOf('}');
        if (from < 0 || to < from) return new(exe, null);
        try
        {
            using var doc = JsonDocument.Parse(output.AsMemory(from, to - from + 1));
            var root = doc.RootElement;
            bool? signedIn = root.TryGetProperty("loggedIn", out var l) && l.ValueKind is JsonValueKind.True or JsonValueKind.False ? l.GetBoolean() : null;
            var method = root.Str("authMethod") ?? "";
            return new(exe, signedIn, root.Str("subscriptionType"), signedIn == true && method.Contains("key", StringComparison.OrdinalIgnoreCase));
        }
        catch (JsonException) { return new(exe, null); }
    }

    private static async Task<string> RunAsync(string exe, string[] args, TimeSpan most, CancellationToken ct)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath(),
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        ClaudeEnvironment.Prepare(info.Environment, exe);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(most);
        using var p = await Task.Run(() => Process.Start(info), ct).ConfigureAwait(false) ?? throw new IOException("did not start");
        try
        {
            p.StandardInput.Close();
            var errors = p.StandardError.ReadToEndAsync(limit.Token);
            var output = await p.StandardOutput.ReadToEndAsync(limit.Token).ConfigureAwait(false);
            await errors.ConfigureAwait(false);
            await p.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            return output;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return ""; }
        finally { try { if (!p.HasExited) p.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } }
    }

    // ---- Where to look. Pure, so tests can run the Windows rules anywhere. ----

    internal sealed record Places(string Home, string Roaming, string Local, IReadOnlyList<string> PathVars, Func<string, string?> Env)
    {
        /// <summary>The PATH of this process may be older than the install, so the one in the registry counts too.</summary>
        public static Places Current() => new(
            Environment.GetEnvironmentVariable("USERPROFILE") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            [Environment.GetEnvironmentVariable("PATH") ?? "", Stored(EnvironmentVariableTarget.User), Stored(EnvironmentVariableTarget.Machine)],
            Environment.GetEnvironmentVariable);

        private static string Stored(EnvironmentVariableTarget where)
        {
            try { return Environment.GetEnvironmentVariable("PATH", where) ?? ""; }
            catch (Exception e) when (e is System.Security.SecurityException or NotSupportedException) { return ""; }
        }
    }

    internal static string? Find(Places at, Func<string, bool> exists, Func<string, IEnumerable<string>> foldersIn)
    {
        foreach (var dir in Folders(at))
            if (exists(Join(dir, "claude.exe"))) return Join(dir, "claude.exe");
        foreach (var shim in Shims(at))
            if (exists(shim) && BesideShim(shim[..^@"\claude.cmd".Length]).FirstOrDefault(exists) is { } native) return native;
        return DesktopCopies(at, foldersIn).FirstOrDefault(exists);
    }

    private static List<string> Folders(Places at)
    {
        List<string> list = [Join(at.Home, @".local\bin"), Join(at.Local, @"Microsoft\WinGet\Links"), Join(at.Local, @"Programs\claude")];
        foreach (var path in at.PathVars) list.AddRange(PathFolders(path, ';', at.Env));
        list.Add(Join(at.Home, @"scoop\shims"));
        list.Add(Join(at.Home, @".bun\bin"));
        return [.. list.Where(d => d.Length > 3).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static IEnumerable<string> Shims(Places at) =>
        Folders(at).Append(Join(at.Roaming, "npm")).Append(Join(at.Local, "pnpm")).Distinct(StringComparer.OrdinalIgnoreCase).Select(d => Join(d, "claude.cmd"));

    /// <summary>An npm install holds the native program next to its claude.cmd.</summary>
    internal static IEnumerable<string> BesideShim(string dir)
    {
        foreach (var modules in new[] { Join(dir, "node_modules"), Join(dir, @"node_modules\@anthropic-ai\claude-code\node_modules") })
            foreach (var package in new[] { "claude-code", "claude-code-win32-x64", "claude-code-win32-arm64" })
            {
                yield return Join(modules, $@"@anthropic-ai\{package}\bin\claude.exe");
                yield return Join(modules, $@"@anthropic-ai\{package}\claude.exe");
            }
    }

    /// <summary>The Claude desktop app brings its own copy, one folder per version. The last resort, newest first.</summary>
    private static IEnumerable<string> DesktopCopies(Places at, Func<string, IEnumerable<string>> foldersIn)
    {
        var roots = foldersIn(Join(at.Local, "Packages")).Where(p => Name(p).StartsWith("Claude_", StringComparison.OrdinalIgnoreCase))
            .Select(p => Join(p, @"LocalCache\Roaming\Claude\claude-code")).Prepend(Join(at.Roaming, @"Claude\claude-code"));
        return roots.SelectMany(foldersIn).Select(d => (d, v: Version.TryParse(Name(d), out var v) ? v : null)).Where(x => x.v is not null)
            .OrderByDescending(x => x.v).Select(x => Join(x.d, "claude.exe"));
    }

    private static IEnumerable<string> FoldersIn(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.GetDirectories(dir) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>PATH entries without quotes and with %NAME% filled in; Windows stores some entries unexpanded.</summary>
    internal static IEnumerable<string> PathFolders(string? path, char separator, Func<string, string?>? env) =>
        (path ?? "").Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => env is null ? d : Expand(d.Trim('"'), env).TrimEnd('\\')).Where(d => d.Length > 0);

    private static string Expand(string text, Func<string, string?> env)
    {
        var parts = text.Split('%');
        if (parts.Length < 3) return text;
        var sb = new StringBuilder(parts[0]);
        for (var i = 1; i < parts.Length; i++)
        {
            if (i + 1 < parts.Length && parts[i].Length > 0 && env(parts[i]) is { } value) { sb.Append(value).Append(parts[i + 1]); i++; }
            else sb.Append('%').Append(parts[i]);
        }
        return sb.ToString();
    }

    private static string Join(string dir, string name) => dir.Length == 0 ? "" : dir.TrimEnd('\\') + "\\" + name;
    private static string Name(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
}
