# Mizon AirPods Windows service

`Mizon.AirPods.Service.exe` is a separate .NET 11 Windows service. Windows
starts it with the permissions needed to manage the enrolled adapter. WinUI
runs with ordinary user permissions. Closing WinUI disconnects its accessory
session and stops the head-motion feed. Stereo remains available because the
service keeps the virtual radio running.

The service owns one physical Intel USB Bluetooth adapter and one paired
AirPods Pro 2 USB-C. The validated Intel hardware ID is `8087:0026`.
The enrolled Windows account can connect through the local named pipe.
The pipe rejects remote clients, checks the headset identity and accepts
only the enumerated AirPods accessory commands. The client verifies the
registered Windows service PID. Windows still owns stereo playback, pairing
and link encryption.

## Private hardware evaluation

The enabled service requires the pinned private build inputs described in
[the AirPods task note](../docs/ai/tasks/2026-12-04-windows-airpods.md).
Prepare the sources outside the repository. The transport is based on GPL-3.0
WPods source and this private executable is for local evaluation. The service
uses the prebuilt Microsoft-signed USB/IP packages for x64 and ARM64. It adds no C or C++ sources
to Mizon. A build without the private inputs can exercise the pipe protocol
but exits without starting a radio.

```powershell
./Integrations/Audio/AirPods/Transport/PreparePrivateRadio.ps1 -UpstreamCheckout <wpods-checkout> -OutputDirectory <private-source-directory>
dotnet publish AirPodsService/Mizon.AirPods.Service.csproj -c Debug -r win-x64 -p:MizonPrivateAirPodsSources=<private-source-directory>
& '<publish-directory>/Mizon.AirPods.Service.exe' --check
```

On Windows on Arm, publish the service with -r win-arm64 -p:Platform=ARM64.
The installer checks the native machine type before registering the service.
The [ARM64 USB/IP 0.9.8.1 release archive](https://static.ossign.org/signed/usbip-win2/USBip-0.9.8.1-arm64-release-attestation-drivers.zip)
contains signed filter and controller packages. ARM64 build support does
not extend enrollment beyond the validated Intel USB hardware ID.

The installer needs one Windows administrator confirmation. Before installation
the selected adapter must be healthy on its original driver. An installed
WPods service must be stopped with startup set to Disabled. Mizon can reuse
the existing signed USB/IP controller when it verifies that the controller
has neither current nor persistent imports. Record the intended Windows account's SID and the paired AirPods
Classic Bluetooth address. The installer copies the published NativeAOT binary
to Program Files, registers automatic startup and leaves the first start to
Windows or the administrator.

```powershell
./AirPodsService/Install.ps1 -PublishedExecutable '<publish-directory>/Mizon.AirPods.Service.exe' -OwnerSid '<windows-account-sid>' -AdapterInstance '<physical-intel-device-instance>' -AirPodsAddress '<12-hex-digits>'
```

After startup, connect the paired AirPods in Windows if needed. Once their
stereo output is active in Mizon, the player automatically connects to the
service for battery, listening mode and head motion. The accessory connection
continues across track changes and with the output picker closed. Switching
to another output frees the accessory connection. Use
`./AirPodsService/Install.ps1 -Remove` from an administrator shell to restore
the original Bluetooth driver and unregister the service. Setup and cleanup
operate only on the controller and packages staged for this lease. An existing
idle controller and its driver packages remain installed after Mizon stops.
The installed service keeps a small recovery record in its protected install
directory until Windows verifies restoration of the original driver. If
shutdown interrupts restoration, the next service launch reads that record
and recovers the enrolled adapter before starting a new session.

## Verification

`--check` exercises the service's Win32 named pipe, identity validation,
command allowlist, framed replies and cancellation of head tracking when the
client disconnects. It does not activate or install a driver or service.
Continuous stereo, case and both earbud charge, confirmed noise control,
motion and service stop/boot recovery must also be verified on the live
radio after WPods is removed.
