using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Terminal.Wpf;
using SessionDeck.App.Native;
using SessionDeck.Core;

namespace SessionDeck.App.Controls;

public interface ITileHost
{
    void CloseTile(ChatViewModel chat);
    void BeginDrag(TerminalTile tile);
    void PopOut(ChatViewModel chat, Point? screen);
}

/// <summary>A chat on screen: its title bar and its terminal, or an explanation when it is not open.</summary>
public partial class TerminalTile : Border
{
    private const string Font = "Cascadia Mono";

    private readonly Deck _deck;
    private readonly ITileHost _host;
    private ChatTerminal? _terminal;
    private TerminalControl? _control;
    private bool _connected, _focusWhenReady;
    private Look? _painted;

    public ChatViewModel Chat { get; }

    public TerminalTile(Deck deck, ChatViewModel chat, ITileHost host)
    {
        _host = host;
        _deck = deck;
        Chat = chat;
        DataContext = chat;
        InitializeComponent();
        chat.PropertyChanged += OnChatChanged;
        ShowPlaceholder();
        ApplyLook();
    }

    /// <summary>Native window that draws the terminal and receives the keyboard.</summary>
    public IntPtr TerminalHandle => _control is null ? IntPtr.Zero : Host(_control)?.Handle ?? IntPtr.Zero;

    public bool CanExpand { set => ExpandButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }

    internal void Attach(ChatTerminal terminal)
    {
        Detach();
        _terminal = terminal;
        _control = new TerminalControl { AutoResize = true, Focusable = true };
        _control.Loaded += (_, _) => Connect();
        _control.IsVisibleChanged += (_, _) => Connect();
        Body.Children.Add(_control);
        Placeholder.Visibility = Visibility.Collapsed;
    }

    public void Detach()
    {
        _terminal?.Detach();
        if (_control is { } control)
        {
            if (_connected) control.Connection = null;
            Body.Children.Remove(control);
            Host(control)?.Dispose();
        }
        _control = null;
        _terminal = null;
        _connected = false;
        ShowPlaceholder();
    }

    public void Release()
    {
        Chat.PropertyChanged -= OnChatChanged;
        Detach();
    }

    private void Connect()
    {
        // Output sent before the native window exists is lost.
        if (_connected || _terminal is null || _control is null || TerminalHandle == IntPtr.Zero) return;
        _connected = true;
        ApplyLook();
        _control.Connection = _terminal;
        _terminal.Resize((uint)_control.Rows, (uint)_control.Columns);
        if (_focusWhenReady) FocusTerminal();
    }

    /// <summary>Applies the colors and the text size, this terminal's own or the default ones.</summary>
    public void ApplyLook()
    {
        var look = Look.Find(Chat.Entry.Theme ?? _deck.State.Settings.Theme);
        Looks.ApplyTo(this, Chat.Entry.Theme is null ? null : look);
        StatusLabel.Foreground = Palette.For(Chat.Status, look.IsDark);
        _control?.SetTheme(Looks.ToTerminal(look), Font, FontSize, Looks.ToColor(look.Back));
        if (_painted == look) return;
        _painted = look;
        if (!_connected || _control is not { } control) return;
        _terminal?.Display(Looks.ToSequence(look));
        Repaint(control, new SolidColorBrush(Looks.ToColor(look.Back)));
    }

    private short FontSize => Chat.Entry.FontSize ?? _deck.State.Settings.FontSize;

    /// <summary>Grows or shrinks the text of this terminal only. 0 goes back to the default size.</summary>
    public void Zoom(int by)
    {
        var size = (short)Math.Clamp(FontSize + by, DeckSettings.MinFontSize, DeckSettings.MaxFontSize);
        Chat.Entry.FontSize = by == 0 || size == _deck.State.Settings.FontSize ? null : size;
        ApplyLook();
        _deck.SaveSoon();
    }

    private void OnZoom(object sender, RoutedEventArgs e)
    {
        Zoom(int.Parse((string)((Button)sender).Tag));
        FocusTerminal();
    }

