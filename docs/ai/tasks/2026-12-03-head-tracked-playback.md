# Head-tracked playback in Mizon for Galaxy Buds3

The playback picker exposes a native 360 Audio toggle for the selected
Galaxy Buds3 or Buds3 Pro on a stereo 48 kHz audio route. The user faces
forward when enabling it. Mizon treats the first valid orientation as
forward and smooths changes before updating the Windows listener.

The normal source and synchronized stems keep their existing clocks. A
stereo frame tap takes the player output and feeds its two channels into
separate Windows object-based HRTF emitters in the same graph. The two
virtual speakers stay fixed while the listener's orientation changes. The
route warms up before crossfading in, preallocates its input frames, and
limits the tap to one quantum per callback. The player bypasses the route
when head data becomes stale, and flushes it on seek. There is no system
loopback, driver installation or change to the Windows sound preference.

The Bluetooth watch uses one serial connection for status and orientation.
Closing the picker keeps the applied mode while the track page remains
active. Switching output or leaving that page releases the session. Release
sends a bounded detach and restores the previously reported headset mode
when the radio is still reachable.

The UI uses the same native toggle for controller A, keyboard, touch and
mouse, with a direct route through the separately approved Spatial audio
MCP operation. Track read consent exposes only availability and requested
operation state. Motion samples stay local to the audio route.

Verification covers physical Buds3 orientation packets and continuous native
HRTF input through a muted synthetic track, opposite listener rotations
using known poses, stem changes, seeks, normal playback bypass, device
switch and independent MCP consent. Both spatial playback fixtures also run
from the Windows x64 NativeAOT test binary. Buds3 Pro, perceptual listening, Xbox
hardware input and Narrator require separate manual verification.

Protocol facts are corroborated by the
[GalaxyBudsClient sensor implementation](https://github.com/timschneeb/GalaxyBudsClient/blob/da9da2783f865b97c560e78c5153bc0228c72674/GalaxyBudsClient/Message/SpatialSensorManager.cs).
The playback renderer uses the
[Windows AudioGraph HRTF model](https://learn.microsoft.com/en-us/windows/apps/develop/media-authoring-processing/audio-graphs).
