using System.Text;
using System.Text.Json;

namespace SessionDeck.Core;

public sealed record TranscriptSummary(
    string? Title, string? LastReply, string? LastPrompt, string? PermissionMode, string? Folder, DateTime Modified);

public sealed record PastChat(string SessionId, string Title, string Folder, string? PermissionMode, DateTime Modified);

/// <summary>Reads the end of the transcripts. They can reach hundreds of MB, so they are never loaded whole.</summary>
public static class Transcript
{
    private const int FirstChunk = 256 * 1024;
    private const int MaxChunk = 8 * 1024 * 1024;

    public static TranscriptSummary? ReadSummary(string path, int maxChunk = MaxChunk)
    {
        try
        {
            var modified = File.GetLastWriteTime(path);
            for (var size = Math.Min(FirstChunk, maxChunk); ; size = Math.Min(size * 4, maxChunk))
            {
                var (lines, complete) = ReadTail(path, size);
                var summary = Parse(lines, modified);
                if (complete || size >= maxChunk || summary is { LastReply: not null, LastPrompt: not null, Title: not null })
                    return summary;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static IReadOnlyList<PastChat> ReadHistory(ClaudePaths paths, int limit = 150)
    {
        if (!Directory.Exists(paths.Projects)) return [];
        return new DirectoryInfo(paths.Projects).EnumerateDirectories()
            .SelectMany(d => d.EnumerateFiles("*.jsonl"))
            .Where(f => Guid.TryParse(Path.GetFileNameWithoutExtension(f.Name), out _))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Take(limit)
            .AsParallel().AsOrdered()
            .Select(f => ToPastChat(f))
            .OfType<PastChat>()
            .ToList();
    }

    private static PastChat? ToPastChat(FileInfo file)
    {
        if (ReadSummary(file.FullName, 1024 * 1024) is not { } summary) return null;
        // The folder may change during a chat; it can only be resumed from the one that names its history.
        var folder = FirstFolder(file.FullName) is { } first && ClaudePaths.ProjectKey(first) == file.Directory!.Name
            ? first : summary.Folder;
        var title = summary.Title ?? summary.LastPrompt;
        return folder is null || string.IsNullOrWhiteSpace(title) ? null
            : new PastChat(Path.GetFileNameWithoutExtension(file.Name), OneLine(title, 90), folder, summary.PermissionMode, summary.Modified);
    }

    private static string? FirstFolder(string path)
    {
        try
        {
            using var reader = new StreamReader(Open(path), Encoding.UTF8);
            for (var i = 0; i < 40 && reader.ReadLine() is { } line; i++)
                if (TryParse(line) is { } doc)
                    using (doc)
                        if (Text(doc.RootElement, "cwd") is { } cwd) return cwd;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    private static (List<string> Lines, bool Complete) ReadTail(string path, int size)
    {
        using var stream = Open(path);
        var start = Math.Max(0, stream.Length - size);
        stream.Seek(start, SeekOrigin.Begin);
        var buffer = new byte[stream.Length - start];
        var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        var lines = Encoding.UTF8.GetString(buffer, 0, read).Split('\n').ToList();
        if (start > 0) lines.RemoveAt(0);
        return (lines, start == 0);
    }

    private static TranscriptSummary Parse(List<string> lines, DateTime modified)
    {
        string? custom = null, auto = null, reply = null, prompt = null, mode = null, folder = null;
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            using var doc = TryParse(lines[i]);
            if (doc is null) continue;
            var root = doc.RootElement;
            if (root.TryGetProperty("isSidechain", out var side) && side.ValueKind == JsonValueKind.True) continue;
            mode ??= Text(root, "permissionMode");
            folder ??= Text(root, "cwd");
            switch (Text(root, "type"))
            {
                case "custom-title": custom ??= Text(root, "customTitle"); break;
                case "ai-title": auto ??= Text(root, "aiTitle"); break;
                case "assistant": reply ??= MessageText(root); break;
                case "user" when !IsMeta(root):
                    if (prompt is null && MessageText(root) is { } text && !text.StartsWith('<')) prompt = text;
                    break;
            }
        }
        return new TranscriptSummary(custom ?? auto, reply, prompt, mode, folder, modified);
    }

    private static bool IsMeta(JsonElement root) =>
        root.TryGetProperty("isMeta", out var meta) && meta.ValueKind == JsonValueKind.True;

    private static string? MessageText(JsonElement root)
    {
        if (!root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object
            || !message.TryGetProperty("content", out var content)) return null;
        if (content.ValueKind == JsonValueKind.String) return NullIfBlank(content.GetString());
        if (content.ValueKind != JsonValueKind.Array) return null;
        return NullIfBlank(string.Join("\n", content.EnumerateArray()
            .Where(b => b.ValueKind == JsonValueKind.Object && Text(b, "type") == "text")
            .Select(b => Text(b, "text"))));
    }

    /// <summary>Drops the Markdown marks that only add noise in a short preview.</summary>
    public static string Plain(string text) => text.Replace("**", "").Replace("`", "");

    public static string OneLine(string text, int max)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= max ? line : line[..(max - 1)].TrimEnd() + "…";
    }

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static JsonDocument? TryParse(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        try { return JsonDocument.Parse(line) is { RootElement.ValueKind: JsonValueKind.Object } d ? d : null; }
        catch (JsonException) { return null; }
    }

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
