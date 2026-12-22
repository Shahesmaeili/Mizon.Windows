# Playlist navigation across Windows surfaces

Opening a song row retains its playlist and prepares the queue without
starting playback. The queue derives the previous and next choices using
the same paged playlist endpoint as Play All. An unrelated song finishing
cannot advance the newly selected playlist.

The track transport, thumbnail toolbar and System Media Transport Controls
use the same queue and directional availability. The thumbnail toolbar
retains flags received before its window is registered. SMTC initializes
with the saved flags and sends both buttons through the queue dispatcher.

The two skip buttons and their notches are lowered by two DIPs.
The TrackAudio.Tests --queue-media-buttons regression covers the real
SMTC dispatch handler and boundaries without opening system chrome.
