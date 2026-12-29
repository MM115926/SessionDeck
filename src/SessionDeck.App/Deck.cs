using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Threading;
using SessionDeck.App.Native;
using SessionDeck.Core;

namespace SessionDeck.App;

public enum DeckView { Chat, Group, Working, Overview }

/// <summary>Application state: which chats exist, which are open, what they are doing and what is being viewed.</summary>
public sealed class Deck : Observable
{
    private static readonly TimeSpan ExitGrace = TimeSpan.FromSeconds(30);

    private readonly DeckStore _store;
    private readonly ClaudePaths _paths;
    private readonly PlanUsageReader _usage;
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly HashSet<ChatViewModel> _waitingTurn = [];
    // Chats that were working since the view was opened: one that finishes stays, so that its answer can be read.
    private readonly HashSet<ChatViewModel> _working = [];
    private LayoutNode? _workingLayout;
    private bool _fromWorking;
    private DeckView _view = DeckView.Chat;
    private ChatViewModel? _selected;
    private GroupEntry? _group;
    private bool _polling, _windowActive, _ending;
    private bool _hasUsage;
    private int _tick;
    private string _summary = "";

    public Deck(DeckStore store, ClaudePaths paths)
    {
        _store = store;
        _paths = paths;
        _usage = new PlanUsageReader(paths);
        State = store.Load();
        Chats = State.Chats.Select(c => new ChatViewModel(c)).ToList();
        Rebuild();
        _group = State.Groups.Find(g => g.Id == State.SelectedGroupId);
        _selected = Chats.Find(c => c.Entry.Id == State.SelectedChatId) ?? Chats.FirstOrDefault();
        _view = _group is null ? DeckView.Chat : DeckView.Group;
        _poll.Tick += async (_, _) => await PollAsync();
        _save.Tick += (_, _) => SaveNow();
    }

    public DeckState State { get; }
    public List<ChatViewModel> Chats { get; }
    public ObservableCollection<SectionViewModel> Sections { get; } = [];
    public ObservableCollection<ChatViewModel> Ordered { get; } = [];
    public ClaudePaths Paths => _paths;
    public bool IsEnding => _ending;
    public bool HasChats => State.Chats.Count > 0;
    public string Summary { get => _summary; private set => Set(ref _summary, value); }
    public UsageViewModel FiveHours { get; } = new("5h", "5-hour limit");
    public UsageViewModel SevenDays { get; } = new("7d", "7-day limit");
    public bool HasUsage { get => _hasUsage; private set => Set(ref _hasUsage, value); }
    public DeckView View => _view;
    public bool IsOverview => _view == DeckView.Overview;
    public bool IsWorkingView => _view == DeckView.Working;
    public int WorkingCount => Chats.Count(IsBusy);
    public ChatViewModel? Selected => _selected;
    public GroupEntry? SelectedGroup => _view == DeckView.Group ? _group : null;
    /// <summary>Arrangement made by hand of the terminals in view.</summary>
    public LayoutNode? Layout => IsWorkingView ? _workingLayout : SelectedGroup?.Layout;

    public event Action? ThemeChanged;
    /// <summary>What the central area has to show has changed.</summary>
    public event Action? ViewChanged;
    internal event Action<ChatViewModel, ChatTerminal>? TerminalStarted;
    public event Action<ChatViewModel>? TerminalStopped;
    public event Action<ChatViewModel>? ChatRemoved;
    public event Action<ChatViewModel, string, string>? Alert;

    public IEnumerable<ChatViewModel> Visible => _view switch
    {
        DeckView.Group when _group is not null => Ordered.Where(c => c.Entry.GroupId == _group.Id && !c.IsDetached
            && (!ShowsOnlyLead(_group) || c.Entry.Id == _group.OrchestratorId)),
        DeckView.Working => Ordered.Where(c => _working.Contains(c) && !c.IsDetached),
        DeckView.Chat when _selected is { IsDetached: false } => [_selected],
        _ => [],
    };

    public static bool IsBusy(ChatViewModel chat) => chat is { Status: ChatStatus.Working or ChatStatus.NeedsYou, Terminal: not null };
    public static bool ShowsOnlyLead(GroupEntry group) => group is { OnlyOrchestrator: true, OrchestratorId: not null };

