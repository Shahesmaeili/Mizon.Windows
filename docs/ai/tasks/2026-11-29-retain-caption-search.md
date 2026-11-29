# Keep signed-in search in the caption while it fits

- Owner: Codex
- Date: 2026-11-29
- Windows baseline: 7e7afc43bc1ca7d374ffe712313187469f3219c9
- Owned files: Controls/HomeHeaderPanel.cs and this handoff

The header first moves section navigation to its own lower row. Search
uses the width left by the current native caption insets and account
cluster. When the remaining title-row slot is below the existing
112-DIP compact search minimum, search shares the lower row. The
existing non-client hit testing follows the actual search bounds.

## Verification

The native WinUI fixture at 125% scaling resized between 1200 and
340 DIPs. Search remained on top at 390 and 400 DIPs while navigation
was below. Search moved to the lower row at 380 and 340 DIPs. The
fixture checked the native search passthrough regions and verified that
the account cluster, caption buttons and Back/overflow still fit.

The MCP access and controller navigation suites passed 378 and 70 checks.
Physical controller input and Narrator speech were outside this run.
