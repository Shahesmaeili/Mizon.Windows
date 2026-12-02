# Interactive random song card

- Status: complete
- Owner: Codex
- Date: 2026-12-02
- Repository and work branch: Mizon.Windows, `codex/random-music-suggestion-popup`
- Base commit: `e65a3d26ef45653b60b7c5c62a9ed0cedceac1f8`
- Scope: music suggestion widget, shared-player entry point, localization and Music Home MCP.

## Request and acceptance criteria

Show real track information, cover, compact waveform and duration in the
existing reveal card. Allow explicit playback and navigation to that song.

## Implementation and decisions

The popup requests a fresh song on reveal or shuffle, and stays open for
interaction. It uses the shared playback engine and the normal details
navigation. The waveform highlights elapsed playback. The same buttons
serve mouse, keyboard and Xbox input. Gamepad B and Escape dismiss the card.
The card cancels pending requests and releases artwork and drawing resources
on close. Existing glass and local gesture feedback remain in use.

## Validation

| Environment | Result | Limits |
| --- | --- | --- |
| Visual Studio MSBuild Debug x64 | Built with nullable warnings treated as errors | No app install |
| MCP access tests | 390 assertions passed | Headless |
| MCP contract tests | 50 passed | Isolated |

Live packaged playback, window rendering and a physical Xbox controller
were not exercised.

## Handoff

Requires the random suggestion endpoint and typed SDK operation. Deploy the
API before testing the updated Windows app against it.

## Publication

Target branch: `main`. Dependencies:
[server b77da79](https://github.com/Shahesmaeili/Mizon.Server.API/commit/b77da79691dfb1c13d42bfa1d3701552361e43f7)
and [SDK 47c7801](https://github.com/Shahesmaeili/Mizon.API.DotNet/commit/47c78012cf179257dccd3a7b1a54eef11516e2af).