    public void Start()
    {
        Notify();
        var visible = Visible.ToHashSet();
        _ = OpenManyAsync(Ordered.Where(c => c.Entry.IsOpen).OrderByDescending(c => c == _selected).ThenByDescending(visible.Contains));
        foreach (var chat in Chats) _ = RefreshPreviewAsync(chat);
        _poll.Start();
    }

    // ---- What is being viewed ----

    public void ShowChat(ChatViewModel chat)
    {
        _fromWorking = false;
        _selected = chat;
        _view = DeckView.Chat;
        Notify();
    }

    public void ShowOverview()
    {
        if (IsOverview) _view = _fromWorking ? DeckView.Working : _group is null ? DeckView.Chat : DeckView.Group;
        else (_fromWorking, _view) = (IsWorkingView, DeckView.Overview);
        Notify();
    }

    /// <summary>Shows side by side the chats that are working now, whatever their group.</summary>
    public void ShowWorking()
    {
        _working.Clear();
        _working.UnionWith(Chats.Where(IsBusy));
        _workingLayout = null;
        _view = DeckView.Working;
        if (_selected is null || !Visible.Contains(_selected)) _selected = Visible.FirstOrDefault() ?? _selected;
        Notify();
    }

    /// <summary>Whether <see cref="ToggleExpanded"/> has something to go to.</summary>
    public bool CanToggle(ChatViewModel chat) => _view != DeckView.Chat ? Visible.Skip(1).Any() : _fromWorking || chat.Entry.GroupId is not null;

    /// <summary>One terminal of the tiled view takes all the space, or goes back to its place.</summary>
    public void ToggleExpanded(ChatViewModel chat)
    {
        if (_view != DeckView.Chat)
        {
            var working = IsWorkingView;
            ShowChat(chat);
            _fromWorking = working;
        }
        else if (_fromWorking)
        {
            _view = DeckView.Working;
            Notify();
        }
        else if (State.Groups.Find(g => g.Id == chat.Entry.GroupId) is { } group) OpenGroup(group);
    }

    /// <summary>Changes the active terminal without leaving the tiled view.</summary>
    public void Focus(ChatViewModel chat)
    {
        if (_selected == chat) return;
        _selected = chat;
        MarkActive();
        SaveSoon();
    }

    public void SetWindowActive(bool active) => _windowActive = active;

    // ---- Opening and closing ----

    public void OpenGroup(GroupEntry group)
    {
        _fromWorking = false;
        _group = group;
        _view = DeckView.Group;
        var chats = Ordered.Where(c => c.Entry.GroupId == group.Id).ToList();
        if (_selected is null || !chats.Contains(_selected) || ShowsOnlyLead(group))
            _selected = chats.Find(c => c.Entry.Id == group.OrchestratorId) ?? chats.FirstOrDefault() ?? _selected;
        Notify();
        _ = OpenManyAsync(chats);
    }

    public Task CloseGroupAsync(GroupEntry group) =>
        Task.WhenAll(Chats.Where(c => c.Entry.GroupId == group.Id).Select(CloseAsync));

    private async Task OpenManyAsync(IEnumerable<ChatViewModel> chats)
    {
        var queue = chats.Where(c => c.Terminal is null).ToList();
        foreach (var chat in queue)
        {
            chat.Entry.IsOpen = true;
            if (chat.Status is ChatStatus.Closed or ChatStatus.Failed) chat.Status = ChatStatus.Starting;
            _waitingTurn.Add(chat);
        }
        SaveSoon();
        foreach (var chat in queue)
        {
            if (!_waitingTurn.Remove(chat) || !chat.Entry.IsOpen) continue;
            await OpenAsync(chat);
            await Task.Delay(150);
        }
    }

