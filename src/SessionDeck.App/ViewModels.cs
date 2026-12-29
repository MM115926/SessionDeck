using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using SessionDeck.App.Native;
using SessionDeck.Core;

namespace SessionDeck.App;

public sealed class ChatViewModel(ChatEntry entry) : Observable
{
    private ChatStatus _status = ChatStatus.Closed;
    private string? _detail;
    private string? _reply;
    private DateTime? _activity;
    private int _number;
    private bool _isActive, _isRenaming, _isLead;

    public ChatEntry Entry { get; } = entry;
    internal ChatTerminal? Terminal { get; set; }
    internal StatusTracker Tracker { get; } = new();
    internal string? LastClaudeName { get; set; }
    internal DateTime PreviewStamp { get; set; }
    internal string? RoleKey { get; set; }
    /// <summary>Its detached window has the focus.</summary>
    internal bool IsWindowActive { get; set; }
    public bool IsDetached => Entry.Detached is not null;
    internal void RefreshDetached() => Raise(nameof(IsDetached));

    public string Name
    {
        get => Entry.Name;
        set
        {
            if (Entry.Name == value) return;
            Entry.Name = value;
            Raise(nameof(Name));
        }
    }

    public string Folder => Entry.Folder;
    public string FolderName => Path.GetFileName(Entry.Folder.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : Entry.Folder;

    public ChatStatus Status
    {
        get => _status;
        set { if (Set(ref _status, value)) Raise(nameof(StatusText), nameof(IsRunning), nameof(StatusBrush)); }
    }

    internal void RefreshBrush() => Raise(nameof(StatusBrush));

    /// <summary>Detail about the status: what Claude asks for, or why it could not be opened.</summary>
    public string? Detail
    {
        get => _detail;
        set { if (Set(ref _detail, value)) Raise(nameof(StatusText)); }
    }

    public string StatusText => Status switch
    {
        ChatStatus.Starting => "Opening…",
        ChatStatus.Working => "Working",
        ChatStatus.NeedsYou => Detail ?? "Needs you",
        ChatStatus.Finished => "Finished",
        ChatStatus.Idle => "Idle",
        ChatStatus.Elsewhere => "In another terminal",
        ChatStatus.Failed => "Could not open",
        _ => "Closed",
    };

    public Brush StatusBrush => Palette.For(Status);
    public bool IsRunning => Status is not (ChatStatus.Closed or ChatStatus.Failed or ChatStatus.Elsewhere);

    public string? Reply { get => _reply; set => Set(ref _reply, value); }
    public DateTime? Activity { get => _activity; set { if (Set(ref _activity, value)) Raise(nameof(ActivityText)); } }

    public string ActivityText => (DateTime.Now - Activity) switch
    {
        null => "",
        { TotalMinutes: < 1 } => "now",
        { TotalHours: < 1 } t => $"{(int)t.TotalMinutes} min ago",
        { TotalDays: < 1 } t => $"{(int)t.TotalHours} h ago",
        { } t => $"{(int)t.TotalDays} d ago",
    };

    public int Number { get => _number; set { if (Set(ref _number, value)) Raise(nameof(NumberText)); } }
    public string NumberText => Number is >= 1 and <= 9 ? Number.ToString() : "";
    public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }
    public bool IsLead { get => _isLead; set => Set(ref _isLead, value); }
    public bool IsRenaming { get => _isRenaming; set => Set(ref _isRenaming, value); }
    internal void RefreshClock() => Raise(nameof(ActivityText));
}

public sealed class SectionViewModel(GroupEntry? group) : Observable
{
    private bool _isActive, _isHeaderVisible = true;

    public GroupEntry? Group { get; } = group;
    public ObservableCollection<ChatViewModel> Chats { get; } = [];
    public bool IsGroup => Group is not null;
    public string Name => Group?.Name ?? "No group";
    public Brush Brush => Group is null ? Palette.Muted : Palette.Parse(Group.Color);
    public bool IsExpanded => Group?.IsCollapsed != true;
    public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }
    public bool IsHeaderVisible { get => _isHeaderVisible; set => Set(ref _isHeaderVisible, value); }
    public string CountText => $"{Chats.Count(c => c.IsRunning)}/{Chats.Count}";
    public bool HasAttention => Chats.Any(c => c.Status == ChatStatus.NeedsYou);

    internal void RefreshAll() => Raise(nameof(Name), nameof(Brush), nameof(IsExpanded), nameof(CountText), nameof(HasAttention));
}

