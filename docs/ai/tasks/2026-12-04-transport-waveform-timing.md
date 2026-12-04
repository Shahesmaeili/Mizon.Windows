# Playback button and waveform timing

2026-12-04 · Windows track details · Codex · `codex/play-icon-tint-dec4` from `a075acf`. Integrates with the waveform brush in `e10aa5d`.

Pausing or resuming an existing song sets the transport's visual target before awaiting the output fade. An unstarted song takes its first state from the real player. If the operation fails, is cancelled or changes tracks, the target reconciles with the audible source. Confirmed playback remains the source for activity, MCP, RGB hardware and system media controls.

The existing Play/Pause outline and the waveform brush receive the same eased progress from the icon's clock. Reversal continues from the sampled position of the active morph. The control settles immediately for reduced motion and releases the timer and preference subscription when unloaded.

The .NET 11 Release TrackAudio `--transport-visuals` checks passed for an unfinished pause, cancelled resume, track change, mid-morph reversal and immediate completion. No audio output or UI input was used by this test. The combined app build and publication are handled at integration. Visual frames on a physical display were not recorded.
