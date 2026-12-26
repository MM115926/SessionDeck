namespace SessionDeck.Core;

/// <summary>Folders that another launch of the application asks the running one to open.</summary>
public sealed class OpenRequests(string data)
{
    private readonly string _box = Path.Combine(data, "requests");

    public void Add(string folder)
    {
        Directory.CreateDirectory(_box);
        var file = Path.Combine(_box, Guid.NewGuid().ToString("N"));
        File.WriteAllText(file + ".tmp", folder);
        File.Move(file + ".tmp", file + ".txt");
    }

    /// <summary>Returns the folders waiting to be opened, once each. Missing folders are dropped.</summary>
    public IReadOnlyList<string> Take()
    {
        var folders = new List<string>();
        if (!Directory.Exists(_box)) return folders;
        foreach (var file in new DirectoryInfo(_box).GetFiles("*.txt").OrderBy(f => f.CreationTimeUtc))
        {
            var folder = File.ReadAllText(file.FullName);
            file.Delete();
            if (Path.IsPathFullyQualified(folder) && Directory.Exists(folder)) folders.Add(Normal(folder));
        }
        return folders;
    }

    private static string Normal(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
}
