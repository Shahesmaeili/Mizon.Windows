# Mizon Windows project map

This is the Windows client source repository, not the backend or database repository. Read [AGENTS.md](../../AGENTS.md) and [COLLABORATION.md](COLLABORATION.md) before editing. [HANDOFF.md](HANDOFF.md) records the latest verified state; source and a fresh build take precedence over historical counts in documents.

## Repository boundaries and dependencies

| Repository/component | Responsibility |
| --- | --- |
| `Mizon.Windows` (this repository) | WinUI application, local playback, native Windows integration, Windows MCP adapter and companion tools |
| `Mizon.API.DotNet` on GitHub; local folder `Mizon.API` | Shared .NET HTTP/streaming/SignalR infrastructure and typed operation SDK |
| `Mizon.Server.API` | HTTP endpoints, business operations, authentication and server-side processing |
| `Mizon.Database` | EF code-first entities, configuration and migrations |

The current developer checkout places this project at `D:/source/repos/Mizon.Windows/Mizon.Windows`, the SDK at `D:/source/repos/Mizon.API`, and the backend at `C:/Users/Ali/source/repos/Mizon.Server.API`. These are machine-specific locations, not portable API contracts. Resolve the real repository roots on a new machine. The application project currently references the SDK through `../../Mizon.API/Mizon.API.Client/Mizon.API.Client.csproj`; the backend solution also references the Windows project. Preserve or deliberately update that checkout layout instead of creating a duplicate source tree.

`ExplorerCommands/`, `Mcp/`, `Taskbar/` and `WindowsSearch/` belong to this Git repository. They contain separate build projects, not separate Git repositories. Their generated `bin`, `obj`, package payloads and installed copies are not the source of truth.

## Visual Studio checkout synchronization

After publishing a Windows change intended for local use, resolve the actual
`Mizon.Windows.csproj` path from the user's Visual Studio solution. Fetch the
published branch and integrate the reviewed change into that checkout, even
when the task was developed and tested in a separate worktree.

- Fast-forward when possible. For a diverged local development branch, review and
  integrate in a separate worktree first, keeping its commits and uncommitted
  edits. Do not publish unrelated local commits.
- Confirm that the published commit is an ancestor of the local checkout's
  `HEAD`, then build that project path with the existing Visual Studio configuration
  when it is safe to do so. Do not make Git updates part of the build.
- Report the local checkout, build and running-app state separately. The next
  build or start loads the updated source. Do not stop a shared debug session
  merely to synchronize files, and report any conflict or lock that prevents
  safe integration.

## Runtime and build configuration

VPN source lives in `Features/Vpn/`, including the particle scene and read-only Windows network state. The [VPN MCP adapter](../../Mcp/VPN.md) shares that state with the page.

- Main project: `Mizon.Windows.csproj`, target `net11.0-windows10.0.26100.0`, minimum Windows target `10.0.19041.0`.
- `global.json` selects .NET SDK 11.0.100 with patch-only roll-forward. All companion
  and verification projects target .NET 11; the OS target/minimum versions are independent.
- The project uses WinUI 3 and currently references experimental Windows App SDK packages plus preview language/SDK components. Read the project file for exact versions rather than silently upgrading them.
- Use a matching `x64` or `ARM64` platform and RID throughout the Windows app and its companions. Keep both supported. Install the matching MSVC desktop tools and Windows SDK libraries for NativeAOT. An x64 host's linker and XAML compiler can produce ARM64 binaries when the ARM64 target tools and libraries are available.
- Use `dotnet publish -c Release -r win-arm64 -p:Platform=ARM64` or the corresponding Visual Studio ARM64 publish profile. Use `win-x64` and `Platform=x64` for the x64 counterpart. Verify the generated package's `ProcessorArchitecture` and the machine type of the app, taskbar hosts, Explorer COM DLL and native dependencies.
- For each new or updated NuGet package, inspect the restored `win-arm64` runtime graph and check separately for DLLs loaded through P/Invoke, COM or a vendor SDK. Tool binaries run on the build host; shipped libraries must match the target architecture. An ARM64 compile does not prove that a vendor driver, Windows extension or accessory works on ARM64 hardware.
- `Program.cs` owns the custom entry point and single-instance activation. `App.xaml.cs` owns DI, startup, protocol/App Actions handling and shared service lifetime. `MainWindow` owns the window material, title bar and main navigation frame.
- Debug compilation, package deployment and NativeAOT publication are different checks. Passing one does not establish the others.
- ExplorerCommands publishes a native COM DLL using source-generated .NET interop. Its package path, class IDs and shell extension registration remain stable across both architectures. Test class activation and command enumeration on each architecture when the interop changes.
- The build also builds/packages the MCP host, taskbar profile companion and ExplorerCommands payload. Inspect custom targets before changing build ordering or resource merging. A build may stop the Mizon Explorer command host to release its binaries; do not replace this with an indiscriminate Explorer restart.
- Package installation/registration, certificates and native shell integration have additional machine requirements. Build-only checks do not install or enable them.

