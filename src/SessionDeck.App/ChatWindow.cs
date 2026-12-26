using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using SessionDeck.App.Controls;
using SessionDeck.Core;

namespace SessionDeck.App;

/// <summary>A chat outside the main window. Closing it sends the chat back; it does not stop it.</summary>
internal sealed class ChatWindow : Window
{
    private readonly ChatViewModel _chat;
    private readonly TerminalTile _tile;
    private readonly Action _save, _returned;
    private bool _forGood;

    public ChatWindow(ChatViewModel chat, TerminalTile tile, Action save, Action returned)
    {
        (_chat, _tile, _save, _returned) = (chat, tile, save, returned);
        var root = new Grid { Children = { tile } };
        Content = root;
        DataContext = chat;
        SetBinding(TitleProperty, new System.Windows.Data.Binding(nameof(ChatViewModel.Name)));
        Icon = Application.Current.MainWindow?.Icon;
        Background = (Brush)Application.Current.FindResource("Back");
        Foreground = (Brush)Application.Current.FindResource("Ink");
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;
        (MinWidth, MinHeight) = (360, 220);
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 36, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), UseAeroCaptionButtons = false });

        tile.UseAsWindow(true);
        tile.Visibility = Visibility.Visible;
        Place(chat.Entry.Detached!);

        Activated += (_, _) => { chat.IsWindowActive = true; Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, tile.FocusTerminal); };
        Deactivated += (_, _) => chat.IsWindowActive = false;
        StateChanged += (_, _) => { root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : default; Remember(); };
        LocationChanged += (_, _) => Remember();
        SizeChanged += (_, _) => Remember();
    }

    public void Reveal()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    /// <summary>Closes without sending the chat back: it was removed from the list.</summary>
    public void CloseForGood()
    {
        _forGood = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        ((Grid)Content).Children.Remove(_tile);
        _chat.IsWindowActive = false;
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (!_forGood) _returned();
    }

    private void Place(WindowBounds saved)
    {
        (Width, Height) = (Math.Max(saved.Width, MinWidth), Math.Max(saved.Height, MinHeight));
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        WindowStartupLocation = WindowStartupLocation.Manual;
        // If the monitor it was on is gone, bring it back into view.
        Left = Math.Clamp(saved.Left, screen.Left, Math.Max(screen.Left, screen.Right - 200));
        Top = Math.Clamp(saved.Top, screen.Top, Math.Max(screen.Top, screen.Bottom - 100));
        if (saved.Maximized) WindowState = WindowState.Maximized;
    }

    private void Remember()
    {
        if (!IsLoaded || WindowState == WindowState.Minimized || _chat.Entry.Detached is not { } saved || RestoreBounds.IsEmpty) return;
        (saved.Left, saved.Top, saved.Width, saved.Height) = (RestoreBounds.Left, RestoreBounds.Top, RestoreBounds.Width, RestoreBounds.Height);
        saved.Maximized = WindowState == WindowState.Maximized;
        _save();
    }
}
