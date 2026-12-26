using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using SessionDeck.Core;

namespace SessionDeck.App.Dialogs;

public partial class AddChatWindow : Window
{
    private sealed record Row(PastChat Chat, bool IsOpenNow, string When, Brush WhenBrush);
    private sealed record Mode(string? Value, string Text);
    private sealed record Folder(string Name, string Path);

    private static readonly Mode[] Modes =
    [
        new(null, "The usual ones (your Claude settings)"),
        new("manual", "Ask before every action"),
        new("acceptEdits", "Edit files without asking"),
        new("plan", "Plan only, touch nothing"),
        new("auto", "Automatic"),
        new("bypassPermissions", "Never ask (dangerous)"),
    ];

    private readonly Deck _deck;
    private readonly Func<GroupEntry?> _newGroup;
    private readonly HashSet<string> _picked = [];
    private List<Row> _rows = [];
    private bool _filling;

    public IReadOnlyList<ChatEntry> Result { get; private set; } = [];

    public AddChatWindow(Deck deck, Func<GroupEntry?> newGroup)
    {
        _deck = deck;
        _newGroup = newGroup;
        InitializeComponent();
        ModeBox.ItemsSource = Modes;
        ModeBox.SelectedItem = Modes.FirstOrDefault(m => m.Value == deck.State.Settings.LastPermissionMode) ?? Modes[0];
        FillGroups(deck.SelectedGroup?.Id);
        ListNote.Text = "Looking for conversations…";
        Loaded += async (_, _) => await LoadAsync();
        Refresh();
    }

    private async Task LoadAsync()
    {
        var paths = _deck.Paths;
        var known = _deck.State.Chats.Select(c => c.SessionId).ToHashSet();
        var (history, live) = await Task.Run(() => (Transcript.ReadHistory(paths), LiveSessions.Read(paths.Sessions)));
        var open = live.ToDictionary(s => s.SessionId, StringComparer.OrdinalIgnoreCase);
        _rows = history.Where(p => !known.Contains(p.SessionId))
            .Select(p => open.TryGetValue(p.SessionId, out var s)
                ? new Row(p with { Title = s.Name ?? p.Title, Folder = s.Folder }, true, "open now", Palette.For(ChatStatus.Finished))
                : new Row(p, false, When(p.Modified), Palette.Muted))
            .OrderByDescending(r => r.IsOpenNow)
            .ToList();
        Recent.ItemsSource = history.Select(p => p.Folder).Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).Take(8)
            .Select(f => new Folder(Path.GetFileName(f.TrimEnd('\\')) is { Length: > 0 } n ? n : f, f)).ToList();
        Filter();
    }

    private static string When(DateTime time) => (DateTime.Today - time.Date).Days switch
    {
        <= 0 => "today " + time.ToString("H:mm"),
        1 => "yesterday",
        < 7 and var d => $"{d} days ago",
        _ => time.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture),
    };

    private void Filter()
    {
        var words = Search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _filling = true;
        Past.ItemsSource = _rows.Where(r => words.All(w =>
            System.Globalization.CultureInfo.CurrentCulture.CompareInfo.IndexOf(r.Chat.Title + " " + r.Chat.Folder, w,
                System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0)).ToList();
        foreach (Row row in Past.Items) if (_picked.Contains(row.Chat.SessionId)) Past.SelectedItems.Add(row);
        _filling = false;
        ListNote.Text = _rows.Count == 0 ? "There are no more saved conversations on this computer."
            : _rows.Any(r => r.IsOpenNow) ? "Select the ones you want. Those open now will move here when you close their terminal."
            : "Select the ones you want to bring back.";
        Refresh();
    }

    private void FillGroups(string? selected)
    {
        _filling = true;
        GroupBox.Items.Clear();
        GroupBox.Items.Add(new ComboBoxItem { Content = "No group" });
        foreach (var group in _deck.State.Groups) GroupBox.Items.Add(new ComboBoxItem { Content = group.Name, Tag = group.Id });
        GroupBox.Items.Add(new ComboBoxItem { Content = "New group…", Tag = "+" });
        GroupBox.SelectedItem = GroupBox.Items.Cast<ComboBoxItem>().First(i => (string?)i.Tag == selected);
        _filling = false;
    }

    private void OnGroupChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || (GroupBox.SelectedItem as ComboBoxItem)?.Tag as string != "+") return;
        Dispatcher.BeginInvoke(() => FillGroups(_newGroup()?.Id));
    }

    private void OnTab(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource == Tabs) Refresh();
    }

    private void OnSearch(object sender, TextChangedEventArgs e) => Filter();
    private void OnFolder(object sender, TextChangedEventArgs e) => Refresh();
    private void OnRecent(object sender, RoutedEventArgs e) => FolderBox.Text = (string)((Button)sender).Tag;

    private void OnPicked(object sender, SelectionChangedEventArgs e)
    {
        if (_filling) return;
        foreach (Row row in e.AddedItems) _picked.Add(row.Chat.SessionId);
        foreach (Row row in e.RemovedItems) _picked.Remove(row.Chat.SessionId);
        Refresh();
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Chat folder", InitialDirectory = Directory.Exists(FolderBox.Text) ? FolderBox.Text : "" };
        if (dialog.ShowDialog(this) == true) FolderBox.Text = dialog.FolderName;
    }

    private bool IsNew => Tabs.SelectedIndex == 1;

    private void Refresh()
    {
        if (Accept is null || FolderBox is null) return;
        Accept.IsEnabled = IsNew ? Path.IsPathFullyQualified(FolderBox.Text.Trim()) && Directory.Exists(FolderBox.Text.Trim()) : _picked.Count > 0;
        Accept.Content = IsNew ? "Start" : _picked.Count > 1 ? $"Add {_picked.Count}" : "Add";
    }

    private void OnAccept(object sender, RoutedEventArgs e)
    {
        var group = (GroupBox.SelectedItem as ComboBoxItem)?.Tag as string;
        if (IsNew)
        {
            var folder = Path.GetFullPath(FolderBox.Text.Trim());
            var name = NameBox.Text.Trim();
            var mode = ((Mode)ModeBox.SelectedItem).Value;
            _deck.State.Settings.LastPermissionMode = mode;
            Result =
            [
                new ChatEntry
                {
                    Folder = folder, GroupId = group, PermissionMode = mode, NameIsCustom = name.Length > 0,
                    Name = name.Length > 0 ? name : "New chat",
                },
            ];
        }
        else
        {
            Result = _rows.Where(r => _picked.Contains(r.Chat.SessionId)).Select(r => new ChatEntry
            {
                SessionId = r.Chat.SessionId, Name = r.Chat.Title, Folder = r.Chat.Folder, GroupId = group,
                PermissionMode = r.Chat.PermissionMode is { } m && LaunchCommand.PermissionModes.Contains(m) ? m : null,
            }).ToList();
        }
        DialogResult = true;
    }
}
