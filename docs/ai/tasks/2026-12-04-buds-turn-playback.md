# Stereo playback during head turns

Codex integrated the Windows changes on `codex/buds-hold-continuity` from
`a075acf`. The affected production paths are the Windows player, its
headset shortcut and the existing permission-scoped track details surface.

The renderer keeps one full-band stereo pair through turns and automatic
recentering. The fractional-delay filter preserves treble when the required
ear delay falls between two PCM samples. Its sample-clock slew limit bounds
each ear's gain even when sensor reports arrive in a batch. Once a seven-second
hold has been verified, the playback clock advances the reference between
fresh reports and freezes it when the data ages out. The control worker can
restore the running decoder during an underrun even while another operation
holds the player lock. Seek, output replacement and teardown still synchronize
with that worker.

## Measured output

The .NET 11 win-x64 NativeAOT TrackAudio fixture ran on the Buds3 stereo
endpoint with per-process WASAPI capture. The orientations in these measurements
were synthetic. The live sensor did not start during the separate attempt.

| Check | Result |
| --- | --- |
| Three injected 320 ms producer stalls, two during player lock contention | Old route produced 270 ms of missing or quiet audio and 300 ms of wrong or missing source tone. Revised route measured 10 ms and 30 ms respectively. |
| Hold a 60-degree right turn, then return to the original heading | L/R difference +7.73 dB before recentering, 0.00 dB after, then −7.73 dB. The central 20–80% of the transition lasted 600 ms. The 13.8-second capture had no silent or missing interval. |
| Moving orientations on the Buds3 output | No measured missing or silent interval during 71.9 seconds. |
| 204 independent-channel PCM probes from 100 Hz to 20 kHz | Worst magnitude error after intentional attenuation was 0.0102 dB. The inactive channel stayed silent. |
| One abrupt 130-degree reversal, irregular frame sizes | Largest measured gain step was 1.47 dB per 10 ms in the DSP test. |
| Normal playback and stems | The NativeAOT track suite passed 64 repeated seeks and the disposal checks. |

These are digital measurements before wireless transport. They do not measure
acoustic output at the wearer's ears. The existing transport scope and headset
permissions continue to own their respective actions. See the [shortcut
changes](2026-12-04-playback-shortcut-details.md), [wear handling](2026-12-04-noise-cancellation-wear.md)
and [waveform timing](2026-12-04-transport-waveform-timing.md).

## Device readings

A read-only status check of the attached SM-R530 reported one-earbud noise
control enabled and both earbuds idle. The integration checks cover one
worn ear, both ears removed, and removal during the confirmation exchange.
The physical ANC setting was left as reported. The model-specific
[Samsung user guide, page 29](https://downloadcenter.samsung.com/content/UM/202507/20250715141035883/SM-R530_R630_UG_EU_Eng_Rev.1.4_250625.pdf#page=29)
describes intensity adjustment for Buds3 Pro.

The selected device's first status reached the reader in about one second.
During this 26-second observation, the headset supplied no fresh case charge.
Live status and extended status can deliver that reading independently of
ear placement. An observed value updates the shortcut immediately and can
be reused for 30 minutes in the process, keyed by physical Bluetooth
container and labeled as last reported. Reopening or receiving diagnostics
does not extend its original retention. The Release and win-x64 NativeAOT
case tests checked two identical models, expired data and packet delivery
before the rest of the diagnostics were available.

The case badge now reflects the case's own charging bit in fresh Galaxy
Buds status packets. The cached percentage can outlive that bit. Release
and win-x64 NativeAOT tests cover independence from left/right charging,
expiry and disconnection. A physical charging transition was unavailable
during this run.

A live Xbox Wireless Headset reported 50 percent battery. Windows supplied
no charging property for its container and no BLE Battery Service was
available. Its shortcut therefore showed no charging indicator. See the
[Xbox telemetry checks](2026-12-04-xbox-charging.md) and the
[playback picker placement checks](2026-12-04-audio-output-popup.md).
