// Reference only. Reads the state of a task already declared in the app package.
// It does not register, enable, or launch any executable.
//
// using System;
// using System.Threading.Tasks;
// using Windows.ApplicationModel;
//
// namespace Mizon.StartCompanion.Launcher;
//
// internal static class StartupTaskStatusExample
// {
//     private const string ExampleTaskId = "SampleStartupTask";
//
//     internal static async Task<string> ReadStatusAsync()
//     {
//         try
//         {
//             StartupTask task = await StartupTask.GetAsync(ExampleTaskId);
//             return task.State switch
//             {
//                 StartupTaskState.Enabled => "Enabled",
//                 StartupTaskState.Disabled => "Disabled",
//                 StartupTaskState.DisabledByUser => "Disabled by the user",
//                 StartupTaskState.DisabledByPolicy => "Disabled by policy",
//                 StartupTaskState.EnabledByPolicy => "Enabled by policy",
//                 _ => task.State.ToString()
//             };
//         }
//         catch (Exception error) when (error is ArgumentException or
//             InvalidOperationException or System.Runtime.InteropServices.COMException)
//         {
//             return "Startup task status is unavailable.";
//         }
//     }
// }
