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
