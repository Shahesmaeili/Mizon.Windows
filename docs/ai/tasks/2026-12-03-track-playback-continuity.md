# Track playback continuity and stem synchronization

- Owner: Windows client
- Base: `0ef10ce` on `main`
- Scope: track details playback, shared Windows audio service, source resolution and playback-cache population
- Protocol: existing track-detail MCP, media API and SDK contracts

## Reproduction

The test decoded the registered master and stems locally, then captured the Windows graph output and matched it against the reference PCM. At 81 and 186 seconds, the original FLAC pair rendered with relative offsets of 6,223 ms and 6,873 ms respectively. The two source recordings had the same timing. Both FLACs lacked a seek table. In a separate control, adding a standard seek table to temporary copies allowed the Windows decoder to seek the files together at 81 seconds. The player's reported positions alone could not detect the fault.

A synthetic case writes different bitrate histories before an identical timing signal. The previous player reproduced 172,032 samples of skew after a compressed seek. The regression fixture measures both channels of the rendered waveform. It also checks the playing, paused, solo, repeat, end, failed-switch, cache reuse and disposal paths.

## Implementation

- Use the decoder's playback position and completion events. Keep native mixing, taskbar progress and SMTC updates on their appropriate clocks. Remove the frame-output branch and managed callback previously used only to count bytes on every render quantum.
- Prepare the next source while the current recording plays. Release old decoders after the new output starts. Serialize replacement, output changes, cancellation and shutdown. An ordinary resume continues from the paused position.
- Decode local compressed stems sequentially to scratch PCM on disk when the mixer first needs them. For a live seek, stop the graph, batch-stop both input nodes, clear stale buffers, seek both decoders and batch-start them before resuming the graph. Keep one prepared pair for switching back and forth. Release its streams and temporary files on replacement or teardown. Existing PCM WAV inputs skip conversion. The original media stays intact.
- Prefer complete local cache files. For an uncached network master, start streaming immediately and defer automatic caching of that recording until stop, end or replacement. Manual download can start immediately. Quitting during the initial stream may leave it uncached. Use the existing SDK cache-only transfer and coalesce UI progress.

## Verification

The full 219-second master was captured through the fixed playback service with Windows process loopback. WASAPI reported zero discontinuity flags. All 435 half-second comparison windows matched the original timeline. No interior silence of at least 250 ms was found. An isolated pre-fix graph run of the same original also showed no such silence during uninterrupted playback. This distinguishes the user's intermittent normal-playback symptom from the reproducible source-switch defect.

On this machine, three paired endpoint runs with identical synthetic source material gave median silence of 526 ms entering the old mixer and 1,038 ms returning, compared with 18 ms and 8 ms in the shipping version (9–29 ms entering, 7–9 ms returning). Median managed allocations in six seconds of normal playback in the isolated process were 2,507,352 and 14,320 bytes. These measurements include the shell test adapters. They do not measure app-wide memory use.

On .NET 11 Release the cache-only SDK path reduced median allocations while copying a 6,935,008-byte local input from 6,942,520 to 6,920 bytes across ten paired runs. The source-resolution and download probe also covered escaped paths, incomplete cache, file-size discrepancies, simultaneous explicit downloads, source replacement, cancellation and stale UI progress on JIT and x64 NativeAOT.

The first PCM implementation still occasionally rendered a one-quantum skew after a seek under load. A controlled A/B test over 180 pseudo-random seeks found 67,472 frames with unequal timing fingerprints before grouping the stop/start transitions and none among 1,260,960 frames after the fix. Live switches on the real track showed no relative offset at 81 or 186 seconds to the 0.125 ms resolution of the reference comparison.

Run the production-source playback suite with `dotnet run --project Mcp/Mizon.Windows.TrackAudio.Tests -c Release -- --seek-stress`. The same flag works on the NativeAOT fixture. The opt-in stress run checks 64 deterministic seeks, including pause/resume, master round trips, stop and restart. The stress fixture passed 64/64 on each of Release JIT and win-x64 NativeAOT; a separate per-process loopback confirmed the stereo timing for a further 64 seeks. A separate local HTTP range smoke used the same player to seek and reach the natural end. NativeAOT code and test inputs contain no private media or paths.

External references: [Microsoft's guidance on Media Foundation seek accuracy](https://learn.microsoft.com/en-us/windows/win32/medfound/processing-media-data-with-the-source-reader), [AudioGraph render callbacks](https://learn.microsoft.com/en-us/uwp/api/windows.media.audio.audiograph.quantumstarted), [FLAC seek tables in RFC 9639](https://www.rfc-editor.org/rfc/rfc9639.html#section-8.5).

The test suite uses generated audio. Private recordings, per-device traces and real account data are excluded. The test machine had one active physical output. Physical controller, Narrator and a second physical endpoint were outside the audio measurement.

## Play and pause fades

The old player contained a 400 ms volume fade that was bypassed during
diagnostics. The updated player restores it for a fresh start, resume and
pause. The fade adjusts the AudioGraph output gain relative to the selected
app volume. Pause stops the graph only after the fade, then captures the
decoder position. Changing between the master and stems while playing
keeps the active output level and does not start a new fade.

The regression fixture checks native output gain during play, volume changes,
pause, resume and an interrupted fade. Per-process WASAPI loopback measured
280–300 ms for the 15–85% portions of the fade on generated audio, with no
discontinuity flags in two runs.
