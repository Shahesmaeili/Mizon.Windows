# Track audio playback checks

Run on Windows with an active output device and the .NET 11 SDK.

~~~powershell
dotnet run -c Release
dotnet publish -c Release -r win-x64 -p:PublishAot=true -o <output>
~~~

Run the published executable on the same machine. The full suite uses FFmpeg on PATH to generate its two synthetic variable-bitrate FLAC inputs. Use `--seek-stress` to include 64 repeated live and paused seeks, with round trips to the master recording and stop/restart. Use `--pcm-only` for the PCM scenarios alone. The fixture creates its own recordings in a temporary directory, mutes its own output node, and leaves system audio settings untouched.

The project links the production audio graph and service, supplies a serial dispatcher and shell adapters, and records the graph's stereo output digitally. The signal has unique positions throughout the recording. The tests locate matching samples independently on both channels to measure continuity, alignment and solo muting after a live switch, seek, resume, output rebuild, failure or repeat. The FLAC recordings carry the same timing marker but have very different bitrate histories before the seek.
# Bluetooth output handoff

Run the test executable with `--bluetooth-handoff` on a machine with two
connected Bluetooth render devices. The test uses a muted generated track,
checks direct changes in both directions during playback, and checks paused
position, resume, and restoration after a rejected endpoint when a capture
endpoint is available. It does not change Windows volume or the default device.

## Head-tracked stereo output

Run `--spatial-stereo-dsp` for the device-independent channel separation,
spectral response and directional impulse checks on the production DSP.

Run `--spatial-output-pcm` to play a low-level synthetic stereo signal on the
default endpoint. Add `--buds-output` to select the connected Buds stereo
endpoint and `--soak` for a 65-second moving scene. The fixture injects known
sensor orientations and uses Windows process loopback scoped to its own PID.
Use `--live-sensor` to test sustained digital continuity with the Buds sensor,
the production Bluetooth status stream and ongoing headset keep-alives active.
It keeps packet timing and signal measurements in memory. The test
checks front balance, graded attenuation at 20° and 65° in either direction,
sustained response time and the longest silent or missing PCM interval after
rendering. An isolated packet also reverses the virtual soundstage between
±65°. Each ear's 10 ms power envelope must traverse intermediate levels and
settle at its independently measured target without more sensor reports.
The digital latency ends at WASAPI. Wireless transport, sensors and
acoustic latency at the wearer's ears require separate hardware measurement.

Run `--spatial-recenter` to measure the seven-second hold, the audible
transition, continued center stability and a turn relative to the new center.
Add `--buds-output` to run it specifically on the connected earbuds.
Add `--uneven-hold` for small heading, pitch and roll changes with intermittent
320 ms gaps in motion reports. To test the wearer's actual motion instead,
run `--spatial-output-pcm --buds-output --live-hold` with the wearer's agreement
and the sensor available. After the probe starts playing, let it establish a
baseline for at least one second, turn to one side and hold through the end.
It compares the energy at each ear before the turn, during it and after the
seven-second hold and smooth return. This procedure applies to measurement;
ordinary playback establishes its reference automatically at any heading.
`--spatial-fidelity --buds-output` compares centered stereo with ordinary
playback on each channel and at four test frequencies.
`--spatial-headroom --buds-output` checks small and wide turns, tilt,
direction changes near the thresholds and peak levels at a low fixture volume.
`--spatial-stall --buds-output` withholds spatial frames for 320 ms three
times, twice during contention for the player lock, and then injects nine
short interruptions separated by brief recoveries. A changing test tone
detects both silence and replay of stale audio. The balance between channels
also identifies repeated switches between the fallback and directional sound.
