#if MIZON_PRIVATE_AIRPODS_RADIO
using System.Diagnostics;
using System.Security.Principal;
using System.ServiceProcess;

namespace Mizon.Windows.Integrations.Audio.AirPods;

internal sealed class AirPodsWindowsService : ServiceBase
{
    private readonly SecurityIdentifier _owner;
    private readonly string _radio;
    private readonly ulong _address;
    private readonly CancellationTokenSource _stopping = new();
    private Task? _worker;

    internal AirPodsWindowsService(SecurityIdentifier owner, string radio, ulong address)
    {
        (_owner, _radio, _address) = (owner, radio, address);
        ServiceName = AirPodsServiceWire.Name;
        CanStop = true;
        CanShutdown = true;
        AutoLog = false;
    }

    protected override void OnStart(string[] args)
    {
        using var wpods = new ServiceController("WPodsService");
        var otherInstalled = false;
        try { _ = wpods.Status; otherInstalled = true; }
        catch (InvalidOperationException failure) when (failure.InnerException is System.ComponentModel.Win32Exception { NativeErrorCode: 1060 }) { }
        if (otherInstalled && (wpods.Status != ServiceControllerStatus.Stopped || wpods.StartType != ServiceStartMode.Disabled))
            throw new InvalidOperationException("The WPods radio service must be disabled and stopped.");
        _worker = Task.Run(RunAsync);
        _ = ObserveCompletionAsync(_worker);
    }

    protected override void OnStop()
    {
        RequestAdditionalTime(TimeSpan.FromSeconds(55));
        StopAndRestore();
    }

    protected override void OnShutdown() => StopAndRestore();

    private void StopAndRestore()
    {
        _stopping.Cancel();
        _worker?.GetAwaiter().GetResult();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _stopping.Dispose();
        base.Dispose(disposing);
    }

    private async Task RunAsync()
    {
        try
        {
            var token = _stopping.Token;
            using var recovery = new AirPodsBootRecovery(_radio);
            await using var lease = await AirPodsRadioLease.TakeAsync(_radio, token, isService: true);
            await using var radio = await AirPodsRadioPackets.StartAsync(_radio, _address, lease.Controller, token);
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
            var pipe = AirPodsServiceEndpoint.ListenAsync(_owner, _address,
                cancel => radio.OpenAccessoryAsync(_address, cancel), lifetime.Token);
            try
            {
                if (await Task.WhenAny(radio.Completion, pipe) == radio.Completion)
                    throw new IOException("The USB/IP radio disconnected.");
                await pipe;
            }
            finally
            {
                await lifetime.CancelAsync();
                try { await pipe; }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested) { }
        catch (Exception error)
        {
            ExitCode = 31;
            Trace.TraceError($"Mizon AirPods service ended ({error.GetType().Name}, 0x{error.HResult:X8}).");
        }
    }

    private async Task ObserveCompletionAsync(Task worker)
    {
        await worker;
        if (!_stopping.IsCancellationRequested) Stop();
    }
}
#endif
