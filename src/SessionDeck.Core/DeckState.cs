using System.Text.Json.Serialization;

namespace SessionDeck.Core;

public sealed class ChatEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SessionId { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "";
    /// <summary>The user chose the name: automatic titles no longer replace it.</summary>
    public bool NameIsCustom { get; set; }
    public string Folder { get; set; } = "";
    public string? GroupId { get; set; }
    public string? PermissionMode { get; set; }
    /// <summary>It was open: it opens again when the application starts.</summary>
    public bool IsOpen { get; set; } = true;
    /// <summary>Text size of this terminal; without a value it uses the default one.</summary>
    public short? FontSize { get; set; }
    /// <summary>Theme of this terminal; without a value it uses the default one.</summary>
    public string? Theme { get; set; }
    /// <summary>With a value, the chat lives in its own window instead of the main one.</summary>
    public WindowBounds? Detached { get; set; }
}

public sealed class GroupEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#6E9BFF";
    public bool IsCollapsed { get; set; }
    /// <summary>Layout arranged by hand; without a value it follows the window size.</summary>
    public LayoutNode? Layout { get; set; }
    public string? OrchestratorId { get; set; }
    /// <summary>Shows only the orchestrator; the others work out of sight.</summary>
    public bool OnlyOrchestrator { get; set; }
}

public sealed class DeckSettings
{
    public const short MinFontSize = 6, MaxFontSize = 32;

    public bool Notifications { get; set; } = true;
    public bool KeepInTray { get; set; } = true;
    public bool TrayHintShown { get; set; }
    public short FontSize { get; set; } = 11;
    public string? Theme { get; set; }
    public string? LastPermissionMode { get; set; }
}

public sealed class WindowBounds
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}

public sealed class DeckState
{
    public int Version { get; set; } = 1;
    /// <summary>List order is the order on screen.</summary>
    public List<ChatEntry> Chats { get; set; } = [];
    public List<GroupEntry> Groups { get; set; } = [];
    public string? SelectedChatId { get; set; }
    public string? SelectedGroupId { get; set; }
    public DeckSettings Settings { get; set; } = new();
    public WindowBounds? Window { get; set; }

    [JsonIgnore]
    public bool IsEmpty => Chats.Count == 0 && Groups.Count == 0;
}
