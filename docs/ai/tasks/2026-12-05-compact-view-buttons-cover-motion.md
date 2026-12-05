# Compact view period buttons and measured cover motion

- Status: complete
- Owner: Codex
- Repository and branch: Mizon.Windows, `codex/compact-views-cover-motion` for `main`
- Base commit: `5f87caea8113eed0a30f00bee2784be21a4cb1b3`
- Owned areas: view period presentation and the in-page cover preview

The three localized period buttons use compact content-sized segments with
22 effective-pixel minimum height. The existing radio semantics, keyboard and
controller focus, and period requests are shared with their previous layout.

The in-page cover preview now animates the fitted, zoomable frame itself
through Composition. The frame and thumbnail are measured in page coordinates
after layout. Ancestor translation and child scaling reach both edges of the
thumbnail, with the page viewport clipping a partially scrolled source.
Closing restores focus after the motion settles, avoiding focus-induced scroll
during transit. Resizing settles the active transition at the requested state.
The inter-page music navigation animation uses its existing path.

## Validation

- Visual Studio MSBuild, .NET 11, Debug x64 build.
- MCP AccessTests passed 459 assertions with synthetic consent, including four
  added geometry regressions for wide, compact, scrolled and hidden endpoints.
- Rendered animation, Narrator and physical controller input remain unverified.
