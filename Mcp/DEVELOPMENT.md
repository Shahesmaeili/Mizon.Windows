# MCP is part of feature development

Messenger uses independent read and control grants. The read tool returns
bounded conversation metadata, never transcripts, profile names or media.
Control opens or closes a peer in the signed-in inbox. No tool sends a message,
starts or accepts a call, or grants itself access.

The separate Song recognition consent grants `mizon_get_music_recognition`
and `mizon_cancel_music_recognition`. These tools read the open search status
and ranked public song IDs or stop its current scan. Starting microphone
capture requires the user's action in WinUI. Closing the flyout clears the
snapshot and revocation immediately gates both tools.

The separate Explorer menu consent grants mizon_get_explorer_menu and
mizon_open_explorer_menu_item. The read uses the current account and language's
local menu snapshot. Opening takes one listed key and calls declared in-app
navigation. Authentication and navigation grants do not imply this permission.

The user requires every new or changed user-facing Mizon feature/page to be
accessible through narrowly scoped MCP read-state/actions and to receive meaningful
MCP integration verification. This is a standing development requirement, not a
claim that existing features are already covered.

Current implemented coverage is **Welcome, Login, Registration, Appearance, declared page navigation,
Mizon taskbar pinning, the active music home and track detail pages, current-user online presence, main-window presentation, the active VPN page and the active artist profile**.
Track details has independent read/control grants. Read includes the current
loading stages and bounded audience counts. Control can open or close the live
listeners and views panels on the active track. Individual listener identities
and sample history are not included in MCP responses. Track details read also
returns up to 64 loaded waveform comment IDs and the current preview ID.
Track duration is presented at whole-second precision. The read state
includes the lyric line count and active zero-based line order.
Track details read includes the active timed lyric header and up to 128
word and letter indices. With its control grant, `playLyricWord` accepts the
current track ID, line order and word index to seek to the stored onset.
`playLyricLetter` continues to accept letter indices with estimated seek
times. Untimed sentences have no playback targets.

