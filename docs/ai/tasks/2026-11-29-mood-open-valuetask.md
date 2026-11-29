# Mood picker opening and ValueTask cache paths

- Status: complete
- Owner: Codex
- Date: 2026-11-29
- Windows branch: codex/windows-mood-open
- Windows baseline: b8c8a95
- Owned areas: mood picker and header preview cache, taskbar mood tooltip, and internal cache-return paths in Windows, Server API and the .NET SDK guidance.

## Request and acceptance criteria

Measure the actual WinUI picker, reduce the wait for the first visible emoji,
remove the taskbar emoji tooltip and document when to use ValueTask across
.NET projects. Preserve existing accessibility, input and cancellation behavior.

## Implementation

The signed-in header schedules the first two encoded preview batches at low
dispatcher priority. The flyout shares the cache and any in-flight requests,
decodes only realized tiles, and still creates the WinUI picker on demand.
The existing four encoded batch and 64 decoded image limits apply. Header
unload cancels the preload. A failed speculative request does not put the
foreground path into retry backoff.

The taskbar emoji retains its automation name, help text and activation.
The tooltip attachment was removed in 5e08126bc71d5014ad05b5f0305711a86448d5dd.

Windows uses ValueTask for the cached mood catalog, encoded previews, extracted
artwork palettes and cached artist media paths. The server uses it for cached
SignalR listener identity. The SDK cache path already returns ValueTask.
Shared pending operations and public network/framework contracts retain Task.

## Verification

| Check | Result and scope |
| --- | --- |
| Native WinUI Debug x64 picker | Four fresh processes per build, two opens per process. The actual picker used bundled PNGs, a simulated catalog delay of 80 ms and a preview response delay of 180 ms per request. The first open followed a 600 ms header settle. |
| First open, median | Flyout Opened 134.75 to 120.05 ms. First 24 ready image sources 401.40 to 200.95 ms. The first viewport showed 0 additional preview requests after opening in four of four updated runs. |
| Reopen, median | First 24 ready image sources 18.30 to 20.75 ms. |
| Unavailable preload | The two speculative requests returned HTTP 503. The real picker retried and displayed 24 previews on the same open. |
| Cached-result allocation | Three rounds of 200,000 synchronous cached-reference calls on .NET 11 Release, with Runtime Async enabled in both cases. Task allocated 72 bytes per call; ValueTask allocated 0. |
| Windows regression suites | 378 MCP access, 70 controller navigation, 50 avatar presence and 82 taskbar activation assertions passed using isolated fixtures. |
| NativeAOT | Taskbar companion published for win-x64. The full Windows app was built as managed WinUI for the picker probe. |
| Server and SDK | Isolated API diagnostics and the SDK operations diagnostics passed. |

The WinUI probe measured control events and image sources with simulated HTTP
timing. Installed taskbar hover, physical controller, Narrator speech and
latency against the live service were not measured.

## Publication

- Server main: 0e8ce76e52e2842ac5177655f44998dd0cd18df0
- .NET SDK main: 25cf71f09950d35a31c004426576f9b6f181e266
- Windows: main
