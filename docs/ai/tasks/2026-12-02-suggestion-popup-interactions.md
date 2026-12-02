# Suggestion popup interactions

- Status: complete
- Owner: Codex
- Date: 2026-12-02
- Repository and branch: Mizon.Windows, `codex/suggestion-popup-interactions`
- Base commit: `1046fd3b4787253ff673758ec5b418a204115a2b`
- Scope: music suggestion popup, cached music-page viewport, shared playback and scoped Music Home MCP.

## Request and acceptance criteria

Dismiss a visible suggestion using its Close button. Restore the interactive
cloud after returning from track details. Keep controls steady between random
suggestions. Let the user scrub the compact waveform.

## Implementation and decisions

The scrim blocks passing input to the music page. Escape and Xbox B focus Close.
Deactivation suspends animation and scrubbing; page exit releases the overlay.
The retained page refreshes the cloud from its active scroll host after layout
and scroll restoration, even if the effective viewport event does not fire.

The displayed song remains while a shuffle loads. The new song and artwork fade
in independently of fixed controls, honoring reduced motion. Pointer scrubbing
previews the position until release. Seeking a paused track keeps it paused.
Before playback, the seek sets the starting position for the next Play.
The native range supports keyboard and Narrator with localized labels, and its
focused Xbox action maps LB/RB to five-second steps.

## Validation

The WinUI Debug x64 build passed with nullable warnings treated as errors.
MCP access diagnostics passed 399 assertions, including scope, explicit close,
time bounds, pause preservation and pointer-position mapping at narrow widths.
The isolated MCP protocol suite passed 50 groups. The standalone particle
checks passed in managed and NativeAOT win-x64 builds.
Live WinUI animation, hardware input and audible seeking require in-app verification.

## Handoff

The server and SDK contracts are the same as the existing random suggestion
endpoint. This task updates Windows only.

## Publication

### Search and suggestion follow-up

The status row collapses when empty and the progress ring is centered over the
popup while fetching a song. Only keyboard/controller focus paints a neutral
waveform caret. The search slot caps the input at 560 DIPs and centers it in
all three responsive layouts. The arithmetic check passed 6,603 width and
caption-inset combinations using the production layout source and headless
layout shims. WinUI Debug x64 and MCP access diagnostics passed.

Target branch: `main`.
