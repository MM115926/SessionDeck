using System.Text.RegularExpressions;

namespace SessionDeck.Core;

public sealed partial class ClaudePaths(string root, string? configuration = null)
{
    public string Sessions => Path.Combine(root, "sessions");
    public string Projects => Path.Combine(root, "projects");
    public string Configuration => configuration ?? Path.Combine(root, ".claude.json");
    /// <summary>Written by a status line script: Claude Code gives the live plan limits only to the status line.</summary>
    public string StatusLineLimits => Path.Combine(root, "pcustom-limits.json");

    public static ClaudePaths Default()
    {
        var custom = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        if (!string.IsNullOrWhiteSpace(custom)) return new ClaudePaths(custom);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new ClaudePaths(Path.Combine(home, ".claude"), Path.Combine(home, ".claude.json"));
    }

    /// <summary>Name of the history folder that belongs to a working folder.</summary>
    public static string ProjectKey(string folder) => NonAlphanumeric().Replace(folder, "-");

    public string? FindTranscript(string sessionId, string? folder = null)
    {
        if (!Guid.TryParse(sessionId, out _) || !Directory.Exists(Projects)) return null;
        var file = sessionId + ".jsonl";
        if (!string.IsNullOrEmpty(folder))
        {
            var direct = Path.Combine(Projects, ProjectKey(folder), file);
            if (File.Exists(direct)) return direct;
        }
        return Directory.EnumerateDirectories(Projects)
            .Select(d => Path.Combine(d, file))
            .FirstOrDefault(File.Exists);
    }

    public static string? FindExecutable()
    {
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "claude.exe");
        if (File.Exists(local)) return local;
        return (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => Path.Combine(d.Trim('"'), "claude.exe"))
            .FirstOrDefault(File.Exists);
    }

    [GeneratedRegex("[^a-zA-Z0-9]")]
    private static partial Regex NonAlphanumeric();
}
