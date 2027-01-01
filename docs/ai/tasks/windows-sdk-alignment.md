# Windows App SDK alignment
## Scope and decisions
Use MizonWindowsAppSdkVersion in the shared Build/MizonArchitecture.props for the app, Taskbar, ExplorerCommands and PaletteProvider renderer tests. Windows version 1.0.137.
## Dependencies and checks
MSBuild PackageReference evaluation confirmed 2.7.1-experimental on x64 and ARM64 for all four projects. Local package metadata declares Foundation 2.7.1-experimental. No restore, build, deployment or hardware verification.
