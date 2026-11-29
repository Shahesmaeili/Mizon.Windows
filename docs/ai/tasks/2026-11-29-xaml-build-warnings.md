# Address WinUI build warnings from the Debug x64 log

- Owner: Codex
- Date: 2026-11-29
- Repository and baseline: Mizon.Windows 0c135103d730fcdf5d99f9ce114fbebaef469e3c
- Owned areas: device sessions loading, track details bindings, WinUI metadata registration and taskbar layout fixtures

Rename the devices progress ring so it does not shadow FrameworkElement.Loading.
Use a one-time compiled binding for the immutable contributor name. Name the
page's track image separately from the card view model's observable cover.
Keep both cover preview bindings and the connected-transition source on the
same page image.

WinUI's automatic provider list included unused experimental Charts and
Tabular providers. Register the core WinUI provider explicitly through the
compiler's DoNotGenerateOtherProviders option. Retain the core provider for
the app controls, templates and resources. If an added XAML library requires
its own metadata provider, register it before App.InitializeComponent.
The taskbar layout fixtures use concrete arrays for CsWinRT AOT analysis.

## Verification

- Visual Studio MSBuild Debug x64 completed. The isolated WinUI run loaded
  track-detail and device-session markup and exercised the signed-in header.
- CS0108, WMC1506 and WMC1507 were eliminated. The generated Charts and
  Tabular providers and their CS8305 warnings were eliminated. The taskbar
  companion built without CsWinRT1032, and its layout checks exited 0.
- The existing WrapPanel diagnostics remain by request. The remaining 19
  non-WrapPanel warnings are CS8305 lines emitted by the XAML compiler for
  three experimental ItemContainer enum types inherited by the native
  SelectorBarItem. A separate minimal project with only the native selector
  and WrapPanel reproduced them on Windows App SDK 2.6.6-experimental.
  No diagnostic suppressions were added.
