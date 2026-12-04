# AirPods and track contributors on Windows

The playback picker uses the same accessory interface, native layout and
scoped controls as other headsets. Windows identifies the AirPods by Bluetooth
product ID or Apple model number. Earbuds use their left and right product
renders and white is the published finish of these in-ear models. AirPods Max
has a representative product photo and an unspecified finish. An aggregate
Windows battery reading, when supplied, stays aggregate.

The .NET 11 AirPods reader uses the Windows BLE watcher for the selected
earbuds. It accepts Apple Proximity Pairing reports whose model, address type
and paired Windows device container all match. Reports carry coarse charge in
10% increments, with wear, charging and case information when present. A
nearby report with an address Windows cannot associate with that container
is ignored. The watcher follows playback-device selection across picker
dismissals and releases its subscription when the device or page changes.
Exception handling, expiry and null values use the existing playback-device
state and its scoped MCP read contract.

AirPods ANC and motion use AAP over Classic L2CAP PSM `0x1001`. The local
Windows socket probe returned `10044` for `AF_BTH/SOCK_SEQPACKET/BTHPROTO_L2CAP`.
The Win32 Bluetooth socket API supports RFCOMM. Windows exposes Classic L2CAP
to Bluetooth profile drivers. With the .NET-only constraint, the AirPods
picker leaves ANC and head tracking unavailable and has no separate process,
driver, installation step or WPods IPC. The same controls still use Samsung's
existing RFCOMM path. See the [Winsock Bluetooth documentation](https://learn.microsoft.com/en-us/windows/win32/bluetooth/bluetooth-and-socket),
[Windows L2CAP profile documentation](https://learn.microsoft.com/en-us/windows-hardware/drivers/bluetooth/creating-a-l2cap-client-connection-to-a-remote-device),
[WPods source reference](https://github.com/FPNDev/wpods/tree/30dc36db1c45aa4dbdfea1dbe67354eba6bac6ef),
and the [public proximity packet layout](https://github.com/will-ch-h/librepods-windowsbridge/blob/main/Proximity%20Pairing%20Message.md).

Track contributor buttons pass the displayed portrait to the existing artist
profile Connected Animation. The active track also shares its loaded
contributor IDs and navigation through existing track MCP permissions.
On-device animation appearance and Xbox controller hardware were outside the
headless checks. The AirPods protocol fixture checks the BLE packet, address
identity, missing data and unavailable controls. The USB-C Pro 2 was identified
on the local machine. This scan found no battery reading that could be tied to
the selected pair, so live charge, wear and case values remain unverified.
