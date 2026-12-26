using Microsoft.Win32;

namespace SessionDeck.App;

/// <summary>The "Open in SessionDeck" entry that File Explorer shows for folders, drives and folder backgrounds.</summary>
internal static class ExplorerMenu
{
    private static readonly string[] Places = [@"Directory\shell", @"Directory\Background\shell", @"Drive\shell"];

    public static bool IsOn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Path(Places[0]));
            return key is not null;
        }
    }

    public static void Set(bool on)
    {
        foreach (var place in Places)
        {
            if (!on) { Registry.CurrentUser.DeleteSubKeyTree(Path(place), false); continue; }
            using var key = Registry.CurrentUser.CreateSubKey(Path(place));
            key.SetValue("", "Open in SessionDeck");
            key.SetValue("Icon", $"\"{Environment.ProcessPath}\"");
            using var command = key.CreateSubKey("command");
            // The final dot keeps the backslash of a drive root from escaping the closing quote.
            command.SetValue("", $"\"{Environment.ProcessPath}\" \"%V\\.\"");
        }
    }

    private static string Path(string place) => $@"Software\Classes\{place}\SessionDeck";
}
