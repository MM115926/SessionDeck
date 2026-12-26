using System.IO;
using System.Windows;
using SessionDeck.Core;

namespace SessionDeck.App;

public partial class App : Application
{
    private Mutex? _single;
    private EventWaitHandle? _show;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // SESSIONDECK_DATA lets a build be tried without touching the real list or clashing with the running app.
        var custom = Environment.GetEnvironmentVariable("SESSIONDECK_DATA");
        var data = string.IsNullOrWhiteSpace(custom)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SessionDeck") : custom;
        Log.Directory = data;

        var requests = new OpenRequests(data);
        if (e.Args is [var folder, ..]) requests.Add(folder);

        var key = "SessionDeck-" + ClaudePaths.ProjectKey(data);
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, key + "-show");
        _single = new Mutex(true, key, out var first);
        if (!first)
        {
            AllowSetForegroundWindow(-1);
            _show.Set();
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, a) => 
        {
            Log.Write(a.Exception);
            a.Handled = true;
            // Failing before there is a window would leave an invisible process that blocks the next launch.
            if (MainWindow is not { IsLoaded: true }) Shutdown(1);
        };
        TaskScheduler.UnobservedTaskException += (_, a) => Log.Write(a.Exception);

        var store = new DeckStore(data);
        var deck = new Deck(store, ClaudePaths.Default());
        Looks.ApplyToApplication(Look.Find(deck.State.Settings.Theme));
        var window = new MainWindow(deck, requests);
        SessionEnding += (_, _) => deck.BeginShutdown();
        ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Dispatcher.BeginInvoke(window.RevealRequested), null, Timeout.Infinite, false);
        window.Show();
        window.Activate();
        if (store.DamagedCopy is { } copy)
            Dialogs.Ask.Tell(window, "The chat list was damaged", $"The last good copy has been restored. The damaged file is at:\n{copy}");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int process);
}
