# Mood picker flicker and failed animation handoff

- Status: complete
- Date: 2026-11-29
- Owner: Codex
- Windows baseline: 23ef39a
- Owned areas: mood flyout layout and lifecycle, bundled emoji tiles, header
  animation fallback, and the taskbar loop handoff.

## Behavior

The flyout computes its column width before the first arrange. The cold
loading indicator waits 450 ms and disappears on completion or close. A
warm popup keeps its result source. Local emoji bind synchronously on
recycling, using the same artwork previously bundled by the picker.

The loop remains active until a replacement loads. When a download or
renderer fails, the header shows the confirmed emoji's preview while its
native loop remains available for the next valid animation. A succeeding
replacement hides the static preview. Replacing or clearing the selection
cancels the earlier pending animation; the taskbar also clears the old
account's artwork when the account changes. No new account or API contracts
were needed.

## Verification

- An actual isolated Debug x64 WinUI process verified repeat opening with
  retained results and no warm spinner, a fixed grid width, atlas cells bound
  before their Loaded event, and scroll with zero bundled preview requests.
- The same probe used two real cached Lottie documents and a missing file.
  It checked keeping the previous scene while the replacement was pending,
  rollback on failure, superseding a pending replacement, and explicit clear.
- Two synthetic animation-download failures displayed the corresponding
  bundled artwork in the header. Testing used no signed-in user.
- The MCP access suite passed 378 checks and the controller suite passed 70.
  The taskbar companion published as NativeAOT win-x64.
- Physical mouse and controller input, Narrator speech, and the already
  running Visual Studio process were outside the isolated verification.
