# Taskbar conversation activation checks

The production-linked .NET 11 suite covers peer selection and identity, call invitations, draft isolation, send retries, read and typing rules, paged history, generated JSON and the shared controller input and Unicode editing code. The fixtures use synthetic contacts and messages. Running them creates no windows, real accounts, media sessions or external messages.

```powershell
dotnet run --project Taskbar/Mizon.Windows.TaskbarActivation.Tests -c Release
dotnet publish Taskbar/Mizon.Windows.TaskbarActivation.Tests -c Release -r win-x64 -p:PublishAot=true
Taskbar/Mizon.Windows.TaskbarActivation.Tests/bin/Release/net11.0/win-x64/publish/Mizon.Windows.TaskbarActivation.Tests.exe
```

The companion's separate `--test-layout` entry covers shell occupancy, portrait placement, monitor edges and the origin of the reveal. See [the companion guide](../Mizon.Windows.Taskbar/README.md). Actual WinUI rendering, input hardware, Narrator and multi-process operation need separate verification.
