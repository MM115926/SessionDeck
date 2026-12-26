using System.IO;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace SessionDeck.App;

/// <summary>The "Open in SessionDeck" entry that File Explorer shows for folders, drives and folder backgrounds.</summary>
internal static class ExplorerMenu
{
    private static readonly string[] Places = [@"Drive\shell", @"Directory\shell", @"Directory\Background\shell"];

    private const string Package = "SessionDeck.Menu";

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
        foreach (var place in Places) SetClassic(place, on);
        _ = Task.Run(() => SetPackageAsync(on));
    }

    private static void SetClassic(string place, bool on)
    {
        if (!on) { Registry.CurrentUser.DeleteSubKeyTree(Path(place), false); return; }
        using var key = Registry.CurrentUser.CreateSubKey(Path(place));
        key.SetValue("", "Open in SessionDeck");
        key.SetValue("Icon", $"\"{Environment.ProcessPath}\"");
        using var command = key.CreateSubKey("command");
        // The final dot keeps the backslash of a drive root from escaping the closing quote.
        command.SetValue("", $"\"{Environment.ProcessPath}\" \"%V\\.\"");
    }

    /// <summary>
    /// The first menu of Windows 11 only lists packaged commands. The package is not signed, so this needs developer
    /// mode; when it cannot be registered the classic entries stay.
    /// </summary>
    private static async Task SetPackageAsync(bool on)
    {
        try
        {
            var manager = new PackageManager();
            if (!on)
            {
                foreach (var package in manager.FindPackagesForUser("").Where(p => p.Id.Name == Package))
                    await manager.RemovePackageAsync(package.Id.FullName);
                return;
            }
            var manifest = System.IO.Path.Combine(AppContext.BaseDirectory, "menu", "AppxManifest.xml");
            if (Environment.OSVersion.Version.Build < 22000 || !File.Exists(manifest)) return;
            var result = await manager.RegisterPackageByUriAsync(new Uri(manifest), new RegisterPackageOptions
            {
                DeveloperMode = true, ExternalLocationUri = new Uri(AppContext.BaseDirectory),
            });
            if (!result.IsRegistered) throw result.ExtendedErrorCode ?? new IOException(result.ErrorText);
            // Packaged commands also show up in the classic menu, except on drives.
            foreach (var place in Places.Skip(1)) SetClassic(place, false);
        }
        catch (Exception e) { Log.Write(e); }
    }

    private static string Path(string place) => $@"Software\Classes\{place}\SessionDeck";
}
