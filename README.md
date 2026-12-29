# SessionDeck

A native Windows app that keeps all your Claude Code sessions in one window and brings them back, conversation included, every time you open it.

![A group of three terminals side by side, with the list of chats on the left](docs/images/tiled-group.png)

![Orchestrator mode: one terminal visible while the rest of the group works out of sight](docs/images/orchestrator.png)

![Overview with one card per chat: status and last reply](docs/images/overview.png)

![A chat in its own desktop window](docs/images/detached-window.png)

## Features

- **Everything comes back.** Chats that were open when you closed the app, or shut the computer down, reopen with their conversation.
- **Status at a glance.** Each chat shows whether it is working, has finished, is idle or needs you. The overview shows the last reply of every chat.
- **Desktop notifications** when a chat finishes or needs an answer and you are not looking at it.
- **Working now.** One click shows every chat that is working side by side, whatever its group.
- **Plan usage.** The 5-hour and 7-day limits, with the time left until each one restarts, are always in view below the list.
- **Groups.** Open a whole group of terminals at once, side by side.
- **Free layout.** Drag a terminal by its bar to split or swap, and drag the dividers to resize. Each group remembers its layout.
- **Detached windows.** Move any chat to its own window, on any monitor. Closing that window sends the chat back.
- **Orchestrator.** Choose one chat to lead a group: it hands out work to the other chats and collects their answers. You can show only that terminal while the rest work.
- **Text size per terminal**, with the buttons, `Ctrl`+wheel or `Ctrl` and `+` / `-`.
- **Themes.** Eight color themes, for the whole app in Settings or for a single terminal from its menu.
- **Open from File Explorer.** Turn it on in Settings to get *Open in SessionDeck* when you right-click a folder.
- **Import existing conversations** saved on the computer, or start new ones.
- **No browser engine.** WPF plus the DirectX terminal control from Windows Terminal.

### Shortcuts

| Keys | Action |
|---|---|
| `Ctrl+1` … `Ctrl+9` | Go to a chat |
| `Ctrl+Shift+1` … `9` | Open a whole group |
| `Ctrl+Tab` | Next chat |
| `Ctrl+Shift+T` | Add a chat |
| `Ctrl+Shift+O` | Overview |
| `Ctrl+Shift+W` | Close the chat |
| `F2` | Rename |
| `Ctrl` and wheel, `+`, `-`, `0` | Text size of that terminal |

## Install

There are no prebuilt binaries: build it as shown below.

Requirements: Windows 10 2004 or later (x64), the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0), and Claude Code installed and signed in.

Known limits:

- Work in progress is cut when the computer shuts down. The conversation is kept, the unfinished turn is not resumed by itself.
- A chat that is open in another terminal is not taken over until you close that terminal.
- A new name reaches the session itself the next time that chat is launched.
- Giving a chat an orchestrator role restarts it once it is idle; text typed but not sent is lost.
- Status comes from the session files Claude Code keeps in its configuration folder. Their format is not documented and may change between versions.
- Plan usage comes from the copy Claude Code keeps in `.claude.json`, which can be more than half an hour old (figures older than 15 minutes are dimmed). For live figures, have your status line script save what it receives to `pcustom-limits.json` in the `.claude` folder, as `{"updated": <unix ms>, "rate_limits": <the rate_limits object>}`.
- Light themes need a session theme that uses the terminal's own colors (the ANSI ones in `/theme`). With fixed colors, some text can be hard to read.
- On Windows 11, *Open in SessionDeck* appears in the first menu only with the optional component below and developer mode turned on, because the package is not signed. Otherwise it is under *Show more options*.
- Every chat that works counts towards your usage limit, and an orchestrator puts several to work.

## Build

```powershell
dotnet test
dotnet publish src/SessionDeck.App -c Release -o publish
.\publish\SessionDeck.exe
```

Optional, for the first context menu of Windows 11 (needs the C++ tools of Visual Studio): run `.\scripts\build-menu.ps1` after publishing, then turn on *Open in SessionDeck from File Explorer* in Settings.

The list of chats is stored in `%APPDATA%\SessionDeck\deck.json`. Set `SESSIONDECK_DATA` to another folder to try a build without touching it.

## Layout

| Path | Contents |
|---|---|
| `src/SessionDeck.Core` | State, storage, session tracking, launch commands and layouts, without UI |
| `src/SessionDeck.App` | WPF application: windows, terminals, notifications |
| `src/SessionDeck.Menu` | Context menu component for Windows 11 (C++) and its package manifest |
| `tests/SessionDeck.Tests` | Unit tests for the core |
| `scripts/build-menu.ps1` | Builds the context menu component |
| `scripts/shot.ps1` | Captures the windows of a running instance |
