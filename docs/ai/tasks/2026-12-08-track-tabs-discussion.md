# 2026-12-08 Track tab transitions and discussion

- Status: complete
- Owner: Codex
- Repository: Mizon.Windows, codex/smooth-track-details-tabs
- Base: 1497f9a
- Related: Mizon.Server.API main, 0765f9f561c7b19e81e0b45fda7b6c9354808ce1
- Ownership: track details tabs, selection indicator, discussion view and scoped MCP checks

## Request and acceptance criteria

Slide the selected background for details tabs and view periods. Give each details tab a loading placeholder, a smooth reveal and an in-tab retry. Redesign comments and allow users to navigate nested reply threads.

## Implementation and decisions

Both radio groups use one native compositor indicator. The existing widget load host presents the details sections and collapses transient progress on cached reads. Comments show the active parent above its immediate replies and support one-level back, including Gamepad B and the scoped MCP action. Portrait requests run only for realized rows with bounded concurrency. Existing posting, sort, tags, timestamp playback and focus/deep-link behavior still use the same operations.

## Validation

| Command / environment | Result | Limits |
| --- | --- | --- |
| WinUI MSBuild Debug x64 | Passed | Build does not validate visible animation or physical controllers |
| MCP AccessTests Release | Passed | Synthetic consent, retry and nested navigation |
| API SQL discussion and related track checks | Passed | Isolated database fixtures |
| Local Arezoomeh discussion sample | Verified | Two roots, five replies and three nested levels |

## Publication and handoff

The server limits artist results to the newest ten and excludes the selected song from both lists. No SDK contract change is required. Running Windows and API processes use the new source at their next launch.
