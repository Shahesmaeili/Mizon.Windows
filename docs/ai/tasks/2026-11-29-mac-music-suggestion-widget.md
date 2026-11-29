# Port the macOS music suggestion signal to the first Windows widget

- Owner: Codex
- Date: 2026-11-29
- Windows baseline: 4d8674d8e09cda11e24e8f55e0efbffbae6df287
- Reference: [MusicPullSuggestion.swift at 37d976a](https://github.com/Shahesmaeili/Mizon.Apple/blob/37d976aa14e32c8a6d461e6f46b2280ca9a65bfb/Sources/MizonAppleUI/Pages/MusicPullSuggestion.swift)
- Owned files: MusicSuggestionMotion, MusicSuggestionSignal and MusicSuggestionWidget, the Windows MusicPage and discovery view model wiring, Music Home localization and MCP contracts/tests, and this handoff.

The control is the first child of the music home editorial rail, above
the library. The existing responsive layout moves that same rail inline
on narrow windows. The signal uses the reference's 270-DIP drawing
surface, 60 × 38-DIP gesture area, 56 deterministic particles, three
filaments, color stops, 92-DIP activation threshold, elastic resistance,
spring and 180 ms reveal delay. The popover rotates through the existing
bilingual sample catalog with the matching artwork. The existing
discovery filter narrows the rotation when it supplies eligible tracks.
This flow is local to the app and opens a suggestion preview.

The localized focusable button uses the same reveal action for keyboard,
controller and accessibility invocation. The close button, Escape and
controller B dismiss the preview. With system animations off, drift and
the spring stop. Live drawing pauses when the window is inactive, and
going offscreen or leaving disposes the drawing surface. Music Home MCP
uses the existing scoped grants. The suggest action brings the actual
widget into view before opening its preview, the suggestion read section
reports its current state, and dismiss closes it.

A standalone Debug x64 WinUI run checked left-rail ordering, the rest and
armed Win2D render, drag geometry and spring, early release and armed
reveal, genre rotation, popover cleanup, the compact hit target,
offscreen suspension, reveal through the native scroll view and
navigation cleanup. Isolated MCP checks passed 382 assertions on service
and consent behavior and 50 contract/transport test groups. The shared
controller navigation suite passed 70 assertions. Rendered Windows and
macOS frames were not compared pixel for pixel. A physical controller,
a Narrator session and a packaged app run were outside these checks.
