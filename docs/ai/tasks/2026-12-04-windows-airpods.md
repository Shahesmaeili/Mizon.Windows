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

## Mizon entry point and process-termination recovery

The Mizon executable handles its scoped AirPods recovery mode before single-instance
registration and WinUI initialization. The Windows App SDK generated bootstrap,
deployment, registration-free WinRT and compatibility helpers run in their
existing order from the normal graphical entry point. This lets the recovery
command work even before package activation. The built Mizon.exe returned the
expected argument-validation exit code from an unpackaged launch.
The mode binds a recovery lease to a live
instance of the same executable, the same Windows session, and the original
process creation time. Before acknowledging readiness, it identifies the exact
physical Intel 8087:0026 adapter and snapshots the installed Bluetooth INF. Its
recovery path runs on owner-process exit (including forced termination) or an
orderly release. Restore selects the original INF and checks the resulting
driver, Bluetooth setup class, and started state. It runs with administrator
rights, and does not install a user-mode Windows service. No app startup path
enables takeover automatically.

The .NET 11 NativeAOT recovery fixture compiled the production recovery and PnP
sources. It rebound the selected Intel adapter to WinUSB, forcibly terminated
only its owner process, and verified restoration to BTHUSB with the original INF
and a healthy device. The installed Mizon session was left running. The worktree
had insufficient space for a full build on D:, so the WinUI Debug x64 build was
verified in an isolated checkout on C:.

## AirPods Pro 2 USB-C and player verification

- The codec fixture checks exact left/right/case charge, truncation,
  preservation of the case observation time, and listening-mode acknowledgments.
  The existing stereo DSP fixture passed as well.
- The live USB/IP fixture received 853 decoded orientations (71 with movement)
  and confirmed a listening-mode change. Both earbuds reported exact charge.
  A live case percentage was available in the prior open-case run.
- A player check linked the production Mizon AudioPlayerService and delivered
  live motion frames from the paired AirPods to its fixture. On the first run,
  starting the AudioGraph failed with AUDCLNT_E_RESOURCES_INVALIDATED
  (0x88890026). The retry, which selected the stereo endpoint after the first
  motion reading, could not obtain a usable AirPods stereo endpoint in time.
- The same Mizon player rendered to those AirPods on the original Windows
  driver. The process-loopback capture measured 1,505 ms of stereo playback
  with no silent or missing PCM interval on the native path.
- After each temporary test, the original Intel driver was verified and the
  temporary USB/IP packages were removed. The live test transport used
  upstream C# sources in a private fixture outside the repository. No WPods
  Windows service, test-signing, unpairing, or removal of hidden Bluetooth audio
  endpoints was used.

Normal app battery, ANC, and spatial controls are pending the in-process radio
transport and an end-to-end pass with stereo output active on the virtual radio.
The published checkpoint contains the recovery entry point, packet codecs and
verification fixture; it does not advertise any new AirPods controls via UI or MCP.

## USB/IP stereo and shared player follow-up

The hardware fixture now discovers the actual AirPods stereo endpoint under
the temporary USB/IP controller before opening AAP. An accepted AVDTP START
only establishes signaling, so the fixture requires measurable process-loopback
PCM before it opens the accessory channel and starts the head-tracking check.

The virtual-radio tests reproduced the following on the paired Pro 2 USB-C.

- One ordered run opened the A2DP endpoint and decoded 2,036 physical
  orientation samples, including 544 showing movement. Both buds supplied
  exact charge and acknowledged the listening-mode request. The loopback
  capture did not contain usable playback audio in that run.
- A separate isolated Raw AudioGraph advanced its decoder for 4,020 ms and
  produced 396 non-silent packets out of 399. The wearer confirmed hearing
  the test signal. The production graph returned zero active PCM packets in
  the equivalent loopback-only run even with Raw mode selected and a 48 kHz
  graph. A repeat with a temporary file tap sometimes advanced briefly and
  then stalled. The standalone Raw direct and submix graphs advanced steadily
  on the same virtual endpoint, including prepared and initially muted inputs.
- The native Windows driver remained a reference path. The shared player
  rendered 1,505 ms of stereo with no missing or silent interval after the
  original adapter driver was restored.
- An attempt to select the inbox Bluetooth INF exclusively on the virtual
  node did not yield a compatible generic driver. The experiment ended and
  the tested radio was restored. The source checkpoint retains the ordinary
  recovery mode.
- Every run ended with the original Intel BTHUSB driver verified and the
  temporary USB/IP packages removed. The short Bluetooth menu disappearances
  coincided with driver takeover and restoration.

