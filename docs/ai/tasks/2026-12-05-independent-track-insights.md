# Independent track detail insights

- Status: implemented
- Owner: Codex
- Repository scope: Mizon.Windows, Mizon.API.DotNet and Mizon.Server.API
- Owned UI: the four track detail insight cards and their existing MCP snapshot
- Server dependency: `5a6d9bb16f85248e85aa884aa93b47960f0a2dbe`
- SDK dependency: `24ab852d375582942cd3a031b19c60322e615b62`

The views period belongs to the views card. Selecting it cancels only the
previous view-history read. Comment, listening and pulse cards read separate
endpoints, have independent loading and retry states, and use their own
server and SDK cache policies. Feedback shows all-time comments, replies and
timed entries. Listening shows plays and unique listeners. Pulse displays the
explicit empty state until a consented measurement source exists.

The four cards use the pre-redesign 100-unit layout, icons, gauges and detail
buttons with independently loaded data. The view card keeps its three compact
period buttons. The existing scoped MCP snapshot adds independent load status
and bounded counts.

## Validation

Server request validation and isolated SQL Server checks passed. SDK diagnostics
verified generated responses and separate cache invalidation. The Windows MCP
checks passed with 462 assertions, including request isolation and cancellation.
The WinUI Debug x64 build passed with the .NET 11 SDK.
Physical gamepad, Narrator and visual rendering require an app run.