Track details control can open a loaded marker by ID or close the bubble.
It can also play from a loaded waveform section using the exact start in
milliseconds and the current track's public ID. The in-app buttons and MCP
share the same playback path, gated by the active track and its lifetime.
The existing track read grant also returns the selected output's volume,
mute and volume-unavailable flag. Optional battery percentages distinguish
the whole device, left bud and right bud. A separate flag identifies a known
two-earbud layout while a side's reading is unavailable. Signal is a measured BLE RSSI in
dBm. Reads use the page's latest snapshot and expire with it. Requesting
track state does not start Bluetooth discovery or expose radio addresses.
The same playback snapshot may include bilateral earbud charge, placement,
voltage, temperature, case charge and ANC state when the selected device
driver supplies those values. `mizon_set_headset_noise_cancellation` requires
separate Headset control consent and uses the same operation as the in-app
toggle on the supported device selected in the open playback device picker.
The existing track read grant reports whether ANC can be enabled and an optional
wear requirement (`wear_one`, `wear_both`, or `waiting_for_status`). Turning
ANC off remains possible when the buds have been removed.
The operation takes the desired state and succeeds after device confirmation.
Track details read exposes the identified accessory model and finish, with
pending flags for output switching, volume writes and ANC. The ANC field
remains the latest confirmed device value while a command is pending.
The same tool accepts either its existing `enabled` flag or an explicit
`mode` drawn from the reported listening modes. These writes still require
Headset control and return success only after confirmation by the headset.
Track details read reports the active track's floating-player corner after a
completed snap. The snapshot leaves it unset for free placement, a closed window,
or another track. It exposes no desktop coordinates and adds no window move tool.
Track details read returns up to 64 loaded contributor IDs.
Track details control can open one of those IDs with `contributorPublicId`.
Track details read includes the active insight period, state, aggregate
view/play/comment totals and up to 30 view buckets. Reading a snapshot also
exposes independent comment, listening and pulse load states, reply/timed
comment counts, unique listeners and pulse sample availability. The selected
period applies to `TotalViews` and `Buckets`. Play and comment totals span the
track's lifetime. Track details control uses `insightPeriod` or `insightPanel`
to change the same controls as the app. Track details read also reports up
to 64 loaded track-story IDs, rail loading and failure, the open viewer ID,
and whether the add preview is open. The track details control grant accepts
one `trackStory` value to open a loaded story by public ID, close the story
surface, retry a failed list, or show the existing add preview. Opening a
story uses the normal viewer and can record a view. The preview has no upload action.
Track details also reports the selected album, artists or comments section,
album availability and up to 30 track IDs from the visible rail. The
`trackRelated` control selects a section, retries its failed read or opens an
ID already loaded in that rail. Retry operates on the failed tab, including
the comments tab. Discussion control also accepts `up` to return one level
from the current reply thread. Opening a track updates the current details
surface and keeps one navigation entry. It uses the same action as the
on-screen cards. With track read permission the response identifies the
newly selected track and its loading state.
Wear, charging and case updates come from the selected Galaxy Buds' live
notification session. The case percentage carries a last-known flag when
the latest status has no case reading. Opening and closing the picker preserve
the current observation and its age for the selected output. A lost case
reading stays available as last known for up to 30 minutes in the same process.
The picker and MCP share this reading. `EarbudCaseIsCharging` reports the
case's own power state independently of stored percentages and each bud's
placement. `PlaybackDeviceIsCharging` reports the selected Xbox Wireless
headset's own charging state when available. Both fields are nullable.
Diagnostic replies cannot extend the lifetime of a case reading. Track details
watches the selected Galaxy Buds while the page is active, including when the
picker is closed. An enabled spatial playback session owns the headset watch until the
player changes output or the user disables it. Voltage, temperature and raw signal strength remain optional diagnostics in the
read contract. The visual shortcut shows earbud and case charge and earbud placement.
Track read consent also exposes availability, pending state and enabled
state for 360 Audio. `mizon_set_headset_spatial_audio` uses the native
picker action and requires independent Spatial audio control consent.
An earlier ANC grant cannot start the sensor. The operation has an explicit
desired state and starts tracking on the first valid orientation. Holding a direction for
over seven seconds gradually moves the soundstage center there. Motion samples and
Bluetooth identifiers stay local to the player.
Leaving track details removes the MCP page controls while the selected
output's spatial playback continues. Reopening the track reads that same state.
The AirPods Windows service uses the same headset-control grants for ANC
and spatial audio. Track read consent reports each earbud's placement and independently reported charging status, as well as the connection state on the
selected output. Opening or closing the picker does not affect that connection.
The player automatically follows the selected compatible stereo endpoint.
MCP cannot start the service, change the driver, or connect and disconnect the headset.
The same scope reports whether the active track is downloading or has a
complete file. Track details control can run `downloadAction: "download"`
or `"show_in_folder"` for that track. The actions never take or return a file path.
The declared `music-comment` navigation goes directly to its list entry.
Track discussion has its own read and control grants. `mizon_get_music_discussion`
returns up to 25 rows from the active track. `mizon_manage_music_discussion`
operates the page’s sorting, pagination, threads, exact comment focus, tag
lookup and timestamp playback. It can also post or vote on the user’s request.
Control alone does not return comments or tag search matches. Never retry an
interrupted post automatically. See the [track discussion handoff](../docs/ai/tasks/2026-11-20-music-comment-discussion.md).
See the [waveform preview handoff](../docs/ai/tasks/2026-11-20-track-popups-waveform-markers.md)
and the
[track detail handoff](../docs/ai/tasks/2026-11-20-music-details.md) for the
bounded state and cover/repeat operations.
VPN has independent read/control grants; [VPN.md](VPN.md) documents its bounded
page state, decorative-particle preference and fixed Windows settings launch.
There is no tunnel engine or configuration mutation in these tools.
Artist profile has independent read/control grants. Read returns a bounded
current view and its latest 48 loaded tracks. Control can change the signed-in
account's follow state, load the next track page and open track details already
present on that page. The [task handoff](../docs/ai/tasks/2026-11-16-person-profile.md)
describes the shared UI and API behavior.
Main-window read/control permissions are independent from appearance and music;
see [window presentation](WINDOW_PRESENTATION.md) for its bounded state/actions.
Appearance, navigation and taskbar pinning have independent read/control permissions; authentication grants never authorize them.
Authentication also covers bounded controller focus, keyboard and help on its
active pages; [AUTH_GAMEPAD.md](AUTH_GAMEPAD.md) defines the read state and actions.
Controller actions cannot activate a button or bypass separate form-submit consent.
Music home has its own read/control/submit permissions. Its bounded cards, featured
player, stories and widget actions are documented in [MUSIC_HOME.md](MUSIC_HOME.md).
It is not a general music-detail, profile, database or backend API surface.
Online presence has an independent read-only scope; see [PRESENCE.md](PRESENCE.md).
Its shared indicator snapshot cannot change focus, publish presence or inspect other users.
Navigation itself exposes location state and opening allowlisted pages/popups only.
Its optional per-invocation result preserves bounded route completion data under
navigation read consent; see [navigation results](NAVIGATION_RESULTS.md).
Its approval does not authorize domain data, playback or downloads. Extend
coverage with the feature being worked on. Do not silently expose unrelated pages,
all services, all endpoints, or arbitrary code execution.