The .NET 11 AAP session attaches to the exact selected device container in the
existing playback accessory driver. Precise battery information, acknowledged
listening modes, head-motion samples, and disconnect cleanup use the same
driver operations as the picker and its existing scoped track-details MCP
contracts. Tests cover a different device, exact partial battery, mode
acknowledgment, motion, and disconnect. The scoped MCP dispatcher suite passed
455 assertions. The shared stereo DSP and NativeAOT protocol fixtures passed.

The advanced session still needs a release transport and a green continuous
stereo run through the production graph on USB/IP. The private physical test
used an external C# source fixture and the Microsoft-signed kernel driver.
The checkpoint remains on the feature branch pending that end-to-end result.

## In-app radio evaluation

The opt-in .NET 11 Debug build uses the same WinUI executable for its
interactive radio lease and elevated recovery mode. It stages the pinned
Microsoft-signed USB/IP packages and creates one temporary controller. Ordinary
output selection, state reads and MCP calls do not request elevation. The
normal release build keeps this opt-in path inactive. The private overlay is
generated locally from the pinned GPL-3.0 WPods source. No upstream C# files
from the overlay are distributed in this branch.

The paired headset reached its virtual Windows A2DP endpoint in both packaged
WinUI attempts. The first attempt failed during output selection, before AAP.
The second connected the headset controls to the selected player output.
The in-app playback measurement was interrupted. Continuous stereo, exact
case charge, confirmed ANC changes and live head tracking in the same WinUI
playback interval remain unverified. The first-run picker now prioritizes the
exact prepared stereo endpoint ahead of other profiles in its device
container. The Raw graph checks for clock progress before starting the track
and reopens a stalled candidate. Existing observed quanta, stereo, seeking,
fade and routing fixture results apply to the production-source tests.

