# Music home first open

- Status: implemented
- Owner: Codex
- Date: 2026-12-30
- Repository: Mizon.Windows, codex/music-first-frame-1230 into main
- Base: d541764
- Scope: music home, shared artwork and cache access, associated headless tests

## Request and acceptance criteria

Reduce work on first entry to music home while keeping the layout, playback,
gesture handling, animation timings, accessibility and existing MCP actions.

## Implementation and decisions

Seed responsive layout from the frame when available. Keep actual page size as
the final authority. Reuse initialized bindings, refresh replaced session sources
and preserve language changes while the page is away. Reuse skeleton coordinates
for equal widths and share preview artwork across ranks on first use.

Keep the six feed requests and existing concurrency bounds. Yield away from the
UI context before entering the SDK disk cache. Join image decoding and palette
sampling before presentation. Limit preview-only notifications to the visible
thumbnails. Defer media surfaces until video selection or preview playback and
prepare the suggestion result on hover, focus or direct activation. The poster
preload margin is independent of the playback gate. No API or permission changes.

## Validation

| Environment or check | Result | Limits |
| --- | --- | --- |
| VS MSBuild, .NET 11 Debug x64 | Passed | Existing project reference binaries, no deployment |
| MusicHome.LocalizationTests | 832 passed | Includes shared image reuse, filtering and language changes. Existing IL2075 in ViewModelBase |
| Mcp.AccessTests | 782 passed | Synthetic grants, input and session lifecycle, reused geometry and poster prefetch |
| Gamepad.Tests and Particle.Tests | 463 and 385056 passed | Headless input and physics |
| Mcp.Tests --isolated | 48 of 50 groups passed, including music home | Remaining failures concern track detail action schema and VPN snapshot |
| Temporary .NET 11 Release comparison with d541764 | Identical heights and 10098 slots across 264 cases | Geometry only, no XAML or GPU |
| Synchronous cache double | Worker thread entered SDK, pre-cancelled call did not enter | No live accounts or network |

The geometry comparison also timed 10000 runs over six loading sections with
measure and arrange at alternating widths. Nine-run medians were 16.22 ms before
and 8.10 ms after. This microbenchmark does not measure navigation or frame rate.

## Handoff

First visible frame, animation smoothness, rapid scroll, fullscreen video,
direct cloud activation and session reentry still need visual verification.
No Windows UI automation, physical controller, ARM64 or NativeAOT run.

## Publication

Windows only, targeting main. No dependency commits.