    public async Task OpenAsync(ChatViewModel chat)
    {
        _waitingTurn.Remove(chat);
        if (chat.Terminal is not null || _ending) return;
        chat.Entry.IsOpen = true;
        chat.Detail = null;
        SaveSoon();

        var (elsewhere, transcript) = await Task.Run(() => (
            LiveSessions.Read(_paths.Sessions).Any(s => s.SessionId == chat.Entry.SessionId),
            _paths.FindTranscript(chat.Entry.SessionId, chat.Entry.Folder)));
        if (chat.Terminal is not null || !chat.Entry.IsOpen || _ending || !Chats.Contains(chat)) return;
        // Two processes writing the same conversation would corrupt it: wait for the other one to end.
        if (elsewhere) { chat.Status = ChatStatus.Elsewhere; return; }

        try
        {
            if (!Directory.Exists(chat.Folder)) throw new DirectoryNotFoundException($"The folder does not exist: {chat.Folder}");
            var role = Role(chat);
            var claude = ClaudePaths.FindExecutable() ?? throw new FileNotFoundException("claude.exe was not found on this computer.");
            var terminal = new ChatTerminal(claude, LaunchCommand.Arguments(chat.Entry, transcript is not null, role.Text), chat.Folder);
            chat.RoleKey = role.Key;
            chat.Tracker.Reset();
            chat.LastClaudeName = null;
            chat.Terminal = terminal;
            chat.Status = ChatStatus.Starting;
            terminal.Exited += (t, code) => _ui.BeginInvoke(() => OnExited(chat, t, code));
            TerminalStarted?.Invoke(chat, terminal);
        }
        catch (Exception e) when (e is IOException or Win32Exception or ArgumentException or DllNotFoundException or System.Runtime.InteropServices.COMException)
        {
            chat.Detail = e.Message;
            chat.Status = ChatStatus.Failed;
        }
    }

    public async Task CloseAsync(ChatViewModel chat)
    {
        _waitingTurn.Remove(chat);
        chat.Entry.IsOpen = false;
        var terminal = chat.Terminal;
        chat.Terminal = null;
        chat.Detail = null;
        chat.Status = ChatStatus.Closed;
        SaveSoon();
        TerminalStopped?.Invoke(chat);
        if (_working.Remove(chat) && IsWorkingView)
        {
            if (_selected == chat) _selected = Visible.FirstOrDefault() ?? chat;
            Notify();
        }
        if (terminal is not null) await terminal.CloseAsync(TimeSpan.FromSeconds(8));
    }

    private void OnExited(ChatViewModel chat, ChatTerminal terminal, int code)
    {
        if (chat.Terminal != terminal || _ending) return;
        chat.Terminal = null;
        chat.Detail = code == 0 ? null : terminal.LastOutput is { Length: > 0 } text ? text : $"Claude exited with code {code}.";
        chat.Status = code == 0 ? ChatStatus.Closed : ChatStatus.Failed;
        TerminalStopped?.Invoke(chat);
        if (code == 0) _ = ForgetAsync();

        // When Windows shuts down, Claude may die before we do. Only if we are still alive was it the user who quit.
        async Task ForgetAsync()
        {
            await Task.Delay(ExitGrace);
            if (_ending || chat.Terminal is not null || chat.Status != ChatStatus.Closed) return;
            chat.Entry.IsOpen = false;
            SaveSoon();
        }
    }

    // ---- Orchestrator ----

    private (string? Key, string? Text) Role(ChatViewModel chat) =>
        TeamPrompt.For(chat.Entry, State.Groups.Find(g => g.Id == chat.Entry.GroupId), State.Chats.Where(c => c.GroupId == chat.Entry.GroupId).ToList());

    /// <summary>Open chats that would have to restart to learn their role.</summary>
    public int RestartsNeeded(GroupEntry group) => Chats.Count(c => c.Entry.GroupId == group.Id && c.Terminal is not null);

    public void SetOrchestrator(GroupEntry group, ChatViewModel? lead)
    {
        group.OrchestratorId = lead?.Entry.Id;
        group.OnlyOrchestrator = lead is not null;
        Rebuild();
        if (lead is not null) OpenGroup(group);
        else Notify();
    }

    public void ToggleOnlyOrchestrator(GroupEntry group)
    {
        group.OnlyOrchestrator = !group.OnlyOrchestrator;
        OpenGroup(group);
    }

    /// <summary>A role can only be given at launch, so each chat restarts as soon as it stops working.</summary>
    private async Task RestartAsync(ChatViewModel chat)
    {
        await CloseAsync(chat);
        await OpenAsync(chat);
    }

    // ---- Detached windows and layout ----

    public void SetDetached(ChatViewModel chat, WindowBounds? bounds)
    {
        chat.Entry.Detached = bounds;
        chat.RefreshDetached();
        if (bounds is null)
        {
            _selected = chat;
            if (!Visible.Contains(chat)) ShowChat(chat);
        }
        else if (_selected == chat && _view == DeckView.Chat)
            _selected = Ordered.FirstOrDefault(c => !c.IsDetached) ?? chat;
        Notify();
    }

