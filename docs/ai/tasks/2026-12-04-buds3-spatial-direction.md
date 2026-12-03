# Galaxy Buds3 head direction and playback continuity

December 4, 2026. Windows playback service, Samsung sensor decoder, picker
instructions, MCP description and TrackAudio fixtures. Base commit `e30418f`.

The [automatic centering follow-up](2026-12-04-buds-auto-center-stereo.md)
replaced the manual forward hold described in this historical test.

## What changed

The Buds3 GRV packet carries W, X, Y, Z. The previous decoder treated the
first number as X. Since permuting components preserves quaternion length,
the validity check and the old synthetic listener-property test both passed.
Replaying the wearer's guided turns through the previous player increased the
right ear by 2.50 dB at the right cue and the left ear by 1.50 dB at the left
cue, each compared with the nearby forward levels.

The decoder now reads the scalar first. At enable, the picker asks the wearer
to face forward and hold still. A short sequence of consistent observations
establishes forward and an estimate of yaw drift. The fit retries during
initial movement for up to 4.5 seconds of sensor reports. If it cannot find
a stable window, tracking starts from the original forward direction without
a bias estimate. The player keeps the calibration for the life of this headset
session. It does not learn away held turns or intentional slow movement.

Each incoming measured orientation wakes a single listener worker. Burst
reports coalesce. A timed wake checks for stalled input during playback, and
the worker sleeps during pause. All listener changes run outside the audio
quantum. The existing per-output ownership, synchronized stems, permission
scope, Xbox action and Narrator status remain in use.

Native frame completion notifications may arrive after the engine has already
played the samples. A bounded pool tolerates delayed notifications without
adding to the two-quanta native audio queue. The callback takes scoped WinRT
buffer references directly and releases them before returning. Reset and
teardown drain any callback already using the buffers.

## Verification

- Production-linked tests cover fixed scalar-first packets, off-axis headset
  mounting, setup movement, stops and reversals, sparse reports, 120 seconds
  of synthetic drift, held angles and a deliberate 0.35°/s turn.
- A simultaneous guided Buds3 run measured the physical sensor and the
  player's stereo output. After the right cue the right ear fell 3.70 dB;
  after the left cue the left ear fell 4.21 dB. The comparison used the
  adjacent forward holds after the voice cues ended. The sensor reported
  +57.0° and −51.2° during the turns. On the final return it still read
  +12.8°. There was no independent head-angle reference.
- The ear test captures only its own process through WASAPI. It plays an
  identical periodic signal in both channels through the selected endpoint.
  At 20° and 65° right, the right channel fell 1.77 and 4.11 dB relative to
  its forward level. At the opposite angles the left fell 1.68 and 4.02 dB.
  Both channels returned to their initial levels at zero. The checked-in test
  encodes the poses as scalar-first packets with an angled earbud mount and
  passes them through the production decoder and renderer.
- On the same Buds3 endpoint and signal, median first digital level change
  across four pose steps was 80.4 ms before and 66.2 ms after. Half-level
  response was 88.4 and 74.1 ms respectively. The old measurement used the
  NativeAOT fixture and this comparison used the revised Release JIT fixture.
  The final NativeAOT run measured medians of 57.8 ms and 64.3 ms.
  WASAPI timestamps exclude the Bluetooth audio link and acoustic delay.
- A separate muted Realtek run delayed returned buffers by 500 ms in an
  instrumented test build. The original implementation submitted 16 batches
  in 1.8 s with eight underruns. The revised implementation submitted 181
  batches with zero underruns. The managed-allocation delta measured within
  the steady rendering callback fell from 11,098 bytes/quantum to zero.
- In the final NativeAOT live soak, orientation remained available in all
  248 quarter-second checks. The longest quiet or missing digital interval
  in 64.86 seconds was 10 ms. The route test also exercised stem selection,
  seek, stop, next track, selection of the same output and switching 360 off.
- The NativeAOT playback and stem suite passed all 64 repeated seeks along
  with normal decoding, output fades, disposal and decoded-file cleanup.
- Full Windows x64 .NET 11 NativeAOT publication succeeded. The existing MCP
  service/access suite passed 436 checks with synthetic consent.
- Real hardware here was Galaxy Buds3. Phone-to-Windows acoustic latency and
  subjective sound quality have no controlled A/B measurement. Buds3 Pro
  and physical controller/Narrator use require separate hardware verification.

Run the Release or win-x64 NativeAOT TrackAudio fixture with
`--spatial-output-pcm --buds-output` for graded ear levels,
`--spatial-output-pcm --live-sensor --soak` for a 65-second physical run, or
`--buds-head-tracking` for route lifetime checks. The real-sensor checks
require both buds to be worn and the RFCOMM channel available.

## Smooth changes in ear level

The renderer interpolates from the current audible listener orientation to
the latest reported target along the shortest arc. A new sensor packet
retargets the current turn. The control worker advances an unfinished turn
even after an isolated packet. Both virtual speakers use the same listener,
so ear levels, arrival times and spectral cues move together.

The JIT fixture sent one sudden reversal from +65° to −65° and back on the
Buds3 stereo endpoint. The largest observed ear-level change per 10 ms fell
from 4.51 to 1.50 dB. Each ear passed through four or five intermediate level
bands and settled within 0.01 dB of its reference. In that run the digital
half-level response to the ordinary 20° and 65° pose steps was 82–89 ms.
Before interpolation it was 57–68 ms. These are digital measurements of
controlled steps; acoustic Bluetooth latency is outside the capture.
The NativeAOT ear test measured at most 1.36 dB per 10 ms and settled within
0.01 dB in both directions. The subsequent physical-sensor soak had valid
tracking at 248/248 observations and a longest quiet or missing digital
interval of 10 ms over 64.85 seconds.
