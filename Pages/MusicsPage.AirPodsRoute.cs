using System;
using System.IO;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Mizon.Windows.Services;
using Mizon.Windows.Services.AirPods;
using Windows.Devices.Enumeration;

namespace Mizon.Windows.Pages;

public sealed partial class MusicsPage
{
    private CancellationTokenSource? _airPodsRouteSetup;

    private void SyncAirPodsRouteButton()
    {
        bool active = AirPodsPlaybackRoute.IsActive;
        bool pending = _airPodsRouteSetup is not null;
        bool supported = _observedAudioOutput?.Endpoint is { } output && AirPodsPlaybackRoute.SupportsOutput(output);
        AirPodsRouteButton.Visibility = AirPodsPlaybackRoute.Available && (active || supported || pending)
            ? Visibility.Visible : Visibility.Collapsed;
        AirPodsRouteLabel.Text = Text(pending ? "AirPodsCancel" : !active ? "AirPodsLink" :
            AirPodsServiceWire.IsRunning() ? "AirPodsDisconnect" : "AirPodsRestore");
        AirPodsRouteProgress.IsActive = pending;
        AirPodsRouteProgress.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
        AirPodsRouteButton.IsEnabled = pending || !ViewModel.IsAudioDeviceSwitchPending;
        AutomationProperties.SetName(AirPodsRouteButton, AirPodsRouteLabel.Text);
        AutomationProperties.SetItemStatus(AirPodsRouteButton, pending ? Text("AirPodsConnecting") : string.Empty);
    }

    private async Task ShowRadioRestoreFailureAsync()
    {
        if (!IsMusicDetailsActive) return;
        AudioOutputPopup.IsOpen = false;
        var dialog = new ContentDialog { XamlRoot = XamlRoot };
        await ShowLocalizedTrackDialogAsync(dialog, () =>
        {
            dialog.Title = Text("AirPodsRestoreFailed");
            dialog.CloseButtonText = Text("Close");
        });
    }

    private async void AirPodsRouteButton_Click(object sender, RoutedEventArgs args)
    {
        if (!IsMusicDetailsActive || !_audioOutputMenuOpen || !AirPodsPlaybackRoute.Available) return;
        if (_airPodsRouteSetup is { } pending) { pending.Cancel(); return; }
        using var request = new CancellationTokenSource();
        _airPodsRouteSetup = request;
        var viewModel = ViewModel;
        try
        {
            SyncAirPodsRouteButton();
            if (AirPodsPlaybackRoute.IsActive)
            {
                if (!await AirPodsPlaybackRoute.StopAsync())
                    await ShowRadioRestoreFailureAsync();
                return;
            }
            if (_observedAudioOutput is not { } selected || !AirPodsPlaybackRoute.SupportsOutput(selected.Endpoint) ||
                !ReferenceEquals(selected, viewModel.SelectedAudioDevice)) return;
            if (selected.Endpoint.UsesUsbIpRadio)
            {
                await AirPodsPlaybackRoute.StartAsync(selected.DeviceInformation, SelectOnDispatcherAsync, request.Token);
                return;
            }

            _restoreAudioOutputFocus = false;
            AudioOutputPopup.IsOpen = false;
            var dialog = new ContentDialog { XamlRoot = XamlRoot, DefaultButton = ContentDialogButton.Close };
            var result = await ShowLocalizedTrackDialogAsync(dialog, () =>
            {
                dialog.Title = Text("AirPodsConfirmTitle");
                dialog.Content = Text("AirPodsConfirmBody");
                dialog.PrimaryButtonText = Text("AirPodsConnect");
                dialog.CloseButtonText = Text("Close");
            });
            if (result != ContentDialogResult.Primary || request.IsCancellationRequested || !IsMusicDetailsActive ||
                !ReferenceEquals(selected, viewModel.SelectedAudioDevice)) return;

            viewModel.IsPreparingAirPodsRoute = true;
            AudioOutputExpansionRequested(this, true);
            await AirPodsPlaybackRoute.StartAsync(selected.DeviceInformation, SelectOnDispatcherAsync, request.Token);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Win32Exception declined) when (declined.NativeErrorCode == 1223) { }
        catch (Exception error)
        {
            AppLog.Information($"AirPods controls unavailable ({error.GetType().Name}, 0x{error.HResult:X8}).");
            if (IsMusicDetailsActive && !request.IsCancellationRequested)
            {
                AudioOutputExpansionRequested(this, false);
                var dialog = new ContentDialog { XamlRoot = XamlRoot };
                await ShowLocalizedTrackDialogAsync(dialog, () =>
                {
                    dialog.Title = Text(error is AirPodsRestoreException ? "AirPodsRestoreFailed" : "AirPodsConnectFailed");
                    dialog.CloseButtonText = Text("Close");
                });
            }
        }
        finally
        {
            _airPodsRouteSetup = null;
            viewModel.RefreshAirPodsRoute();
            if (IsMusicDetailsActive) SyncAudioAccessory();
        }

        Task SelectOnDispatcherAsync(DeviceInformation output, CancellationToken token)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!DispatcherQueue.TryEnqueue(async () =>
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    if (!IsMusicDetailsActive || !await viewModel.SelectPreparedAirPodsAsync(output, token))
                        throw new IOException("The player could not switch to the selected virtual stereo endpoint.");
                    completion.TrySetResult();
                }
                catch (Exception error) { completion.TrySetException(error); }
            }))
                completion.TrySetException(new IOException("The playback window is closing."));
            return completion.Task.WaitAsync(token);
        }
    }
}
