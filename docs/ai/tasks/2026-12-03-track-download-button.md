# Track download button

The button on the active track detail page uses the existing completed audio
cache check. File metadata already contains everything needed to identify the
cache. A download leaves the completed state visible in the page. Pressing the
folder button then opens File Explorer with that file selected.

The button retains native focus and exposes its localized state to Narrator.
Its visible icon or progress ring occupies the same slot. A stale local file
is rechecked before launch. The scoped track MCP contract uses the same
download and reveal operations and returns readiness without a local path.

The isolated MCP access suite checks denied actions, invalid combinations,
download and reveal, and departure from the page. The Windows Explorer
presentation and physical gamepad focus are outside that fixture.