/// <summary>One of the plan limits, as shown at the bottom of the list.</summary>
public sealed class UsageViewModel(string label, string title) : Observable
{
    private static readonly TimeSpan Old = TimeSpan.FromMinutes(15);

    private UsageLimit? _limit;
    private DateTimeOffset _updated;

    public string Label { get; } = label;
    public string Title { get; } = title;
    public double Percent => Math.Clamp(_limit?.Percent ?? 0, 0, 100);
    public string PercentText => _limit is null ? "–" : $"{Math.Round(_limit.Percent)}%";
    public string ResetText => _limit is null ? "" : Left(_limit.Resets - DateTimeOffset.Now);
    public bool IsOld => DateTimeOffset.Now - _updated > Old;
    public Brush Brush => Percent switch
    {
        > 85 => Palette.For(ChatStatus.Failed),
        > 60 => Palette.For(ChatStatus.NeedsYou),
        _ => Palette.For(ChatStatus.Working),
    };

    public string Hint => (_limit is null
        ? $"{Title}: it has restarted, or there is no figure yet"
        : $"{Title}: {PercentText} used\nRestarts {When(_limit.Resets)}") + $"\nUpdated {When(_updated)}";

    internal void Update(UsageLimit? limit, DateTimeOffset updated)
    {
        (_limit, _updated) = (limit, updated);
        Refresh();
    }

    internal void Refresh() => Raise(nameof(Percent), nameof(PercentText), nameof(ResetText), nameof(IsOld), nameof(Brush), nameof(Hint));

    private static string When(DateTimeOffset time) => time.LocalDateTime.ToString(
        time.LocalDateTime.Date == DateTime.Today ? "HH:mm" : "ddd d MMM, HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    private static string Left(TimeSpan t) => t switch
    {
        { TotalDays: >= 1 } => $"{(int)t.TotalDays}d {t.Hours}h",
        { TotalHours: >= 1 } => $"{(int)t.TotalHours}h {t.Minutes}m",
        _ => $"{Math.Max(1, (int)t.TotalMinutes)}m",
    };
}

public static class Palette
{
    public static readonly string[] GroupColors = ["#6E9BFF", "#4CC38A", "#F5B83D", "#F2788F", "#A78BFA", "#4CC9D9", "#F28C52", "#9AA3B2"];
    public static readonly Brush Muted = Parse("#7A8090");
    private static readonly Brush Working = Parse("#6E9BFF"), Needs = Parse("#F5B83D"), Done = Parse("#4CC38A"),
        Other = Parse("#A78BFA"), Error = Parse("#F2656A"), Off = Parse("#454A57");
    private static readonly Brush WorkingInk = Parse("#2F62D9"), NeedsInk = Parse("#8A5A00"), DoneInk = Parse("#1C7A45"),
        OtherInk = Parse("#7A3FC0"), ErrorInk = Parse("#B3261E"), MutedInk = Parse("#666D7B");

    /// <summary>Whether the application theme is dark.</summary>
    internal static bool IsDark { get; set; } = true;

    public static Brush For(ChatStatus status) => For(status, IsDark);

    public static Brush For(ChatStatus status, bool dark) => status switch
    {
        ChatStatus.Working or ChatStatus.Starting => dark ? Working : WorkingInk,
        ChatStatus.NeedsYou => dark ? Needs : NeedsInk,
        ChatStatus.Finished => dark ? Done : DoneInk,
        ChatStatus.Elsewhere => dark ? Other : OtherInk,
        ChatStatus.Failed => dark ? Error : ErrorInk,
        ChatStatus.Idle => dark ? Muted : MutedInk,
        _ => dark ? Off : MutedInk,
    };

    public static Brush Parse(string color)
    {
        Color c;
        try { c = (Color)ColorConverter.ConvertFromString(color); }
        catch (FormatException) { c = Colors.SlateGray; }
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }
}
