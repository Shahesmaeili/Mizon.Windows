# Music suggestion rendering and dismissal

- Status: implemented
- Owner: Codex
- Repository: Mizon.Windows
- Base commit: `91b29e5`
- Scope: suggestion renderer, widget lifetime and popup button sounds

## Implementation

Classify particle and filament geometry into inline opacity buckets in a
single pass. Keep the existing stroke and fill order. Reuse radial brushes,
the blur effect, ripple profiles and the sampled arrival paths. Rebuild the
arrival paths when the card, cloud or destination changes coordinates.
Share one spring sample per frame between projection, lighting and audio.
Retain renderer resources on the current Win2D device across canvas changes.

Closing the result releases the card's arrival surface and song request. The
cloud continues on its current clock. Leaving the music page still releases
the whole gesture. Result controls use silent WinUI interactions. The Next
and Close handlers no longer send sound cues.

## Verification

| Check | Result | Scope |
| --- | --- | --- |
| Debug x64 build | Passed | Main WinUI project |
| Particle suite, .NET 11 and x64 NativeAOT | 206,892 checks passed in each build | Physics, audio synthesis and feedback |
| Isolated MCP and gamepad suites | 50 test groups and 463 controller checks passed | Existing scopes, input and dispatch |
| Offscreen Win2D parity | 430 samples in dark and light themes | Output matched within the original renderer's own repeated-render variation |

In the offscreen Release run, pull frame median was 2.124 to 1.907 ms
and managed allocation was 15,832 to 13,144 bytes. Arrival median was
0.938 to 0.855 ms. Arrival p95 was 2.161 to 2.315 ms in this run.
This measures drawing and submission, with alternating order per pass.
Live window frame pacing, external lighting and physical controllers were
outside the run.
