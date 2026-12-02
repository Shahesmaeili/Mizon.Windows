# Interactive music video player

- Owner: Windows client, branch `codex/music-video-projection-studio`
- Base: `85756e3`, December 2, 2026
- Publication target: `Mizon.Windows/main`

## Music home

The cover below Top Artists has a compositor-driven optical lens. The glass
uses the same decoded image as the poster. Pointer motion and pressure move
the lens, iris and reflection at different depths. Click the cover to play.
Dragging across it picks a time from the strip and releasing starts that cue.
The four native scene buttons provide the same action for touch, keyboard,
Xbox and Narrator. They also preview a frame on hover or keyboard focus. During
playback the frame appears in a small monitor over the footage.

The rail briefly samples four frames of the hovered or focused clip. One timer
serves the rail, stops during playback and respects reduced motion. Each demo
has four 640 × 360 JPEGs extracted from its packaged video. Cue points use
integer quarter-duration boundaries. The first preview samples 0.75 s to skip
the black opening frame while playback at that cue still starts at zero.
The native seek slider overlays a 96-bin RMS envelope of each clip's audio.
When replacing a demo file, regenerate its frames and audio envelope together.

The native decoder applies the requested playback rate and loop setting.
Opening a cue from idle waits for the source to become seekable. New selections,
navigation, cancellation and stopping supersede pending cues. The [music-home
MCP contract](../../../Mcp/MUSIC_HOME.md) uses the same operations.

## Verification

- Debug x64 WinUI build on .NET 11 with nullable warnings promoted to errors.
- Six renders from an isolated WinUI host at widths from 250 to 1120 DIPs.
  They cover both languages and themes, readable controls, thumbnail decoding,
  the shared lens image and frame preview/reset. A short animation records
  pointer motion, charge/release and scene inspection on the actual control.
- The native player fixture tested all three local media files, the five
  playback rates, seeking to a cue, looping over the end and cancellation.
  Its sources use the local file path in the unpackaged host.
- The MCP access suite passed 417 assertions, the protocol suite passed 50
  groups, the published NativeAOT MCP companion catalog passed, and the
  music-home localization suite passed 848 checks.
- Physical controller input, Narrator speech and frame cadence in the live
  application were outside these checks. The full WinUI app was built in Debug.