    /// <summary>Changes the theme of one chat, or the default one without a chat.</summary>
    public void SetTheme(ChatViewModel? chat, string? id)
    {
        if (chat is null) State.Settings.Theme = id;
        else chat.Entry.Theme = id;
        SaveSoon();
        ThemeChanged?.Invoke();
        foreach (var each in Chats) each.RefreshBrush();
        FiveHours.Refresh();
        SevenDays.Refresh();
    }

    /// <summary>Every terminal goes back to following the default theme.</summary>
    public void ClearChatThemes()
    {
        foreach (var chat in Chats) chat.Entry.Theme = null;
        SaveSoon();
        ThemeChanged?.Invoke();
    }

    public void SetLayout(LayoutNode? layout)
    {
        if (IsWorkingView) _workingLayout = layout;
        else if (SelectedGroup is { } group) group.Layout = layout;
        else return;
        SaveSoon();
        ViewChanged?.Invoke();
    }

    /// <summary>Saves first: from here on, no exit counts as a decision of the user.</summary>
    public void BeginShutdown()
    {
        if (_ending) return;
        _ending = true;
        _poll.Stop();
        SaveNow();
    }

    public Task ShutdownAsync()
    {
        BeginShutdown();
        return Task.WhenAll(Chats.Select(c => c.Terminal).OfType<ChatTerminal>().Select(t => t.CloseAsync(TimeSpan.FromSeconds(6))));
    }

    // ---- List ----

    public ChatViewModel Add(ChatEntry entry)
    {
        State.Chats.Add(entry);
        var chat = new ChatViewModel(entry);
        Chats.Add(chat);
        Rebuild();
        _ = RefreshPreviewAsync(chat);
        return chat;
    }

    public Task OpenAddedAsync(IReadOnlyList<ChatViewModel> chats)
    {
        if (chats.Count == 0) return Task.CompletedTask;
        ShowChat(chats[0]);
        return OpenManyAsync(chats);
    }

    public async Task RemoveAsync(ChatViewModel chat)
    {
        var index = Ordered.IndexOf(chat);
        State.Chats.Remove(chat.Entry);
        Chats.Remove(chat);
        Rebuild();
        if (_selected == chat) _selected = Ordered.Count == 0 ? null : Ordered[Math.Clamp(index, 0, Ordered.Count - 1)];
        var closing = CloseAsync(chat);
        ChatRemoved?.Invoke(chat);
        Notify();
        await closing;
    }

    public void Rename(ChatViewModel chat, string name)
    {
        name = Transcript.OneLine(name, 80);
        if (name.Length == 0 || name == chat.Name) return;
        chat.Name = name;
        chat.Entry.NameIsCustom = true;
        SaveSoon();
    }

    public GroupEntry AddGroup(string name, string color)
    {
        var group = new GroupEntry { Name = name, Color = color };
        State.Groups.Add(group);
        Rebuild();
        return group;
    }

    public void EditGroup(GroupEntry group, string name, string color)
    {
        (group.Name, group.Color) = (name, color);
        Rebuild();
        ViewChanged?.Invoke();
    }

    public void ToggleGroup(GroupEntry group)
    {
        group.IsCollapsed = !group.IsCollapsed;
        Rebuild();
    }

    public void RemoveGroup(GroupEntry group)
    {
        foreach (var chat in State.Chats.Where(c => c.GroupId == group.Id)) chat.GroupId = null;
        State.Groups.Remove(group);
        if (_group == group)
        {
            _group = null;
            if (_view == DeckView.Group) _view = DeckView.Chat;
        }
        Rebuild();
        Notify();
    }

    public void MoveChat(ChatViewModel chat, string? groupId, ChatViewModel? before)
    {
        if (chat == before) return;
        State.Chats.Remove(chat.Entry);
        chat.Entry.GroupId = groupId;
        var index = before is null ? -1 : State.Chats.IndexOf(before.Entry);
        State.Chats.Insert(index < 0 ? State.Chats.Count : index, chat.Entry);
        Rebuild();
        Notify();
    }

