# Artist scene recovery across display changes

Codex owns the Windows changes in `Shell/RenderDisplayLifetime.cs` and
`Features/Music/Discovery/ArtistModelView.cs`. Integration base `7086f1d`.

The last packaged client failure was a native access violation in NVIDIA's
user-mode graphics driver. Windows recorded it 49 seconds after waking from
Modern Standby. The last application log for that process recorded a successful
textured artist scene load on music home the previous evening. There was no
matching crash dump or event identifying a monitor handoff or the calling control.

The artist control on music home and the person profile now retires its scene
on a hosting-display change, XAML surface loss, display off or system suspend.
The control cancels texture uploads and coalesces recovery before attaching
a new graph for the latest model. Normal movement within a display and unrelated
content-island changes do not rebuild it. Power and display callbacks are scoped
to the loaded control. Reading the Windows App SDK suspend state requires a
first suspend notification.

A hidden WinUI fixture used the production control, lifetime and GLB loader with
the bundled textured artist. Fifteen checks exercised startup, actual child-visual
attachment, repeated invalidation and recovery, an interrupted load, unload and
reload. The fixture supplied synthetic interruption notifications and a real
dispatcher and rendered with Intel Iris Xe. Only one display was active during
verification. A physical output switch, NVIDIA rendering and an overnight
sleep/wake cycle remain unverified. Debug x64 build, 50 isolated MCP test groups
and 463 gamepad assertions passed.
