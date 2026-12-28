# Start song suggestions

- Owner: Codex
- Date: 2026-12-28
- Repository and branch: Mizon.Windows, codex/shared-skeleton-fades
- Base commit: c481152
- Owned areas: companion view, song suggestion UI, app lifetime, particle checks and package version
- Status: implemented, interactive verification pending

## Request and acceptance criteria

Render the song cloud below the film carousel. Preserve the discovery page
gesture and animation. Show the song result on the desktop with animated dimming.

## Implementation and decisions

Windows.UI.Xaml owns the slot, pointer capture, keyboard and controller
activation, WriteableBitmap and the enlarged drag popup. The authenticated
Mizon instance renders the original Win2D signal into a reusable target.
A per-user session channel carries local gesture coordinates and a single
latest BGRA frame. Neither UI waits on a contended mutex. The 400 ms lease
expires if the panel stops refreshing. A missing publisher, sign-out or
unload stops the preview. The app owns the WinUI result window spanning
the virtual desktop. It centers the original result on the source display
and keeps the same widget instance for the gesture and arrival. Existing
permission-gated music home actions target the open desktop suggestion
while that adapter is available. The feature adds no endpoint or launcher
behavior. Pair both binaries for deployment or rollback.

## Verification and follow-up

Check the x64 app and Native AOT panel, particle checks including isolated
channel round-trip, gamepad session and MCP access suites. The broader
isolated MCP suite has baseline VPN and music detail schema failures.
No launcher or Start UI was run. Manually compare idle, drag, tear, release,
close, feedback, playback, keyboard, touch, pen and Xbox input on a real
desktop. Check Start visibility, high DPI and mixed monitor layouts.
Rendering includes a GPU readback and cross-process copy. Measure latency
and clipping on hardware before asserting a pixel or timing match.
