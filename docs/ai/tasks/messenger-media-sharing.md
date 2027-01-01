# Messenger sharing and unread state

## Scope and decisions
Share playlists and media in chat, surface inbox navigation, last seen and unread badges.
The authenticated MessengerShareTargets hub method pages recent or followed eligible accounts in batches of 24.
Direct messages carry readable title, caption and a constrained Mizon link. Opening a playlist still requires normal access.
The preview reflects the sender's snapshot. Session activity approximates last seen. No new HTTP endpoint, cache or database migration.

## Dependencies and checks
Deploy the server before the updated SDK and Windows app. Windows uses the existing Quick Chat companion.
Movie and series cards use four local entries. MCP exposes the unread total under existing Messenger read access only.
Checked changed C# syntax, JSON, XML and whitespace. No build, live messages, performance measurements or UI automation.
Pending synthetic regression suite, two-account access checks, Xbox input, animations, native badges and ARM64 verification.

## Playlist card playback and artwork
Windows 1.0.134 resolves the first track cover with viewer credentials, limits concurrent loads,
and cancels lookups on conversation changes. The play command resolves the displayed message
by conversation, id and sequence and starts the existing playlist service. No new API or access grant.
Added a synthetic playback routing case. Static syntax, XAML manifest and targeted semantic checks only.
Pending live playback, offline, permission changes, gamepad, x64/ARM64 and deployment checks.

## Synchronized media cards
Windows 1.0.135 loads track artwork from the authenticated music response, using the same bounded downloader as playlist previews.
Quick Chat watches player state, audible track and queue identity only while needed. Explicit pause and resume commands validate the displayed message and reuse the active source.
The synthetic companion test covers shared song and queue state, switching tracks, pausing either card and detaching listeners.
Static checks only. Pending executable integration, visual transitions, input devices and real audio.
