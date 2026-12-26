using SessionDeck.Core;

namespace SessionDeck.Tests;

public sealed class OpenRequestsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("deck").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void Folders_are_returned_once_and_normalized()
    {
        var requests = new OpenRequests(_root);
        var folder = Directory.CreateDirectory(Path.Combine(_root, "my project")).FullName;
        requests.Add(folder + @"\.");
        Assert.Equal([folder], requests.Take());
        Assert.Empty(requests.Take());
    }

    [Fact]
    public void A_drive_root_keeps_its_backslash()
    {
        var requests = new OpenRequests(_root);
        var drive = Path.GetPathRoot(_root)!;
        requests.Add(drive + @"\.");
        Assert.Equal([drive], requests.Take());
    }

    [Fact]
    public void Missing_and_relative_folders_are_dropped()
    {
        var requests = new OpenRequests(_root);
        requests.Add(Path.Combine(_root, "gone"));
        requests.Add("relative");
        Assert.Empty(requests.Take());
    }
}
