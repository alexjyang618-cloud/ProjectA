// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
namespace Cue.Core.Claude;

/// <summary>The variables a claude process starts with.</summary>
internal static class ClaudeEnvironment
{
    /// <summary>
    /// Every other CLAUDE* and ANTHROPIC* variable is dropped. An API key left in the owner's environment would silently bill
    /// them for each request instead of using their plan, and other variables could change the model or the server.
    /// </summary>
    private static readonly HashSet<string> Kept = new(StringComparer.OrdinalIgnoreCase) { "CLAUDE_CODE_GIT_BASH_PATH", "CLAUDE_CONFIG_DIR", "CLAUDE_CODE_OAUTH_TOKEN" };

    private static readonly (string Name, string Value)[] Ours =
    [
        // Without it every second answer ends 1.5 s late.
        ("CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC", "1"),
        // Claude Code reads a file into the conversation when the text says @path, and our text holds the screen: a web page or an
        // email could make it read the owner's files. This turns that off; LaunchSpec also denies reading, as a second lock.
        ("CLAUDE_CODE_DISABLE_ATTACHMENTS", "1"),
        // A note about the folder and the platform, about 270 tokens with every request. The prompt says what matters.
        ("CLAUDE_CODE_DISABLE_ENVIRONMENT_INFO", "1"),
        // The date comes with our own text, with the time and the time zone.
        ("CLAUDE_CODE_DISABLE_CURRENT_DATE", "1"),
        ("CLAUDE_CODE_DISABLE_CLAUDE_MDS", "1"),
        ("CLAUDE_CODE_DISABLE_AUTO_MEMORY", "1"),
        // The default of 10 tries takes minutes. Three take about 4 seconds, long enough for Wi-Fi to come back after sleep.
        ("CLAUDE_CODE_MAX_RETRIES", "3"),
    ];

    public static bool Drops(string name) =>
        (name.StartsWith("CLAUDE", StringComparison.OrdinalIgnoreCase) || name.StartsWith("ANTHROPIC", StringComparison.OrdinalIgnoreCase)) && !Kept.Contains(name);

    public static void Prepare(IDictionary<string, string?> env, string exe)
    {
        foreach (var name in env.Keys.Where(Drops).ToList()) env.Remove(name);
        foreach (var (name, value) in Ours) env[name] = value;
        if (!OperatingSystem.IsWindows()) return;
        // Some versions refuse to start without Git Bash, and do not look everywhere.
        if (!env.ContainsKey("CLAUDE_CODE_GIT_BASH_PATH") && GitBash(File.Exists, Environment.GetEnvironmentVariable) is { } bash) env["CLAUDE_CODE_GIT_BASH_PATH"] = bash;
        if (Path.GetDirectoryName(exe) is { Length: > 0 } dir)
            env["PATH"] = dir + Path.PathSeparator + (env.TryGetValue("PATH", out var old) ? old : "");
    }

    internal static string? GitBash(Func<string, bool> exists, Func<string, string?> env)
    {
        string?[] roots = [env("ProgramFiles"), env("ProgramW6432"), env("ProgramFiles(x86)"), env("LOCALAPPDATA") is { Length: > 0 } l ? l + @"\Programs" : null];
        return roots.Where(r => !string.IsNullOrEmpty(r)).Select(r => r + @"\Git\bin\bash.exe").FirstOrDefault(exists);
    }
}
