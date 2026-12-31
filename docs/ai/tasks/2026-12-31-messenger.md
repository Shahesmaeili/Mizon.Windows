# Direct Messenger | 2026-12-31

## Scope
Replace the taskbar owner's portrait with pinned contacts. One-to-one text,
typing, read positions, presence and explicitly accepted audio/video calls.
The main client profile offers pin management. No groups or full conversation list.

## Implementation
Mizon.Database cec591a, Mizon.Server.API 2c90802 and Mizon.API.DotNet 27813bf.
The shell owns one MessengerSession per validated account. A same-user named
pipe checks both endpoints, carries bounded snapshots and typed commands,
and shares no API credential. The authenticated socket owns the network
connection. Pages use exclusive sequence cursors with a 240-message display
window. A stable sender message ID reconciles event and receipt order.
Pins are per-account. No production user receives automatic contacts.

The native Windows calling implementation reuses the prototype's WASAPI
and Media Foundation C++ bridge with C# .NET 11 orchestration, a 24 kHz
mono µ-law relay and H.264 video. See Taskbar/Mizon.Windows.Taskbar/README.md.
Calls start capture on acceptance only. The server relays the packets over
the application transport. This is single-server routing without end-to-end
media encryption. No LAN listener, new service or automatic answers.

## Checks
- VS MSBuild Debug x64 integrated build and Release taskbar x64 NativeAOT publish passed.
- Managed companion Release x64 and ARM64, 124 placement checks, 68 chat/controller checks, 117 presence checks.
- Taskbar/Mizon.Windows.Messenger.Tests exercises actual pipes and the SDK on loopback with a synthetic hub, dispatcher and call surface.
- Native x64 media tests passed 214 checks, including 60 synthetic H.264 frames.
- MCP AccessTests passed 795 checks. The isolated companion suite passed Messenger
  and 49 of 51 groups. Track detail schema and VPN snapshot failures predate this task.

## Handoff
The ARM64 desktop C++ toolchain is missing here. No ARM64 device, live human
calls, visual automation, Narrator, physical controller, pen or touch verification.
An already running build must be restarted with the updated API and Windows package.
Do not send real messages or start calls during automated verification.
