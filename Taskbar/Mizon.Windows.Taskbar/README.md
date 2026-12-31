# Mizon taskbar conversations

The independent .NET 11 WinUI 3 companion uses its existing process-owned XAML island in the Windows taskbar. It shows the current user's pinned contacts with presence and unread counts. A selected unpinned conversation or call may temporarily add its contact. The signed-in user's own account and mood stay in Mizon.

Selecting a portrait opens a companion-owned acrylic chat window. Its origin follows the portrait's measured screen coordinates and the actual taskbar edge, including negative monitor coordinates and display scaling. The panel can shrink or shift near a screen edge. The shell host keeps its existing collision checks and scrolls the row if fewer slots fit. It hides when no safe placement exists. Windows does not reserve a public slot for this child, so future shell layout changes can affect placement.

## Controls

- Tap or click a peer, or use the portrait's context menu to choose a conversation. The pin next to Close changes the selected contact's pin. Closing leaves a call active until explicitly ended.
- Enter sends a message and Shift+Enter adds a line. Ctrl+Tab cycles contacts. Escape closes the controller keyboard first, then the conversation. Earlier messages load above the current reading position. Latest returns to the newest page when the older history window is full.
- In an active chat, Xbox directional input navigates, A selects or opens text entry, B goes back, the bumpers switch peers and the right stick scrolls. The English and Persian keyboard supports X for deletion and the triggers for caret movement.
- Incoming calls open without requesting foreground activation. Answer, decline and end commands identify the invitation. Mizon owns the call window, media devices and network connection.
- Calling requires an eligible recipient with a connected Messenger session. An undeliverable invitation leaves messaging connected. The call outcome belongs to that peer and clears on the next call, changing chats, disconnect or after six seconds. A new call requires an explicit press of the voice or video button.
- Desktop acrylic stays active when focus moves elsewhere. The header blurs the scrolling history independently. Windows transparency and contrast settings still take precedence.

## Ownership and cleanup

The signed-in app stages the companion's build output in an immutable runtime directory and publishes a version-one profile snapshot in `%USERPROFILE%\.mizon\TaskbarProfile\profile.json`. The companion uses the confirmed account ID, main process ID, process creation time and language. A missing owner, logout, process exit or disconnect removes the chat surface. The companion process can wait for a subsequent login.

A current-user named pipe carries typed state and commands using the linked `MessengerWire` and `MessengerClient` contracts. The companion receives local media-cache paths and bounded history. It stores no API credentials, conversation logs or drafts on disk. In-memory drafts belong to a peer under one account. A failed send keeps its message ID for an explicit retry. An incoming notification alone never marks a message read.

## Verification

Run from the Windows repository root.

```powershell
dotnet build Taskbar/Mizon.Windows.Taskbar -c Release -p:Platform=x64 -r win-x64
Taskbar/Mizon.Windows.Taskbar/bin/x64/Release/net11.0-windows10.0.22621.0/win-x64/Mizon.Windows.Taskbar.exe --test-layout
dotnet run --project Taskbar/Mizon.Windows.TaskbarActivation.Tests -c Release
```

The geometry switch exits before WinUI startup, the mutex and any shell inspection. It writes the assertion count to the companion log. The [activation suite](../Mizon.Windows.TaskbarActivation.Tests/README.md) exercises the production state and input paths with synthetic contacts. These checks leave live UI, hardware, accessibility and actual IPC delivery for separate verification.

The normal `--replace` startup path requests that the previous companion exit and allows eight seconds for cleanup. The companion never stops Explorer or the main application.
