# Head-tracked playback in Mizon for Galaxy Buds3

The [December 4 hardware follow-up](2026-12-04-buds3-spatial-direction.md)
supersedes the original pose filter, timer and frame-pool measurements below.

The playback picker exposes a native 360 Audio toggle for the selected
Galaxy Buds3 or Buds3 Pro on a stereo 48 kHz audio route. The user faces
forward when enabling it. Mizon treats the first valid orientation as
forward. A time-based quaternion filter follows movement faster than noise
near rest. Listener updates run every 15 ms independently of page rendering.
Short, capped prediction uses the graph's reported latency and queued PCM.

The normal source and synchronized stems keep their existing clocks. A
stereo frame tap takes the player output and feeds its two channels into
separate Windows object-based HRTF emitters in the same graph. The two
virtual speakers stay fixed while the listener's orientation changes. A
bounded stereo queue preserves samples returned in bursts and primes two
quanta before blending in the HRTF output. Both branches submit matched
sample counts and reuse allocated input frames. The player bypasses the
route when head data becomes stale and flushes it on seek or track handoff. There is no system
loopback, driver installation or change to the Windows sound preference.

The player owns the serial connection for status and orientation. Closing
the picker, navigating away or advancing a playlist preserves the selected
headset session and renderer. A device change or explicit off releases the
session. Release sends a bounded detach and restores the previously reported
headset mode when the radio is still reachable.

The UI uses the same native toggle for controller A, keyboard, touch and
mouse, with a direct route through the separately approved Spatial audio
MCP operation. Track read consent exposes only availability and requested
operation state. Motion samples stay local to the audio route.

Verification covers physical Buds3 orientation packets and continuous native
HRTF input through a muted synthetic track, opposite listener rotations
using known poses, stem changes, seeks, normal playback bypass, device
switch and independent MCP consent. Both spatial playback fixtures also run
from the Windows x64 NativeAOT test binary. The persistent route test on
Buds3 submitted 181 PCM batches in a 1.8-second steady window with zero
discarded pairs or underruns. Buds3 Pro, perceptual listening, Xbox
hardware input and Narrator require separate manual verification.

Protocol facts are corroborated by the
[GalaxyBudsClient sensor implementation](https://github.com/timschneeb/GalaxyBudsClient/blob/da9da2783f865b97c560e78c5153bc0228c72674/GalaxyBudsClient/Message/SpatialSensorManager.cs).
The playback renderer uses the
[Windows AudioGraph HRTF model](https://learn.microsoft.com/en-us/windows/apps/develop/media-authoring-processing/audio-graphs).
