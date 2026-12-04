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

AirPods ANC and head tracking use AAP over Classic L2CAP PSM `0x1001`. On
Windows build `26340`, `SOCK_SEQPACKET` returned `10044` at socket creation.
`SOCK_STREAM` created an L2CAP socket, but native Winsock `connect` returned
`10050` on the connected AirPods Pro 2 USB-C, with either the PSM or the AAP
service UUID in `SOCKADDR_BTH`. The paired AirPods' AAP PnP node had no
bound profile driver. The documented Win32 socket path is RFCOMM and the
documented L2CAP connection path is the Bluetooth profile-driver API.
The .NET-only picker leaves the AirPods ANC and head-tracking controls
unavailable. The same controls still use Samsung's existing RFCOMM path.
See the [Winsock Bluetooth documentation](https://learn.microsoft.com/en-us/windows/win32/bluetooth/bluetooth-and-socket),
[Windows L2CAP profile documentation](https://learn.microsoft.com/en-us/windows-hardware/drivers/bluetooth/creating-a-l2cap-client-connection-to-a-remote-device),
[WPods adapter architecture](https://github.com/FPNDev/wpods#what-setup-changes),
and the [AirPods Pro 2 USB-C protocol reference](https://github.com/librepods-org/librepods/blob/main/docs/AAP%20Definitions.md).

In a second live BLE check, the close-to-open case transition produced a
public `07 19 01` report with both earbud levels and case level. A scan while
the AirPods were connected found two BLE advertising addresses overall.
Neither identity matched the selected Classic address or resolved through
`BluetoothLEDevice.FromBluetoothAddressAsync` to a paired BLE endpoint in
the same Windows device container. Windows exposed zero standard GATT Battery
Service interfaces and zero HID entries for that container. BLE decoding
works on the Pro 2 USB-C in the physical case test. The missing association
between the BLE report and the paired device prevents automatic readout for
the selected headset. [Public proximity packet layout](https://github.com/will-ch-h/librepods-windowsbridge/blob/main/Proximity%20Pairing%20Message.md).

Track contributor buttons pass the displayed portrait to the existing artist
profile Connected Animation. The active track also shares its loaded
contributor IDs and navigation through existing track MCP permissions.
On-device animation appearance and Xbox controller hardware were outside the
headless checks. The AirPods protocol fixture checks the BLE packet, address
identity, missing data and unavailable controls. The USB-C Pro 2 was identified
on the local machine. The in-app watcher did not receive a report that met
its paired-device identity check. The case scan was a separate .NET probe.

## Signed USB/IP hardware proof

With explicit permission for a temporary test of the active Intel `8087:0026`
radio, the Microsoft-signed `usbip-win2` 0.9.8.1 UDE and filter packages were
verified against the distribution pinned by WPods. A .NET 11 NativeAOT test
process opened the virtual controller, attached the radio over loopback using
the driver's IOCTL, and opened AAP on the paired AirPods Pro 2 USB-C. The test
used the upstream C# radio transport outside the repository. It ran without
registering the WPods Windows service or invoking the USB/IP command-line
client for attach. [Pinned driver asset](https://github.com/FPNDev/wpods/blob/30dc36db1c45aa4dbdfea1dbe67354eba6bac6ef/native/fetch-usbip.ps1) ·
[Driver release](https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1).

The paired headset reported all three battery components over AAP and
acknowledged the requested listening-mode change. The first sensor request
produced no motion samples. A repeat with the upstream RTBuddy capability
negotiation and alternate start format produced 852 decoded orientation
samples, including 92 showing movement. These runs verified the
headset side of spatial audio. The live 360 mix in the Mizon player remains
unverified. [RTBuddy implementation reference](https://github.com/Untrosss/HeadTracker).

Installing the extension with a global device update returned `3010` for
the USB hubs. Staging the filter package and applying the UDE package only
to the temporary virtual controller allowed the test to run without a restart.
The test supervisor verified restoration of the original Intel driver and
removed the temporary USB/IP packages. [PnPUtil return codes](https://learn.microsoft.com/en-us/windows-hardware/drivers/devtest/pnputil-return-values).

The app's release path still requires a design for radio ownership and
recovery. The modified radio depends on the relay process while it is bound
to WinUSB. Exiting that process removes the virtual radio, and a process
that terminates unexpectedly cannot restore its own device binding.
