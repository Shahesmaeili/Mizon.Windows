# Windows handoff

## Quick Chat frame and call outcomes — 2026-12-31

Version 1.0.131 uses the floating player's persistent acrylic, an independent
header blur and native resting corners. Messenger reports failed invitations
separately from connectivity. See [scope and verification](tasks/2026-12-31-quick-chat-glass.md).

## Direct Messenger — 2026-12-31

Version 1.0.126 adds pinned conversations and one-to-one calls to the Windows
taskbar companion. See [the Messenger handoff](tasks/2026-12-31-messenger.md).

## Music home first open — 2026-12-30

Version 1.0.125 defers video surfaces, preview artwork and the suggestion
result tree. The existing feed operations, interaction contracts and animation
timelines remain in place. See [measurements and remaining checks](tasks/2026-12-30-music-first-open.md).

## Standalone desktop suggestions — 2026-12-28

As of 1.0.114 the cloud runs locally in the panel. The separate MSIX
Suggestions entry handles a single bounded request. The main window
does not provide frames, navigate or handle playback for this popup.
See [deployment and verification](tasks/2026-12-28-start-cloud.md).

## Unified Visual Studio and main source — 2026-12-28

Version 1.0.113 retains the accessory, audio, localized controls and tests
from the Visual Studio checkout at `fbcbff5`. It uses Windows App SDK
2.7.1-experimental and FluentIcons.WinUI 2.2.346-ci. See the [service
notes](../../AirPodsService/README.md) for the optional external radio
inputs. Syncing the source does not install drivers or provision a service.
Keep the previous checkout branch for its local history.

The x64 checkout build, synthetic AirPods protocol and session checks,
spatial DSP and MCP access checks passed. Live hardware, ARM64 and the
Start panel visuals remain unverified.

## Start song suggestions — 2026-12-28

The companion and app must be updated together. See the [rendering and
desktop result notes](tasks/2026-12-28-start-cloud.md) for scope and checks.

## Music suggestion cloud performance — 2026-12-28

The cloud now schedules a single pending frame from XAML rendering. The
pointer tear gate still samples every frame, independently of the 60 Hz
simulation budget. Keep the two halves of the clipped arrival on the same
clock. See [measurements and remaining checks](tasks/2026-12-28-suggestion-cloud-performance.md).

## Track voice renditions — 2026-12-16

See the [voice rendition handoff](tasks/2026-12-16-track-voice-renditions.md).


Updated: 2026-12-09. This records the latest source and verification checkpoint. Check Git status, remote changes and active task notes before continuing.

## Track music video button — 2026-12-13

Track details uses the active video and optional cover from the existing Music
contract. The cover button opens the music-video page in placeholder mode.
Existing demo and music-video activation routes retain their playback behavior.

## Track playlist insights — 2026-12-13

The fourth track details card shows the count of other people's playlists the
viewer may open, plus a native button for the latest addition. Track Details
MCP permissions cover reading this widget and opening its current playlist.

## VPN globe and glass controls — 2026-12-12

The VPN page turns off the globe grid, scanlines and glitch bands. The
floating controls use a translucent dock, a circular power button and
three color-coded readouts. The dock supports Windows high contrast and
continues to use the existing VPN page and scoped MCP operations.

## Full-page VPN globe — 2026-12-09

The globe fills the available VPN page. The floating dock contains the existing
Windows VPN settings action and the download, upload and ping readouts. The
upstream coordinate ticker, left readout and hover labels are disabled on this
page. The VPN animation preference keeps the globe visible when animation is
disabled.

## DevWinUI ParticleGlobe on VPN — 2026-12-09

VPN shows the original DevWinUI globe and its offline country map in the
center of the page. See [integration and checks](tasks/2026-12-09-vpn-particle-globe.md).

## Track playhead and contributor roles — 2026-12-09

The upper waveform retains the selected position while playback is idle or
paused. A person now appears once with every credited role. See
[implementation and checks](tasks/2026-12-09-track-seek-contributor-roles.md).

## Interactive waveform sections — 2026-12-09

Waveform section buttons play from their exact start and react to hover or
focus. See [interaction and verification](tasks/2026-12-09-interactive-waveform-structure.md).
Emphasis now grows from the center and the middle area has its own hit targets.
See [waveform input lanes](tasks/2026-12-09-waveform-input-lanes.md).

## Timed lyric header — 2026-12-09

The track details expander header shows timed word and letter highlights
and supports seeking from a letter. See [the scope and checks](tasks/2026-12-09-timed-lyric-header.md).

## Timed waveform structure — 2026-12-09

Track details shows timed sections and their catalog colors on the waveform.
The Track Details read scope can see labels and millisecond ranges. See
[implementation and checks](tasks/2026-12-09-music-file-structures.md).

## Touch and pen input — 2026-12-09

The Windows development guide now requires touchscreen and pen support for
every interactive change. The input review fixed custom music, search, and
fullscreen paths. See the [touch and pen checks](tasks/2026-12-09-touch-and-pen-input.md).

## Acoustic song recognition — 2026-12-09

The main search microphone captures locally and sends only acoustic landmarks
over SignalR. The result list updates before recording completes. Separate
MCP consent allows reading recognized track IDs and stopping an active scan.
See the [Windows behavior and checks](tasks/2026-12-09-audio-recognition.md).
The microphone supports a hold, release and down-to-lock gesture with local
sound-level feedback. See the [recording controls](tasks/2026-12-09-microphone-recording-feedback.md).

## Windows client source layout

Feature-owned WinUI files now live in `Features/`. The window and navigation
live in `Shell/`, reusable code in `Shared/`, and Windows adapters in
`Integrations/`. Namespaces match their owners. The app has common framework
imports in `GlobalUsings.cs`; linked files keep the imports required by their
separate hosts and tests. The project map records the major entry points.

The package is version 1.0.5.0. The installed application display name is
bilingual, and package resources hold the matching descriptions. The
[Windows listing](../windows-metadata.md) records support, Store keywords
and the procedure for incrementing the version.

## Server-driven Windows right-click menu

The File Explorer command and the background both expose one Mizon submenu
with ordered, localized entries from GET /Clients/WindowsExplorerMenu. The
old static Silo command and artwork are removed. Explorer reads a generated,
session- and language-bound LocalSettings snapshot. WinUI refreshes it upon
validated sign-in, language changes and every two minutes while signed in.
A matching snapshot can be used offline for up to 24 hours. An empty,
unavailable or expired list hides the command. Server logo identifiers
select packaged icons and server routes must resolve to declared, read-only
Mizon page destinations. The Explorer menu MCP permission is independent
of generic navigation and uses the same snapshot and route validation.

## Image loading in WinUI

