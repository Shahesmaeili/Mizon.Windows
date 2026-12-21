# Live pitch for replacement vocals

The track voice flyout has one native pitch slider above the voice list.
It is available after a replacement voice is selected and adjusts from -6
to +6 semitones. Choosing another voice resets pitch to zero. The active
rendition retains its pitch through seek, pause/resume and output rebuild.

The pitch graph processes only replacement vocal frames. Two overlapping
variable-delay reads produce exactly one output frame per input frame and
smooth changes in pitch ratio. The instrumental stays on its native decoder
connection. Zero pitch uses the dry vocal route. Seeking clears pitch history.
The processor is managed code and uses the existing WinRT frame pool.

MCP exposes the current pitch through track-detail read permission and uses
the existing voice selection action with an additional optional
pitchSemitones property. This property adjusts the named variant only when
it is already selected. Track-detail control consent still applies.

TrackAudio.Tests --vocal-pitch-dsp checks frequency and phase in both
directions. The --voice-stems fixture checks actual AudioGraph PCM with the
Safar master, Hayedeh vocal and original instrumental, including a seek and
a paused switch back to the master. Physical controller, ARM64 hardware,
listening quality and packaged WinUI interaction were not exercised.