The configured Codex server is named `mizon`. At the user's explicit request,
approval of a paired client now persists across app/host restarts until revoked
inside Mizon. Initial consent still belongs exclusively to the user. A configured
server/profile or a self-reported name does not itself grant access.

For visual-only styling changes, reuse the existing MCP contract and relevant
checks; do not invent tools or implementation-mirroring tests for colors, margins
or layout. New behavior or observable state requires meaningful MCP coverage.

## Existing implementation map

Paths below are relative to the Windows app repository root:

| Responsibility | Existing path |
| --- | --- |
| Typed request/result DTOs and source-generated JSON | `Mcp/Mizon.Windows.Mcp.Contracts/McpAuthContracts.cs` |
| Bounded current-user pipe protocol | `Mcp/Mizon.Windows.Mcp.Contracts/McpPipeProtocol.cs` |
| Scope and connection permission policy | `Mcp/Mizon.Windows.Mcp.Contracts/McpAccessPolicy.cs` |
| DPAPI-protected client proof and remembered scopes | `Mcp/Mizon.Windows.Mcp.Contracts/McpClientCredentialStore.cs`, `McpRememberedGrantStore.cs` |
| App-owned consent, connection lifetime and IPC dispatch | `Integrations/Mcp/McpAccessService.cs` |
| Live authentication-page/business adapter | `Integrations/Mcp/McpAuthenticationService.cs` |
| Typed appearance contract and shared-settings adapter | `Mcp/Mizon.Windows.Mcp.Contracts/McpAppearanceContracts.cs`, `Integrations/Mcp/McpAppearanceService.cs` |
| Typed navigation contract and shared deep-link adapter | `Mcp/Mizon.Windows.Mcp.Contracts/McpNavigationContracts.cs`, `Integrations/Mcp/McpNavigationService.cs`, `Shell/Navigation/AppDeepLinkCatalog.cs` |
| Typed taskbar pin contract and shared profile-menu adapter | `Mcp/Mizon.Windows.Mcp.Contracts/McpTaskbarPinContracts.cs`, `Integrations/Mcp/McpTaskbarPinService.cs`, `Integrations/Taskbar/TaskbarPinService.cs` |
| Typed music home contract, input validation and independent permission flags | `Mcp/Mizon.Windows.Mcp.Contracts/McpMusicHomeContracts.cs`, `McpAccessPolicy.cs`, `McpAuthContracts.cs` |
| Music home adapter and active-page lifetime boundary | `Integrations/Mcp/IMcpMusicHomeService.cs`, `Integrations/Mcp/McpMusicHomeService.cs`, `Features/Music/Discovery/MusicPage.Mcp.cs` |
| Shared featured player, story and widget controls | `Features/Music/Discovery/DiscoveryFeatureHero.Mcp.cs`, `StoryViewer.Mcp.cs`, `ArtistSpotlight.Mcp.cs`, `WeeklyRhythmPanel.Mcp.cs`, `LatestMusicNewsPanel.Mcp.cs`, `MusicDiscoveryRail.Mcp.cs` |
| Stdio host using the official MCP SDK | `Mcp/Mizon.Windows.Mcp/Program.cs` |
| Explicit tool discovery and dispatch | `Mcp/Mizon.Windows.Mcp/MizonAuthTools.cs` |
| Music home tool input schemas and explicit parser | `Mcp/Mizon.Windows.Mcp/MizonMusicHomeTools.cs` |
| Current-user presence contract and read-only adapter | `Mcp/Mizon.Windows.Mcp.Contracts/McpPresenceContracts.cs`, `Integrations/Mcp/McpPresenceService.cs`, `Features/Profiles/Presence/ProfilePresenceContracts.cs` |
| Input descriptions and generated output schemas | `Mcp/Mizon.Windows.Mcp/MizonAuthSchemas.cs` |
| Companion-to-app connection and cancellation | `Mcp/Mizon.Windows.Mcp/MizonAuthPipeClient.cs` |
| Consent/settings interface | `Integrations/Mcp/McpAccessPanel.xaml`, `Integrations/Mcp/McpConnectionCard.xaml`, `MainWindow.Mcp.cs` |
| Protocol, schema, SDK and permission checks | `Mcp/Mizon.Windows.Mcp.Tests/` |
| App permission/appearance adapter integration checks | `Mcp/Mizon.Windows.Mcp.AccessTests/` |
| Music home contract, SDK dispatch and production adapter checks | `Mcp/Mizon.Windows.Mcp.Tests/MusicHomeContractTests.cs`, `MusicHomeDispatchTests.cs`, `Mcp/Mizon.Windows.Mcp.AccessTests/MusicHomeTests.cs` |
| Live music-widget localization model checks | `Mcp/Mizon.Windows.MusicHome.LocalizationTests/` |
| Client launcher and setup | `Mcp/ClientSetup/README.md` |

