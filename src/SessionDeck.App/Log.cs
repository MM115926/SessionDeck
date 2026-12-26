using System.IO;

namespace SessionDeck.App;

internal static class Log
{
    public static string Directory { get; set; } = Path.GetTempPath();

    public static void Write(Exception e)
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            File.AppendAllText(Path.Combine(Directory, "errors.log"), $"{DateTime.Now:s} {e}\n\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
