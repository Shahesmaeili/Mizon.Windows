# Live Galaxy Buds telemetry in the playback picker

The picker watches the selected Galaxy Buds over one RFCOMM connection while
open. Extended status initializes model and ANC. Basic status notifications
have a different layout and update the wear, charge and case values as soon
as they arrive. A missing case reading preserves the last reported
percentage, which has a distinct flag in MCP and a help label in the picker.
The watch closes on picker dismissal, output switch or window lifetime end.
An ANC command temporarily takes ownership of that same Bluetooth transport.

The live Buds3 check put one earbud in the open case while the other was
connected. The first reading contained 39% case battery, left in case and
right wearing, 1.93 seconds into the cold run. Temperatures followed on the
same connection. The hardware did not report valid battery voltage in this
run, and the user requested its removal from the visible picker.

Battery, placement and temperature have separate badges. Case charge sits
below the product artwork. The native ANC toggle shows its confirmed state
and in-place progress. Translated text uses the shared IranSans resource
when the app is in Persian. The 360 Audio card reports availability.
GalaxyBudsClient can read motion data over Bluetooth. At the reviewed
[upstream revision](https://github.com/timschneeb/GalaxyBudsClient/blob/da9da2783f865b97c560e78c5153bc0228c72674/GalaxyBudsClient/Platform/SpatialAudio/SpatialAudioSinkFactory.cs),
the spatial playback sink is implemented on macOS and the Windows fallback
has no audio output. The Mizon panel does not claim that sensor activation
alone spatializes playback.

Run the headless OutputVolume and MCP Access suites for protocol, command,
switch and cancellation coverage. The TrackAudio console suite has an
opt-in `--watch-accessories` read-only hardware check. Physical controller,
Narrator and visual rendering require manual verification.
