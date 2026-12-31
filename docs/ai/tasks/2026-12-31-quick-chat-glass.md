# Quick Chat frame and call outcomes

- Status: source complete, runtime verification pending
- Owner: Codex, 2026-12-31
- Repository: Mizon.Windows, codex/quickchat-glass-calls from cbeed74
- Scope: taskbar Quick Chat, shared acrylic backdrop, Messenger session and MCP read metadata

## Request and acceptance criteria

Remove the white outline, use regular Windows corners and keep acrylic on
deactivation. Blur scrolling messages beneath the slightly darker header.
An undeliverable voice or video invitation must leave chat usable.

## Implementation and decisions

The GDI region exists only for the reveal animation. The resting window uses
DWM rounding with no border and the same independent backdrop configuration
as the floating player. The header samples in-app content using Composition.
Focus still controls typing, read receipts and controller input.

The hub can return false when a contact has no subscribed device. The session
keeps call outcomes scoped to the relevant chat. A late busy notification
supersedes a generic failure for the same invitation. Existing Messenger read
permission exposes only a bounded callIssue value. Call commands remain manual.

## Validation and handoff

Roslyn syntax checks, scoped semantic checks against existing local references,
XML parsing and git diff --check passed. Static checks used existing XAML
declarations supplemented with the two new named borders. Source generators,
builds and executable tests were skipped at the user's request. Added synthetic
voice/video, recovery, busy, layout and MCP checks. Verify the frame at multiple
scales, unfocused scrolling, accessible inputs and calls with two signed-in
clients on the next build. No UI automation or live invitations were used.

## Publication

Target main. No SDK, server route or database change.

## 1.0.132 follow-up

The 1.0.131 screenshot still showed a white frame without focus and sharp
bubbles beneath the blur. The chat HWND now handles non-client calculation
and painting locally. A live CompositionVisualSurface samples the ScrollViewer
before its parent clips the sharp layer below the header. Roslyn scoped checks
with the additional viewport declaration and XML parsing passed. No build or
visual run. Verify both focus states and repeated scrolling on the next launch.
