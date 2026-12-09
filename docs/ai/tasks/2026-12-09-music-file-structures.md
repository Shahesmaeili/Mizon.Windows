# Waveform structure colors from the catalog — 2026-12-09

- Status: complete for Windows x64, ARM64 packaging prerequisite reported below
- Owner: Codex
- Base: 5cec31c
- Branch: codex/arezoomeh-structure
- Ownership: track details background structure lane, track-scoped MCP read
  state, timeline tests and version 1.0.6.0.
- Dependencies: Mizon.Server.API 527ae536b002cdec74f355ef73f79042121331ff,
  Mizon.API.DotNet c7566be80d7194619f30873f4864529e1849790b.

The line between both waveform rows renders the exact span of each timed
structure from GET /Musics/MusicFileStructures and uses the returned catalog
color. Track metadata, waveform, comments and playback continue independently
of this request. A new track clears the previous result and the file identity
and cancellation checks reject stale completions. No segments are shown for
unannotated tracks or unsuccessful reads. Each range has a localized accessible
name with timestamps. The existing waveform hit targets and controller,
touch, pen and keyboard behavior continue through the same seek/comment
controls because the new visual lane does not receive pointer input.
Track Details read consent exposes only the active track's bounded list of
tag names and offsets and its loading state. Authentication or music home
grants do not expose this state.

Validation: Debug/win-x64 WinUI build and 559 MCP service assertions passed,
including range projection, loaded structure read and the empty loading state.
The ARM64 native packaging attempt reached the MCP publish and could not find
the MSVC ARM64 tools in this Visual Studio installation. Real device, visual
and Narrator input checks require a live run. Version 1.0.6.0 was set using
the repository version script.
