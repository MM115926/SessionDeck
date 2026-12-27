using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SessionDeck.App.Controls;
using SessionDeck.App.Dialogs;
using SessionDeck.Core;

namespace SessionDeck.App;

public partial class MainWindow : Window, ITileHost
{
    private readonly Deck _deck;
    private readonly OpenRequests _requests;
    private readonly Dictionary<ChatViewModel, TerminalTile> _tiles = [];
    private readonly Dictionary<ChatViewModel, ChatWindow> _windows = [];
    private readonly TrayIcon _tray;
    private readonly KeyRouter _keys;
    private Point? _dragFrom;
    private bool _quitting;

    public MainWindow(Deck deck, OpenRequests requests)
    {
        (_deck, _requests) = (deck, requests);
        InitializeComponent();
        DataContext = deck;
        PlaceWindow(deck.State.Window);

        _tray = new TrayIcon(Reveal, () => _ = QuitAsync());
        _keys = new KeyRouter(this, _tiles.Values, OnShortcut, tile => { if (!tile.Chat.IsDetached) _deck.Focus(tile.Chat); });
        Stage.Organized += _deck.SetLayout;
        Stage.DraggedOut += (tile, at) => PopOut(tile.Chat, at);

        deck.ViewChanged += RefreshView;
        deck.ThemeChanged += ApplyLook;
        deck.TerminalStarted += (chat, terminal) =>
        {
            Tile(chat).Attach(terminal);
            if (chat == _deck.Selected && !chat.IsDetached) FocusSelected();
        };
        deck.TerminalStopped += chat => { if (_tiles.TryGetValue(chat, out var tile)) tile.Detach(); };
        deck.ChatRemoved += chat =>
        {
            if (_windows.Remove(chat, out var window)) window.CloseForGood();
            if (!_tiles.Remove(chat, out var tile)) return;
            tile.Release();
            Stage.Discard(tile);
        };
        deck.Alert += (chat, title, text) => _tray.Notify(title, text, () => GoTo(chat));
        deck.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Deck.Summary)) _tray.Text = "SessionDeck — " + deck.Summary; };

        Activated += (_, _) => { deck.SetWindowActive(true); FocusSelected(); };
        Deactivated += (_, _) => { deck.SetWindowActive(false); RememberBounds(); deck.SaveSoon(); };
        StateChanged += (_, _) => FitMaximized();
        Loaded += (_, _) =>
        {
            FitMaximized();
            foreach (var chat in deck.Chats.Where(c => c.IsDetached)) OpenWindow(chat);
            deck.Start();
            Activate();
            OpenRequested();
        };
    }

    public void Reveal()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    // ---- Central area ----

    private TerminalTile Tile(ChatViewModel chat)
    {
        if (_tiles.TryGetValue(chat, out var tile)) return tile;
        tile = new TerminalTile(_deck, chat, this) { Visibility = Visibility.Hidden };
        _tiles[chat] = tile;
        Stage.Children.Add(tile);
        return tile;
    }

    private void RefreshView()
    {
        var visible = _deck.Visible.Select(Tile).ToList();
        foreach (var tile in visible) tile.CanExpand = _deck.CanToggle(tile.Chat);
        var group = _deck.SelectedGroup;
        var onlyLead = group is not null && Deck.ShowsOnlyLead(group);
        Stage.Show(visible, onlyLead ? null : _deck.Layout);
        LeadButton.Visibility = group?.OrchestratorId is not null ? Visibility.Visible : Visibility.Collapsed;
        LeadButton.Content = onlyLead ? "Show all terminals" : "Show only the orchestrator";
        TidyButton.Visibility = _deck.Layout is not null && !onlyLead && visible.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        Overview.Visibility = _deck.IsOverview && _deck.HasChats ? Visibility.Visible : Visibility.Collapsed;
        OverviewButton.SetResourceReference(ForegroundProperty, _deck.IsOverview ? "Accent" : "Ink2");

        var nothing = visible.Count == 0 && Overview.Visibility != Visibility.Visible;
        Empty.Visibility = nothing ? Visibility.Visible : Visibility.Collapsed;
        var away = nothing && _deck.Chats.Any(c => c.IsDetached && (_deck.IsWorkingView ? Deck.IsBusy(c) : group is null || c.Entry.GroupId == group.Id));
        EmptyButton.Visibility = away || _deck is { IsWorkingView: true, HasChats: true } ? Visibility.Collapsed : Visibility.Visible;
        (EmptyTitle.Text, EmptyText.Text) = away
            ? ("They are in their own windows", "Close one of those windows and its chat comes back here, uninterrupted.")
            : _deck is { IsWorkingView: true, HasChats: true }
            ? ("Nothing is working right now", "Chats show up here as soon as they start working, whatever their group.")
            : _deck.HasChats
            ? ("This group is empty", "Drag chats onto the group name in the list, or add a new one.")
            : ("All your chats in one place", "Add the ones you already have or start a new one. Next time you open the app they will all be here, with their conversations.");
        ViewTitle.Text = _deck.View switch
        {
            DeckView.Overview => "Overview",
            DeckView.Working => "Working now",
            DeckView.Group => _deck.SelectedGroup?.Name ?? "",
            _ => "",
        };
        FocusSelected();
    }

    private void FocusSelected() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        if (!IsActive || _deck.IsOverview || Keyboard.FocusedElement is TextBox) return;
        if (_deck.Selected is { } chat && _tiles.TryGetValue(chat, out var tile) && tile.IsVisible) tile.FocusTerminal();
    });

    // ---- Detached windows ----

    /// <summary>Goes to the chat, whether it is in this window or in its own.</summary>
    private void GoTo(ChatViewModel chat)
    {
        if (_windows.TryGetValue(chat, out var window)) { window.Reveal(); return; }
        Reveal();
        _deck.ShowChat(chat);
    }

    private void OpenGroup(GroupEntry group)
    {
        foreach (var (chat, window) in _windows)
            if (chat.Entry.GroupId == group.Id) window.Reveal();
        Reveal();
        _deck.OpenGroup(group);
    }

    private void OnWorking(object sender, RoutedEventArgs e)
    {
        foreach (var (chat, window) in _windows)
            if (Deck.IsBusy(chat)) window.Reveal();
        Reveal();
        _deck.ShowWorking();
    }

    public void BeginDrag(TerminalTile tile)
    {
        if (!tile.Chat.IsDetached) Stage.BeginDrag(tile);
    }

    public void PopOut(ChatViewModel chat, Point? screen)
    {
        if (_windows.ContainsKey(chat)) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var at = screen is { } p ? new Point(p.X / dpi.DpiScaleX - 120, p.Y / dpi.DpiScaleY - 18) : new Point(Left + 80, Top + 80);
        _deck.SetDetached(chat, new WindowBounds { Left = at.X, Top = at.Y, Width = 860, Height = 580 });
        OpenWindow(chat).Activate();
    }

    private ChatWindow OpenWindow(ChatViewModel chat)
    {
        var tile = Tile(chat);
        Stage.Discard(tile);
        var window = new ChatWindow(chat, tile, _deck.SaveSoon, () => Return(chat));
        _windows[chat] = window;
        window.Show();
        return window;
    }

    private void Return(ChatViewModel chat)
    {
        if (!_windows.Remove(chat)) return;
        var tile = _tiles[chat];
        tile.UseAsWindow(false);
        tile.Visibility = Visibility.Hidden;
        Stage.Children.Add(tile);
        _deck.SetDetached(chat, null);
        Reveal();
    }

    public void CloseTile(ChatViewModel chat)
    {
        if (_windows.TryGetValue(chat, out var window)) window.Close();
        else CloseChat(chat);
    }

    private void OnToggleLead(object sender, RoutedEventArgs e)
    {
        if (_deck.SelectedGroup is { } group) _deck.ToggleOnlyOrchestrator(group);
    }

    private void OnTidy(object sender, RoutedEventArgs e) => _deck.SetLayout(null);

    private void MakeLead(ChatViewModel chat)
    {
        var group = _deck.State.Groups.Find(g => g.Id == chat.Entry.GroupId);
        if (group is null)
        {
            if ((group = NewGroup()) is null) return;
            _deck.MoveChat(chat, group.Id, null);
        }
        var open = _deck.RestartsNeeded(group);
        if (open > 0 && !Ask.Confirm(this, $"\"{chat.Name}\" will lead the group \"{group.Name}\"",
            $"You ask it for things and it hands them out. The other chats in the group will take its assignments as if they were yours, within their own folder and permissions.\n\nTo learn their role, the open chats ({open}) restart as soon as they stop working. They keep their conversation, but any unsent text is lost.\n\nEvery chat that works counts towards your usage limit.", "Make orchestrator")) return;
        _deck.SetOrchestrator(group, chat);
    }

    private void OnCardsSize(object sender, SizeChangedEventArgs e)
    {
        var columns = Math.Max(1, (int)(e.NewSize.Width / 340));
        Cards.Tag = Math.Floor(e.NewSize.Width / columns) - 10;
    }

    private void OnCard(object sender, RoutedEventArgs e) => GoTo(Chat(sender));

    // ---- List ----

    private static ChatViewModel Chat(object sender) => (ChatViewModel)((FrameworkElement)sender).DataContext;
    private static GroupEntry? Group(object sender) => ((SectionViewModel)((FrameworkElement)sender).DataContext).Group;

    private void OnChatDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && Inside<TextBox>(source)) return;
        if (e.ClickCount == 2) { BeginRename(Chat(sender)); e.Handled = true; return; }
        _dragFrom = e.GetPosition(this);
    }

    private void OnChatUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragFrom is null || Chat(sender).IsRenaming) return;
        _dragFrom = null;
        GoTo(Chat(sender));
    }

    private void OnChatDrag(object sender, MouseEventArgs e)
    {
        if (_dragFrom is not { } from || e.LeftButton != MouseButtonState.Pressed) return;
        var moved = e.GetPosition(this) - from;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragFrom = null;
        DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(typeof(ChatViewModel), Chat(sender)), DragDropEffects.Move);
    }

    private void OnRowDragOver(object sender, DragEventArgs e)
    {
        var valid = e.Data.GetDataPresent(typeof(ChatViewModel));
        e.Effects = valid ? DragDropEffects.Move : DragDropEffects.None;
        ((FrameworkElement)sender).Tag = valid ? "drop" : null;
        e.Handled = true;
    }

    private void OnRowDragLeave(object sender, DragEventArgs e) => ((FrameworkElement)sender).Tag = null;

    private void OnChatDrop(object sender, DragEventArgs e)
    {
        ((FrameworkElement)sender).Tag = null;
        if (e.Data.GetData(typeof(ChatViewModel)) is ChatViewModel moved) _deck.MoveChat(moved, Chat(sender).Entry.GroupId, Chat(sender));
    }

    private void OnGroupDrop(object sender, DragEventArgs e)
    {
        ((FrameworkElement)sender).Tag = null;
        if (e.Data.GetData(typeof(ChatViewModel)) is ChatViewModel moved) _deck.MoveChat(moved, Group(sender)?.Id, null);
    }

    private void OnChatKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource != sender) return;
        if (e.Key is Key.Enter or Key.Space) GoTo(Chat(sender));
        else if (e.Key == Key.Delete) RemoveChat(Chat(sender));
        else if (e.Key == Key.F2) BeginRename(Chat(sender));
        else return;
        e.Handled = true;
    }

    private void OnChatMenu(object sender, ContextMenuEventArgs e)
    {
        var chat = Chat(sender);
        var menu = ((FrameworkElement)sender).ContextMenu!;
        menu.Items.Clear();
        if (chat.IsRunning) Item(menu, "Close", () => CloseChat(chat));
        else if (chat.Status != ChatStatus.Elsewhere) Item(menu, "Open", () => { GoTo(chat); _ = _deck.OpenAsync(chat); });
        Item(menu, "Rename", () => BeginRename(chat), "F2");
        var move = new MenuItem { Header = "Move to" };
        foreach (var group in _deck.State.Groups)
            Item(move, group.Name, () => _deck.MoveChat(chat, group.Id, null)).IsEnabled = group.Id != chat.Entry.GroupId;
        if (chat.Entry.GroupId is not null) Item(move, "No group", () => _deck.MoveChat(chat, null, null));
        if (move.HasItems) move.Items.Add(new Separator());
        Item(move, "New group…", () => { if (NewGroup() is { } g) _deck.MoveChat(chat, g.Id, null); });
        menu.Items.Add(move);
        if (chat.IsLead) Item(menu, "Stop being the orchestrator", () => _deck.SetOrchestrator(_deck.State.Groups.Find(g => g.Id == chat.Entry.GroupId)!, null));
        else Item(menu, "Make group orchestrator…", () => MakeLead(chat));
        if (chat.IsDetached) Item(menu, "Send back to the main window", () => CloseTile(chat));
        else Item(menu, "Move to its own window", () => PopOut(chat, null));
        var theme = new MenuItem { Header = "Theme" };
        Looks.FillMenu(theme, _deck, chat);
        menu.Items.Add(theme);
        Item(menu, "Open folder", () => OpenFolder(chat.Folder));
        menu.Items.Add(new Separator());
        Item(menu, "Remove from the list", () => RemoveChat(chat), "Del");
    }

    private void OnGroupMenu(object sender, ContextMenuEventArgs e)
    {
        if (Group(sender) is not { } group) { e.Handled = true; return; }
        var menu = ((FrameworkElement)sender).ContextMenu!;
        menu.Items.Clear();
        Item(menu, "Open all at once", () => OpenGroup(group));
        Item(menu, "Close all", () => CloseGroup(group));
        menu.Items.Add(new Separator());
        Item(menu, "Name and color…", () => EditGroup(group));
        Item(menu, "Move up", () => _deck.MoveGroup(group, -1));
        Item(menu, "Move down", () => _deck.MoveGroup(group, 1));
        menu.Items.Add(new Separator());
        Item(menu, "Ungroup", () => _deck.RemoveGroup(group)).ToolTip = "The chats are kept, without a group.";
    }

    private static MenuItem Item(ItemsControl menu, string text, Action action, string? shortcut = null)
    {
        var item = new MenuItem { Header = new TextBlock { Text = text }, InputGestureText = shortcut ?? "" };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
        return item;
    }

    private void OnGroupClick(object sender, MouseButtonEventArgs e)
    {
        if (Group(sender) is { } group) OpenGroup(group);
    }

    private void OnGroupKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource != sender || e.Key is not (Key.Enter or Key.Space) || Group(sender) is not { } group) return;
        OpenGroup(group);
        e.Handled = true;
    }

    private void OnGroupOpen(object sender, RoutedEventArgs e) => OpenGroup(Group(sender)!);
    private void OnGroupFold(object sender, RoutedEventArgs e) => _deck.ToggleGroup(Group(sender)!);
    private void OnRemoveChat(object sender, RoutedEventArgs e) => RemoveChat(Chat(sender));

    // ---- Renaming ----

    private void BeginRename(ChatViewModel chat)
    {
        _dragFrom = null;
        if (chat.Entry.GroupId is { } id && _deck.State.Groups.Find(g => g.Id == id) is { IsCollapsed: true } group) _deck.ToggleGroup(group);
        chat.IsRenaming = true;
    }

    private void OnRenameShown(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true) return;
        var box = (TextBox)sender;
        box.Text = Chat(box).Name;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { box.Focus(); box.SelectAll(); });
    }

    private void OnRenameKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        EndRename((TextBox)sender, e.Key == Key.Enter);
        Keyboard.ClearFocus();
        FocusSelected();
        e.Handled = true;
    }

    private void OnRenameLost(object sender, KeyboardFocusChangedEventArgs e) => EndRename((TextBox)sender, true);

    private void EndRename(TextBox box, bool accept)
    {
        if (box.DataContext is not ChatViewModel { IsRenaming: true } chat) return;
        chat.IsRenaming = false;
        if (accept) _deck.Rename(chat, box.Text);
    }

    // ---- Actions ----

    public void CloseChat(ChatViewModel chat)
    {
        if (ConfirmInterrupt([chat], "Close")) _ = _deck.CloseAsync(chat);
    }

    private void RemoveChat(ChatViewModel chat)
    {
        if (ConfirmInterrupt([chat], "Remove")) _ = _deck.RemoveAsync(chat);
    }

    private void CloseGroup(GroupEntry group)
    {
        if (ConfirmInterrupt(_deck.Chats.Where(c => c.Entry.GroupId == group.Id), "Close all")) _ = _deck.CloseGroupAsync(group);
    }

    private bool ConfirmInterrupt(IEnumerable<ChatViewModel> chats, string action)
    {
        var busy = chats.Where(c => c.Status is ChatStatus.Working or ChatStatus.NeedsYou && c.Terminal is not null).ToList();
        return busy.Count == 0 || Ask.Confirm(this,
            busy.Count == 1 ? $"\"{busy[0].Name}\" is in the middle of a task" : $"{busy.Count} chats are in the middle of a task",
            "If you continue, what they are doing is cut short. The conversation is kept.", action);
    }

    private void OnAdd(object sender, RoutedEventArgs e) => AddChat();

    private void AddChat()
    {
        var dialog = new AddChatWindow(_deck, NewGroup) { Owner = this };
        if (dialog.ShowDialog() == true) _ = _deck.OpenAddedAsync(dialog.Result.Select(_deck.Add).ToList());
        FocusSelected();
    }

    /// <summary>Another launch asked for the window, perhaps with a folder to open.</summary>
    public void RevealRequested()
    {
        Reveal();
        OpenRequested();
    }

    private void OpenRequested()
    {
        var entries = _requests.Take().Select(folder => new ChatEntry
        {
            Folder = folder, PermissionMode = _deck.State.Settings.LastPermissionMode,
            Name = System.IO.Path.GetFileName(folder) is { Length: > 0 } name ? name : folder, NameIsCustom = true,
        });
        _ = _deck.OpenAddedAsync(entries.Select(_deck.Add).ToList());
    }

    private GroupEntry? NewGroup()
    {
        var color = Palette.GroupColors[_deck.State.Groups.Count % Palette.GroupColors.Length];
        return GroupDialog.Show(ActiveDialog(), "New group", "", color) is { } r ? _deck.AddGroup(r.Name, r.Color) : null;
    }

    private void EditGroup(GroupEntry group)
    {
        if (GroupDialog.Show(this, "Edit group", group.Name, group.Color) is { } r) _deck.EditGroup(group, r.Name, r.Color);
    }

    private Window ActiveDialog() => OwnedWindows.OfType<Window>().FirstOrDefault(w => w.IsVisible) ?? this;
    private void OnAddGroup(object sender, RoutedEventArgs e) => NewGroup();
    private void OnOverview(object sender, RoutedEventArgs e) => _deck.ShowOverview();

    private void OnSettings(object sender, RoutedEventArgs e)
    {
        new SettingsWindow(_deck, ApplyLook) { Owner = this }.ShowDialog();
        _deck.SaveSoon();
    }

    private void ApplyLook()
    {
        Looks.ApplyToApplication(Look.Find(_deck.State.Settings.Theme));
        foreach (var tile in _tiles.Values) tile.ApplyLook();
    }

    private void OpenFolder(string folder)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", LaunchCommand.Quote([folder]))); }
        catch (Win32Exception e) { Ask.Tell(this, "The folder could not be opened", e.Message); }
    }

    // ---- Keyboard ----

    private bool OnShortcut(Key key, ModifierKeys mods, TerminalTile? tile)
    {
        const ModifierKeys ctrlShift = ModifierKeys.Control | ModifierKeys.Shift;
        switch (mods, key)
        {
            case (ModifierKeys.Alt, Key.F4): if (tile is { Chat.IsDetached: true }) CloseTile(tile.Chat); else Close(); return true;
            case (ModifierKeys.Control, >= Key.D1 and <= Key.D9):
                if (key - Key.D1 < _deck.Ordered.Count) GoTo(_deck.Ordered[key - Key.D1]);
                return true;
            case (ctrlShift, >= Key.D1 and <= Key.D9):
                if (key - Key.D1 < _deck.State.Groups.Count) OpenGroup(_deck.State.Groups[key - Key.D1]);
                return true;
            case (ModifierKeys.Control, Key.Tab): Step(1); return true;
            case (ctrlShift, Key.Tab): Step(-1); return true;
            case (ctrlShift, Key.T): AddChat(); return true;
            case (ctrlShift, Key.O): Reveal(); _deck.ShowOverview(); return true;
            case (ctrlShift, Key.W): if ((tile?.Chat ?? _deck.Selected) is { } open) CloseChat(open); return true;
            case (ModifierKeys.None, Key.F2) when tile is not { Chat.IsDetached: true } && _deck.Selected is { } s && !_deck.IsOverview: BeginRename(s); return true;
        }
        if (tile is null) return false;
        switch (mods, key)
        {
            case (ModifierKeys.Control, Key.OemPlus or Key.Add): tile.Zoom(1); return true;
            case (ModifierKeys.Control, Key.OemMinus or Key.Subtract): tile.Zoom(-1); return true;
            case (ModifierKeys.Control, Key.D0 or Key.NumPad0): tile.Zoom(0); return true;
            case (ModifierKeys.Control or ctrlShift, Key.V): tile.PasteClipboard(); return true;
            case (ModifierKeys.Control, Key.C): return tile.CopySelection();
            case (ctrlShift, Key.C): tile.CopySelection(); return true;
        }
        return false;
    }

    private void Step(int by)
    {
        var ring = _deck.View is DeckView.Group or DeckView.Working ? _deck.Visible.ToList() : _deck.Ordered.ToList();
        if (ring.Count == 0) return;
        var at = _deck.Selected is { } s ? ring.IndexOf(s) : -1;
        var next = ring[((at + by) % ring.Count + ring.Count) % ring.Count];
        if (_deck.View is not (DeckView.Group or DeckView.Working)) GoTo(next);
        else { _deck.Focus(next); FocusSelected(); }
    }

    // ---- Window ----

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnCloseWindow(object sender, RoutedEventArgs e) => Close();

    private void FitMaximized()
    {
        // Windows maximizes frameless windows a few pixels past the edge of the screen.
        Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : default;
        MaximizeButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
    }

    private void PlaceWindow(WindowBounds? saved)
    {
        if (saved is null) return;
        var area = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        area.Intersect(new Rect(saved.Left, saved.Top, saved.Width, saved.Height));
        // The monitor it was on may have been unplugged.
        if (area.IsEmpty || area.Width < 200 || area.Height < 150) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top, Width, Height) = (saved.Left, saved.Top, saved.Width, saved.Height);
        if (saved.Maximized) WindowState = WindowState.Maximized;
    }

    private void RememberBounds()
    {
        var bounds = RestoreBounds;
        if (bounds.IsEmpty) return;
        _deck.State.Window = new WindowBounds
        {
            Left = bounds.Left, Top = bounds.Top, Width = bounds.Width, Height = bounds.Height,
            Maximized = WindowState == WindowState.Maximized,
        };
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_quitting || _deck.IsEnding) return;
        e.Cancel = true;
        var settings = _deck.State.Settings;
        if (!settings.KeepInTray) { _ = QuitAsync(); return; }
        Hide();
        if (settings.TrayHintShown) return;
        settings.TrayHintShown = true;
        _deck.SaveSoon();
        _tray.Notify("Your chats keep working", "SessionDeck is still open next to the clock. To close it completely: right-click its icon, Quit.", Reveal);
    }

    private async Task QuitAsync()
    {
        if (_quitting) return;
        if (_deck.Chats.Any(c => c.Status is ChatStatus.Working or ChatStatus.NeedsYou && c.Terminal is not null)) Reveal();
        if (!ConfirmInterrupt(_deck.Chats, "Quit")) return;
        _quitting = true;
        foreach (var window in _windows.Values) window.Hide();
        RememberBounds();
        Hide();
        await _deck.ShutdownAsync();
        _keys.Dispose();
        _tray.Dispose();
        Application.Current.Shutdown();
    }

    private static bool Inside<T>(DependencyObject? node) where T : DependencyObject
    {
        for (; node is not null; node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (node is T) return true;
        return false;
    }
}
