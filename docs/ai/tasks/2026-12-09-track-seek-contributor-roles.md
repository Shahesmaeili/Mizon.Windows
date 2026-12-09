# Track playhead and contributor roles

- Status: implemented
- Owner: Windows client
- Date: 2026-12-09
- Branch: `codex/track-seek-contributor-roles`
- Scope: track details, local audio transport, scoped MCP contracts, English and Persian resources

## Behavior

The upper waveform and its keyboard and Xbox shortcuts share one playhead action. A loaded source seeks without changing its playback state. With no source for the displayed track, the position is saved for the next Play action and immediately shown in the waveform and time label. Normal and stem playback use the saved offset. Explicit lyric, comment and structure playback still starts at its own timestamp. Switching tracks clears the saved offset.

Track details groups credits by public person ID in API order. Each card retains the existing profile action and displays the distinct roles as icons with localized tooltips. Narrator reads the person's name and role summary from the same focus stop. The SDK and server keep their existing per-role payload.

Track Details read consent exposes the playhead and grouped roles. The existing control tool accepts a track ID and timestamp for playhead selection. It shares the page action and preserves playback state.

## Validation and handoff

The .NET 11 x64 Debug build and 589 headless MCP and feature assertions passed. The assertions cover exact waveform coordinates, queued and loaded seeking, wrong-track and closed-page actions, read-only consent, person grouping, and duplicated credits. Live playback, Narrator and physical keyboard, Xbox, touch and pen checks remain separate. Build the Visual Studio checkout to pick up the new source in the app.
