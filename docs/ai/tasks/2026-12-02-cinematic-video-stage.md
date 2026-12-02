# Inline video stage below Top Artists

- Status: complete
- Owner: Codex
- Date: 2026-12-02
- Repository and branch: Mizon.Windows, `codex/cinematic-music-video-stage`
- Base commit: `e289b5b0fbd2b60aa5a477ba2401ca2e9b839f29`
- Scope: video showcase, shared video playback and Music Home MCP.

## Request and acceptance criteria

Place the player directly after Top Artists and integrate video controls into
its cover. Make the section adaptive and animate clip changes.

## Implementation and decisions

The stage crossfades existing local posters and changes the outline and genre
accent with the selected clip. An inline WinUI video surface uses the shared
playback session for the bundled clips. The overlay contains previous, next,
play, pause, mute, a native seek slider and the dedicated-player action.

A wide content slot displays a side filmstrip. A narrow slot puts the thumbnails
below the cover. The layout preserves the seek control in a compact stage.
Poster fades honor reduced-motion settings. Navigating away releases the video
session. Scrolling the stage past its visible center or deactivating the window
pauses the preview. Xbox direction and A use native focus and activation,
LB/RB move between clips and B exits the inline preview while it has focus.

The existing MCP `play` action still opens the dedicated player. The scoped
`resume`, `pause`, `seek`, `mute`, `previous` and `next` actions operate the same
inline controls, and read state exposes the selected clip's position and audio
state under existing music-home read permission.

## Handoff

WrapPanel's WMC1501/CS8305 warnings originate from the separately edited track
details page. The stage uses WinUI Grid for both arrangements.

## Validation

- WinUI Debug x64 build passed with nullable warnings treated as errors.
- MCP access diagnostics passed 412 assertions. The protocol suite passed
  50 isolated groups. The NativeAOT MCP companion passed the catalog check.
- A headless Windows MediaPlayer opened all three bundled sample files, played
  them muted, paused and sought to four seconds. The rendered overlay, audible
  playback and the physical controller were outside this test.

## Publication

Target branch: `main`.
