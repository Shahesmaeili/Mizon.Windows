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
