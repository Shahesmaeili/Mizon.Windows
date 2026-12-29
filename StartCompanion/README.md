# Mizon Start Companion

The panel renders its Windows.UI.Xaml song cloud below the film carousel.
It hosts the centered suggestion card and its monitor-wide animated scrim in
a popup belonging to Start. The packaged Mizon.Suggestions executable runs
without a card window and handles suggestions and playback over a same-user,
session-scoped pipe. The launcher keeps it ready while the panel is attached.
The package must be deployed and an account session must be valid to fetch songs.
See [integration notes](../docs/ai/tasks/2026-12-28-start-cloud.md).

This optional Windows companion is based on the C# source from the STARTPANEL prototype.
The two projects publish as .NET 11 Native AOT. The launcher loads its adjacent
`Mizon.Panel.dll` and targets only the current Windows session's Start menu.
Mizon's normal launch does not start the companion.

The launcher reads the existing per-user Mizon profile snapshot and checks that its publisher is still the running Mizon instance. The panel reads a short-lived display-only profile from a user/session-scoped channel. Music, Movies & series, Apps, and VPN use the existing authenticated deep links. Neither endpoint stores account credentials.

## Build

In Visual Studio, set **Mizon.Launcher** as the startup project and press F5.
The launcher build publishes the panel for the same runtime identifier and copies the native DLL into the build output.

Use the .NET 11 SDK, Windows SDK 10.0.26100.0, and the matching Visual Studio Native AOT linker tools.
Publish both projects for the same architecture as the Windows shell. Use a separate output
directory per architecture and keep the two published files together.

```powershell
dotnet publish Panel/Mizon.Panel.csproj -c Release -r win-x64 -o out/win-x64
dotnet publish Launcher/Mizon.Launcher.csproj -c Release -r win-x64 -o out/win-x64
```

Open Start at least once before starting the launcher manually. Keep the launcher open
while the panel is in use. Ctrl+C detaches the panel. The Start host keeps the loaded
Native AOT module mapped until it exits. The launcher loads a versioned copy from its
per-user cache so Visual Studio can rebuild the panel while Start is running.
Use only one Start companion at a time. The panel depends on the Start visual structure
from the prototype; shell changes can make it unavailable. The launcher reports when Start does not confirm attachment.
