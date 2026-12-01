# Match Mac music suggestion haptics and synchronize RGB

- Owner: Codex
- Date: 2026-12-01
- Windows baseline: 7c2097bb82238a9a64f520e21ffe6fe4de29f311
- Mac reference: [26f04ac on the experimental branch](https://github.com/Shahesmaeili/Mizon.Apple/commit/26f04ace94d24fde21f5a481fcc38794ba4d9380).
- Scope: music suggestion pointer lifecycle, the existing RGB.NET OpenRGB
  output, typed WinRT haptics and source-linked verification.

Mac's 14 movement steps and 30 ms cooldown share the same pulse clock with
the 40 ms hold timer. Sustained pulls above 45% use the Mac interval curve,
short releases pulse according to their current strength, and the sampled
tear plays a level-change pulse and stops recurring feedback. The native
Windows adapter maps these to supported device waveforms. It accepts a
recently used haptic pointer through InputHapticsManager and keeps its
controller through the stationary phase. The existing Windows target
now uses the 26100.87 .NET projection to compile the API with an OS and
availability check.

The RGB overlay uses the real pointer position, visual shockwave clock,
shadow and shared pulse state. It runs through the existing RGB.NET and
OpenRGB worker with latest-frame coalescing. A compatible keyboard gets
a spatial wave and single-zone devices get the pulse and shadow. Static
per-LED controllers join cloud playback while in their existing Static
mode. Direct-mode controllers continue to receive the music waveform.
Completing or canceling the drag clears the overlay, restores the most
recent playback color or the initial LED values, and stops its timer.
The scoped MCP suggestion action and Xbox activation still open the same
card directly. Direct opening can cancel a captured pointer gesture.

## Verification

- Built the .NET 11 x64 WinUI application with nullable warnings as errors.
  Unrelated pre-existing Windows API, WrapPanel and CsWinRT warnings remain.
- The ASUS TUF Gaming F15 FX507ZC4 running Windows 11 build 26340.10032
  exposed the native haptics API. Its device-presence check returned false,
  so this machine can verify the silent path for its ASUS Precision Touchpad.
- The existing OpenRGB server exposed a Razer DeathAdder, Razer DeathStalker
  and the one-zone ASUS keyboard in Static mode. The production RGB worker
  sent frames to all three. Device readbacks confirmed differing keyboard
  values, restoration of the prior LED colors, owner replacement and
  restoration of the latest playback color after the cloud overlay.
- The production particle and feedback harness passed 206,860 assertions
  under .NET 11 and x64 NativeAOT. A separate x64 NativeAOT application
  ran the same RGB device checks and WinRT capability probe.
- The standalone WinUI fixture exercised a native composition-frame tear,
  stationary-hold timer, release, shared direct opening, reduced motion,
  viewport changes and teardown of the widget's feedback and drawing resources.
- The existing scoped MCP suite passed 386 service assertions and the
  controller navigation suite passed 70 synthetic assertions. Physical
  trackpad feedback, a physical Xbox controller and Narrator require hardware
  or accessibility verification outside these tests.

## Keyboard cadence follow-up

Baseline: 8fa5175be477f52618611a343420be66cda96d16.

The OpenRGB worker paces each physical controller and samples the newest
render state when it is due. Per-key boards use a 40 ms minimum interval
and a wider wave whose reach follows the distance from the grab point.
Single-zone boards use a 90 ms interval and a rounded pulse with a longer
rise and fade. A release or cancellation still restores the original or
current playback color immediately through the shared worker.

In the same 60 Hz scripted gesture, OpenRGB color readbacks changed every
45 ms before and 47 ms after at the median on the Razer DeathStalker V2.
The median interval on the ASUS TUF keyboard moved from 50 ms to 95 ms.
The number of observed ASUS changes in the 1.45-second measurement window
went from 30 to 15. Both devices returned to their starting colors.
The readbacks measure the OpenRGB controller state, and the model checks
cover the visible wave's outward travel, including an off-center tear.
The .NET 11 and NativeAOT model harnesses passed 206,864 assertions,
the scoped MCP suite passed 386 and the controller navigator passed 70.
The NativeAOT controller probe also measured roughly 46 ms on Razer and
93 ms on ASUS and confirmed restoration on both devices.
