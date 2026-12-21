# Alternative vocals use live stem playback

Voice selection downloads the converted vocal and original instrumental together.
The existing track-details action (WinUI controller, keyboard or the authorized
MCP selection tool) shares this path. A running or paused track keeps its
timeline when switching. The optional manual mixer changes the balance of the
already-playing stems. Closing it restores neutral balance.

The TrackAudio fixture can exercise playback with real files through the
production service using --voice-stems <master> <vocals> <instrumental>.
The development Safar/Hayedeh files passed live switching, seek, digital PCM
capture and paused restoration of the master. The standard audio suite also
passed after the earlier intermittent initial fade assertion. This does not
exercise the packaged WinUI controls or implement vocal pitch adjustment.
