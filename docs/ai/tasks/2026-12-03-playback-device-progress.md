# Playback device shortcuts and headset models

Owner: Codex. Repository: Mizon.Windows. Base: c779ed2. Scope: track
details playback-device picker, Windows audio settings, and their MCP state.

The target output row, volume control and ANC toggle show progress during
their own actions. The selected output and ANC state reflect confirmed
settings. Slider input continues to coalesce changes from dragging or held
controller buttons. The controls retain their original focus behavior. Their
localized automation status reports pending operations.

Vendor diagnostics run separately from Bluetooth battery and signal discovery.
Buds3 status can populate charge, wear and ANC as soon as the first frame
arrives. The temperature and voltage query completes independently of the
standard scan. Reopening the picker can reuse fresh information. Closing it
cancels reads and pending ANC. Other device sessions cannot update the picker
with a cancelled or obsolete sample.

The Samsung driver supports the Galaxy Buds generations in GalaxyBudsClient's
model catalog, including first-generation RFCOMM framing, Buds+ color offsets
and the Buds Live ANC message. Color IDs identify both the model and finish.
Left and right product images sit inside the battery and wear readings,
with case charge below. Original Galaxy Buds use a model reference image
because that protocol has no color field. Unknown finishes reserve the
image space without choosing a color.

The Xbox card puts the product image on the left and playback telemetry
on the right. Wireless 1944, Wireless 2065 and Stereo 1984 each use a packaged
transparent image of that model. The two wireless images were cut out from
Microsoft's official renders with ImageGen. A generic analog or controller jack does not
identify the attached hardware, so it remains a generic output. Wired
Stereo Headset has no charging or Bluetooth status to display. See
[the image sources](../../../Assets/Headsets/LICENSE.txt).

Samsung 360 Audio requires a compatible Samsung renderer and is unavailable
in the Windows Bluetooth picker. The visible control reflects this status.

The source-linked fixture verifies model/finish decoding, Xbox identity
selection, independent status/diagnostic stages and the device switch,
queued volume and ANC lifecycles. Isolated MCP tests exercise the pending
flags and model metadata. The live Buds3 test received basic status in 753 ms
and diagnostic temperature in 1,963 ms, selecting the white image pair.
Physical Xbox variants, controller focus and Narrator require manual checks.

The current panel is a playback shortcut. Dedicated per-device configuration
belongs in the future Settings surface and can reuse the driver contracts.
The [WPods repository](https://github.com/FPNDev/wpods) is a source reference
for a future AirPods driver.
