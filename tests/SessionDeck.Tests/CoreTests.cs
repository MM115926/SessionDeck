using System.Text.Json;
using SessionDeck.Core;

namespace SessionDeck.Tests;

public sealed class CoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sessiondeck-").FullName;
    private const string Id = "11111111-2222-3333-4444-555555555555";

    public void Dispose() => Directory.Delete(_dir, true);

    private static LiveSession Live(string? status) => new(1, Id, "C:\\x", null, false, status, null);

    [Fact]
    public void Store_round_trips_chats_groups_and_order()
    {
        var store = new DeckStore(_dir);
        var state = new DeckState();
        state.Groups.Add(new GroupEntry { Id = "g", Name = "Rockets" });
        state.Chats.Add(new ChatEntry { Name = "music", GroupId = "g" });
        state.Chats.Add(new ChatEntry { Name = "trailer", IsOpen = false });
        store.Save(state);

        var loaded = new DeckStore(_dir).Load();
        Assert.Equal(["music", "trailer"], loaded.Chats.Select(c => c.Name));
        Assert.Equal("g", loaded.Chats[0].GroupId);
        Assert.False(loaded.Chats[1].IsOpen);
        Assert.Equal("Rockets", loaded.Groups.Single().Name);
    }

    [Fact]
    public void Store_recovers_from_backup_and_keeps_the_damaged_file()
    {
        var store = new DeckStore(_dir);
        var state = new DeckState();
        state.Chats.Add(new ChatEntry { Name = "one" });
        store.Save(state);
        store.Save(state);
        File.WriteAllText(Path.Combine(_dir, "deck.json"), "{ \"Chats\": [");

        var reopened = new DeckStore(_dir);
        Assert.Equal("one", reopened.Load().Chats.Single().Name);
        Assert.True(File.Exists(reopened.DamagedCopy));
    }

    [Fact]
    public void Live_sessions_skip_dead_processes_and_broken_files()
    {
        File.WriteAllText(Path.Combine(_dir, "1.json"),
            $$"""{"pid":1,"sessionId":"{{Id}}","cwd":"C:\\a","procStart":"7","name":"n","nameSource":"user","status":"busy"}""");
        File.WriteAllText(Path.Combine(_dir, "2.json"), $$"""{"pid":2,"sessionId":"{{Id}}"}""");
        File.WriteAllText(Path.Combine(_dir, "3.json"), "{\"pid\":3,");

        var live = Assert.Single(LiveSessions.Read(_dir, (pid, start) => pid == 1 && start == 7));
        Assert.Equal(("busy", "n", true), (live.Status, live.Name, live.NameSetByUser));
    }

    [Fact]
    public void Live_sessions_reject_a_reused_pid()
    {
        var me = Environment.ProcessId;
        var start = System.Diagnostics.Process.GetCurrentProcess().StartTime.ToFileTimeUtc();
        var file = Path.Combine(_dir, "1.json");
        File.WriteAllText(file, $$"""{"pid":{{me}},"sessionId":"{{Id}}","procStart":"{{start}}"}""");
        Assert.Single(LiveSessions.Read(_dir));
        File.WriteAllText(file, $$"""{"pid":{{me}},"sessionId":"{{Id}}","procStart":"{{start - TimeSpan.TicksPerHour}}"}""");
        Assert.Empty(LiveSessions.Read(_dir));
    }

    [Fact]
    public void Finishing_unseen_is_unread_until_viewed()
    {
        var t = new StatusTracker();
        Assert.Equal(ChatStatus.Starting, t.Update(null, TimeSpan.FromSeconds(1), false));
        Assert.Equal(ChatStatus.Idle, t.Update(Live("idle"), default, false));
        Assert.Equal(ChatStatus.Working, t.Update(Live("busy"), default, false));
        Assert.Equal(ChatStatus.NeedsYou, t.Update(Live("waiting"), default, false));
        Assert.Equal(ChatStatus.Working, t.Update(Live("busy"), default, false));
        Assert.Equal(ChatStatus.Finished, t.Update(Live("idle"), default, false));
        Assert.Equal(ChatStatus.Finished, t.Update(Live("idle"), default, false));
        Assert.Equal(ChatStatus.Idle, t.Update(Live("idle"), default, true));
        Assert.Equal(ChatStatus.Idle, t.Update(Live("idle"), default, false));
    }

    [Fact]
    public void Silent_start_asks_for_attention() =>
        Assert.Equal(ChatStatus.NeedsYou, new StatusTracker().Update(null, TimeSpan.FromSeconds(13), false));

    [Fact]
    public void Arguments_resume_only_with_history()
    {
        var chat = new ChatEntry { SessionId = Id, Name = "auto" };
        Assert.Equal(["--session-id", Id], LaunchCommand.Arguments(chat, false));
        Assert.Equal(["--resume", Id], LaunchCommand.Arguments(chat, true));
        chat.NameIsCustom = true;
        chat.Name = "-x";
        chat.PermissionMode = "plan";
        Assert.Equal(["--resume", Id, "--name=-x", "--permission-mode", "plan"], LaunchCommand.Arguments(chat, true));
        chat.PermissionMode = "made-up";
        Assert.DoesNotContain("--permission-mode", LaunchCommand.Arguments(chat, true));
        chat.SessionId = "--something-else";
        Assert.Throws<ArgumentException>(() => LaunchCommand.Arguments(chat, true));
    }

    [Theory]
    [InlineData("a", "a")]
    [InlineData("a b", "\"a b\"")]
    [InlineData("", "\"\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData("C:\\my folder\\", "\"C:\\my folder\\\\\"")]
    public void Quote_follows_windows_rules(string arg, string expected) =>
        Assert.Equal(expected, LaunchCommand.Quote([arg]));

    [Fact]
    public void Summary_takes_last_reply_ignoring_subagents_tools_and_meta()
    {
        var path = Path.Combine(_dir, Id + ".jsonl");
        object Msg(string type, object content, bool side = false, bool meta = false) => new
        { type, isSidechain = side, isMeta = meta, cwd = "C:\\p", permissionMode = "plan", message = new { content } };
        File.WriteAllLines(path, new object[]
        {
            Msg("user", "fix the bug"),
            new { type = "ai-title", aiTitle = "Fix" },
            Msg("assistant", new[] { new { type = "text", text = "Done: it was an index." } }),
            Msg("assistant", new[] { new { type = "tool_use", name = "Bash" } }),
            Msg("user", new[] { new { type = "tool_result", content = "ok" } }),
            Msg("assistant", new[] { new { type = "text", text = "I am a subagent" } }, side: true),
            Msg("user", "internal", meta: true),
        }.Select(o => JsonSerializer.Serialize(o)).Append("{\"type\":\"assis"));

        var s = Transcript.ReadSummary(path)!;
        Assert.Equal(("Fix", "Done: it was an index.", "fix the bug", "plan", "C:\\p"),
            (s.Title, s.LastReply, s.LastPrompt, s.PermissionMode, s.Folder));
    }

    [Fact]
    public void Summary_looks_further_back_past_huge_records()
    {
        var path = Path.Combine(_dir, Id + ".jsonl");
        File.WriteAllLines(path,
        [
            """{"type":"assistant","message":{"content":[{"type":"text","text":"far away"}]}}""",
            $$"""{"type":"api-request","blob":"{{new string('x', 900_000)}}"}""",
        ]);
        Assert.Equal("far away", Transcript.ReadSummary(path)!.LastReply);
    }

    [Fact]
    public void History_uses_the_folder_the_chat_was_started_in()
    {
        var paths = new ClaudePaths(_dir);
        var project = Directory.CreateDirectory(Path.Combine(paths.Projects, "C--my-app")).FullName;
        File.WriteAllLines(Path.Combine(project, Id + ".jsonl"),
        [
            """{"type":"user","cwd":"C:\\my_app","message":{"content":"hello"}}""",
            """{"type":"user","cwd":"C:\\my_app\\sub","message":{"content":"go on"}}""",
        ]);
        var past = Assert.Single(Transcript.ReadHistory(paths));
        Assert.Equal(("C:\\my_app", "go on"), (past.Folder, past.Title));
        Assert.NotNull(paths.FindTranscript(Id));
        Assert.Null(paths.FindTranscript("..\\..\\x"));
    }

    [Theory]
    [InlineData(1, 1600, 900, 1, 1)]
    [InlineData(2, 1600, 900, 2, 1)]
    [InlineData(4, 1600, 900, 2, 2)]
    [InlineData(6, 1600, 900, 3, 2)]
    [InlineData(2, 700, 1400, 1, 2)]
    public void Tiles_fit_the_window(int n, double w, double h, int columns, int rows) =>
        Assert.Equal((columns, rows), TileLayout.Fit(n, w, h));

    [Fact]
    public void Previews_drop_markdown_marks() => Assert.Equal("- Done: run test", Transcript.Plain("- **Done:** run `test`"));
}
