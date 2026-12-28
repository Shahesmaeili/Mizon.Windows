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

Version 1.0.114 supersedes the shared frame transport. Windows.UI.Xaml owns
pointer capture, keyboard and gamepad activation, the WriteableBitmap and
the expanded popup. Motion, release, projection, tear gate, burst simulation,
opacity easing and synthesized sound are compiled from the music feature.
The panel uses a CPU rasterizer instead of loading Win2D into its host.
Stroke, glow and ripple details still require visual comparison. The panel
does not control RGB or trigger the application's haptics adapter.

The panel dispatches mizon-suggestion with bounded geometry only. The
Suggestions package entry starts Mizon.Suggestions.exe in its own process.
The two entry points use the same packaged runtime and compiled application
code. The suggestion path executes before main instance registration, creates
only the desktop window and exits on close. It uses the SDK, existing
package account session, its own player and the original WinUI result.
Changing the account closes the result. Only Details navigates to Mizon.
Existing music home MCP access covers the in-app widget only. No desktop
remote control or shared authorization was introduced.

## Verification and follow-up

Redeploy the updated package along with the panel. Check the x64 output
manifest and appxrecipe for Mizon.Suggestions.exe. The particle checks
cover independent drawing, tear vs short release, recovery, negative display
origins and rejected protocol input. Gamepad and MCP access checks use
synthetic inputs. No launcher or Start UI was run. Verify actual protocol
activation, authenticated playback, desktop dimming, touch, pen, Xbox,
mixed DPI and rendering cost on hardware. Check ARM64 and native MSIX
output separately. No app startup or system settings were changed.
