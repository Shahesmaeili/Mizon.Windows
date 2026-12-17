# Hardware RGB brightness

Owner: Codex. Branch: codex/hardware-rgb-brightness. Base: 705469a.

Mizon keeps the RGB.NET OpenRGB provider for color and uses the documented
OpenRGB protocol 4 UpdateMode write for the active mode's hardware brightness.
The existing OpenRGB.NET 3.1.1 dependency does not expose a brightness
argument on UpdateMode. No settings or hardware mode are saved. The output
worker preserves the mode data, reuses the packet and restores the captured
brightness when it releases the controller normally.

Pause reaches each controller's reported maximum. Playback uses the smoothed
waveform envelope mapped onto the controller's real range. Duplicate steps
are skipped and controllers with coarse ranges have a slower write cadence.
Color brightness remains the fallback for controllers that lack the capability.

Only RGB.NET.Devices.OpenRGB is a direct dependency. Its existing transitive
OpenRGB.NET version remains 3.1.1. The Asus and Razer providers were unused.

A live protocol readback check exercised the connected ASUS TUF keyboard
(1 to 3), Razer Deathstalker V2 keyboard (102 to 255) and Razer Deathadder
mouse (40 to 100). All original brightness values were restored and read back.
The check used the same production writer without interacting with playback
UI or changing saved profiles.

OpenRGB color readback matched the pre-test values for all three devices.

Follow-up: controllers with five or fewer hardware increments keep their
brightness at the hardware maximum. Their waveform envelope is applied to RGB
channels; pause applies unscaled yellow. Fine-grained controllers keep hardware
waveform modulation. Original hardware brightness is restored on release.
