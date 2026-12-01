# Match the December Mac music cloud and grabbing cursor

- Owner: Codex
- Date: 2026-12-01
- Windows baseline: 79045a270dcee7fe46f489ed7fb6a6596ee5e287
- Mac reference: experimental `codex/mac-pull-music-suggestion` at `b890b9929ea286ef36c83a5d549ab30022e4d20b`. The branch revision was local on the Mac. The implementation uses its recorded Swift source and diffs.
- Ownership: the first left music widget, its cloud physics, Win2D drawing and native cursor surface, and source-linked particle checks.

The Mac update adds a press impulse, charge that propagates between
neurons, faster orbits and discharges during a graded pull, and ejected
motes. The selected node keeps its position while held, transfers its
spring offset and velocity back to the cloud on release, and can be
picked again from its current projection. Win2D draws the revised
lightning silhouettes and shadows, breathing field, wavy tether,
discharge ripples and tear front.

The tear gate samples held input on a WinUI composition frame. Crossing
and releasing or retreating between frames leaves the card closed.
Once a tear is sampled, delayed filaments take the live pointer at each
launch. The arrival trace starts at the tear time plus 320 ms even if
the user releases later. Reduced motion retains the gesture and static
card. The existing scoped suggest, next and dismiss actions still use
the same active card, and keyboard and controller invocation remain
independent from the pointer's threshold.

The pointer surface reuses the app's DPI-specific grab assets via the
WinUI native cursor. Mouse capture selects the closed hand, release
over the target restores the open hand, and leave or cancellation
clears the override. Unload disposes native cursor resources.

## Verification

- Built the .NET 11 WinUI application for x64 with nullable warnings treated
  as errors. Existing evaluation warnings for WinUI WrapPanel remain.
- The standalone WinUI fixture used the production widget and Win2D drawing
  at the minimum window width. It checked the native open and closed cursors,
  release inside and outside, cancellation, a real composition-frame tear,
  reduced motion, card navigation and cleanup when scrolled offscreen.
  It rendered four Windows frames covering idle, press, graded pull and tear.
- The production physics harness passed 206,847 assertions under both JIT
  and a published x64 NativeAOT executable. The existing scoped access
  suite passed 386 MCP assertions, and the shared controller navigator
  passed 70 synthetic assertions.
- Full application NativeAOT publishing, Narrator and physical controller
  hardware were outside these checks. A same-size, synchronized native
  Mac and Windows capture is still needed for a pixel-by-pixel comparison.