Backend operations live in
`C:/Users/Ali/source/repos/Mizon.Server.API/Mizon.Server.Logic/Operations`.
Shared contracts and client SDK live in `D:/source/repos/Mizon.API/Mizon.API`
and `D:/source/repos/Mizon.API/Mizon.API.Client`. If these repositories move,
resolve their actual roots before editing; do not create a second copy.

## Nearby device discovery

`mizon_get_nearby_devices` reads the shared discovery status, total and per-platform
counts and public media transfer totals under the separate **Nearby devices** read scope. It can neither enable
advertising nor read device, account or network identifiers. The Windows header
owns local discovery preference changes. Scope and transport checks live under
`Mizon.Windows.Mcp.AccessTests` and `Mizon.Windows.Mcp.Tests` respectively.

## Implementing a feature

1. Define the minimal observable state and user-intended actions. Add a
   feature-specific typed contract/adapter when extending beyond authentication;
   do not turn the authentication DTO into an arbitrary command envelope.
2. Publish explicit tool names, descriptions, required/optional inputs, enums,
   limits and output schemas through `tools/list`. Keep schema and runtime DTOs
   synchronized. Agents should know the contract without seeing app source.
3. Call the same business service, operation or live-page view model as the UI.
   Preserve its validation, authorization, navigation and lifecycle. Do not
   resolve a second transient page/view model that is disconnected from the UI.
   Marshal UI-owned changes to its dispatcher; keep I/O asynchronous.
4. Add an explicit permission group for each new feature domain in the existing
   in-app gate and consent UI. Authentication read/control approval must never
   implicitly authorize music, settings or other future tools. Within each group,
   distinguish reads, control and consequential submission where appropriate.
   Show the user the new requested scopes before granting access. Discovery may
   list the catalog before approval, but protected data/actions remain gated.
   There must be no MCP operation to approve itself or alter its own scopes.
