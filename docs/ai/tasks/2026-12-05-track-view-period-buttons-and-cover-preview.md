# Track view period buttons and cover preview anchors

- Status: complete
- Owner: Codex
- Date: 2026-12-05
- Repository and branch: Mizon.Windows, `codex/track-views-cover` for `main`
- Base commit: `2d76e8c5fb2c78bb42ac201da1a8527eff83b3e0`
- SDK checkout for verification: Mizon.API.DotNet `e81c1b9`
- Owned areas: the view trend card and the in-page cover preview in track details

## View period buttons

The view card has three equal-width native radio buttons in a single row,
with a theme accent for the current period. Monthly is the initial selection.
The existing Persian and English labels, native directional focus and scoped
MCP period action use the same selection and request path. The current request
is canceled when a different period or a different track replaces it.

## Cover preview

The zoomable preview is fitted to the available viewport at the cover's aspect
ratio before the native connected animation starts. Opening samples the current
thumbnail, while closing uses the fitted preview frame and the current visible
thumbnail. The backdrop fades independently. The returning overlay is removed
on completion, cancellation or page exit. A resize during a transition cancels
the outdated motion and leaves the requested open or closed state in place.

## Validation

| Check | Result | Limits |
| --- | --- | --- |
| Visual Studio MSBuild, .NET 11, Debug x64, isolated checkout | Passed | Existing project warnings and no full app NativeAOT publish |
| MCP AccessTests, Release | 455 assertions passed | Production service and synthetic page/consent |
| MCP protocol suite, Release isolated | 50 test groups passed | No live app or real grants used |
| XAML structure and Git whitespace checks | Passed | Verifies the period controls, default and zoomable frame structure |

The actual animation, visual focus and physical gamepad/Narrator were not
exercised. The user's Visual Studio checkout and running app were kept separate.

## Publication

Windows-only changes on `main` via the isolated task branch. No API, SDK or
database changes are required.