## Async return types

Prefer `ValueTask<T>` for measured hot paths that frequently return a
synchronous result, such as a memory-cache hit, and have one direct await
per call. Keep `Task<T>` for shared in-flight work, repeated awaits, task
combinators, and public or framework contracts that already require it.
Only call `AsTask()` once at an actual composition boundary. Preserve
cancellation, timeouts, and fault behavior, and apply the CA2012 guidance.
Non-generic methods that already return `Task.CompletedTask` need their
own allocation or throughput evidence before a conversion.

Review the cache-hit and cache-miss paths together. Check allocations on the
hot path, and exercise pending work, cancellation and the existing consumer
contract. Keep source-generated JSON and test NativeAOT where supported.

## Touchscreens and pens

Touch and pen support are required across all Windows pages, dialogs, popups,
and controls, including shared shell features. Every task changing an interactive
surface must account for both inputs during implementation and verification.

- Use native WinUI buttons, text entry, sliders, menus, scrolling, and selection
  for their platform touch and pen behaviors. Reuse the same action for tap,
  pen tip, mouse, keyboard, Xbox, and Narrator where each is applicable.
- Give frequent actions comfortable targets. Aim for 40 × 40 effective pixels
  or larger, including invisible hit padding where the visual is compact.
  Check targeting at the minimum window width and multiple display scales.
- Offer tap or an accessible menu for actions also offered on hover, right
  click, or the mouse wheel. Reserve hover for previews and visual feedback.
  Preserve native press-and-hold and pen context gestures when supported.
- On a scrolling surface, commit tap actions after WinUI recognizes the tap.
  Capture a pointer only for an intentional continuous gesture and match its
  pointer ID. Keep scrolling, text selection, and unrelated contacts available.
  Release ownership on cancel, capture loss, app deactivation, or unload.
- Distinguish pen-tip contact from hover, barrel and eraser input where a
  custom control owns pointer handling. Use pressure only for features where
  pressure has an intentional meaning.
- Verify tap, scroll, long press, drag, cancellation and repeated activation
  where applicable. Use headless tests for pure gesture logic and permission
  scopes. Record what was exercised on a real touchscreen or pen separately.

