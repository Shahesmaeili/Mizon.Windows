# Music suggestion cloud rendering

- Status: complete
- Owner: Codex
- Date: 2026-12-28
- Repository and branch: Mizon.Windows, codex/shared-skeleton-fades
- Base commit: `132f333`
- Related work: [previous rendering pass](2026-12-03-music-suggestion-rendering.md)
- Owned areas: music suggestions, particle checks, package version and handoff

## Request and acceptance criteria

Improve idle, drag and release performance while preserving the motion,
visual effects, trigger, input semantics and feedback.

## Implementation and decisions

Use the compositor clock to pace updates and the existing monotonic clock
for interaction and physics. Queue at most one update after the pending
Win2D draws. Unsubscribe when the widget is inactive or out of view.
Keep reduced-motion input and RGB lifetime independent of animated redraws.

Read contiguous particle data by reference and compact expired motes in
order. Compute wave parameters once per frame. A live widget can retain
one burst buffer after the first tear. Reinitialize it in the same random
sequence on the next compatible gesture. It is released with the activity.

Use vector bounds checks to skip fully masked effects in the exterior
popup. Keep visible compound paths intact because pruning individual
figures changed antialiasing in comparison runs. Limit the inline arrival
surface to tiles around the cloud, pointer and card. No new dependencies,
API, permission or MCP actions.

## Validation

| Check | Result | Scope |
| --- | --- | --- |
| VS MSBuild Debug x64 | Passed, 69 warnings, none in Suggestions | Isolated worktree, .NET 11 |
| Mizon.Windows.Particle.Tests | 385,042 assertions each in Release and win-x64 NativeAOT | Includes frame cadence, expiry order and fresh vs reused burst trajectories |
| Gamepad and MCP access suites | 463 and 656 checks passed | Synthetic sessions, consent and lifecycle |
| MCP isolated suite | 48/50 groups passed | Same track action and VPN snapshot schema failures reproduced on unmodified 132f333 |

An external Release harness compiled both revisions side by side, advanced
independent simulations with the same timestamps and compared projected dot
buffers byte for byte. It alternated draw order, warmed up two passes and
measured six with an 840 × 840 Win2D target at 96 DPI. The figures below
measure drawing and submission, excluding XAML scheduling and presentation.

| Median time per draw (ms) | Original | Updated |
| --- | ---: | ---: |
| Inline idle | 0.229 | 0.230 |
| Inline pull | 1.008 | 0.983 |
| Inline burst | 1.757 | 1.777 |
| Inline arrival | 0.403 | 0.418 |
| Exterior pull | 1.037 | 0.095 |
| Exterior pull nearer the edge | 1.125 | 0.339 |
| Exterior burst | 1.795 | 1.455 |
| Exterior arrival | 0.422 | 0.089 |

Inline draw cost stayed roughly level. The largest savings were in the
second pass, when the exterior popup was present. A separate three-second
simulation with a repeated burst allocated 0 managed bytes after warmup,
down from 70,136. That figure excludes Win2D objects and the UI.

For each of three render configurations, 430 dark and light samples showed
at most 6/255 channel variation. Projected dot data matched exactly. In
216 additional cropped arrival frames at 100–200% scaling, 116 alpha values
differed by up to 48/255 along rasterized strokes. The four measured
1920 × 1080 cases used 22–51% of the original arrival target area.

## Handoff

Verify live frame pacing in WinUI, during window resize and across monitor
scales. Physical touch, pen, Xbox, external lights, audio and ARM64 hardware
were not exercised. The offscreen checks do not measure displayed FPS.

## Publication

Windows main only. Preserve the Visual Studio checkout's local project
configuration when integrating. The commit containing this note is recorded
by Git.
