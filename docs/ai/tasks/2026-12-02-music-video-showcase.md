# Music home video showcase

- Status: complete
- Owner: Codex
- Date: 2026-12-02
- Repository and branch: Mizon.Windows, `codex/music-video-showcase`
- Base commit: `65e8c0788c5017292adbb535d90ca48ebc14ad38`
- Scope: Windows music home, bundled media, the existing music video player and scoped Music Home MCP.

## Request and acceptance criteria

Add a visually distinct section for several playable sample music videos.
The user plans to integrate persistent catalog data later.

## Implementation and decisions

The gallery sits below the featured player. It keeps one selected poster in
view with a short, reduced-motion-aware transition between clips. Native
buttons support pointer, keyboard, Narrator and Xbox focus. Explicit Play
opens the existing music video page and hands playback to its native player.
Only the selected local clip is opened. Playback releases its source when
leaving the page. The gallery and MCP share a bounded local catalog.

The built-in ImageGen tool generated the posters. The packaged JPEGs and MP4s
are in `Assets/MusicVideos`. FFmpeg encoded the motion and original synthesized
stereo instrumentals as 960×540 H.264/AAC clips.

### Image prompts

- Neon Run: Wide 16:9 electronic music-video still. A silhouetted dancer at the end of a rain-slick brutalist backstreet, neon magenta and cyan reflected in puddles, analog grain, clean shadowed lower-left area, no lettering or UI.
- Afterglow: Wide 16:9 downtempo still. A mirrored glass sculpture in a pink desert valley at dusk, sandstone cliffs, warm coral reflections, violet shadows and film grain, no lettering or UI.
- Blue Hour: Wide 16:9 ambient still. A person in a dark coat on a breakwater reaching into mist, an ink-blue ocean, silver spray and a distant cyan beacon, no lettering or UI.

## Checks and integration

FFmpeg decoded all video and audio streams. FFprobe confirmed stereo AAC and
H.264 for all three 12–16 second clips. MSBuild includes all six media assets.
WinUI Debug x64 passed. The MCP access suite passed 404 assertions and the
isolated protocol suite passed all 50 groups on rerun.
The NativeAOT MCP companion passed tool discovery and schema validation.
Live rendering, audible playback and physical Xbox input require a
packaged app session. Follow-on catalog data can replace the bundled entries
while reusing the gallery and native player.

## Publication

Target branch: `main`.