    private void OnTheme(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (Button)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), FontSize = 13 };
        Looks.FillMenu(menu, _deck, Chat);
        menu.IsOpen = true;
    }

    public void FocusTerminal()
    {
        _focusWhenReady = !_connected;
        if (!_connected || _control is null) return;
        _control.Focus();
        SetFocus(TerminalHandle);
    }

    /// <summary>Copies the selection. Returns false if nothing was selected.</summary>
    public bool CopySelection()
    {
        var text = _control?.GetSelectedText();
        if (string.IsNullOrEmpty(text)) return false;
        try { Clipboard.SetDataObject(text, true); }
        catch (COMException e) { Log.Write(e); }
        return true;
    }

    public void PasteClipboard()
    {
        if (_terminal is null) return;
        try
        {
            if (Clipboard.ContainsText()) _terminal.Paste(Clipboard.GetText());
            else if (Clipboard.ContainsFileDropList()) PasteFiles(Clipboard.GetFileDropList().Cast<string>());
            // Alt+V is the shortcut Claude uses on Windows to take an image from the clipboard.
            else if (Clipboard.ContainsImage()) _terminal.WriteInput("\x1bv");
        }
        catch (COMException e) { Log.Write(e); }
    }

    public void Type(char character) => _terminal?.WriteInput(character.ToString());

    private void PasteFiles(IEnumerable<string> files) =>
        _terminal?.Paste(string.Join(' ', files.Select(f => f.Contains(' ') ? $"\"{f}\"" : f)) + " ");

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effects = DragDropEffects.Copy;
        else e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        PasteFiles(files);
        if (!Chat.IsDetached) _deck.Focus(Chat);
        FocusTerminal();
    }

    private Point? _pressed;

    private void OnHeaderDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { _pressed = null; OnExpand(sender, e); return; }
        _pressed = e.GetPosition(this);
        _deck.Focus(Chat);
        // Without the capture, a quick drag enters the native terminal window and WPF stops seeing the mouse.
        Header.CaptureMouse();
    }

    private void OnHeaderMove(object sender, MouseEventArgs e)
    {
        if (_pressed is not { } from) return;
        if (e.LeftButton != MouseButtonState.Pressed) { EndPress(); return; }
        var moved = e.GetPosition(this) - from;
        if (moved.Length < 8) return;
        EndPress();
        _host.BeginDrag(this);
    }

    private void OnHeaderUp(object sender, MouseButtonEventArgs e)
    {
        if (_pressed is null) return;
        EndPress();
        FocusTerminal();
    }

    private void EndPress()
    {
        _pressed = null;
        Header.ReleaseMouseCapture();
    }

    /// <summary>In its own window, the chat bar acts as the title bar.</summary>
    public void UseAsWindow(bool alone)
    {
        MaximizeButton.Visibility = MinimizeButton.Visibility = alone ? Visibility.Visible : Visibility.Collapsed;
        PopOutButton.Visibility = alone ? Visibility.Collapsed : Visibility.Visible;
        if (alone) CanExpand = false;
        CloseButton.ToolTip = alone ? "Send back to the main window. The chat stays open." : "Close the chat (Ctrl+Shift+W). The conversation is kept.";
        System.Windows.Automation.AutomationProperties.SetName(CloseButton, alone ? "Send back to the main window" : "Close chat");
    }

    private void OnPopOut(object sender, RoutedEventArgs e) => _host.PopOut(Chat, null);
    private void OnMinimize(object sender, RoutedEventArgs e) => Window.GetWindow(this)!.WindowState = WindowState.Minimized;

    private void OnMaximize(object sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this)!;
        window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnExpand(object sender, RoutedEventArgs e)
    {
        if (_deck.View == DeckView.Chat && _deck.SelectedGroup is null && Chat.Entry.GroupId is { } id)
        {
            if (_deck.State.Groups.Find(g => g.Id == id) is { } group) _deck.OpenGroup(group);
        }
        else _deck.ShowChat(Chat);
    }

    private void OnClose(object sender, RoutedEventArgs e) => _host.CloseTile(Chat);
    private void OnOpen(object sender, RoutedEventArgs e) => _ = _deck.OpenAsync(Chat);

    private void OnChatChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChatViewModel.StatusBrush))
            StatusLabel.Foreground = Palette.For(Chat.Status, Look.Find(Chat.Entry.Theme ?? _deck.State.Settings.Theme).IsDark);
        if (e.PropertyName is nameof(ChatViewModel.Status) or nameof(ChatViewModel.Detail)) ShowPlaceholder();
    }

    private void ShowPlaceholder()
    {
        if (_control is not null) return;
        (PlaceholderTitle.Text, PlaceholderText.Text) = Chat.Status switch
        {
            ChatStatus.Starting => ("Opening…", "Restoring the conversation."),
            ChatStatus.Elsewhere => ("This chat is open in another terminal", "Close that terminal and it will show up here by itself, with the whole conversation."),
            ChatStatus.Failed => ("Could not open", Chat.Detail ?? ""),
            _ => ("Chat closed", "The conversation is saved. Open it to pick up where you left off."),
        };
        PlaceholderButton.Content = Chat.Status == ChatStatus.Failed ? "Try again" : "Open chat";
        PlaceholderButton.Visibility = Chat.Status is ChatStatus.Closed or ChatStatus.Failed ? Visibility.Visible : Visibility.Collapsed;
        Placeholder.Visibility = Visibility.Visible;
    }

    /// <summary>SetTheme leaves the scroll bar column of an open terminal in the previous color.</summary>
    private static void Repaint(DependencyObject parent, Brush back)
    {
        if (parent is Panel panel) panel.Background = back;
        else if (parent is System.Windows.Controls.Primitives.ScrollBar bar) { bar.Background = back; return; }
        else if (parent is UserControl control) control.Background = back;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) Repaint(VisualTreeHelper.GetChild(parent, i), back);
    }

    private static HwndHost? Host(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as HwndHost ?? Host(child)) is { } found) return found;
        }
        return null;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr window);
}