`Common/ImageReveal` is the default for `Image` and `PersonPicture` in the
Windows app. The taskbar companion uses it for the profile photo. Apply the
same behavior to a dedicated image-only surface when using an `ImageBrush`.
The fade begins on the next dispatcher turn, after WinUI finishes the image
and layout callback. It uses an independent opacity storyboard for 190 ms,
honors Windows animation preferences and avoids replaying the same decoded
source when a view reattaches. Replacing the source or unloading the target
cancels the queued reveal and releases any active storyboard.

The previous implementation started the native element animation inside the
image and binding callbacks. WinUI reported a native 0xC000027B after opening
track details. An isolated Windows App SDK 2.7.1 probe linked to the old code
reproduced that fail-fast. The fixed source passed 183 offscreen assertions,
including 30 image replacements and ten detach/reattach cycles for images,
portraits, brush artwork and covers with their own handoff.

Keep the existing cache and fallback path. Connected-animation layers and the
hero crossfade own their presentation and must not also run the implicit effect.
The bundled emoji atlas already displays decoded tiles as part of binding.

Track details holds the landed connected cover until its matching detail image
has decoded. The decoded image is drawn beneath the preview, which fades away
over 120 ms. A canceled or superseded track clears the preview and storyboard.
Direct entry uses the standard image reveal. Offscreen WinUI checks covered
early and late decode, track replacement, timeout, cancellation and reduced
motion. The installed page was not checked visually.

## Native ARM64 — 2026-12-08

The Windows app, taskbar profile host, taskbar preview DLL/host, MCP companion
and Explorer command DLL select the same platform. The Explorer command
server uses source-generated COM with the existing CLSIDs and package path.
The Palette provider selects the manifest architecture from its executable.
The ARM64 NativeAOT publish and unsigned MSIX were cross-built on x64.
Explorer class activation, command enumeration and icon lookup were exercised
against the native x64 DLL. [Dependency evidence and outstanding hardware
checks](tasks/2026-12-08-native-arm64.md).

The Animations, Behaviors and Media Toolkit package references were removed.
Lottie still renders the repeating mood animation and the tap effect in both
the app header and the taskbar companion.

## Track details discovery rails

Album and singer sections reuse the music home's discovery rail. Opening a
related track keeps the existing details page and runs the native connected
animation from the realized tile to its cover. The same selection path backs
mouse, keyboard, controller and scoped MCP access. The frame entry remembers
the selected track for a return from another page. The staged artwork loader
is bounded and owned by the active rail. Album and artist artwork retry a
transient metadata transport error once, using the same rail cancellation
token and SDK cache. A permanent failure records the API error code locally.
Details
tabs and view periods use a shared moving selection surface. An in-place track change keeps the selected related tab and the
last known album layout until the destination metadata resolves. Selection motion
runs on the input turn and the read can start independently on a subsequent
dispatcher turn. Each details tab has a loading placeholder and can retry its own failed request. Comments
keep paging, posting, voting and links. Reply threads show the parent and reset
the reply list to its beginning. Comment text supports native selection and a
controller-accessible copy action. Platform logos appear for recognized sources.
A timestamp uses the current audio source when available and awaits only file
metadata when starting a stopped track. Comment portraits load for realized rows
only. The shared story overlay keeps page controls enabled and manages pointer
input and focus while it is open. The cover preview likewise keeps the track
controls enabled, contains keyboard/controller focus while open, and gives
Escape or Xbox B priority over the underlying discussion. Deep-linked comments
continue to select the discussion section. Remixes stay hidden pending the
database relationship and backend endpoint. The lyrics expander is present from
the initial layout, with an empty state when no lyric lines are available.

## AirPods USB/IP playback evaluation

The .NET 11 NativeAOT Windows service owns the virtual radio while running.
The WinUI player automatically follows the compatible selected AirPods Pro 2
USB-C stereo endpoint. Its accessory connection survives picker close and track
navigation. Changing playback output releases the client pipe while the Windows
service keeps running. The picker shares the Galaxy Buds layout and controls,
with no separate AirPods connect or disconnect action.

The service reused the idle signed controller after WPods was disabled and
recovered a stale WinUSB binding using the saved original Intel INF. The paired
AirPods returned exact earbud and case batteries, an acknowledged listening-mode
change and physical head motion. The WinUI player subsequently rendered continuous
44.1 kHz stereo. See the [service setup](../../AirPodsService/README.md) and
the [hardware verification](tasks/2026-12-04-windows-airpods.md) for what was
measured and remaining limits.

## Loading indicators

Track details uses the cover and metadata layout, the two-band waveform,
the existing insight cards, and matching rail and discussion placeholders.
Loading uses skeletons, circular indicators, or status text without a linear
indicator. Account, mood saving and featured video use rings. Featured video
still displays a measured transfer percentage when available.

The music home and track details story rails use the same card-sized
placeholder and widget entrance. Start the rail pending before its first
binding and reset the placeholder when a new track clears the previous cards.
Keep populated rails visible on refresh and preserve cached back navigation.
A native offscreen WinUI fixture passed 32 assertions for delayed results,
track replacement, warm refresh and back navigation, errors and empty lists.

## Track details audio

Track details uses the native decoder clock for ordinary playback. Mixer stems
share a staged stop, seek and start sequence over seekable PCM. See the
[playback changes, measured output and regression checks](tasks/2026-12-03-track-playback-continuity.md).

The playback device picker reads Core Audio volume independently of Bluetooth.
The picker groups stereo and hands-free profiles by their physical Bluetooth
device. Its battery tags preserve both slots once the device reports a side,
and recognize Galaxy Buds3 by its Windows Bluetooth product ID. Direct
Bluetooth output changes release the previous audio graph before opening the next.
See the [device readings and hardware checks](tasks/2026-12-03-playback-device-telemetry.md).
The [accessory driver handoff](tasks/2026-12-03-bluetooth-accessory-drivers.md)
records the tested Buds3 diagnostics and Xbox Bluetooth capability boundaries.
The [live Buds telemetry follow-up](tasks/2026-12-03-live-buds-telemetry.md)
records case battery verification, the new badges and the 360 Audio boundary.
Mizon now renders [head-tracked 360 Audio](tasks/2026-12-03-head-tracked-playback.md)
for the selected Galaxy Buds3 or Buds3 Pro in the track player. The feature
follows the player across track and page changes, retaining the selected
headset session and forwarding both channels over one shared playback bus.
The [Buds3 direction and audio continuity check](tasks/2026-12-04-buds3-spatial-direction.md)
records the scalar-first sensor format, startup calibration, measured ear levels
and process-scoped playback tests for delayed frame completions.
The [automatic centering and stereo follow-up](tasks/2026-12-04-buds-auto-center-stereo.md)
supersedes the forward calibration instructions. It also covers stereo fidelity
and recovery when spatial frames arrive late.
The [turn fidelity and interruption report](tasks/2026-12-04-buds-turn-playback.md)
supersedes the angle-based route switching and records the one-stream renderer,
the contended playback tests, and wear-aware headset controls.
See the [real Buds3 hold and playback checks](tasks/2026-12-04-spatial-uneven-hold.md)
for seven-second recentering with uneven motion reports. The
[selected headset watch](tasks/2026-12-04-selected-headset-watch.md) describes
how the selected device keeps reporting when the playback device menu closes.
See the [AirPods and track contributors handoff](tasks/2026-12-04-windows-airpods.md)
for BLE fallback, AAP read and control coverage, 44.1 kHz playback and scoped
driver recovery.
The track insights panel shows daily, monthly and yearly view history and
uses the same aggregate endpoint for listening patterns and comment totals.
Each card opens a native detail flyout. See the [track insight handoff](tasks/2026-12-04-track-insights.md).