    public void MoveGroup(GroupEntry group, int offset)
    {
        var from = State.Groups.IndexOf(group);
        var to = Math.Clamp(from + offset, 0, State.Groups.Count - 1);
        State.Groups.RemoveAt(from);
        State.Groups.Insert(to, group);
        Rebuild();
    }

    private void Rebuild()
    {
        var known = State.Groups.Select(g => g.Id).ToHashSet();
        foreach (var chat in State.Chats.Where(c => c.GroupId is not null && !known.Contains(c.GroupId))) chat.GroupId = null;

        var byEntry = Chats.ToDictionary(c => c.Entry);
        Sections.Clear();
        Ordered.Clear();
        foreach (var group in State.Groups.Cast<GroupEntry?>().Append(null))
        {
            var section = new SectionViewModel(group);
            if (group is not null && !State.Chats.Exists(c => c.Id == group.OrchestratorId && c.GroupId == group.Id)) group.OrchestratorId = null;
            foreach (var entry in State.Chats.Where(c => c.GroupId == group?.Id))
            {
                var chat = byEntry[entry];
                chat.IsLead = group is not null && group.OrchestratorId == entry.Id;
                section.Chats.Add(chat);
                Ordered.Add(chat);
                chat.Number = Ordered.Count;
            }
            section.IsHeaderVisible = group is not null || (State.Groups.Count > 0 && section.Chats.Count > 0);
            if (group is not null || section.Chats.Count > 0) Sections.Add(section);
        }
        MarkActive();
        RefreshSummary();
        Raise(nameof(HasChats));
        SaveSoon();
    }

    private void Notify()
    {
        MarkActive();
        Raise(nameof(View), nameof(IsOverview), nameof(IsWorkingView), nameof(Selected));
        ViewChanged?.Invoke();
        SaveSoon();
        _ = PollAsync();
    }

    private void MarkActive()
    {
        foreach (var chat in Chats) chat.IsActive = chat == _selected && _view != DeckView.Overview;
        foreach (var section in Sections) section.IsActive = section.Group is not null && section.Group == SelectedGroup;
    }

    // ---- Tracking ----

    private async Task PollAsync()
    {
        if (_polling || _ending) return;
        _polling = true;
        try
        {
            var live = await Task.Run(() => LiveSessions.Read(_paths.Sessions));
            if (_ending) return;
            var visible = _windowActive ? Visible.ToHashSet() : [];
            foreach (var chat in Chats.ToList()) Update(chat, live, visible.Contains(chat) || chat is { IsDetached: true, IsWindowActive: true });
            RefreshSummary();
            JoinWorking();
            if (_tick++ % 4 != 0) return;
            await RefreshUsageAsync();
            foreach (var chat in Chats)
            {
                chat.RefreshClock();
                if (IsOverview) _ = RefreshPreviewAsync(chat);
            }
        }
        finally { _polling = false; }
    }

    private async Task RefreshUsageAsync()
    {
        if (await Task.Run(() => _usage.Read(DateTimeOffset.Now)) is not { } usage) return;
        FiveHours.Update(usage.FiveHour, usage.Updated);
        SevenDays.Update(usage.SevenDay, usage.Updated);
        HasUsage = true;
    }

    private void JoinWorking()
    {
        if (!IsWorkingView) return;
        var joined = Chats.Where(c => IsBusy(c) && _working.Add(c)).ToList();
        if (joined.Count == 0) return;
        if (_selected is null || !Visible.Contains(_selected)) _selected = Visible.FirstOrDefault() ?? _selected;
        Notify();
    }

    private void Update(ChatViewModel chat, IReadOnlyList<LiveSession> live, bool viewed)
    {
        if (chat.Terminal is not { } terminal)
        {
            var elsewhere = live.Any(s => s.SessionId == chat.Entry.SessionId);
            if (elsewhere && !_waitingTurn.Contains(chat)) chat.Status = ChatStatus.Elsewhere;
            else if (!elsewhere && chat.Status == ChatStatus.Elsewhere)
            {
                chat.Status = ChatStatus.Closed;
                if (chat.Entry.IsOpen) _ = OpenAsync(chat);
            }
            return;
        }

        var mine = live.FirstOrDefault(s => s.Pid == terminal.ProcessId);
        if (mine is not null) Adopt(chat, mine);

        var before = chat.Status;
        var now = chat.Tracker.Update(mine, DateTime.UtcNow - terminal.StartedAt, viewed);
        chat.Detail = now == ChatStatus.NeedsYou ? Describe(mine) : null;
        chat.Status = now;
        if (now is ChatStatus.Idle or ChatStatus.Finished && chat.RoleKey != Role(chat).Key)
        {
            _ = RestartAsync(chat);
            return;
        }
        if (now == before) return;
        _ = AnnounceAsync(chat, now, viewed);
    }

