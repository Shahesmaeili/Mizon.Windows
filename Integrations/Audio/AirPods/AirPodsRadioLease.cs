using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.Integrations.Audio.AirPods;

// The elevated instance only operates the selected physical radio. It survives
// failure of the UI process and restores the original INF before exiting.
internal sealed class AirPodsRestoreException(Exception error)
    : IOException("Windows has not confirmed restoration of the original Bluetooth driver.", error);

internal sealed class AirPodsRadioLease : IAsyncDisposable
{
    private readonly EventWaitHandle _release;
    private readonly Process _watch;
    internal AirPodsUsbIpController Controller { get; }
    private AirPodsRadioLease(EventWaitHandle release, Process watch, AirPodsUsbIpController controller)
        => (_release, _watch, Controller) = (release, watch, controller);

    internal static async Task<AirPodsRadioLease> TakeAsync(string instance, CancellationToken token, bool isService = false)
    {
        token.ThrowIfCancellationRequested();
        if (!AirPodsRadioBinding.IsSupportedInstance(instance)) throw new ArgumentException("Unsupported physical radio.");
        using var owner = Process.GetCurrentProcess();
        var id = Guid.NewGuid();
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, AirPodsRadioRecovery.ReadyName(id), out var newReady);
        using var prepared = new EventWaitHandle(false, EventResetMode.ManualReset, AirPodsRadioRecovery.PreparedName(id), out var newPrepared);
        using var proceed = new EventWaitHandle(false, EventResetMode.ManualReset, AirPodsRadioRecovery.ProceedName(id), out var newProceed);
        var release = new EventWaitHandle(false, EventResetMode.ManualReset, AirPodsRadioRecovery.ReleaseName(id), out var newRelease);
        Process? watch = null;
        AirPodsUsbIpController? controller = null;
        try
        {
            if (!newReady || !newRelease || !newPrepared || !newProceed) throw new IOException("The radio lease could not be created.");
            var launch = new ProcessStartInfo(Environment.ProcessPath ?? throw new IOException("Mizon executable not found."))
            {
                UseShellExecute = !isService,
                Verb = isService ? "" : "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            launch.ArgumentList.Add(AirPodsRadioRecovery.AcquireSwitch);
            launch.ArgumentList.Add(owner.Id.ToString(CultureInfo.InvariantCulture));
            launch.ArgumentList.Add(owner.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture));
            launch.ArgumentList.Add(id.ToString("N"));
            launch.ArgumentList.Add(instance);
            // ShellExecute can wait for UAC. Keep it off the window dispatcher.
            watch = await Task.Run(() => Process.Start(launch), token).ConfigureAwait(false)
                ?? throw new IOException("The radio recovery process could not start.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(80));
            using var processExited = new AirPodsRadioRecovery.ProcessWaitHandle(watch.SafeHandle);
            await WaitForSignalAsync(prepared).ConfigureAwait(false);
            controller = AirPodsUsbIpController.Open();
            controller.EnsureIdle();
            timeout.Token.ThrowIfCancellationRequested();
            proceed.Set();
            await WaitForSignalAsync(ready).ConfigureAwait(false);
            return new(release, watch, controller);

            async Task WaitForSignalAsync(EventWaitHandle signal)
            {
                var outcome = await Task.Run(() => WaitHandle.WaitAny([processExited, timeout.Token.WaitHandle, signal])).ConfigureAwait(false);
                if (outcome == 2) return;
                timeout.Token.ThrowIfCancellationRequested();
                throw new IOException("The physical radio was not prepared.");
            }
        }
        catch
        {
            controller?.Dispose();
            release.Set();
            try
            {
                if (watch is not null) await WaitForRestoreAsync(watch).ConfigureAwait(false);
            }
            finally
            {
                release.Dispose();
                watch?.Dispose();
            }
            throw;
        }
    }

    private static async Task WaitForRestoreAsync(Process watch)
    {
        // Never terminate restoration if PnP is slow.
        await watch.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(45)).ConfigureAwait(false);
        if (watch.ExitCode != 0) throw new IOException("Windows did not confirm radio recovery.");
    }

    public async ValueTask DisposeAsync()
    {
        try { Controller.Dispose(); }
        finally
        {
            _release.Set();
            try { await WaitForRestoreAsync(_watch).ConfigureAwait(false); }
            catch (Exception error) when (error is IOException or TimeoutException or InvalidOperationException)
            { throw new AirPodsRestoreException(error); }
            finally { _watch.Dispose(); _release.Dispose(); }
        }
    }
}