## Inline music video stage

The music video player follows Top Artists. Its cover combines playback,
audio, timeline and full-player controls in a single adaptive surface.
See the [stage and navigation handoff](tasks/2026-12-02-cinematic-video-stage.md).
The three clips now have individual poster prints and a matching contact-sheet
rail. See the [art direction and render checks](tasks/2026-12-02-video-sleeves.md).

## Music home video showcase

The music page contains a responsive showcase for three offline preview
clips with original instrumentals. The gallery and Music Home MCP actions
share the catalog and the existing native player page. See the [media and
playback handoff](tasks/2026-12-02-music-video-showcase.md).

## Search and suggestion polish

The header centers Search in its available slot with a 112-DIP compact minimum
and 560-DIP maximum. The suggestion popup uses a centered progress ring, removes
the idle status row and draws a neutral caret for keyboard/controller waveform
focus. See the [interaction check](tasks/2026-12-02-suggestion-popup-interactions.md).

## Music suggestion close, refresh and waveform controls

The explicit Close action owns dismissal. Navigation back to music home
resamples the current scroll viewport to recreate the particle cloud.
Shuffle retains the current card's data until the new song is ready, then
animates the content independently of the buttons. The waveform supports
pointer scrubbing, accessible range input and scoped MCP seek. See the
[interaction and lifecycle check](tasks/2026-12-02-suggestion-popup-interactions.md).

## Interactive music suggestion card

Each reveal or shuffle loads a catalog song. The glass card shows its cover,
metadata and compact waveform, and provides shared-player controls and a
track-details action. See the [behavior and verification](tasks/2026-12-02-random-music-suggestion.md).

## Music cloud settling, result backdrop and window edge

The suggestion card uses its original Desktop Acrylic background and theme
fill with a soft, centered shadow. It fades in a translucent page scrim.
An unconstrained WinUI popup extends the cloud and arrival strands over the shell tabs
and past the window. Its mask follows the live music-page bounds.
The tear threshold is about 276 DIPs.
See [the window-edge and RGB check](tasks/2026-12-01-music-cloud-window-edge.md).

## Music suggestion firework sound

The pull gesture drives a procedural fuse sound through a local Windows
sound-effects graph. Tear and arrival cues use the existing animation events.
The sound graph closes on deactivation or when the widget leaves view.
See [the sound handoff](tasks/2026-12-01-music-suggestion-sound.md).

## Music suggestion haptics and RGB

The music cloud follows Mac revision 26f04ac for input feedback. The
Windows projector exposes InputHapticsManager and RGB.NET renders the
same gesture locally through the existing OpenRGB service. Per-key
keyboards use a broader, slower wave. Single-zone controllers use a
longer pulse and an independent 90 ms submission interval.
See [the haptics and RGB verification](tasks/2026-12-01-music-suggestion-haptics-rgb.md).

## Mac experimental music cloud and grab cursor

The first music widget follows Mac experimental revision b890b99. Press
and partial pull drive the charged cloud without opening the card. Only
a composition frame that samples a held threshold crossing tears it.
Released filaments use the latest pointer position and the card's arrival
follows the tear clock. Windows uses native open and closed hand cursors.
See [the December music-cloud check](tasks/2026-12-01-music-cloud-frame-parity.md).

## Music home featured player compact layout

The featured-player visual states live on the WinUI control root so
the existing 560-DIP media threshold activates the compact overlay.
The compact title, artist and transport layout follows the current Mac
reference. See [the compact player check](tasks/2026-11-29-featured-player-mac-compact.md).

## XAML build warnings

Device-session loading and track-details bindings no longer produce the
shadowing and binding diagnostics from the reported build. The main app
registers the core WinUI XAML metadata provider explicitly. Add other
library providers explicitly if new controls require them. The inherited
ItemContainer evaluation diagnostics still reproduce with the native
selector on a newer experimental SDK.

See [the build warning record](tasks/2026-11-29-xaml-build-warnings.md).

## Responsive signed-in header

The profile, mood and nearby devices stay inside the native caption insets.
When controls need a second row, section navigation moves first. Search
stays beside the account cluster until its caption slot is narrower than
the compact search minimum. NavigationView keeps its native Back and
overflow behavior. Only first-row controls register title-bar input
regions. The internal navigation frame retains its existing lifecycle.

Search now fills the space after the measured section menu. The native
placeholder for empty pane content is set to zero only in this header.

See [the responsive header record](tasks/2026-11-29-responsive-home-header.md)
and the [search width](tasks/2026-11-29-header-search-width.md) and
[search row](tasks/2026-11-29-retain-caption-search.md) follow-ups.

## Shared native skeleton shimmer

The Shimmer Labs NuGet package has been removed. The widget, track artwork,
track metadata and waveform skeletons share a managed attachment backed by
WinUI Composition. It uses the original 1.6-second sweep and its light and
dark gradient stops over the existing geometry. The sweep is shared by
visible placeholders with the same theme and compositor. The base fills
remain available when the effect is disabled or the window uses high
contrast or reduced motion.

See [the task record](tasks/2026-11-29-native-shimmer.md) for validation.

## Stable mood picker and animation handoff

The picker sets its column width before opening, retains the current result
source across native closes, and shows the loading ring only for a cold
request still pending after 450 ms. Bundled emoji bind to recycled cells
before their Loaded event and retain the shared image on same-cell swaps.

The current loop stays visible while a replacement is being fetched and
parsed. If the header cannot render the replacement, it uses the confirmed
emoji's own preview. Superseded loads cannot replace the newer selection;
clearing a mood releases the displayed animation. The taskbar companion
retains the last animation during a pending replacement for the same account.

See [the task record](tasks/2026-11-29-mood-picker-stability.md) for validation.

## Local emoji previews and DevWinUI removal

The WinUI mood picker crops one bundled image sheet for the 580 existing
Telegram preview images. Opening and scrolling no longer need image requests
for those items. The authenticated catalog still controls selection, and the
existing preview API remains the fallback for newly added catalog entries.
Missing artwork uses a neutral symbol so the Windows emoji font stays out of
the picker. The sheet is held by the signed-in header and released on unload.

