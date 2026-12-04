# Playback device shortcut details

2026-12-04 · Windows UI · Codex · `codex/headset-panel-trim-dec4` from `a075acf`.

The earbud shortcut now places the product artwork and charge and placement badges directly on the flyout. It keeps both sides, the case reading, and the ANC and spatial audio controls. Device rows and Xbox headset details no longer show an estimated signal level. Narrator's row name includes the remaining battery and volume readings. The output menu reserves space for the device switch indicator and continues to size itself to the device names.

The optional raw RSSI and temperature fields still serve approved track detail MCP readers. Radio discovery already supplies that bounded snapshot. The display-only conversion to an estimated signal percentage and its localized labels were removed.

Verified the two XAML files, the remaining elements and both localized resource tables. The .NET 11 Release BluetoothAudio suite passed. The isolated MCP Access suite passed all 436 assertions, including headset telemetry and consent. Its existing CS8602 warning is in MusicDetailsTests. Physical controller, Narrator and rendered appearance were not exercised in these checks. Full WinUI build and publication belong to the combined audio change.
