# Centered waveform emphasis and separate input lanes — 2026-12-09

- Owner: Codex
- Base: f36cd57
- Branch: codex/isolate-waveform-lanes
- Ownership: track waveform hit testing, centered section motion, lane-boundary
  regression check and Windows version 1.0.8.0.

Waveform section emphasis scales the two-DIP stroke around its vertical
midpoint and fades to full opacity. The hover and keyboard-focus effects
share the same motion and respect the Windows animation setting.

Top and bottom bar margins belong to their interactive surfaces. The gap
between them belongs to the colored section buttons where a section exists.
Otherwise it has no waveform action. The pointer-motion and tap handlers
classify the same lane boundaries, so crossing into the gap clears either
bar highlight. The hand cursors on the waveform bars are confined to the
bar lanes. Section clicks, taps, keyboard and Xbox activation still reach
the exact stored section start through the existing playback path.

Checks cover the production classifier at both fractional boundaries, plus
the existing scoped MCP playback and lifecycle tests. Live visual and
physical controller, pen and touchscreen checks were not run.