See Microsoft's [touch interaction guidance](https://learn.microsoft.com/en-us/windows/apps/develop/input/touch-interactions)
and [pointer input guidance](https://learn.microsoft.com/en-us/windows/apps/develop/input/handle-pointer-input).

## UI and feature ownership

Put each capability's pages, view models, supporting state and controls in
one feature. Give the owning folder the matching namespace and name
cross-feature dependencies explicitly. Keep partial classes together in
one namespace, including native implementations split across driver folders.
App-wide framework imports live in `GlobalUsings.cs`. Source-linked files
retain the imports needed to build independently.

| Area | Source |
| --- | --- |
| Entry, windows and navigation | `App.xaml`, `Program.cs`, `Shell/`, `Shell/Navigation/`, `Shell/Search/` |
| Authentication | `Features/Authentication/`. Registration is a mode of `LoginPage`; gamepad input has its own subfolder. |
| Music home and suggestions | `Features/Music/Discovery/` and `Features/Music/Suggestions/`. Shared catalog cards live in `Features/Music/Catalog/`. |
| Track details, library, video and playback | `Features/Music/Details/`, `Features/Music/Library/`, `Features/Music/Video/` and `Features/Music/Playback/`. |
| Profiles, stories and following | `Features/Profiles/`, `Features/Stories/` and `Features/Following/`. Presence and mood belong to profiles. |
| Settings and VPN | `Features/Settings/` and `Features/Vpn/`. |
| Reusable UI, MVVM and imaging | `Shared/`; keep business and window ownership in the feature or shell. |
| Diagnostics, localization and storage | `Infrastructure/`. Localized string resources stay in `Strings/`. |
| Windows integrations | `Integrations/` contains Explorer, taskbar, App Actions, nearby discovery and audio hardware adapters. |
| MCP and native companion hosts | `Integrations/Mcp/` contains app adapters. `Mcp/`, `ExplorerCommands/`, `Taskbar/` and `WindowsSearch/` retain separate build projects. |
| Package metadata | `Package.appxmanifest` owns the package version and identity. See [the Windows listing](../windows-metadata.md) for metadata and release versioning. |


The names `MusicPage` (discovery) and `MusicsPage` (details) are intentionally documented because they are easy to confuse. Do not rename them during unrelated work. View-model names end with `ViewModel`.

`SectionLandingPage` currently hosts the movies/apps landing destinations. Do not invent fully implemented movie, series or genre detail pages merely because a future feature is mentioned in conversation.

## Navigation and deep links

The supported catalog is [DeepLinks.md](../../DeepLinks.md), backed by `Shell/Navigation/AppDeepLinkCatalog.cs` and `AppActivationRoute.cs`. Use public GUID identifiers, never database integer IDs. Route strings are independent of the displayed language.

- `mizon://welcome` is deliberately unsupported. Welcome remains an internal session-validation page; dedicated authentication MCP development tools can still inspect/open/retry it through the app's permission gate.
- A normal music detail link does not autoplay. Explicit `action=play`/`action=download` links retain their own behavior.
- Content links received while signed out preserve their target until normal authentication succeeds. Explicit logout cancels pending activation; navigation cannot race an outstanding sign-out.
- Invalid input must not erase a valid queued destination. Newer requests supersede older asynchronous navigation work.
- MCP page navigation uses the same routing flow, but never exposes arbitrary URI execution, automatic playback or download under a navigation permission.
- Connected animations are optional inputs to navigation. Pages must also work with direct links, cached-page reuse and no animation source.

## MCP capability boundary

See [Mcp/DEVELOPMENT.md](../../Mcp/DEVELOPMENT.md) for the authoritative contract and consent requirements.

Implemented domains are authentication pages, appearance, declared destination navigation, pinning the Mizon application to the taskbar, the active music home page and current-user presence. Music home has separate read/control/submit grants; see [MUSIC_HOME.md](../../Mcp/MUSIC_HOME.md). Presence has its own read-only permission and shares the header/taskbar service; see [PRESENCE.md](../../Mcp/PRESENCE.md). This coverage is not a general music-detail/profile/backend API. Appearance, navigation and taskbar pinning each have separate read/control grants. Existing grants never imply permission for a new domain.

Opening a music/profile/settings page through navigation is not permission to read all its business data, change settings, play music or submit a form. Full feature-by-feature business MCP coverage has **not** been implemented. Extend narrowly when adding new behavior, and use the same underlying service/operation as the UI.

Main-window presentation also has independent Window read/control grants. They
expose availability/fullscreen/control visibility and an explicit fullscreen
setting only; they do not authorize arbitrary window geometry, closing or
minimization. See [WINDOW_PRESENTATION.md](../../Mcp/WINDOW_PRESENTATION.md).

Pairing can persist across restarts, but only the exact user-approved scopes are restored. Discovery may be public; protected calls are not. No test may approve a real connection, enter real account details or click the Windows pin confirmation just to make a test pass.

## Headless verification map

Run from this repository root. Most suites are console applications using production-linked code; do not assume `dotnet test` discovers them. Choose checks relevant to the change and avoid concurrently building the same project/configuration from multiple agents.

```powershell
dotnet run --project WindowsSearch/Mizon.Windows.Activation.Tests -c Release
dotnet run --project Taskbar/Mizon.Windows.TaskbarPin.Tests -c Release
dotnet run --project Mcp/Mizon.Windows.Mcp.Tests -c Release -- --isolated
dotnet run --project Mcp/Mizon.Windows.Mcp.AccessTests -c Release
dotnet run --project Mcp/Mizon.Windows.Discovery.Tests -c Release --no-launch-profile
dotnet run --project WindowsSearch/Mizon.Windows.Shortcut.Tests -c Release
```

The default MCP commands above use synthetic consent and isolated pipes/stores. They do not approve the configured user connection or submit real forms. The discovery lifecycle suite uses ephemeral test UDP ports rather than the production discovery port.

Additional suites have specific requirements:

- [Palette provider tests](../../WindowsSearch/Mizon.Windows.PaletteProvider.Tests/README.md): native ABI, streaming, parser and optionally registered/live backend integration. Read the README before using `--remote`, `--live-api` or other opt-in modes; these have different runtime/data effects.
- `WindowsSearch/Mizon.Windows.PaletteProvider.RendererTests`: installed WinUI/Windows renderer diagnostics, not a generic headless replacement for visual testing.
- [Shortcut tests](../../WindowsSearch/Mizon.Windows.Shortcut.Tests/README.md): isolated temporary fixtures; do not create real desktop shortcuts just for regression checks.
- `WindowsSearch/Mizon.MediaDownloader.Tests`: shared downloader/cache regression coverage. Inspect its entry point and fixtures before choosing a live transfer.

Build the WinUI application with Visual Studio MSBuild and the required Windows tooling. On the current machine the installation is Visual Studio 18 Insiders; use discovery rather than hardcoding that installation on another machine:

```powershell
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$msbuild = & $vswhere -latest -prerelease -products * -requires Microsoft.Component.MSBuild -find 'MSBuild/**/Bin/MSBuild.exe' | Select-Object -First 1
& $msbuild Mizon.Windows.csproj /t:Build /m:2 /p:Configuration=Debug /p:Platform=x64 /p:GenerateAppxPackageOnBuild=false /p:AppxPackageSigningEnabled=false /nologo
```

For a real app run, use the user's existing Visual Studio solution/startup profile when requested. It may start both client and backend. Do not launch a second Visual Studio instance or kill the user's active debugging session merely to verify a build. Do not run Windows UI automation unless the user requests it.

## NativeAOT and performance boundaries

`Mcp/Mizon.Windows.PerformanceBenchmarks` measures production deep-link parsing
and source-generated MCP JSON/framing with synthetic data, outside the WinUI host.
Its README documents warmup, raw samples, allocation units and baseline isolation.
It cannot establish GUI working set, rendering, playback or native window performance.

Use typed DTOs, source-generated JSON, explicit dispatch and existing C#/WinRT projection patterns. Keep UI changes on the dispatcher and I/O asynchronous. Propagate cancellation, unsubscribe events, cancel outstanding work and release native/video/composition resources at the actual owner's lifetime boundary.

An AOT-friendly source change is not proof of a successful native publication. Pure activation and taskbar pin service suites can be published with `-r win-x64 -p:PublishAot=true`; this tests their included production logic, not the entire WinUI application or the real Windows pin dialog. The main Debug build is not a full native publish. Some projects/integrations have their own publication modes; inspect each project file and report precisely what was built/run.

Do not quote memory or latency improvements without measurements from the same scenario and configuration. Debugger, Windows UI/runtime allocations, decoded media, GPU resources and managed heap sizes are different quantities. Respect the user's preference to preserve UI design and playback behavior while optimizing.

## Windows integration caveats

- Taskbar **pinning** uses official `TaskbarManager`, checks fresh OS pin state and requires a foreground user confirmation. It does not use the independent profile companion's taskbar embedding mechanism. Never substitute a persistent application flag for the OS pin state.
- `Taskbar/Mizon.Windows.Taskbar` is the independent profile/mood companion. Its lifetime intentionally differs from the main window. Its native hosting and the separate widgets experiment are OS-sensitive; inspect their own code/docs before changing them.
- ExplorerCommands runs as a separate COM integration. Manifest, architecture, built payload and registered/loaded version must agree. Do not edit generated AppX manifests or assume a successful build replaced a loaded shell binary.
- The new Palettes/System Composer Search integration depends on the installed Windows runtime and verified ABI. Its supported host controls are not unrestricted application XAML. The superseded Search protocol-indexer/catalogue implementation was removed; do not reintroduce it as a shortcut for a live-search feature.
- Taskbar thumbnail transport buttons belong to the main app preview, not the independent profile companion. JumpList, PiP, App Actions, deep links and taskbar pinning are separate integration surfaces with distinct lifecycle requirements.

## Handoff expectations

Record changed behavior, owned paths, affected repositories/contracts, checks actually executed, unverified UI/consent-dependent cases and known limits. Link source documents rather than copying stale inventories. Finished task changes need an accurate commit and push under the standing user instruction; leave another agent's unfinished changes untouched.

## Pixel-perfect controls

Every control in every Windows page, dialog, flyout, widget and companion must match its design pixel for pixel at the corresponding size and scale. Use the supplied reference when available. Otherwise follow the established Mizon control and its shared styles.

- Match bounds, padding, spacing, text baselines, typography, icon alignment, corner radii, strokes, colors and shadows. Keep shared edges crisp at the target DPI.
- Check resting, hover, pressed, focused, selected, disabled and loading states where applicable. Avoid unintended shifts, clipping, seams and blurry borders during transitions or after images and fonts load.
- Compare narrow and wide layouts at representative display scales such as 100%, 125%, 150% and 200%. Preserve responsive layout, text scaling, RTL and LTR alignment, visible focus and accessible input targets.
- Record which visual comparisons were performed and which remain unverified. A successful build alone cannot establish pixel accuracy.

## Motion throughout the app

Animate visible color, loading, reveal, and layout transitions across the Windows app. Keep adjacent elements in sync with expanding and collapsing surfaces. Retarget from the current visual state on rapid changes, release motion callbacks when a surface unloads, and apply the final state immediately when Windows animations are disabled.
