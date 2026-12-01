# Port the experimental Mac music suggestion to Windows

- Owner: Codex
- Date: 2026-12-01
- Windows baseline: 0ac674ba301098ffa952f73c393862a33f91fdd2
- Mac reference: local branch `codex/mac-pull-music-suggestion`, commit `e215050259b5616bf7e47cea132b6c8aca3fb9c1`, recovered from the Mac task's versioned source excerpts and recorded diffs. Its earlier main-branch gesture is described in the [superseded parity record](2026-11-29-mac-music-suggestion-widget.md).
- Ownership: the suggestion widget, its projection/spring/activity/burst and Win2D renderer, the music home overlay and existing suggestion rotation, localized labels and the existing scoped MCP contract.

The 116-DIP cloud keeps 90 projected dots, 12 lightning hubs, logarithmic
pull resistance and the experimental spring. It discharges at rest.
A full pull compresses the ambient glow, generates an expanding wave and
launches up to 800 burst particles and 150 returning filaments. The
rotating card is centered in the music viewport. Its 38 arrival paths
pass through the pointer's actual release coordinates and trace the
card. The text reveals in three staggered stages. The used Windows
primitives are WinUI acrylic, Win2D strokes and native input/focus.

An early release does not open a card. A completed drag waits for the
initial collapse interval if necessary. Keyboard, controller and
consented MCP use the same local card and genre-aware rotation. The
existing consent scope adds next on the open suggestion. Focus stays
within the card until outside dismissal, Escape or controller B.
Keyboard/controller use and an attached accessibility client can keep
the suggestion open. Reduced motion preserves the static cloud and
immediate suggestion. Leaving the viewport releases its render
resources and dismisses the card.

Verification includes the normal Debug x64 WinUI build with nullable diagnostics
treated as errors, 386 isolated MCP consent and adapter assertions, 50 MCP
contract/transport groups, 780 bilingual resource assertions and 70 shared
controller navigation assertions. The three production cloud state files
also published and executed in an isolated x64 NativeAOT console fixture.
The pre-existing WrapPanel evaluation warnings and localization test's
ViewModelBase trimming warning are still present.

The isolated native WinUI run exercised the final production files at
compact width. It verified rail ordering, idle lightning, spring continuity,
short and armed release, the raw release origin, centered card layout,
Rock rotation, repeated next, canceled invocation, scroll reveal, and
render resource cleanup. It produced stills of the Windows drawing.
Matching frames against the Mac renderer, packaged NativeAOT publishing
for the whole application, and use with a physical controller or Narrator
remain unverified.
