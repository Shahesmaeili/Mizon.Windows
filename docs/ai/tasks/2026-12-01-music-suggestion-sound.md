# Dynamic firework sound for the song suggestion

- Owner: Codex
- Date: 2026-12-01
- Repository: Mizon.Windows
- Base: `c68f25a133d42caffe0ab0a824f4ffca47170d61`
- Scope: suggestion-widget gesture hooks, procedural sound, WinRT sound-effects output and related tests.

The fuse uses filtered noise and short sparks. The live pull and projected
cloud size change the output. Spring velocity changes its strength and spark
rate. The held-frame tear makes a short snap and a delayed crackle on the
same clock as the visual shockwave. Releasing below the tear threshold fades
the fuse into a return sound. The card arrival, next action and dismissal
each have a short cue. The resting cloud is quiet.

Keyboard and Xbox controller activation use the same result action and
sound as direct activation. Music and the Windows media transport controls
keep their existing audio session. The effect uses its own Windows sound
category and starts only for local input. Preparation is asynchronous on
hover or focus. The device graph stops once the audio tail ends and is
released on viewport exit, window deactivation or page unload. Device
loss finishes the current session and permits another local attempt.

The existing Music Home MCP permission, result and dismissal contracts
continue to drive the same picker. Remote actions do not start a local cue.
The separate native fixture taps the graph after the input node while its
speaker output is muted. It measures the change in rendered sample energy
and verifies the stop, cancellation and restart paths. The linked JIT and
NativeAOT particle tests check cue timing, silence, bounds and the effect of
varying each live parameter. Physical listening and controller hardware
remain outside the automated checks.

Validation passed with the Windows Debug x64 build, 206,890 linked assertions
each in .NET 11 and NativeAOT, and 386 scoped MCP access assertions.

## Stereo direction

The Windows sound-effects node supplies interleaved stereo PCM. The fuse
and tear follow the pointer's horizontal displacement from the grab point.
The release sound follows the same side and returns toward center. A vertical
pull and direct activation stay centered. The audio callback smooths changes
in direction and keeps the combined channel power stable.

The Debug x64 build and 206,896 assertions passed in both .NET 11 and
NativeAOT. The native AudioGraph probe measured balanced output at the center
and confirmed that the stronger channel switched direction as the pointer
moved. It also verified tear placement and device graph cleanup.