5. Preserve the user-requested persistent pairing policy. A random credential tied
   to a locally configured host profile restores only the exact scopes approved by
   the user. Never restore by client name, title, version or logo. New domains must
   still get explicit approval; authentication grants do not authorize future
   features. Revocation removes the saved grant and cancels every live session for
   that identity, including work from an older authorization generation. Offline
   approved clients stay visible and revocable. Global disable suspends access
   without forgetting grants. Legacy clients with no pairing proof stay session-only.
   Tool discovery must be side-effect free: return schemas without connecting to
   the app or creating a consent request. Only explicit tool calls connect. Keep
   pipe-availability deadlines separate from the UI-dispatched handshake budget;
   a temporarily busy UI must not cause repeated consent requests.
6. Use source-generated JSON and explicit dispatch compatible with .NET 11 and
   NativeAOT. Avoid reflection-based discovery, dynamic invocation and generic
   shell/SQL/HTTP execution tools. Propagate cancellation and release subscriptions,
   streams, UI bindings and connection resources. Never automatically retry a
   mutation whose result may already have reached the backend.
7. Return sanitized structured outcomes. Distinguish permission, validation,
   unavailable-page, cancellation and backend errors. Read-state DTOs must not
   contain passwords, tokens or cookies; diagnostics must not log secret input
   or raw authentication responses.

## Definition of done

- The feature's intended reads/actions are discoverable with accurate input and
  output schemas; existing callers continue to work or receive an explicit,
  documented contract change.
- Meaningful MCP tests exercise the feature through its actual MCP transport or
  dispatcher boundary and check the observable result, not merely method calls.
  Include applicable pending/denied/revoked and insufficient-scope cases,
  cancellation/errors, restart restoration, offline/live revocation, wrong proof,
  corrupt/failed storage, stale/disconnected sessions and cleanup. New business
  scenarios need coverage beyond the existing authentication smoke checks.
- Reuse existing tests and test doubles where possible. For real app integration,
  use a user-approved connection and only task-authorized changes. Never automate
  consent, create a real account, submit real credentials or mutate real user
  data solely to obtain a green test. Prior task authorization does not remove
  the technical in-app permission gate.
- Run the relevant build, source-generation/AOT checks and MCP integration checks.
  The existing baseline commands are in
  [the protocol test README](Mizon.Windows.Mcp.Tests/README.md). They exercise the
  actual SDK without opening the app, approving consent or submitting a form.
- Headless MCP tests verify functional behavior/state and do not replace visual,
  animation or UI performance checks. They cannot prove layout, hover, connected
  animation, translucency or rendering smoothness. Respect the user's existing
  request not to use Windows UI automation unless they explicitly ask for it.
- Report what was implemented and checked, including any test blocked by missing
  user consent or unavailable services. Do not call unexecuted app integration,
  visual behavior or every existing feature verified.

Track details exposes `CanShareTrack` and uses `shareAction: "copy_link"` or
`"open_windows_share"` under the track details control grant. Both use the
same active-track checks and actions as the buttons. Opening Windows Share
presents the OS surface for the user to select a recipient.

Track details exposes a bounded reaction list with each type ID, emoji, count,
selection, and pending state. The track details control grant accepts
`reactionTypePublicId` for one reaction from the active page and reuses the same
cancellable transfer and rollback as the native reaction button.

Track insights exposes up to five recent playlists in `RecentPlaylists`.
The track-details control grant accepts `openPlaylistPublicId` for one
of those rows on the active page and uses the same navigation as its card.

The track-details grant can read bounded lyric row orders and timestamps.
Its control counterpart uses `playLyricLine` with the current public
track ID and an existing lyric row order.

The track transport exposes previous and next availability for its active
playlist. Track details control can send queueStep previous or next. It
calls the same queue operation as the visible transport; no queue is
created by reading the state or moving from a standalone track.

Track details repeatMode accepts off, one and all. Readback reports the
mode separately. The legacy repeatEnabled action still controls single-track
repeat for existing clients.

Track Details permissions also cover the opened music album. The active
album snapshot includes the current page and public media IDs. Control
accepts open_album from the track's insight action, then albumAction for
next, previous, retry or a media ID listed on the current album page.

Track lyric translation uses the existing Track Details read/control grants.
Read returns only the available translation IDs and titles and the current
selection. Control accepts `selectLyricTranslation` for the named active
track. A null lyric ID restores the original text alone. The handler shares
the ComboBox selection operation and rejects unavailable or stale IDs.
