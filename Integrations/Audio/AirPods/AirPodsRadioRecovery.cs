using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Mizon.Windows.Integrations.Audio.AirPods;

// This mode runs in a second instance of Mizon.exe, before WinUI activation.
// Keep driver restoration independent of the audio process and its dispatcher.
internal static class AirPodsRadioRecovery
{
    internal const string Switch = "--airpods-radio-watch";
    internal const string AcquireSwitch = "--airpods-radio-acquire";
    private const int InvalidArguments = 2;
    private const int RecoveryFailed = 3;

    internal static int Run(string[] args)
    {
        if (args is not [Switch or AcquireSwitch, var ownerText, var startedText, var leaseText, var deviceId] ||
            !int.TryParse(ownerText, NumberStyles.None, CultureInfo.InvariantCulture, out var ownerId) || ownerId <= 0 ||
            !long.TryParse(startedText, NumberStyles.None, CultureInfo.InvariantCulture, out var started) ||
            !Guid.TryParseExact(leaseText, "N", out var lease) || lease == Guid.Empty ||
            !AirPodsRadioBinding.IsSupportedInstance(deviceId))
            return InvalidArguments;
#if !MIZON_PRIVATE_AIRPODS_RADIO
        if (args[0] == AcquireSwitch) return InvalidArguments;
#endif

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
                if (owner.HasExited || release.WaitOne(0)) return InvalidArguments;
                var radio = AirPodsRadioBinding.Capture(deviceId);
                using var ownerExited = new ProcessWaitHandle(owner.SafeHandle);
#if MIZON_PRIVATE_AIRPODS_RADIO
                using var provisioned = args[0] == AcquireSwitch ? PrepareController() : null;
#endif
                try
                {
                    if (owner.HasExited || release.WaitOne(0)) return InvalidArguments;
                    if (args[0] == AcquireSwitch)
                    {
                        using var prepared = EventWaitHandle.OpenExisting(PreparedName(lease));
                        using var proceed = EventWaitHandle.OpenExisting(ProceedName(lease));
                        prepared.Set();
                        if (WaitHandle.WaitAny([ownerExited, release, proceed], TimeSpan.FromSeconds(30)) != 2) return 0;
                        radio.UseWinUsb();
                        if (owner.HasExited || release.WaitOne(0)) return 0;
                    }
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
            Trace.TraceError($"AirPods driver recovery ended ({error.GetType().Name}, 0x{error.HResult:X8}).");
            return RecoveryFailed;
        }
    }

    internal sealed class ProcessWaitHandle : WaitHandle
    {
        internal ProcessWaitHandle(SafeProcessHandle process) =>
            SafeWaitHandle = new(process.DangerousGetHandle(), ownsHandle: false);
    }

    private static bool TryAcquire(Mutex mutex)
    {
        try { return mutex.WaitOne(0); }
        catch (AbandonedMutexException) { return true; }
    }

#if MIZON_PRIVATE_AIRPODS_RADIO
    private static IDisposable? PrepareController() =>
        AirPodsDriverProvisioning.TryPrepare(out var cleanup) ? cleanup : throw new IOException("USB/IP driver preparation failed.");
#endif
    internal static string PreparedName(Guid lease) => $@"Local\Mizon.AirPods.Prepared.{lease:N}";
    internal static string ProceedName(Guid lease) => $@"Local\Mizon.AirPods.Proceed.{lease:N}";
    internal static string ReadyName(Guid lease) => $@"Local\Mizon.AirPods.Ready.{lease:N}";
    internal static string ReleaseName(Guid lease) => $@"Local\Mizon.AirPods.Release.{lease:N}";
}
