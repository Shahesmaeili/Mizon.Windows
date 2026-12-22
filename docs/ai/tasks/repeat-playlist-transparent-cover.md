# Playlist repeat and transparent cover

The repeat control cycles off, one track and the whole playlist. Repeat All
rewinds the existing paged queue when it reaches the end, using the original
ordering. The player completes the current recording so the queue can advance.

The track cover slot preserves its dimensions when awaiting artwork. It no
longer renders a solid placeholder. Its rounded drop-shadow mask is rendered
off-screen, and the shadow is hidden while the destination image is absent.

TrackAudio.Tests --repeat-all checks completion dispatch. MCP access tests
exercise the repeat mode and the legacy single-track control.
