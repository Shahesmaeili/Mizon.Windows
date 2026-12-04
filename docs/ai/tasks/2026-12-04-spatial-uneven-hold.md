# Buds3 held turns and playback continuity

The Windows track player starts moving the center after seven seconds of holding
a direction. The glide takes 1.5 seconds. The initial reference can have any
heading. The renderer follows the unfiltered measured turn while a separate
detector tracks the average facing direction and distinguishes post-turn
settling from a continuous pan. A fresh, similar pose on both sides of an
uneven radio interval can confirm a hold. A real pause, a stale interval or a
different direction breaks it.

## Device measurements

With the wearer's agreement, the Windows fixture played a low-level generated
stereo signal to a physical Buds3. The second live run received 938 orientation
reports over 22.2 seconds. Typical spacing was 14 ms, but one interval lasted
1.025 seconds. Normal neck movement while holding the turn and these longer
intervals repeatedly invalidated the earlier stationary detector. There was
no missing or silent audio in the 21.7-second live capture, even though its
final L/R difference stayed at +6.02 dB.

Replaying the same orientations and original timing through the production
pose and stereo DSP preserved the turned balance (+5.83 dB). In the final
held window the old detector produced +6.00 dB and the revised detector
produced −0.27 dB. The retained checks use synthetic motion in both directions
and test the seven-second boundary, settling, sustained movement, sparse
reports, a real pause and an interrupted recovery. No personal motion trace
or recorded PCM is included.

The same captured motion also ran in real time through the production player
on the Buds3 output. Windows process loopback measured +0.54 dB in the
initial reference window and +5.85 dB after turning. Across successive
half-second windows during the return it measured +5.83, +3.63, +0.77
and −0.41 dB. The late held window averaged −0.27 dB. No silent or
missing interval was detected in 21.76 seconds of post-render audio.

## Interrupted playback

If the spatial PCM queue runs dry, the player immediately uses the still-running
decoder. After repeated short interruptions it waits for 140 ms of healthy
spatial frames before moving back. Nine short interruptions previously caused
17 switches of the stereo image. The revised player made one in the same
test. During a separate part of the probe, three injected 320 ms stalls
included two periods of contention for the player lock. The integrated run
measured a maximum quiet or missing interval of 10 ms and a maximum wrong or
missing source tone of 30 ms.

The 32-tap fractional-delay kernel now uses SIMD dot products on supported
hardware. The .NET 11 Release microbenchmark on this machine measured a median
of 8.4 µs per 480-frame stereo block, previously 15.5 µs. The 204 channel
and frequency checks from 100 Hz to 20 kHz kept the worst magnitude error at
0.0102 dB after intended attenuation. Neither the microbenchmark nor process
loopback measures acoustic or wireless output at the wearer's ears.

See the [track audio test instructions](../../../Mcp/Mizon.Windows.TrackAudio.Tests/README.md)
and the [playback device watch lifecycle](2026-12-04-selected-headset-watch.md).
