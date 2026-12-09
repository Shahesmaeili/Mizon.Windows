# Interactive waveform sections — 2026-12-09

- Status: complete
- Owner: Codex
- Base: a74e7d5
- Branch: codex/interactive-waveform-structure
- Ownership: the track details section lane, playback routing, localized
  accessibility, scoped MCP action and Windows version 1.0.7.0.

Each waveform section has a native button and hand cursor. Its stroke
animates independently of its hit area, rises by three DIPs, doubles in
thickness and becomes opaque on mouse/pen hover or keyboard focus. Windows
animation preferences are honored. The button occupies its exact horizontal
segment span, including the short start segment. Each waveform bar row has
one additional DIP of clearance from the colored lane. Waveform seek and
comment surfaces retain their own actions outside that lane.

Click, tap, keyboard or Xbox A plays from the selected segment's exact
millisecond start via the existing music activation path. A stale selection
cannot start the wrong song. Pending selection operations are cancelled on
replacement and page unload. MCP set track details uses the same path under
the existing Track details control grant, requires the active track ID and
one exact loaded section start, and preserves independent read permissions.

Validation: Debug win-x64 WinUI build, 564 isolated access/feature service
assertions, MCP catalog discovery and local schema validation all passed.
Visual behavior, physical input and real audio playback were not exercised in
the running user's app. ARM64 native packaging was not re-run on this host
with the documented missing ARM64 MSVC prerequisite.
