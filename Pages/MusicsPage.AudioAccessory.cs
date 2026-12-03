using Microsoft.UI.Xaml;
using Mizon.Windows.Services;
using System;
using System.Threading;

namespace Mizon.Windows.Pages;

public sealed partial class MusicsPage
{
    private bool _changingEarbudNoiseCancellation;

    private void SyncAudioAccessory()
    {
        if (!_audioOutputMenuOpen) return;
        var device = _observedAudioOutput;
        var show = device?.Telemetry.HasSeparateEarbudBatteries == true;
        AudioAccessoryPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show || device is null) return;

        var details = device.AccessoryDetails;
        LeftEarbudReadings.Text = DescribeEarbud(details?.Left, device.Telemetry.LeftBatteryPercent);
        RightEarbudReadings.Text = DescribeEarbud(details?.Right, device.Telemetry.RightBatteryPercent);
        EarbudCaseReading.Text = FormatEarbudPercentage(details?.CaseCharge);

        EarbudNoiseCancellationButton.Visibility = details?.NoiseCancellation.HasValue == true
            ? Visibility.Visible : Visibility.Collapsed;
        EarbudNoiseCancellationButton.IsChecked = details?.NoiseCancellation;
        EarbudNoiseCancellationButton.IsEnabled = !ViewModel.IsAudioDeviceSwitchPending;
    }

    private string DescribeEarbud(EarbudStatus? status, byte? fallbackBattery)
    {
        var placement = status?.Placement switch
        {
            EarbudPlacement.Wearing => "EarbudWearing",
            EarbudPlacement.Idle => "EarbudIdle",
            EarbudPlacement.InCase or EarbudPlacement.ClosedCase => "EarbudInCase",
            EarbudPlacement.Disconnected => "EarbudDisconnected",
            _ => "EarbudUnknown"
        };
        var voltage = status?.Voltage is double volts
            ? Localization.Format("MusicDetails/EarbudVoltage", volts) : Text("EarbudVoltageUnknown");
        var temperature = status?.Temperature is double degrees
            ? Localization.Format("MusicDetails/EarbudTemperature", degrees) : Text("EarbudTemperatureUnknown");
        return $"{FormatEarbudPercentage(status?.Charge ?? fallbackBattery)}\n{voltage}\n{temperature}\n{Text(placement)}";
    }

    private string FormatEarbudPercentage(byte? value) =>
        value is byte charge ? Localization.Format("MusicDetails/AudioOutputPercent", charge) : "—";

    private async void EarbudNoiseCancellation_Click(object sender, RoutedEventArgs args)
    {
        if (!_audioOutputMenuOpen || ViewModel.IsAudioDeviceSwitchPending ||
            _observedAudioOutput?.AccessoryDetails?.NoiseCancellation is not bool current) return;
        if (_changingEarbudNoiseCancellation)
        {
            SyncAudioAccessory();
            return;
        }
        _changingEarbudNoiseCancellation = true;
        EarbudActionHint.Visibility = Visibility.Collapsed;
        SyncAudioAccessory();
        try
        {
            if (!await ViewModel.SetSelectedEarbudNoiseCancellationAsync(!current, CancellationToken.None) && _audioOutputMenuOpen)
            {
                EarbudActionHint.Text = Text("EarbudNoiseCancellationFailed");
                EarbudActionHint.Visibility = Visibility.Visible;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { AppLog.Error("The Bluetooth headset did not confirm the noise cancellation change.", error); }
        finally
        {
            _changingEarbudNoiseCancellation = false;
            SyncAudioAccessory();
        }
    }
}