    /// <summary>Inside a chat the user can switch conversation (/clear) or name (/rename).</summary>
    private void Adopt(ChatViewModel chat, LiveSession mine)
    {
        if (chat.Entry.SessionId != mine.SessionId)
        {
            chat.Entry.SessionId = mine.SessionId;
            SaveSoon();
        }
        if (string.IsNullOrWhiteSpace(mine.Name) || mine.Name == chat.LastClaudeName) return;
        var first = chat.LastClaudeName is null;
        chat.LastClaudeName = mine.Name;
        if (mine.Name == chat.Name) return;
        if (mine.NameSetByUser ? first && chat.Entry.NameIsCustom : chat.Entry.NameIsCustom) return;
        chat.Name = mine.Name;
        chat.Entry.NameIsCustom = mine.NameSetByUser;
        SaveSoon();
    }

    private static string Describe(LiveSession? live) => live?.WaitingFor switch
    {
        "permission prompt" or "sandbox request" => "Asks for permission",
        "input needed" => "Has a question",
        _ => "Needs you",
    };

    private async Task AnnounceAsync(ChatViewModel chat, ChatStatus status, bool viewed)
    {
        if (status is not (ChatStatus.Finished or ChatStatus.NeedsYou or ChatStatus.Idle)) return;
        await Task.Delay(300);
        await RefreshPreviewAsync(chat);
        if (viewed || !State.Settings.Notifications || chat.Status != status || status == ChatStatus.Idle) return;
        // In orchestrator mode, a member finishing matters to the orchestrator; a permission request matters to the user.
        if (status == ChatStatus.Finished && !chat.IsLead && State.Groups.Find(g => g.Id == chat.Entry.GroupId) is { } team && ShowsOnlyLead(team)) return;
        var title = status == ChatStatus.Finished ? $"{chat.Name} has finished" : $"{chat.Name}: {chat.StatusText.ToLowerInvariant()}";
        Alert?.Invoke(chat, title, Transcript.OneLine(chat.Reply ?? chat.FolderName, 180));
    }

    private async Task RefreshPreviewAsync(ChatViewModel chat)
    {
        var stamp = chat.PreviewStamp;
        var summary = await Task.Run(() =>
            _paths.FindTranscript(chat.Entry.SessionId, chat.Folder) is { } path && File.GetLastWriteTime(path) != stamp
                ? Transcript.ReadSummary(path) : null);
        if (summary is null) return;
        chat.PreviewStamp = summary.Modified;
        if (summary.LastReply is { } reply) chat.Reply = Transcript.Plain(reply);
        chat.Activity = summary.Modified;
    }

    private void RefreshSummary()
    {
        int Count(ChatStatus s) => Chats.Count(c => c.Status == s);
        var parts = new List<string>();
        if (Count(ChatStatus.NeedsYou) is > 0 and var needs) parts.Add(needs == 1 ? "1 needs you" : $"{needs} need you");
        if (Count(ChatStatus.Working) is > 0 and var working) parts.Add($"{working} working");
        if (Count(ChatStatus.Finished) is > 0 and var done) parts.Add($"{done} finished");
        Summary = parts.Count > 0 ? string.Join("  ·  ", parts) : Chats.Any(c => c.IsRunning) ? "All idle" : "Nothing open";
        Raise(nameof(WorkingCount));
        foreach (var section in Sections) section.RefreshAll();
    }

    // ---- Saving ----

    public void SaveSoon()
    {
        if (_ending) return;
        _save.Stop();
        _save.Start();
    }

    private void SaveNow()
    {
        _save.Stop();
        State.SelectedChatId = _selected?.Entry.Id;
        State.SelectedGroupId = _group is not null && _view != DeckView.Chat ? _group.Id : null;
        try { _store.Save(State); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); }
    }
}
