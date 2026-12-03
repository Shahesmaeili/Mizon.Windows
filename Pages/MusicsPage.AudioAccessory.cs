using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Mizon.Windows.Services;
using Mizon.Windows.ViewModels.Items;
using System;
using System.Threading;

namespace Mizon.Windows.Pages;

public sealed partial class MusicsPage
{
    private void SyncAudioAccessory()
    {
        if (!_audioOutputMenuOpen) return;
        var device = _observedAudioOutput;
        SyncXboxHeadset(device);
        var show = device?.Telemetry.HasSeparateEarbudBatteries == true;
        AudioAccessoryPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show || device is null)
        {
            EarbudCommandProgress.IsActive = false;
            return;
        }

        var artwork = device.Endpoint.AccessoryDriver?.GetProductImages(device.ReportedEarbudFinish);
        UpdateEarbudProductImage(LeftEarbudImage, artwork?.Left);
        UpdateEarbudProductImage(RightEarbudImage, artwork?.Right);
        UpdateEarbudProductImage(EarbudPairImage, artwork?.Pair);

        var details = device.AccessoryDetails;
        var pending = ViewModel.PendingHeadsetDevice == device;
        var batteries = device.DisplayTelemetry;
        LeftEarbudCharge.Text = FormatEarbudPercentage(batteries.LeftBatteryPercent);
        RightEarbudCharge.Text = FormatEarbudPercentage(batteries.RightBatteryPercent);
        LeftEarbudReadings.Text = DescribeEarbud(details?.Left);
        RightEarbudReadings.Text = DescribeEarbud(details?.Right);
        AutomationProperties.SetName(LeftEarbudReadings, $"{Text("EarbudLeft")} · {LeftEarbudCharge.Text} · {LeftEarbudReadings.Text}");
        AutomationProperties.SetName(RightEarbudReadings, $"{Text("EarbudRight")} · {RightEarbudCharge.Text} · {RightEarbudReadings.Text}");
        EarbudCaseReading.Text = FormatEarbudPercentage(details?.CaseCharge);

        EarbudNoiseCancellationButton.Visibility = pending || details?.NoiseCancellation.HasValue == true
            ? Visibility.Visible : Visibility.Collapsed;
        if (details?.NoiseCancellation is bool confirmed)
            EarbudNoiseCancellationButton.IsChecked = confirmed;
        EarbudCommandProgress.IsActive = pending;
        EarbudCommandProgress.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetItemStatus(EarbudNoiseCancellationButton,
            pending ? Text("EarbudApplyingNoiseCancellation") : string.Empty);
        EarbudNoiseCancellationButton.IsEnabled = !ViewModel.IsAudioDeviceSwitchPending;
    }

    private void SyncXboxHeadset(AudioDeviceItemViewModel? device)
    {
        var model = device?.Endpoint.XboxModel;
        XboxHeadsetDetails.Visibility = model.HasValue ? Visibility.Visible : Visibility.Collapsed;
        if (device is null || model is not XboxHeadsetModel headset) return;

        XboxHeadsetName.Text = XboxHeadsetModels.Name(headset);
        UpdateEarbudProductImage(XboxHeadsetImage, XboxHeadsetModels.Photo(headset));
        XboxHeadsetVolume.Text = device.OutputVolume is { } volume
            ? OutputStateLabel(volume) : Text("AudioOutputVolumeUnavailable");
        var telemetry = device.DisplayTelemetry;
        XboxHeadsetBattery.Visibility = headset == XboxHeadsetModel.Stereo1984 ? Visibility.Collapsed : Visibility.Visible;
        XboxHeadsetBattery.Text = telemetry.BatteryPercent is byte charge
            ? Localization.Format("MusicDetails/AudioOutputBattery", charge) : Text("HeadsetBatteryUnavailable");
        XboxHeadsetSignal.Visibility = telemetry.SignalDbm.HasValue ? Visibility.Visible : Visibility.Collapsed;
        XboxHeadsetSignal.Text = telemetry.SignalDbm is int dbm
            ? Localization.Format("MusicDetails/AudioOutputSignalMeasurement", dbm) : string.Empty;
    }

    private static void UpdateEarbudProductImage(Image image, string? uri)
    {
        if (uri is null) image.Source = null;
        else if ((image.Source as BitmapImage)?.UriSource?.AbsoluteUri != uri)
            image.Source = new BitmapImage { DecodePixelHeight = 216, UriSource = new Uri(uri) };
    }

    private string DescribeEarbud(EarbudStatus? status)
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
        return $"{voltage}\n{temperature}\n{Text(placement)}";
    }

    private string FormatEarbudPercentage(byte? value) =>
        value is byte charge ? Localization.Format("MusicDetails/AudioOutputPercent", charge) : "—";

    private async void EarbudNoiseCancellation_Click(object sender, RoutedEventArgs args)
    {
        SyncAudioAccessory();
        if (!_audioOutputMenuOpen || ViewModel.IsAudioDeviceSwitchPending || ViewModel.PendingHeadsetDevice is not null ||
            _observedAudioOutput is not { AccessoryDetails.NoiseCancellation: bool current } device) return;
        EarbudActionHint.Visibility = Visibility.Collapsed;
        var menuRoot = _audioOutputRoot;
        try
        {
            if (await ViewModel.SetSelectedEarbudNoiseCancellationAsync(!current, CancellationToken.None)) return;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error) { AppLog.Error("The Bluetooth headset did not confirm the noise cancellation change.", error); }
        if (_audioOutputMenuOpen && _audioOutputRoot == menuRoot && _observedAudioOutput == device)
        {
            EarbudActionHint.Text = Text("EarbudNoiseCancellationFailed");
            EarbudActionHint.Visibility = Visibility.Visible;
        }
    }
}
