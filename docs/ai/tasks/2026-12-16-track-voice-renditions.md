# Choose a prepared track voice

The details page uses a native, localized voice picker. It restores the
original voice on request and reuses the active graph, play/pause state,
position, mix balance, and existing media cache. The picker appears when the
 server returns playable variants. The track Details MCP read/control paths
 expose/select the same bounded options under existing track grants. Synthetic
 consent checks cover read-only denial, enabled control, stale track or variant,
 mixed commands and resetting the voice.

x64 Debug and the headless MCP access checks were run. Narrator, Xbox hardware,
pen/touch, and installed full NativeAOT playback have separate runtime
verification requirements.
