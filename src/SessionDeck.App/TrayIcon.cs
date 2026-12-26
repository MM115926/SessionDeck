using System.IO;
using System.Windows;
using Microsoft.Win32;
using Windows.UI.Notifications;
using Forms = System.Windows.Forms;

namespace SessionDeck.App;

internal sealed class TrayIcon : IDisposable
{
    private const string AppId = "SessionDeck";
    private readonly Forms.NotifyIcon _icon;
    private Action? _onNotificationClick;

    public TrayIcon(Action open, Action quit)
    {
        using var stream = OpenIcon();
        _icon = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize), Text = "SessionDeck", Visible = true };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) open(); };
        _icon.BalloonTipClicked += (_, _) => _onNotificationClick?.Invoke();
        _icon.ContextMenuStrip = new Forms.ContextMenuStrip();
        _icon.ContextMenuStrip.Items.Add("Open SessionDeck", null, (_, _) => open());
        _icon.ContextMenuStrip.Items.Add("Quit", null, (_, _) => quit());
    }

    // Windows rejects texts longer than 127 characters.
    public string Text { set => _icon.Text = value.Length > 120 ? value[..120] : value; }

    public void Notify(string title, string text, Action onClick)
    {
        try { ShowToast(title, text, onClick); }
        catch (Exception e)
        {
            Log.Write(e);
            _onNotificationClick = onClick;
            _icon.ShowBalloonTip(6000, title.Length > 60 ? title[..59] + "…" : title, text, Forms.ToolTipIcon.None);
        }
    }

    // Windows drops tray balloons while a full screen application is running; toasts stay in the notification center.
    private static void ShowToast(string title, string text, Action onClick)
    {
        using (var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{AppId}"))
        {
            key.SetValue("DisplayName", AppId);
            key.SetValue("IconUri", IconFile());
        }
        var xml = ToastNotificationManager.GetTemplateContent(ToastTemplateType.ToastText02);
        var lines = xml.GetElementsByTagName("text");
        lines[0].AppendChild(xml.CreateTextNode(title));
        lines[1].AppendChild(xml.CreateTextNode(text));
        var toast = new ToastNotification(xml);
        toast.Activated += (_, _) => Application.Current?.Dispatcher.BeginInvoke(onClick);
        ToastNotificationManager.CreateToastNotifier(AppId).Show(toast);
    }

    private static string IconFile()
    {
        var path = Path.Combine(Log.Directory, "app.ico");
        if (File.Exists(path)) return path;
        using var from = OpenIcon();
        using var to = File.Create(path);
        from.CopyTo(to);
        return path;
    }

    private static Stream OpenIcon() => Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico")).Stream;

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
