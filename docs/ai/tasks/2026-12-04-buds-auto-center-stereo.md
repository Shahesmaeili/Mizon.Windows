# Galaxy Buds automatic centering and stereo playback

Windows playback, December 4, 2026. Integrated by Codex from `e038376`.
The change is local to the Windows player, its existing control and tests.

## Head tracking

The first valid earbud orientation establishes the initial reference. The
player follows motion immediately and estimates yaw drift in the background.
Seven seconds of continuous reports within two degrees of the held pose
start a 1.5-second eased rotation toward that direction. A turn interrupts
the transition at its current reference. A gap over 250 ms restarts the
hold. The reference belongs to the selected headset session across tracks
and page navigation. The localized picker and its existing consent-scoped
MCP command describe this behavior.

## Stereo and continuity

At center, the original interleaved stereo PCM feeds both ears at unity gain.
The stereo node and binaural emitters share the decoder, sample indices and
playback clock. Small horizontal turns introduce an ear-level difference and
a fractional interaural delay in the stereo pair. Larger turns and tilts
transition to the native Windows binaural emitters. Separate thresholds for
entering and leaving that mode prevent fluctuations as the head steadies.
The spatial producer publishes how much playable audio is
actually queued. If it misses its deadline, playback switches to the running
native decoder connection, then resumes spatial output from fresh samples.

## Verification

On the Windows Buds3 stereo output the previous centered renderer reduced
an isolated channel by about 6.5 dB. The updated route matched normal playback
to 0.01 dB at center, including separate channels and 100 Hz, 1 kHz, 4 kHz
and 12 kHz probes. Input for the pose and output-level comparisons was synthetic.
At 12 degrees right, the 1 kHz probe retained its left level and fell by
1.58 dB on the right. The tests include loud source peaks at a low playback
volume, hovering around both angle thresholds, pitch, roll and diagonal turns.
With a simulated 1.8°/s gyro drift and movement already underway when tracking
started, the first measurable change of more than 0.1° occurred 7.04 seconds
into the first hold. After 8.56 seconds the residual angle was 0.01°.

The post-render tests capture only the fixture process. `--spatial-recenter`
uses an arbitrary initial orientation, turns 60 degrees, holds it for over
seven seconds and turns back relative to the new center. The NativeAOT
output measured an 8.13 dB left/right difference before the transition,
0.00 dB after it and −8.27 dB when returning to the original direction.
The `--spatial-stall --buds-output` test delays spatial frame production by 320 ms three times while a
native decoder plays a changing tone. The old renderer produced 300 ms of
silence and up to 360 ms of missing or mistimed tone. In the revised NativeAOT
run the longest quiet or missing output was 1.3 ms and the longest interval
with a missing or mistimed tone was 50 ms. In the Release JIT run they were
8.3 ms and 50 ms respectively. In the final win-x64 NativeAOT live-sensor
soak, all 248 sensor checks had a fresh orientation. Windows delivered 64.8 s
of digital audio with no measured silent or missing interval. The playback
suite passed 64 repeated seeks, stem switching and disposal. The full .NET 11
Windows app and the TrackAudio fixture published as win-x64 NativeAOT.
The isolated MCP protocol suite passed all 50 groups and
the app-side service suite passed 436 assertions with synthetic consent.
Windows loopback measures digital output before the
Bluetooth link. It cannot measure acoustic latency or identify the cause of
a specific interruption heard outside the test. The tests reuse the existing
localized controller action. Physical controller and Narrator checks were
outside these audio runs.
