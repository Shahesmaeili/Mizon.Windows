# Server-driven Explorer context menu

- Status: complete
- Owner: Codex
- Date: 2026-12-08
- Repository and branch: Mizon.Windows, codex/server-explorer-menu
- Base commit: e8d114a35caf9bf3e712dfc80e64d72224e46ca6
- Related repositories: Mizon.Server.API (bb1b449), Mizon.API.DotNet (6517f28)
- Owned areas: Explorer manifest and COM handler, authenticated catalog, typed SDK operation, local menu state and dedicated MCP consent

## Request and acceptance criteria

Populate one Mizon submenu in Windows Explorer from an ordered backend list,
with localized titles, in-app paths and logos. Support different lists per
account with static initial data. Remove the hard-coded Silo entry.

## Implementation and decisions

The server-defined keys initially offer Music and Playlists. A per-account
server setting selects the subset and order. The icon field selects bundled
icons. Explorer does not make HTTP requests. Mizon synchronizes the bounded
list after sign-in, on a language change and every two minutes. Server cache
is 60 seconds and SDK cache is up to 45 seconds. The matching offline snapshot
can last up to 24 hours. An expired or signed-out snapshot hides the command.
The new MCP permission exposes only the current menu and opening listed keys.

## Validation

| Command / environment | Result | Limits |
| --- | --- | --- |
| API diagnostics and SDK operation checks | Passed | Synthetic sessions, cache and generated JSON |
| MCP access tests and isolated companion suite | Passed | Synthetic consent and navigation |
| Explorer NativeAOT x64 and ARM64 | Published | Checked native class creation and Silo removal on x64 |

## Handoff

Menu rendering and click behavior inside a newly registered Explorer package
and controller input on physical hardware have not been verified. On the first
run, sign in while the updated API is available to populate the local snapshot.

## Publication

Push the reviewed changes to main separately in Windows, SDK and server.