WinUI no longer references the DevWinUI or DevWinUI.Shader packages or their
resource dictionary. The store carousel uses local artwork, shadows and lights,
a native determinate progress ring and a dispatcher timer. CompactOverlay
uses the same project-owned acrylic implementation as the main window.

See [the task record](tasks/2026-11-29-mood-scroll-devwinui.md) for timings
and coverage.

## Previous mood prefetch and async cache paths

The header preloads the first viewport's two encoded emoji batches at low
dispatcher priority. The picker shares that bounded cache, creates its grid on
demand, and decodes only realized tiles. A failed preload can be retried by the
picker, and unloading the header cancels the preload. The taskbar mood button
no longer opens a tooltip and still exposes its automation name and help text.

The [task record](tasks/2026-11-29-mood-open-valuetask.md) contains the WinUI
timings, test limits, and the matching server/SDK commits. Follow the async
return type guidance in [PROJECT.md](PROJECT.md#async-return-types).

## Mood picker and taskbar presentation — 2026-11-28

The native mood flyout centers the virtualized emoji grid and keeps the
profile, mood and nearby controls on the same header baseline. Realized
items read previews in batches of at most 32 IDs through the typed SDK.
The picker retains up to four recent encoded batches and 64 decoded
previews. Closing the flyout cancels its view lifetime. Recycled tiles
cancel their decode and the last tile waiting for a batch cancels its
request. The companion reserves its normal mood width and renders the
cached animated asset when it is ready.

The picker requires the server and SDK batch changes. Debug x64 build and
headless MCP access and gamepad navigation suites passed. Live opening,
hover and taskbar rendering were not inspected.

## Nearby devices panel matches the macOS layout — 2026-11-28

The Windows flyout follows the [Mac panel](https://github.com/Shahesmaeili/Mizon.Apple/blob/b4604d3234cfa26d1999cf0ea0f81688c2b94481/Sources/MizonAppleUI/Pages/NearbyDevicesControl.swift).
It uses native acrylic, a fixed title and close button, and a scrollable
body with the discoverability switch, bounded radar sweep, and compact
device rows. The radar uses up to six real peers with their platform colors.
Rows include app versions and load public avatars when visible. The switch
uses the persisted preference and retry calls the discovery start operation.
The signed-in shell runs discovery independently of flyout visibility.
The read-only Nearby Devices MCP scope exposes aggregate discovery state.

The flyout follows Persian and English layout, system color and motion
settings, native D-pad and A focus, and B or Escape dismissal. Closing it
releases the radar animation and avatar lookups. Debug x64 build, bilingual
resource key parity, discovery, MCP access/protocol and controller navigation
checks passed. Live UI, physical controller and Narrator were not inspected.

## Header presence cutout during the Welcome transition — 2026-11-28

The Gravity connected animation targets an outer photo host. The transparent
cutout stays on the inner photo host, so the animation and the badge clip
use separate composition visuals. Hover still scales the picture inside
the clip, while the presence badge remains fixed at the physical bottom right.
The existing presence and navigation MCP scopes are reused.

Verification passed with the Debug x64 WinUI build and the existing presence
geometry, presence lifecycle, MCP access and controller navigation suites.
The live rendering of the transition and hover was not inspected.

## Windows nullability and location access — 2026-11-28

Home no longer requests Windows location access, reads or logs coordinates,
or starts the unused heart-rate scan that was gated on that permission.
The package no longer declares the location capability. The standalone
Bluetooth helper remains available.

Nullable reference analysis remains enabled. The fixes model optional XAML
template parts, media metadata and native resources explicitly. Audio
initialization publishes the graph after its output nodes are ready. The
media-cache regression suite references the actual SDK assembly so it
includes the downloader's current dependencies.

Verified using Visual Studio Debug x64 and Release x64 builds with
`WarningsAsErrors=nullable`, standalone Palettes and Widgets builds, and
the automated MCP access, authentication, controller and media-cache
checks. The source and generated Debug and Release AppX manifests have no location
capability. Live playback, visual controls, Narrator and controller hardware
were not exercised.

## Welcome profile transition — 2026-11-28

Welcome uses WinUI's Gravity connected animation to hand off the loaded
profile photo to the Home header. The first rendered frame with valid caption
and avatar bounds starts the animation. The default Music page is constructed
after native completion so its XAML and widget startup do not block the
handoff. The presence badge stays fixed. Windows animations disabled or a
missing photo loads Music immediately. Cancellation, a rejected start, or
the bounded layout/completion timers release the default landing.
Explicit section and deep-link navigation take priority and unload clears
the render handler, completion handler, and timer.

Verification passed on .NET 11 with the Debug x64 WinUI build and Release
checks in Mcp.AuthTests, Mcp.AccessTests, AuthOutcome.Tests,
Gamepad.NavigationTests and DeepLinkResults.Tests. The rendered transition,
physical controller, Narrator and full WinUI NativeAOT publication were not
tested.

## Same-account device presence — 2026-11-25

The Windows header and taskbar follow the signed-in account's active devices when the Mizon window is inactive. The existing presence read scope shares the same snapshot. See the [task record](tasks/2026-11-25-windows-account-presence.md) for dependencies and verification.

## Verified LAN media transfer — 2026-11-21

The shared media downloader prefers verified cached or LAN pieces for public
assets eligible at the origin. Read [the cross-platform handoff](tasks/2026-11-21-lan-media-transfer.md).

## Nearby devices — 2026-11-21

The home header shows live Windows, Apple and other compatible Mizon devices over
Bonjour DNS-SD. The Windows session starts discovery independently of the popup.
See the [cross-platform contract and task checks](tasks/2026-11-21-nearby-devices.md).

## Track comment discussion — 2026-11-20

Track details has a paged discussion, nested replies, votes, tagged links and
a composer that can attach a playback time. A copied comment link reveals the
specific comment even outside the loaded page. See the
[task record](tasks/2026-11-20-music-comment-discussion.md) for dependencies and verification.

## Track flyouts and waveform markers — 2026-11-20

The audience panel and waveform bubble use Desktop Acrylic inside the popup
presenter, like the header profile menu. The presenter has a theme-colored
fallback when Windows cannot attach the material.
Waveform comment avatars open a text bubble, and its icon focuses the matching
comment in the existing list. See the [task record](tasks/2026-11-20-track-popups-waveform-markers.md)
for the scoped MCP actions and the taskbar indicator follow-up.

## Online audience in the taskbar preview — 2026-11-20

The existing preview adapter displays global online accounts and the signed-in
account’s online followers below the four native playback controls. It shares the
app’s SignalR connection and exposes the same aggregates through the existing
permission-gated MCP presence read. See the [task record](tasks/2026-11-20-taskbar-audience-presence.md).

## Track detail layout, transport and input — 2026-11-20

Track actions move below the heading only when their measured sizes no longer
fit. The waveform stays on its own and can seek from keyboard or Xbox focus.
The four insights retain the compact design, with native XAML rings and a
seven-point chart. Cards fill the section width in one, two or four columns.
Full-screen presentation allows four columns at a narrower viewport. The support button uses its own
theme-aware native template. The page uses native transport
and cover actions, resolves credit portraits through the media cache, and
exposes independent track-detail grants in MCP.
See the [task record](tasks/2026-11-20-music-details.md).

## Welcome typography and profile entrance — 2026-11-18

The Welcome labels, error actions and language tooltip bind to the current
locale font. Home seeds the native caption inset before layout and starts the
connected profile animation after the destination bounds settle. See the
[task record](tasks/2026-11-18-welcome-font-profile-entrance.md).

## Main shell tab selection — 2026-11-18

The four top navigation items now reflect the actual page in the inner frame.
Pages such as Settings and profiles clear the selection. Returning to a
section landing page selects its tab. See the
[task record](tasks/2026-11-18-main-shell-tab-selection.md).

## Taskbar preview build inputs — 2026-11-18

The deployed Debug payload was older than the caption-retention fix. After the
correct NativeAOT payload was loaded, the user confirmed the route opened and
the row stayed in place. Visual Studio now tracks the preview inputs and copies.
The experimental startup-cursor handling was reverted at the user's request.
See the [task record](tasks/2026-11-18-taskbar-preview-startup.md).

## Taskbar preview row retention — 2026-11-18

The bound card retains its action row when Mizon changes its title before the
shell refreshes the caption. The isolated XAML test covers the stale caption,
a short missing caption, and rejecting a different window. See the
[task record](tasks/2026-11-18-taskbar-row-retention.md).

## Deep-link loading — 2026-11-18

Loading is displayed at the source button. The taskbar preview's playlists
and storage action buttons show individual native rings until their
protocol-for-results receipts finish. The music details, playlists and
following-activity routes still wait for their initial data. The main-window
loading chip was removed at the user's request. Existing navigation read consent
controls pending-link visibility in MCP. See the
[preview guide](../../Taskbar/Mizon.Windows.PreviewXaml/README.md) and the
[preview loading task record](tasks/2026-11-18-preview-button-loading.md).

## XAML inside the taskbar preview — 2026-11-18

A .NET 11 NativeAOT C#/XAML adapter adds a real Grid row beneath the existing four
transport controls. The native-toolbar fallback was reverted. See the
[task record](tasks/2026-11-18-taskbar-preview-xaml.md) and the
[component guide](../../Taskbar/Mizon.Windows.PreviewXaml/README.md) for the
confirmed rendering and both destination clicks, the earlier
prototype Explorer crash and the Windows-build/NativeAOT lifetime boundaries.

## Account focus follow-up — 2026-11-16

An invalid controller sign-in returns to the password after the form's enabled
state settles, including if WinUI sent focus to the language picker. The picker
uses a single globe in the login header and retains its native dropdown.
Caption navigation marks the selected Windows button with a passive outline.
It no longer reads or repositions the mouse. See the current
[auth controller contract](../../Mcp/AUTH_GAMEPAD.md).

## Native caption and account layout — 2026-11-16

The native title bar in windowed authentication is selectable with controller Up
from the highest control and Left/Right across the buttons. The duplicate buttons
from View help have been removed. The language picker now uses the left side of
the title strip. Medium layouts retain a smaller showcase and explicitly apply
the current language's font to its labels. Typed identifier restrictions also
cover paste, controller keyboard and the existing auth MCP edit operation.
See [the task note](tasks/2026-11-16-auth-native-caption.md).

## Auth controller and turning card — 2026-11-15

Successful login/registration, rejected requests and local registration validation
now have separate bounded haptic patterns. Feedback starts enabled and the
controller View help can turn it off. Success transfers once to Welcome on the same window and
controller, without delaying authentication; cancellation, deactivation, disconnect
and page disposal stop feedback. No credential data is included in the handoff.

Authentication MCP read-state includes result feedback and focused window
controls. Read/control/submit permission separation is preserved. The View
help exposes selectable Minimize, Maximize/Restore and Close buttons. Rejected
submissions recover focus from the inline AI notice while modal consent keeps
its scope. The existing card spring reserves projection space inside the form
viewport, leaving the showcase and language picker independent. See
[controller, focus and card requirements](tasks/2026-11-15-auth-controller-window.md).

## Xbox controller authentication — 2026-11-12

Login/Registration/Welcome now own native controller sessions, bounded focus,
contextual button help and a Persian/English controller keyboard. Original form
validation, animated face transitions, accessibility/localization and busy guards
remain. All standard controls have contextual mappings; Guide/Share remain OS-owned.
No polling without active foreground ownership and a connected controller; unload,
window-close and deactivation stop resource work. Modal dialogs retain input ownership.

MCP authentication read/control adds a typed controller snapshot and bounded focus,
keyboard/help and optional vibration actions. There is no arbitrary input injection,
Accept/Menu or submission bypass. Other domain permissions do not change. See
[MCP contract](../../Mcp/AUTH_GAMEPAD.md) and
[UI mappings, lifecycle and validation](tasks/2026-11-12-auth-controller-ui.md).

Validation: Debug x64 WinUI build; 234 input/session, 34 text-edit, 32 production
navigator, 46 auth-adapter and 291 permission assertions; 49 isolated MCP protocol
groups. Input/text-edit NativeAOT executables and companion NativeAOT publication/
catalog checks passed. The 23 new resource keys match in fa/en. Physical controller,
actual vibration, visual layout/motion, and Narrator output remain manually unverified;
no Windows UI automation or real account submission was performed.

The future-controller requirement is now shared policy revision 2026-11-12.1 in
all four repositories. This does not imply that all pre-existing pages support it.

## Floating story editorial strip — 2026-11-11

Stutter follow-up (2026-11-12): native pointer-position expressions replace
per-mouse-sample dispatcher callbacks and eight keyframe restarts. Only
enter/exit transitions run finite animations, sampling the current pose;
ordinary motion keeps the compositor connection. The recovery-only move
handler re-arms hover after resize or deactivation. See
[smooth-motion changes and validation](tasks/2026-11-12-story-orbit-smooth-motion.md).

Pointer-motion follow-up (2026-11-12): each collage now uses a stationary input
canvas and independent mouse responses for photo, frame, shadows, headline,
edition and star. Composition combines those offsets with the existing idle
motion, retargets without resetting and restores the pose on lifecycle exit.
The reference-derived shapes, images and typography remain unchanged. See
[motion implementation and validation](tasks/2026-11-12-story-orbit-pointer-motion.md).

Image-loading fix (2026-11-12): the packaged app log showed all three cards
failing in `Path.set_Data`: the outline and matte reused one parent-owned XAML
PathGeometry. Each now owns a separate geometry tree. Optional decoration/motion
failure no longer hides the successfully initialized photo. See
[cause and checks](tasks/2026-11-12-story-orbit-image-loading.md).

The follow-up now traces six separate photo/paper contours from the supplied
1600x1200 reference, replacing scaled duplicate outlines. A shared layout space
preserves the reference's staggering/crops; tinted ambient and neutral contact
shadows include reserved edge space. See [traced frames and validation](tasks/2026-11-11-story-orbit-traced-frames.md).

MusicPage now places three decorative organic portrait collages immediately
above MusicStories. Native Composition animates portrait, contours, badge and
typography independently. The reference-match follow-up uses the original
Illustration/Team images and a similar generated left portrait approved by the
user when its original could not be found. The English reference labels and
22/23/24 editions are intentional; these decorative labels no longer localize.
The strip is responsive, skips decorative Narrator output and stops
its animation/resource work with the page lifecycle and Windows motion setting.
No new API, MCP action or package is added. See
[initial implementation](tasks/2026-11-11-story-orbit-showcase.md) and
[reference alignment, source credits and verification](tasks/2026-11-11-story-orbit-reference-match.md).
Live visual validation was not performed; existing music-home MCP checks and
Debug x64 compilation passed.

## VPN page and local Particle — 2026-11-11

Follow-up: constrained page content now explicitly centers within the viewport,
and the particle canvas uses LTR physical coordinates even in Persian. Pointer
positions are read from that canvas rather than the RTL parent. See
[centering/input fix](tasks/2026-11-11-vpn-centering-pointer.md); live mouse/resize
verification remains separate from successful build and headless checks.

VPNPage now uses its own upstream-derived Particle control, retaining the effect
with bounded work and explicit Win2D/observer cleanup. DevWinUI remains installed
for other pages, per the user's scope. The page has responsive translucent
cards, live fa/en resources, dark/light/high-contrast, shared loading and
accessible controls. Internet state comes from Windows; no VPN tunnel service
exists yet, so usage and Mizon connection status remain honestly unavailable.
The setup action opens Windows VPN settings; it does not establish a connection.

The page exposes independent MCP VPN read/control scopes, including saved
particle preference, loading and bounded errors. See [VPN contract](../../Mcp/VPN.md)
and [validation/remaining visual checks](tasks/2026-11-11-vpn-page-integration.md).
Debug x64, isolated behavior/permission tests and native helper/catalog checks
passed. Actual UI, Narrator speech and full-app AOT publication were not tested.

## Correlated deep-link responses and taskbar loading — 2026-11-11

The existing `mizon` protocol now declares `ReturnResults="optional"`. Native
results use the bounded version-1 source-generated JSON envelope in
`Shell/Navigation/AppDeepLinkResult.cs`; see [the caller contract](../../DeepLinks.md).
Program retains the native result operation before single-instance redirection
returns. Startup, cancellation, replacement, failure and closure report at most
once through the existing navigation flow. Page-only success is explicitly
`opened`; profile, comment, story readiness and playback/download use their
actual completion outcome. Normal shell links keep their existing behavior.

The independent taskbar profile waits for a verified native response and shows
a stationary ProgressRing beside the unchanged presence badge/photo animation.
It uses the main app's published PFN, a caller-owned HWND, a 60-second deadline,
and account/disposal cancellation. No token is published to the companion.
MCP navigation receives typed receipts and native pending URI under existing
independent navigation permissions; it still cannot play/download music.

Debug x64 and headless/native helper checks passed. Deployment, actual taskbar
child-HWND result delivery/focus, visible ring/DPI and Narrator speech remain
unverified; no Windows UI automation or registration changes were performed.
The changed protocol manifest requires a normal MSIX Deploy before runtime use.
See [integration evidence and limits](tasks/2026-11-11-deep-link-results-integration.md).

## Fullscreen header and window controls — 2026-11-11

Crash follow-up: native thumbnail/F11/button presenter mutations are deferred and
coalesced outside input callbacks; chrome updates follow presenter completion,
toolbar motion is stopped before replacing the presenter, and native header
regions wait for the new inset layout. Late/disposed callbacks are guarded.
Debug x64 build and 215 access/transition assertions passed. The reported
CoreMessagingXP stowed exception lacked its inner exception/dump. The user then
retested fullscreen entry/exit and confirmed no further crash on 2026-11-11.
This is user-reported live validation, not an automated reproduction of its cause.
See [crash evidence](tasks/2026-11-11-fullscreen-crash.md).

The following visual fix suppresses RootGrid's automatic F11 hover tooltip and
removes F11 from the exit-button tooltip. F11 still invokes the same operation and
remains available as Narrator accelerator metadata; see [tooltip follow-up](tasks/2026-11-11-hide-fullscreen-tooltip.md).

Home's hardcoded 148-DIP caption margin is replaced by the actual Windows
RightInset converted through the current XAML scale; fullscreen reserves zero
caption space and clears stale native passthrough regions. A top-edge WinUI
overlay reveals minimize/exit/close controls without reflow; F11 uses the same
presenter operation. This is app-owned UI: the installed SDK has no configurable
OS-provided mouse-hover fullscreen toolbar. Minimize retains fullscreen.

Independent window read/control MCP grants expose a bounded state and explicit
fullscreen setting; older grants do not authorize either. Debug x64 build,
187 access assertions, 41/41 MCP protocol groups and the NativeAOT MCP host/catalog
passed. Live hover/DPI/Narrator/fullscreen restore were not automated.
See [implementation and validation](tasks/2026-11-11-fullscreen-header.md) and
[MCP contract](../../Mcp/WINDOW_PRESENTATION.md).

## Taskbar mood click effect placement — 2026-11-11

The click effect now sits entirely above the actual taskbar top, separated by
8 logical pixels and horizontally centered on the emoji. Screen-to-XAML
conversion preserves placement across DPI changes; invalid/disconnected roots
cancel the popup through its existing cleanup path. The main-window emoji is
unchanged. See [verification and limits](tasks/2026-11-11-taskbar-mood-effect-above.md).

## Taskbar placement recovery — 2026-11-11

The profile/mood host now reclaims the rightmost suitable free space when Windows
removes an item. Removed the sticky previous-position shortcut; unchanged bounds
still skip native movement. Debug x64 build, 36 actual companion layout checks and
159 existing MCP access checks passed. Live shell UI was not manipulated.
See [evidence and limits](tasks/2026-11-11-taskbar-reclaim-space.md).

## Header/taskbar presence — 2026-11-11

Header and taskbar share a bottom-right online/offline badge with a transparent
photo cutout. The main window's focus and existing authenticated SignalR connection
own the state; disconnected, inactive or closed ownership cannot stay green.
Taskbar process/lease checks preserve the companion's independent lifetime.
`mizon_get_presence_state` adds a separate read-only Presence consent group.

The follow-up increases badge clearance to 2.5 logical pixels, keeps the badge
stationary while only the photo animates, and extends the taskbar HWND region to
include the whole badge. See [spacing/motion evidence](tasks/2026-11-11-profile-presence-spacing.md).

Verified: integrated Debug x64 build; 38 coordinator/IPC assertions in managed and
NativeAOT execution; 50 avatar/taskbar checks; 159 MCP access assertions; 38/38 MCP
protocol groups; native MCP catalog and matching server/SDK SignalR diagnostics.
No live UI, Narrator speech, self-approval or whole-app NativeAOT publish was tested.
See [implementation, dependencies and limits](tasks/2026-11-11-profile-presence.md).

## Featured media spectrum and transitions — 2026-11-18

- The border watches high contrast through the host window's desktop `ThemeSettings`. The legacy `AccessibilitySettings.HighContrastChanged` registration returned `0x80070490` in the packaged app's `Hero_Loaded` and interrupted player initialization. Managed and NativeAOT tests with a hidden WinUI window reproduced the failure and verified repeated initialization and disposal with the desktop API. If desktop notifications are unavailable, the border reads the current contrast setting without relying on that registration.
- The music home hero draws a thin radial Composition border that follows the mouse on the music page within 76 DIPs of the player. The light strengthens smoothly toward the edge, tracks scroll and viewport changes, and fades farther away. Its palette comes from the selected artwork or one cached video frame, with the selected video's poster as fallback. Reduced motion makes visibility immediate, and inactive or high-contrast surfaces suppress the effect.
- A separate exterior halo takes its input from the live spectrum stroke, retains its local colors through a GPU Gaussian blur, and shares the stroke's proximity opacity. The halo is created on demand and stays outside the rounded player through a geometric clip. The artwork shadow has independent ownership. Managed and NativeAOT WinUI smoke checks covered the effect graph, bounds changes, visibility and disposal. Live rendering in the installed page was not examined.
- The hero's Combined Lights treatment pairs its ambient and pointer-follow lights with a press ripple. Primary clicks and touch presses inside the active hero start a warm Composition spotlight at the press position, expand it and fade it out. Reduced motion, viewport loss and fullscreen stop the dynamic lights. Native pointer and focus handling stay with the existing controls. Managed and NativeAOT WinUI checks covered the light registrations, press gating, rapid restarts and disposal. The installed player was not visually tested.
- The hero rechecks its bounds against the main feed viewport when the retained music page reattaches, including after scroll restoration. An unchanged offset can leave XAML with no new effective-viewport event. The refresh reactivates visible content and lights without forcing a scroll or changing focus. Managed and NativeAOT hidden WinUI checks covered same-offset reattachment without a viewport notification and the offscreen case. The installed app's full navigation and appearance were not tested.
- Managed and NativeAOT proximity checks covered all four sides, diagonal distance, the range boundary and repeated Composition attachment and cleanup. Live pointer routing during scroll was not exercised in the installed app.
- The outgoing image or representative video frame remains behind the incoming layer until it is ready. The directional fade, scaling and pivot all use the media layer's Composition visual while the transport and focus targets stay in place. Assigning the XAML element's `CenterPoint` after `GetElementVisual` previously threw `0x80070005`. Selection cancels stale sampling and previous transitions.
- Existing MCP music-home action scopes and controller mappings remain the entry points. Managed and NativeAOT checks exercised palette sampling with generated media, and a hidden WinUI window verified the reveal regression, repeated interruption and hover state transitions. The MCP access and gamepad suites passed. Actual animation appearance, Narrator, and physical Xbox input were not checked.

## Music home localization, MCP and artwork — 2026-11-11

- Music home uses Light, Dark and High Contrast resources for widget ink, captions and loading surfaces. Artist and section accents follow the local theme, editorial story text adapts where it extends beyond photos, and the hero's dark media overlays use matching transport foregrounds. Managed and NativeAOT WinUI checks exercised the palette and skeleton brushes through a Light–Dark–Light round trip. Full-page visual inspection in the installed app was not performed.
The current music home (`MusicPage`, not details `MusicsPage`) now uses live
Persian/English resources for center cards, five widgets, story viewer and profile/
demo previews, with language-specific direction/fonts and Narrator labels.
Language changes preserve decoded images, models, card identity and selection.

Three typed MCP tools expose bounded active-page state, refresh and allowlisted
actions through the actual page/controls. Music read/control/submit consent is
independent from all prior grants. Cached offscreen pages cannot be read. Playback
handoff, cancellation, revocation, redaction and remembered scopes are covered.
See [MCP music home](../../Mcp/MUSIC_HOME.md) and
[the task evidence](tasks/2026-11-11-music-home-mcp-localization.md).

Verified: WinUI Debug x64 build; 134 production access-service assertions; 35/35
SDK/protocol groups; published NativeAOT MCP discovery 1/1; 750 presentation and
resource checks in both managed and NativeAOT execution. Test `.resw` outputs are
excluded from the main MRT resource scan, including nested test `bin` folders.
Existing preview/nullability/trim warnings remain; whole-app NativeAOT publishing,
live permission approval, visual layout/animation and actual Narrator output were
not tested. No Windows UI automation or real MCP self-approval was performed.

Related server commit `f939cb1ce2a964eef62a62a094c81ce95de42c20` replaced artwork
for 12 demo stories and 4 featured slides through a narrow .NET Logic operation.
Dedicated media IDs prevent stale image caches and preserve original avatars/music
covers. Canonical server App_Data paths, licensing, checksums, idempotency and actual
read-operation verification are documented in the server task note. No schema or
SDK upgrade is required. The new home MCP scopes need the user's own in-app grant
when the updated application/host is launched; older scopes do not inherit them.

## .NET 11 migration

The current project graph targets .NET 11; SDK 11.0.100 is pinned with patch-only
roll-forward. Windows target/minimum OS versions and Windows App SDK versions stay
unchanged. See [the migration task](tasks/2026-11-10-net11-upgrade.md) for validation
and the benchmark boundary. Previous checkpoint results below remain historical.

The migration reproduced an ExplorerCommands clean-build failure inside Visual
Studio's full-framework MSBuild (`GenerateClsidMap`, incompatible HostModel metadata
method). The project now uses the official .NET TaskHost for the three SDK COM
generation tasks. A fresh VS Rebuild passes; COM hosting remains enabled. No SDK
installation files, Windows registration or running companion processes were patched.

Fresh .NET 11 verification includes all 16 existing projects plus the new headless
benchmark, main WinUI Debug/Release x64, managed regression suites, NativeAOT
activation/pinning checks and actual NativeAOT MCP catalog validation. The detailed
task note separates compile checks, synthetic behavior and unverified visual/live
scenarios. Existing preview/nullability/WinRT and Release trim warnings remain.

## Latest completed behavior

### Canonical deep links

- [DeepLinks.md](../../DeepLinks.md) lists 18 supported route definitions and the nine settings section slugs. `AppDeepLinkCatalog` and `AppActivationRoute` are the runtime authority.
- Public IDs are GUIDs. Normal music detail navigation does not autoplay; explicit play/download links retain separate actions.
- Single-instance activation, pending content after sign-in, invalid-link rejection, cancellation/supersession and sign-out guards are implemented.
- The user explicitly rejected a public Welcome link. `mizon://welcome`, its legacy aliases and typed navigation requests are rejected. Welcome remains internal session validation. MCP can report the internal location as `welcome` with `uri=null`; the dedicated authentication development tools remain available under their existing consent scope.
- The navigation MCP tools can open declared destinations and read location state. They cannot submit forms, play/download tracks or read all destination business data under that permission.

### Pin main application to the taskbar

- The header profile menu contains the localized “Pin Mizon to the taskbar” action, styled with the existing profile actions and Narrator metadata.
- `TaskbarPinService` queries actual Windows pin state when the menu opens and when the main window reactivates while the menu is present. A pinned app hides the action; an external Unpin is detected on the next refresh. There is no persisted fake “pinned” flag or constant polling loop.
- Clicking first waits for the native MenuFlyout to finish closing, then calls the official Windows pin request. The user confirms in Windows. Duplicate requests are gated; cancellation and app shutdown respect the outstanding native operation's ownership.
- The new MCP tools are `mizon_get_taskbar_pin_state` and `mizon_request_taskbar_pin`. Separate taskbar read/control grants default to false, are explicitly approved in the app, and can be revoked. The adapter shares the same service as the profile menu.
- The new implementation targets pinning the **main application icon**. It does not replace or change the existing independent profile/mood taskbar companion.

## Verification evidence for this checkpoint

The checks below were executed during the latest implementation work on the developer machine. They are historical evidence for that source state; rerun relevant checks after changes.

| Check | Observed result | Scope |
| --- | --- | --- |
| Main WinUI build | `Debug x64` passed | Compiles app, generated XAML/projections and dependent payloads; existing warnings remain |
| Activation/App Actions suite | 600 assertions passed, managed and NativeAOT win-x64 | Production parser/catalog/action registration fixtures; no app launch or real navigation |
| Taskbar pin service suite | 25 assertions passed, managed and NativeAOT win-x64 | Production service logic with synthetic OS state, unpin refresh, foreground/policy refusal, duplicates, cancellation and disposal |
| MCP protocol suite | 31/31 groups passed | Actual SDK/stdio/isolated pipe boundary, schemas, allowed navigation destinations, independent taskbar tools and connection lifecycle |
| MCP access integration suite | 110 assertions passed | Production permission service/view model/adapters with synthetic backend and isolated consent store; persisted/revoked scopes, redaction, errors and cleanup |

Local evidence files were written under `D:/MizonTaskDiagnostics`: `taskbar-pin-build.log`, `taskbar-mcp-protocol.log`, `taskbar-mcp-access.log`, `taskbar-pin-aot-build.log` and the Welcome-removal AOT logs. These files are local diagnostics, not required repository inputs and not intended for Git publication.

**Not verified by these checks:** actual Windows pin confirmation/acceptance, final menu rendering or animation, real API-backed page navigation, end-to-end music playback, or a full NativeAOT publication of the entire WinUI app. No Windows UI automation or self-approval of a live MCP connection was performed for this work.

## Existing feature areas to preserve

The source contains music discovery widgets/hero/stories, music details with waveform/lyrics/comments/live presence and stem mixing, playlists, following activities, profiles, PiP, mood emojis, theme/material and language preferences, Windows Search, ExplorerCommands, JumpList, App Actions, taskbar preview buttons and independent taskbar companions. This inventory identifies code ownership; it is not a claim that every area is complete or covered by current MCP tools.

The movies/apps destinations use their existing landing implementation. Do not claim film/series detail infrastructure or unrestricted profile/music MCP control that the source does not provide. Follow the separate server/SDK/database handoffs for cross-layer changes.

## Important limits and next-task checks

- Full feature-by-feature MCP business coverage remains future work. Current domains are authentication, appearance, declared navigation, Mizon taskbar pinning, active music home and current-user presence. See [the development guide](../../Mcp/DEVELOPMENT.md).
- Live consent remains user-owned even though paired grants persist. A tool catalog or configured Codex/Claude server does not imply an active grant for a new domain.
- Windows App SDK and some Windows integration surfaces are experimental or OS-dependent. Record installed runtime/build information for integration-specific failures rather than assuming every machine supports the same host.
- Source paths and the backend solution currently reflect this developer's checkout layout. Verify project references when using an independent worktree or a new machine.
- The repository had accumulated many feature changes before this publication task. The publication coordinator owns the initial all-code snapshot. Future tasks should commit only their scoped changes, with their own handoff and push result, rather than sweeping another agent's unfinished files.
- Markdown entry points help agents read the same durable context; they cannot synchronize an already-running AI conversation or prevent concurrent writes. Use [COLLABORATION.md](COLLABORATION.md), separate worktrees and explicit ownership.

### Start panel preview
The Start companion has a clipped avatar with a demo presence dot, a sample username and emoji,
and a local three-card film and series preview. The existing profile snapshot still supplies the
account name and photo. The preview has no backend or permission changes. The footer follows the
start of the Phone Link action band when available and exposes its menu through a native flyout.

Start preview 1.0.95 reuses the four news covers and regular glyphs from the FluentIcons
font. Its local rotation pauses when the host surface is hidden. Recoverable Start
visual-tree errors release the stale panel and retry attachment with a short backoff.

The Start companion uses the live Phone Link backdrop from
`RightCompanion / CompanionRoot / AcrylicBorder`. The search header's acrylic is
a distinct surface. Mizon applies a 3% neutral lift over the borrowed dark
material, behind its content, and leaves light themes, high contrast and solid
fallbacks untinted. Never replace the live backdrop with a screenshot-derived
solid fill. Verify material parity visually on the target Windows build.

The Start companion retains its overlay and owned inset across normal hide/show
cycles and places the overlay under the native animation root when available.
Its host-side timer checks the launcher process handle and
stops on launcher exit or unexpected visual-tree errors. A live or stranded
attachment blocks a second session. Verify by reopening Start repeatedly,
closing the launcher normally, terminating it while Start is open, and
checking that native Start still opens after each case.
