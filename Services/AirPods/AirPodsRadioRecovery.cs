using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Mizon.Windows.Services.AirPods;

// This mode runs in a second instance of Mizon.exe, before WinUI activation.
// Keep driver restoration independent of the audio process and its dispatcher.
internal static class AirPodsRadioRecovery
{
    internal const string Switch = "--airpods-radio-watch";
    private const int InvalidArguments = 2;
    private const int RecoveryFailed = 3;

    internal static int Run(string[] args)
    {
        if (args is not [Switch, var ownerText, var startedText, var leaseText, var deviceId] ||
            !int.TryParse(ownerText, NumberStyles.None, CultureInfo.InvariantCulture, out var ownerId) || ownerId <= 0 ||
            !long.TryParse(startedText, NumberStyles.None, CultureInfo.InvariantCulture, out var started) ||
            !Guid.TryParseExact(leaseText, "N", out var lease) || lease == Guid.Empty ||
            !AirPodsRadioBinding.IsSupportedInstance(deviceId))
            return InvalidArguments;

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return InvalidArguments;

            using var owner = Process.GetProcessById(ownerId);
            using var current = Process.GetCurrentProcess();
            if (owner.HasExited || owner.SessionId != current.SessionId ||
                owner.StartTime.ToUniversalTime().Ticks != started ||
                !string.Equals(owner.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                return InvalidArguments;

            using var ready = EventWaitHandle.OpenExisting(ReadyName(lease));
            using var release = EventWaitHandle.OpenExisting(ReleaseName(lease));
            using var exclusive = new Mutex(false, @"Local\Mizon.AirPods.RadioRecovery");
            if (!TryAcquire(exclusive)) return InvalidArguments;
            try
            {
                var radio = AirPodsRadioBinding.Capture(deviceId);
                using var ownerExited = new ProcessWaitHandle(owner.SafeHandle);
                try
                {
                    if (owner.HasExited) return InvalidArguments;
                    ready.Set();
                    WaitHandle.WaitAny([ownerExited, release]);
                }
                finally
                {
                    GC.KeepAlive(owner);
                    radio.Restore();
                }
                return 0;
            }
            finally { exclusive.ReleaseMutex(); }
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or ArgumentException or
                                      IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            AppLog.Information($"AirPods driver recovery ended ({error.GetType().Name}, 0x{error.HResult:X8}).");
            return RecoveryFailed;
        }
    }

    private sealed class ProcessWaitHandle : WaitHandle
    {
        internal ProcessWaitHandle(SafeProcessHandle process) =>
            SafeWaitHandle = new(process.DangerousGetHandle(), ownsHandle: false);
    }

    private static bool TryAcquire(Mutex mutex)
    {
        try { return mutex.WaitOne(0); }
        catch (AbandonedMutexException) { return true; }
    }

    internal static string ReadyName(Guid lease) => $@"Local\Mizon.AirPods.Ready.{lease:N}";
    internal static string ReleaseName(Guid lease) => $@"Local\Mizon.AirPods.Release.{lease:N}";
}
