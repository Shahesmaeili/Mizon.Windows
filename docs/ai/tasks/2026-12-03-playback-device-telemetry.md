# Track playback device readings

The Windows track detail page owns this change. The integration base was
`3087deb512d682f1f174031e5219d0992ad9547e`. Server and SDK contracts are unaffected.

## What changed

The old page waited for track loading and a paired-device Bluetooth scan before displaying Core Audio volume. It treated missing data as a failed read. It also matched batteries by display name and sometimes used the minimum of several cells, which could substitute an external battery for the earbuds.

The page now starts its render watcher on entry and reads each endpoint independently. Opening the picker refreshes volume immediately. A pending read and a confirmed failure have distinct UI states. A transient failure preserves the latest known volume and reads predating a slider write cannot overwrite the user's change.

Battery services are correlated to a render endpoint's physical device container. Bluetooth SIG presentation descriptors identify the sides. Devices with one verified device-wide reading get one icon. Known earbud pairs retain separate icons when a reading is missing. Opening the picker can briefly sample passive BLE advertisements whose address and address type match a paired radio on the same physical device. Only fresh RSSI is used. The signal percentage in the tooltip and accessible description is an estimate on a −90 to −50 dBm scale. Both descriptions include the raw measurement.

The picker samples Bluetooth at most once per 15-second interval while displayed in the normal steady state. Page exit and closing the picker cancel pending radio work. The previous application-start battery diagnostic was removed.

## Verification

On the connected Galaxy Buds3, the two Battery Services identified left (`0x010D`) and right (`0x010E`) and reported 93% and 94% in an uncached read. An external cell (`0x0110`) was excluded. The same headset supplied a fresh BLE signal and the built-in speakers had no Bluetooth tags. Measurements are snapshots and vary over time.

A combined run opened the production picker view model with both real readers on a Windows dispatcher. The playback switch was a test double to preserve the audio route. Selected volume reached 55% at 65 ms. The two buds then reported 92% and 94% and a fresh −57 dBm signal at 1,508 ms. The second reading did not gate the first.

- `Mcp/Mizon.Windows.OutputVolume.Tests` exercises the production watcher, volume state and native endpoint reader. With a deliberately stalled Bluetooth reader and a playback test double, initial selected volume arrived in 40 ms on .NET 11 Release and 39 ms with x64 NativeAOT. These timings end at the view model.
- `Mcp/Mizon.Windows.BluetoothAudio.Tests` checks the SIG battery roles, missing or conflicting data, zero values, address types, RSSI freshness and cancellation. Its optional `--live` flag reads connected outputs without changing them.
- MCP reuses the active track detail grant. Its isolated access tests cover different earbud values, a real zero and missing data after an output change. Radio addresses, endpoint IDs and device names are excluded from this contract.
- Headless bilingual row checks cover missing metrics, mute, real zero, independent sides and RSSI formatting. Visual layout, spoken output and physical controller navigation have not been verified on hardware.

Reference specifications are the [Bluetooth Battery Service](https://www.bluetooth.com/wp-content/uploads/Files/Specification/HTML/BAS_v1.1/out/en/index-en.html) and [Windows Bluetooth LE advertisement RSSI](https://learn.microsoft.com/en-us/windows/uwp/devices-sensors/ble-beacon).

## Device picker follow-up

The picker uses compact icons and percentages for volume, charge and signal.
The signal badge sits eight DIPs after the device title. The flyout fits the
longest title plus space for the badge and stays within the window budget.
Tooltips and the radio button's accessible name carry the readings.

The device watcher correlates Bluetooth render profiles by physical container
and PnP parent. The picker prefers the non-hands-free output for media and
reads volume from that endpoint. Windows on this system exposed four render
endpoints for three physical outputs. The two Xbox entries were A2DP and HFP.
An endpoint being recreated receives one bounded native retry. If audio graph
creation still fails, the current graph keeps playing.

With the real playback engine and a muted generated track, four successive
switches to the Xbox stereo output advanced the timeline. One attempt to switch
to Buds3 while both headsets were connected returned Windows
`AUDCLNT_E_UNSUPPORTED_FORMAT`; playback on the prior route continued.
Physical button controls, spoken Narrator output and rendered layout were
outside the automated checks.

The connected Galaxy Buds3's exact Bluetooth PnP product identity provides
two battery slots before GATT responds. The paired LE Battery Service can
still be read during a short A2DP state transition. The picker retains the last
confirmed percentage for each side for up to 30 seconds. An expired or
unavailable value is shown as a dash on that side.

Opening Xbox while the Buds3 graph was alive reproduced
`AUDCLNT_E_ENDPOINT_CREATE_FAILED`, and the same sequence reproduced in the
opposite direction. The destination opened successfully immediately after
disposing the old graph. For Bluetooth-to-Bluetooth changes, the player
captures the current position, releases the old graph, and reopens the
same recording on the requested endpoint. It restores the prior route and
play state if the next endpoint fails. The internal speakers are never
used as an intermediate output.

[Windows Bluetooth Classic audio profiles](https://learn.microsoft.com/windows-hardware/drivers/bluetooth/bluetooth-classic-audio)
