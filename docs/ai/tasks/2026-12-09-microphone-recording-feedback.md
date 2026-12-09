# Recording gestures and live microphone feedback

- Status: complete
- Owner: Codex
- Date: 2026-12-09
- Repository: Mizon.Windows
- Base: afde3dc
- Owned areas: search microphone, capture lifecycle, localization and recognition MCP state

A mouse press, finger contact or pen tip starts the existing recognition session.
Dragging down 60 DIPs latches capture. An ordinary release stops the audio graph
and finishes fingerprint upload while the server's final results can still arrive.
A locked release opens the results flyout and keeps capturing. Its Stop button
ends input gracefully. Native keyboard, Narrator and controller activation open
a hands-free session. Capture keeps the existing ten-second bound and closes on
loss of window activation, dismissal or cancellation.

The original Mizon double-curve halo reads a normalized RMS envelope from the
existing audio graph. It uses separate attack and release smoothing, a fixed-size
Win2D surface and the same unconstrained, noninteractive WinUI popup mechanism
used by the music suggestion effect. Reduced motion and high contrast use a
static ring. The level stays in memory in the recording process. The existing
independently consented MCP result now reports hold, locked, hands-free and
finishing modes, with no audio level or additional permission.

Reviewed Telegram's public [Android recording implementation](https://github.com/DrKLO/Telegram/blob/4a0740dc2a41e53bbb563eee9dafdcf3999bb8d7/TMessagesProj/src/main/java/org/telegram/ui/Components/ChatActivityEnterView.java#L2977)
for its two amplitude-driven shapes and [desktop voice recording controls](https://github.com/telegramdesktop/tdesktop/blob/1044202c31df95c49a2773fddca6ddb8797b0048/Telegram/SourceFiles/history/view/controls/history_view_voice_record_bar.cpp#L2207)
for lock feedback. Mizon computes and renders its shape using its own code and palette.

WinUI Debug x64 build and 553 MCP access assertions passed. The assertions cover
pointer ownership, one-way latching, gradual level transitions and consent-gated
mode changes. Physical microphone, rendered overflow, pen and touchscreen
hardware still need interactive verification. Windows package version 1.0.4.0.
