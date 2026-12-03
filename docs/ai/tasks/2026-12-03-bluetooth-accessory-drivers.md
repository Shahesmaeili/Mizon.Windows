# Playback accessory drivers

`IPlaybackAccessoryDriver` handles accessory-specific reads and optional
commands. The picker selects a driver by the paired Windows Bluetooth
hardware ID. The Xbox Wireless Headset driver uses the Windows playback,
volume and battery information that the current Bluetooth connection exposes.
The Xbox-specific configuration interface requires a GIP connection and
`xboxAccessoryManagement`. This connection enumerates ordinary Bluetooth audio.

The Galaxy Buds3 driver reads the status and diagnostics frames over the
identified device's RFCOMM service. Its UI presents paired charging
levels, placement, voltage and temperature, plus the case charge. Zero
placeholder values for volts, temperature and case charge appear as missing.
The ANC control requires a known headset state and updates its displayed
value only after a response or notification confirms the requested state.
The track MCP read gives access to the bounded measurements without device
identifiers. The ANC command uses the same operation as the UI and requires
separate Headset control consent. The requested headset must be selected in
the open playback device picker.

Microsoft Spatial Sound provides host spatial rendering. Samsung's documented
360 Audio with head tracking requires a compatible Galaxy host or supported TV.
The Windows app has no equivalent rendering path for the Buds sensor yet.

Live Buds3 packets yielded separate charge levels, both placements and ANC
state. The diagnostic source returned 35 °C for each earbud on one sample and
placeholder zeros on another. Voltage and case charge were unavailable on the
tested firmware and connection state. Synthetic inputs validate nonzero
readings, separate placement, missing fields and frame checksum. Hardware
settings were left as found. Narrator output and physical controller focus
were not manually verified.

Sources for [Samsung's 360 Audio support](https://www.samsung.com/au/support/mobile-devices/activate-360-audio-on-galaxy-buds/),
[Xbox media and accessory specifications](https://www.xbox.com/en-us/accessories/headsets/xbox-wireless-headset),
[Windows GIP headset operations](https://learn.microsoft.com/en-us/uwp/api/windows.gaming.input.preview.headsetoperation),
and [GalaxyBudsClient's diagnostic protocol field layout](https://github.com/timschneeb/GalaxyBudsClient/blob/da9da2783f865b97c560e78c5153bc0228c72674/GalaxyBudsClient/Message/Decoder/DebugGetAllDataDecoder.cs).
