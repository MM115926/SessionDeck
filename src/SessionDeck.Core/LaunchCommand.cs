using System.Text;

namespace SessionDeck.Core;

public static class LaunchCommand
{
    public static readonly IReadOnlyList<string> PermissionModes =
        ["manual", "acceptEdits", "plan", "auto", "dontAsk", "bypassPermissions"];

    /// <summary>
    /// A chat that was never written to has no history and cannot be resumed: it is created again with the same id.
    /// </summary>
    public static IReadOnlyList<string> Arguments(ChatEntry chat, bool hasTranscript, string? role = null)
    {
        if (!Guid.TryParse(chat.SessionId, out _)) throw new ArgumentException("Invalid session identifier.");
        List<string> args = [hasTranscript ? "--resume" : "--session-id", chat.SessionId];
        // Team members address each other by name, so it has to be the one the user sees.
        if ((chat.NameIsCustom || role is not null) && chat.Name.Length > 0) args.Add("--name=" + chat.Name);
        if (chat.PermissionMode is { } mode && PermissionModes.Contains(mode)) args.AddRange(["--permission-mode", mode]);
        // Unless the recorded copy is turned off, resuming would reuse the old instructions.
        if (role is not null) args.AddRange(["--append-system-prompt", role, "--system-prompt-snapshot", "off"]);
        return args;
    }

    /// <summary>Joins the arguments using the quoting rules of CommandLineToArgvW.</summary>
    public static string Quote(IEnumerable<string> args)
    {
        var line = new StringBuilder();
        foreach (var arg in args)
        {
            if (line.Length > 0) line.Append(' ');
            if (arg.Length > 0 && !arg.AsSpan().ContainsAny(" \t\n\v\"")) { line.Append(arg); continue; }
            line.Append('"');
            var slashes = 0;
            foreach (var c in arg)
            {
                if (c == '\\') { slashes++; continue; }
                line.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
                slashes = 0;
            }
            line.Append('\\', slashes * 2).Append('"');
        }
        return line.ToString();
    }

    /// <summary>
    /// Variables a parent process leaves to its children. Inheriting them would make a chat believe it is a subprocess of another.
    /// </summary>
    public static bool IsInheritedSessionVariable(string name) => name.ToUpperInvariant() is
        "CLAUDECODE" or "CLAUDE_PID" or "CLAUDE_EFFORT" or "CLAUDE_CODE_CHILD_SESSION" or "CLAUDE_CODE_SESSION_ID"
        or "CLAUDE_CODE_MESSAGING_SOCKET" or "CLAUDE_CODE_MESSAGING_TOKEN" or "CLAUDE_CODE_BRIDGE_SESSION_ID"
        or "CLAUDE_CODE_CHILD_NOTES_DIR" or "CLAUDE_CODE_SESSION_ATTENDED" or "CLAUDE_CODE_ENTRYPOINT"
        or "CLAUDE_CODE_EXECPATH" or "CLAUDE_CODE_STARTER_READS_FOLDER_SETTINGS";
}
