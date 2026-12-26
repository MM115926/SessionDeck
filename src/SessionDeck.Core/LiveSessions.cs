using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace SessionDeck.Core;

public sealed record LiveSession(
    int Pid, string SessionId, string Folder, string? Name, bool NameSetByUser, string? Status, string? WaitingFor);

/// <summary>Reads the live session records that each process keeps in the configuration folder.</summary>
public static class LiveSessions
{
    public static IReadOnlyList<LiveSession> Read(string directory, Func<int, long, bool>? isAlive = null)
    {
        isAlive ??= IsAlive;
        var result = new List<LiveSession>();
        if (!Directory.Exists(directory)) return result;

        foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var doc = JsonDocument.Parse(stream);
                var root = doc.RootElement;
                if (!root.TryGetProperty("pid", out var pidValue) || !pidValue.TryGetInt32(out var pid)) continue;
                if (Text(root, "sessionId") is not { } id) continue;
                _ = long.TryParse(Text(root, "procStart"), out var started);
                if (!isAlive(pid, started)) continue;
                result.Add(new LiveSession(pid, id, Text(root, "cwd") ?? "", Text(root, "name"),
                    Text(root, "nameSource") == "user", Text(root, "status"), Text(root, "waitingFor")));
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // File half written or just deleted: the next pass reads it.
            }
        }
        return result;
    }

    /// <summary>
    /// A power cut leaves orphan files behind and Windows reuses PIDs, so the start time is compared too.
    /// </summary>
    private static bool IsAlive(int pid, long startedFileTime)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return startedFileTime == 0
                || Math.Abs(process.StartTime.ToFileTimeUtc() - startedFileTime) < TimeSpan.TicksPerSecond * 2;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
