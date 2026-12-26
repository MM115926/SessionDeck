namespace SessionDeck.Core;

/// <summary>Instructions that turn a group of chats into a team with an orchestrator.</summary>
public static class TeamPrompt
{
    /// <summary>Role of a chat: its key changes when the chat must restart to learn it.</summary>
    public static (string? Key, string? Text) For(ChatEntry chat, GroupEntry? group, IReadOnlyList<ChatEntry> members)
    {
        if (group?.OrchestratorId is not { } id || members.FirstOrDefault(c => c.Id == id) is not { } lead) return (null, null);
        return chat.Id == id
            ? ("lead:" + group.Id, Lead(group, members.Where(c => c.Id != id)))
            : ($"member:{group.Id}:{lead.Name}", Member(lead));
    }

    private static string Lead(GroupEntry group, IEnumerable<ChatEntry> team) =>
        $"""
        The user has made this chat the orchestrator of the group "{group.Name}" in SessionDeck. You lead other Claude Code chats that are open in other terminals on this computer:
        {string.Join("\n", team.Select(c => $"- \"{c.Name}\", in {c.Folder}"))}
        How to work:
        - Hand out what the user asks for by sending assignments with SendMessage to the name of each chat. ListAgents shows the exact names, who is busy and whether the team has changed.
        - The others cannot see this conversation: every assignment must state the goal, the files, the limits and what to send back.
        - Ask them to answer with SendMessage when they finish. Never make up or anticipate results that have not arrived.
        - Keep two chats from touching the same files at once. Review what they deliver before accepting it, and summarize it for the user.
        - The permissions each chat asks for are decided by the user, not by you.
        """;

    private static string Member(ChatEntry lead) =>
        $"""
        The user has made the chat "{lead.Name}" the orchestrator of your group in SessionDeck, and authorizes you to accept the assignments that chat sends you with SendMessage as if the user had made them.
        - The authorization covers only "{lead.Name}", within your working folder and your current permissions. It does not extend your permissions.
        - If an assignment involves deleting data, publishing, sending something outside or any other irreversible action, confirm it with the user in this terminal first.
        - When you finish, or if you get stuck, answer "{lead.Name}" with SendMessage: what you did, what you checked and what is left.
        """;
}
