using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using SessionDeck.Core;

namespace SessionDeck.App.Dialogs;

internal sealed class SettingsWindow : Window
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public SettingsWindow(Deck deck, Action fontChanged)
    {
        var settings = deck.State.Settings;
        var size = new TextBlock { Text = settings.FontSize.ToString(), Width = 34, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Button Step(string text, int by, string name)
        {
            var button = new Button { Content = text, Width = 34, Padding = new Thickness(0, 4, 0, 4) };
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            button.Click += (_, _) =>
            {
                settings.FontSize = (short)Math.Clamp(settings.FontSize + by, DeckSettings.MinFontSize, DeckSettings.MaxFontSize);
                size.Text = settings.FontSize.ToString();
                fontChanged();
            };
            return button;
        }

        var close = new Button { Content = "Done", IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(18, 6, 18, 6), Margin = new Thickness(0, 20, 0, 0) };
        var clear = new Button { Content = "Use it in every terminal", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 6, 0, 4) };
        clear.ToolTip = "Some terminals have their own theme. This removes it.";
        clear.Visibility = deck.Chats.Any(c => c.Entry.Theme is not null) ? Visibility.Visible : Visibility.Collapsed;
        clear.Click += (_, _) => { deck.ClearChatThemes(); clear.Visibility = Visibility.Collapsed; };
        var panel = new StackPanel
        {
            Margin = new Thickness(22, 16, 22, 20),
            Children =
            {
                Option("Open when Windows starts", "Turn the computer on and your chats open by themselves.", StartsWithWindows(), v => SetStartWithWindows(v)),
                Option("Keep running next to the clock when the window closes", "The chats keep working. Use Quit on the icon to close them.", settings.KeepInTray, v => settings.KeepInTray = v),
                Option("Notify me", "When a chat finishes or needs you and you are not looking at it.", settings.Notifications, v => settings.Notifications = v),
                Option("Open in SessionDeck from File Explorer", "Right-click a folder to start a chat in it. Windows 11 lists it under Show more options.", ExplorerMenu.IsOn, ExplorerMenu.Set),
                new TextBlock { Text = "Theme", Margin = new Thickness(0, 6, 0, 0) },
                Looks.Picker(settings.Theme, id => deck.SetTheme(null, id)),
                clear,
                new DockPanel
                {
                    Margin = new Thickness(0, 10, 0, 0), LastChildFill = false,
                    Children = { new TextBlock { Text = "Default text size", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) }, Step("−", -1, "Smaller"), size, Step("+", 1, "Larger") },
                },
                Quiet(new TextBlock
                {
                    Margin = new Thickness(0, 22, 0, 0), TextWrapping = TextWrapping.Wrap, LineHeight = 21,
                    Text = "Ctrl+1…9  go to a chat\nCtrl+Shift+1…9  open a whole group\nCtrl+Tab  next chat\nCtrl+Shift+T  add chat\nCtrl+Shift+O  overview\nCtrl+Shift+W  close the chat\nF2  rename\nCtrl and wheel, Ctrl and + or −  text size of that terminal",
                }),
                close,
            },
        };
        Title = "Settings";
        Content = panel;
        Width = 440;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Side");
        SetResourceReference(ForegroundProperty, "Ink");
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;

        CheckBox Option(string title, string note, bool value, Action<bool> changed)
        {
            var box = new CheckBox
            {
                IsChecked = value, Margin = new Thickness(0, 4, 0, 8), VerticalContentAlignment = VerticalAlignment.Top,
                Content = new StackPanel { Children = { new TextBlock { Text = title }, Quiet(new TextBlock { Text = note, FontSize = 12, TextWrapping = TextWrapping.Wrap }) } },
            };
            // Click is not raised when a screen reader toggles the box.
            box.Checked += (_, _) => changed(true);
            box.Unchecked += (_, _) => changed(false);
            return box;
        }
    }

    private static TextBlock Quiet(TextBlock text)
    {
        text.SetResourceReference(TextBlock.ForegroundProperty, "Ink2");
        return text;
    }

    private static bool StartsWithWindows()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue("SessionDeck") is string;
    }

    private static void SetStartWithWindows(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue("SessionDeck", $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue("SessionDeck", false);
    }
}
