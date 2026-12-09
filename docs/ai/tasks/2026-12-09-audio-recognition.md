# Microphone song recognition in Windows

- Status: complete
- Owner: Codex
- Date: 2026-12-09
- Repository: Mizon.Windows
- Base: e9a6e2c
- Owned areas: shell search, audio capture, localization and permission-gated MCP controls

## Behavior

The microphone button in the main search opens a native flyout. When the
authenticated SignalR invocation reports readiness, WinUI starts an AudioGraph
capture without a speaker connection. Only spectral hashes and frame numbers
are uploaded. The bounded capture queue and stepwise extractor keep audio graph
callbacks free of network and FFT work. Active capture stops after ten seconds
or when the operator cancels, selects a result, dismisses the flyout, leaves
the app or loses the connection.

WinUI updates the ranked list without reopening the flyout. Candidate activation
calls the existing track navigation path. The microphone, focusable results
and stop/close button support native keyboard, Narrator and Xbox controller
navigation. Back dismisses the flyout and releases the active microphone.
English and Persian labels are bundled.

The separately consented Song recognition MCP scope returns session status and
ranked public track IDs. It can stop a scan already started in the app.
Closing the panel clears the MCP result snapshot. Older permissions confer no
access to these tools. The microphone is activated from the local UI.

## Verification

Debug x64 WinUI build, NativeAOT x64 publication and headless MCP checks
using the production pipe, policy and dispatcher. All 544 access assertions
and 50 companion protocol groups passed. Cases cover consent, old grants, ranked results,
cancel, close and revocation. A physical microphone, controller, Narrator and
rendered flyout still need a Windows UI test.

## Dependencies

The soundtrack fingerprint and SDK stream use Mizon.API.DotNet main at
`8a0d32c662c4313a8abb1bf82ffc62af553b30c3`. The SignalR contract and
indexer were published on Mizon.Server.API main at
`838439dcd80a0209ca8c0a32c8985bb4128a002a`. The paced-response optimization
is on main at `dc23bc66a1f6bc2f94f56de27f02ee1a2e674669`.
