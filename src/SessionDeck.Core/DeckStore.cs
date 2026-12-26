using System.Text.Json;

namespace SessionDeck.Core;

/// <summary>Keeps the chat list on disk. A power cut halfway through a write cannot lose it.</summary>
public sealed class DeckStore(string directory)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly object _gate = new();

    private string FilePath => Path.Combine(directory, "deck.json");
    private string BackupPath => Path.Combine(directory, "deck.bak.json");

    /// <summary>Where an unreadable file was set aside, if there was one.</summary>
    public string? DamagedCopy { get; private set; }

    public DeckState Load()
    {
        if (TryRead(FilePath) is { } state) return state;
        if (File.Exists(FilePath))
        {
            DamagedCopy = Path.Combine(directory, $"deck.damaged-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Move(FilePath, DamagedCopy);
        }
        return TryRead(BackupPath) ?? new DeckState();
    }

    public void Save(DeckState state)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(directory);
            var temp = FilePath + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, state, Json);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(FilePath)) File.Replace(temp, FilePath, BackupPath);
            else File.Move(temp, FilePath);
        }
    }

    private static DeckState? TryRead(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<DeckState>(File.ReadAllText(path), Json) : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
