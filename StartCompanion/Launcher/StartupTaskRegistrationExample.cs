// Reference only. Every line is commented out.
//
// Packaged desktop app manifest example:
//
// Add xmlns:desktop="http://schemas.microsoft.com/appx/manifest/desktop/windows10"
// to Package and include desktop in IgnorableNamespaces. Put the following in
// Package/Applications/Application/Extensions. The executable must be part of
// the package. SampleStatusNotifier.exe is a standalone sample app.
//
// <desktop:Extension Category="windows.startupTask"
//                    Executable="Samples\SampleStatusNotifier.exe"
//                    EntryPoint="Windows.FullTrustApplication">
//   <desktop:StartupTask TaskId="SampleStatusNotifier"
//                        Enabled="false"
//                        DisplayName="Sample status notifier" />
// </desktop:Extension>
//
// C# example for the packaged app's first foreground launch:
//
// using System.Threading.Tasks;
// using Windows.ApplicationModel;
// using Windows.Storage;
//
// internal static class StartupTaskRegistrationExample
// {
//     private const string TaskId = "SampleStatusNotifier";
//     private const string RequestedKey = "SampleStatusNotifierStartupRequested";
//
//     internal static async Task<StartupTaskState> RegisterOnFirstLaunchAsync()
//     {
//         var settings = ApplicationData.Current.LocalSettings.Values;
//         var task = await StartupTask.GetAsync(TaskId);
//
//         if (settings.TryGetValue(RequestedKey, out var requested) && requested is true)
//             return task.State;
//
//         var state = task.State;
//         if (state == StartupTaskState.Disabled)
//             state = await task.RequestEnableAsync();
//
//         // Preserve the user's or administrator's decision on subsequent launches.
//         settings[RequestedKey] = true;
//         return state;
//     }
// }
//
// Call from a first-launch flow after the user opts in:
// StartupTaskState state = await StartupTaskRegistrationExample.RegisterOnFirstLaunchAsync();
//
// Windows starts the enabled entry on subsequent sign-ins. Registration does
// not start the sample executable in the current session.