Read-only inspection of installed WPods 0.4.5 on the same host found
`WPodsService` running under LocalSystem with an automatic start. The
[upstream installer](https://github.com/FPNDev/wpods/blob/06671c10a2beb8c8179cb21a697dad31a618c5e8/installer/WPods.iss)
requests administrative rights once. The service keeps the virtual radio
alive independently of the visible app. The experimental Mizon path uses an
interactive lease instead. It rejects a controller already present before
provisioning any temporary drivers and does not register a persistent
service. Installing both radio owners on one adapter is outside this test.

## Installed service check

On the development PC, WPodsService was stopped and set to Disabled.
Its existing signed controller had no active or persistent imports.
The .NET 11 NativeAOT Mizon service reused that controller and started
under its own registered service account as the single radio owner.
The ordinary WinUI package saw the resulting stereo endpoint. A
standard-user protocol check authenticated to the installed service.
The real AirPods sent exact battery for
both earbuds, confirmed a listening-mode change and restoration, and
sent 212 valid orientation samples during approximately 103 degrees of
physical movement. The case had no valid percentage while both buds
were being worn.

The real track page could not select the AirPods stereo endpoint.
An independent shared WASAPI Initialize and both Raw and Default
AudioGraph returned 0x8889000F for that paired endpoint after reconnect.
On the same controller, the Buds3 stereo endpoint opened and its Raw
graph advanced. The available hardware evidence localizes the observed
failure below Mizon's player pipeline to creation of that Windows audio
endpoint. It does not establish a failed USB transfer or a driver root cause.
Restarting only the selected A2DP device returned Win32 3010.
Continuous AirPods stereo, in-app 360 Audio and post-reboot startup must
be verified separately.

## Recovery after Windows restart and 44.1 kHz playback

The approved restart left the adapter on WinUSB. The original service then
exited with code 31 because it could not capture a native binding. The
service now records the original INF before switching and recovers that
binding before any new takeover. The updated installed binary started from
the actual post-reboot WinUSB state using the previously verified Intel INF.
WPods stayed stopped and disabled. A second full boot was not used for this check.

After recovery, Core Audio reported a 44,100 Hz stereo endpoint. Shared
WASAPI and Raw AudioGraph both opened. A 15-second process-loopback capture
of Arezome in the real WinUI player produced 1,497 packets with zero timestamp
gap. Both channels had signal in 1,494 packets. The longest interval with
silent PCM was 30 ms.

The installed service subsequently read a valid case charge of 43% while
one bud was in the open case. With both buds worn, the normal WinUI
accessory panel connected without an administrator prompt and rendered
individual left and right percentages.

The head-tracked path now creates its input and tap at the graph rate
and scales timing and DSP coefficients at both 44.1 and 48 kHz. The
impulse-delay regression and existing stereo DSP checks passed.

## Automatic accessory connection and the shared headset panel

The selected AirPods Pro 2 USB-C stereo graph now opens the enrolled headset
through the installed Mizon service. The player retains that pipe across
picker closes and page changes. Switching output cancels and drains the old
client before starting the next one. WinUI has no manual connect/disconnect
control, and a quiet, live AAP session no longer loses its last confirmed
telemetry after the regular battery freshness window.

The AirPods panel uses the existing per-earbud badges for placement and
battery. The AAP decoder combines wear reports, explicit primary-bud changes
and physical battery identities. Charging and placement are independent,
so an earbud can be both in its case and charging. An unavailable case
immediately shows its last measured percentage as last known. Protocol
references: [LibrePods AAP notifications](https://github.com/librepods-org/librepods/blob/main/docs/AAP%20Definitions.md#ear-detection)
and [WPods's role and battery handling](https://github.com/FPNDev/wpods/blob/06671c10a2beb8c8179cb21a697dad31a618c5e8/src/WPods/Core/Aap.cs).

The AirPods listening modes are native, directly selectable buttons in the
picker. Mouse, keyboard and directional focus use the same command path.
The panel highlights the device-confirmed mode and displays progress while
it waits. The existing MCP track read scope reports each side's placement
and optional charging bit. Existing headset-control permission still gates
mode changes.

In the 1.0.0.7 hardware build, Arezome played on the paired AirPods,
the panel reopened with the same connection and per-side readings,
and the player reported 360 Audio on. A 15-second process loopback with
360 Audio enabled measured 1,498 stereo packets, 1,495 with signal in both
channels, no gap between packet timestamps and at most 30 ms of silent PCM.
The NativeAOT service and development API retained their original PIDs.

With 1.0.0.8 the real picker confirmed a pointer-driven change from Adaptive
to ANC. Inserting the left bud into its open case also produced exact charge
on that side and a live case reading. AAP wear packets need their own
notification setup. The service now negotiates features, waits for the
initial settings window and enables wear detection after subscribing.
The wait and setting are run only once in an accessory pipe session.
Selecting Off enables that mode on the enrolled AirPods before requesting
it. Both actions are scoped to the existing approved headset and pipe.
NativeAOT service fixtures passed command order, ACL framing, identity
rejection and cleanup.

After a live service update, Windows re-enumerated the AirPods as a 48 kHz
endpoint. Shared WASAPI, Default and Raw AudioGraph all produced
0x8889000F on AirPods even as the Buds3 endpoint opened at 48 kHz.
A restart of just the selected MMDevice completed but did not recover
the endpoint. Restarting its A2DP profile returned 3010 (reboot required).
The user approved one reboot for recovery and physical verification.

### Post-reboot recovery check

The protected NativeAOT service started automatically after the approved
reboot and WPods stayed disabled. The AirPods Raw endpoint initially opened
with stereo at 48 kHz and advanced 132 quanta in 1.3 seconds. The failure
subsequently returned both in WinUI and in a new independent WASAPI process.
The user approved removing and pairing only the AirPods. Windows confirmed
the new pairing and exposed its stereo profile, but that profile still
returned 0x8889000F. The same WinUI picker successfully switched between
the laptop speakers and Buds3, and Buds3 was restored as the active output.
The development API again answered HTTPS on port 5128.

The real accessory transport reported charge and case state, but no confirmed
wear or primary-role frame was observed during the sampled physical transitions.
A separate hardware probe received the device's ANC state but did not receive
an acknowledgment for Off. The recorded PCM continuity is specific to the
earlier stable route and does not verify end-to-end playback after the
recurring Windows stereo endpoint failure.

### Recovery with the Windows playback endpoint selected

The user removed both AirPods from their case and selected them as the
Windows playback device. A fresh independent WASAPI process then opened
the same physical AirPods endpoint. Raw AudioGraph rendered two channels
at 48 kHz and advanced 133 quanta in 1.3 seconds. The older WinUI build
already open in Visual Studio selected the AirPods and played Arezome.
Its 15-second process loopback contained 1,497 stereo packets with no
timestamp gap and at most 30 ms of silent PCM.

In the updated WinUI build, a fresh explicit switch from laptop speakers
to those AirPods succeeded. The picker automatically opened the accessory
connection and read both earbud percentages. With 360 Audio on, the
15-second process loopback contained 1,497 packets, 1,487 with signal
in both channels, zero timestamp gap and at most 30 ms of silent PCM.
The device did not acknowledge a change to Transparency during that
test, and no wear report was observed in the sampled session.

The existing Visual Studio source location was updated on a separate
local branch at this verification branch's revision. The original source
branch and the user's two unrelated local edits were preserved. Debug x64
built successfully using the checkout's existing dependencies. Only the
older WinUI process was detached from the debugger. The development API
remained attached to the same Visual Studio session and was not restarted.
