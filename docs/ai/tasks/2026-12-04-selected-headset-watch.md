# Keep the selected headset connected between picker visits

The Windows track details page owns its selected Galaxy Buds status watch for
the page lifetime. Opening the picker reads the same model instance, including
wear, charge, ANC, and the most recent case report. Closing the picker keeps
receiving changes and preserves the observation time. After a disconnect,
selection change, or page exit, closed watches cannot update the new selection.
An ANC command submitted while the picker was open can receive confirmation
after it closes. Selecting another output or canceling the command still stops it.
The existing 360 playback owner supplies status through its sensor session and
survives page navigation.

With the picker closed, a selected Bluetooth device using standard battery
telemetry is refreshed on the 15-second schedule. Its Windows queries target
its container and skip advertisement sampling. Other rows expire independently
after 30 seconds. The accessories panel keeps its existing native actions,
localized UI, controller mappings, and scoped MCP permissions.

The Release OutputVolume fixture exercises the native OS watcher and read-only
volume enumeration with synthetic accessory drivers and writes. Run its
`--accessory-lifetime` scenario for five rapid reopens, hidden notifications,
spatial ownership, selected-only polling, stale callbacks, and teardown using
synthetic endpoints. The task was implemented in the Windows repository on
`codex/persistent-output-accessory-dec4` from `cef7718`.
