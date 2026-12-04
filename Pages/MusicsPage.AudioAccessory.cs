using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Mizon.Windows.Controls.TrackDetails;
using Mizon.Windows.Services;
using Mizon.Windows.ViewModels;
using Mizon.Windows.ViewModels.Items;
using System;
using System.Threading;
using Symbol = FluentIcons.Common.Symbol;

namespace Mizon.Windows.Pages;

public sealed partial class MusicsPage
{
    private long _earbudSpatialAction;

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
        var left = Text("EarbudLeft");
        var right = Text("EarbudRight");
        UpdateEarbudBadges(left, details?.Left, batteries.LeftBatteryPercent,
            LeftEarbudCharge, LeftEarbudPlacement);
        UpdateEarbudBadges(right, details?.Right, batteries.RightBatteryPercent,
            RightEarbudCharge, RightEarbudPlacement);
        var model = details?.Model ?? device.ReportedEarbudFinish?.Model ?? GalaxyBudsModels.FromDeviceName(device.Title);
        var (caseCharge, lastKnown) = device.DisplayCaseCharge;
        var caseLabel = caseCharge is byte percent
            ? Localization.Format(lastKnown ? "MusicDetails/EarbudCaseLastPercent" : "MusicDetails/EarbudCasePercent", percent)
            : Text("EarbudCaseWaiting");
        var caseHint = caseCharge is null ? Text("EarbudCaseRefreshHint")
            : lastKnown ? Text("EarbudCaseLastKnown") : null;
        var caseCharging = device.DisplayCaseIsCharging == true;
        if (caseCharging)
        {
            caseLabel = $"{(caseCharge.HasValue ? caseLabel : Text("EarbudsCase"))} · {Text("EarbudCharging")}";
            if (!caseCharge.HasValue) caseHint = null;
        }
        EarbudCaseReading.Update(caseCharging ? Symbol.Flash : BatterySymbol(caseCharge), model == GalaxyBudsModel.Buds ? null : caseLabel,
            caseLabel, Localization.TextFontFamily, caseHint);

        EarbudNoiseCancellationButton.Visibility = pending || details?.NoiseCancellation.HasValue == true
            ? Visibility.Visible : Visibility.Collapsed;
        if (details?.NoiseCancellation is bool confirmed)
            EarbudNoiseCancellationButton.IsChecked = confirmed;
        EarbudCommandProgress.IsActive = pending;
        EarbudCommandProgress.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
        EarbudNoiseIcon.Visibility = pending ? Visibility.Collapsed : Visibility.Visible;
        var noiseEnabled = details?.NoiseCancellation == true;
        var wearHint = NoiseWearHint();
        EarbudNoiseStatus.Text = pending ? Text("EarbudNoiseApplying") : noiseEnabled
            ? wearHint is null ? Text("EarbudNoiseOn") : $"{Text("EarbudNoiseOn")} · {wearHint}"
            : wearHint ?? Text("EarbudNoiseOff");
        AutomationProperties.SetItemStatus(EarbudNoiseCancellationButton, pending
            ? Text("EarbudApplyingNoiseCancellation") : EarbudNoiseStatus.Text);
        EarbudNoiseCancellationButton.IsEnabled = ViewModel.CanSetSelectedEarbudNoiseCancellation(!noiseEnabled);
        EarbudSpatialAudioTile.Visibility = model is GalaxyBudsModel.BudsLive or GalaxyBudsModel.BudsPro or
            GalaxyBudsModel.Buds2 or GalaxyBudsModel.Buds2Pro or GalaxyBudsModel.Buds3 or GalaxyBudsModel.Buds3Pro or
            GalaxyBudsModel.Buds4 or GalaxyBudsModel.Buds4Pro ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumn(EarbudSpatialAudioTile, EarbudNoiseCancellationButton.Visibility == Visibility.Visible ? 1 : 0);
        Grid.SetColumnSpan(EarbudSpatialAudioTile, EarbudNoiseCancellationButton.Visibility == Visibility.Visible ? 1 : 2);
        Grid.SetColumnSpan(EarbudNoiseCancellationButton, EarbudSpatialAudioTile.Visibility == Visibility.Visible ? 1 : 2);
        var spatialAvailable = ViewModel.IsEarbudSpatialAudioAvailable;
        var spatialPending = ViewModel.IsEarbudSpatialAudioPending;
        EarbudSpatialAudioTile.IsEnabled = (spatialAvailable || spatialPending) && !ViewModel.IsAudioDeviceSwitchPending && !pending;
        EarbudSpatialAudioTile.IsChecked = ViewModel.IsEarbudSpatialAudioEnabled;
        EarbudSpatialStatus.Text = Text(spatialPending ? "EarbudSpatialAudioConnecting" : !spatialAvailable
            ? "EarbudSpatialAudioStatus" : ViewModel.IsEarbudSpatialAudioEnabled ? "EarbudNoiseOn" : "EarbudNoiseOff");
        EarbudSpatialProgress.IsActive = spatialPending;
        EarbudSpatialProgress.Visibility = spatialPending ? Visibility.Visible : Visibility.Collapsed;
        EarbudSpatialIcon.Visibility = spatialPending ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetItemStatus(EarbudSpatialAudioTile, EarbudSpatialStatus.Text);
    }

    private void SyncXboxHeadset(AudioDeviceItemViewModel? device)
    {
        var model = device?.Endpoint.XboxModel;
        XboxHeadsetDetails.Visibility = model.HasValue ? Visibility.Visible : Visibility.Collapsed;
        if (device is null || model is not XboxHeadsetModel headset) return;

        XboxHeadsetName.Text = XboxHeadsetModels.Name(headset);
        XboxHeadsetName.FontFamily = Localization.TextFontFamily;
        UpdateEarbudProductImage(XboxHeadsetImage, XboxHeadsetModels.Photo(headset));
        var volume = device.OutputVolume;
        var volumeLabel = volume is { } state ? OutputStateLabel(state) : Text("AudioOutputVolumeUnavailable");
        XboxHeadsetVolume.Update(volume?.IsSilent == true ? Symbol.SpeakerMute : Symbol.Speaker2,
            volumeLabel, volumeLabel, Localization.TextFontFamily);
        var telemetry = device.DisplayTelemetry;
        var chargeLabel = headset != XboxHeadsetModel.Stereo1984 && telemetry.BatteryPercent is byte charge
            ? Localization.Format("MusicDetails/AudioOutputBattery", charge) : null;
        var charging = headset != XboxHeadsetModel.Stereo1984 && telemetry.DeviceIsCharging == true;
        if (charging)
            chargeLabel = chargeLabel is null ? Text("EarbudCharging") : $"{chargeLabel} · {Text("EarbudCharging")}";
        XboxHeadsetBattery.Update(charging ? Symbol.Flash : BatterySymbol(telemetry.BatteryPercent), chargeLabel,
            chargeLabel ?? string.Empty, Localization.TextFontFamily);
    }

    private static void UpdateEarbudProductImage(Image image, string? uri)
    {
        if (uri is null) image.Source = null;
        else if ((image.Source as BitmapImage)?.UriSource?.AbsoluteUri != uri)
            image.Source = new BitmapImage { DecodePixelHeight = 216, UriSource = new Uri(uri) };
    }

    private void UpdateEarbudBadges(string side, EarbudStatus? status, byte? charge, HeadsetMetricBadge batteryBadge,
        HeadsetMetricBadge placementBadge)
    {
        var phase = status?.Placement switch
        {
            EarbudPlacement.Wearing => "EarbudWearing",
            EarbudPlacement.Idle => "EarbudIdle",
            EarbudPlacement.InCase or EarbudPlacement.ClosedCase => "EarbudInCase",
            EarbudPlacement.Charging => "EarbudCharging",
            EarbudPlacement.Disconnected => "EarbudDisconnected",
            _ => null
        };
        var battery = charge is byte percent ? Localization.Format("MusicDetails/AudioOutputPercent", percent) : null;
        var placement = phase is not null ? Text(phase) : null;
        var font = Localization.TextFontFamily;
        batteryBadge.Update(BatterySymbol(charge), battery, $"{side} · {battery}", font);
        placementBadge.Update(status?.Placement == EarbudPlacement.Charging ? Symbol.Flash : Symbol.Headphones,
            placement, $"{side} · {placement}", font);
    }

    private static Symbol BatterySymbol(byte? charge) => charge switch
    {
        null => Symbol.BatteryWarning,
        <= 15 => Symbol.Battery0,
        <= 40 => Symbol.Battery4,
        <= 70 => Symbol.Battery6,
        <= 90 => Symbol.Battery8,
        _ => Symbol.Battery10
    };

    private string? NoiseWearHint() => ViewModel.SelectedEarbudNoiseWearRequirement switch
    {
        EarbudNoiseWearRequirement.WearOne => Text("EarbudNoiseWearOne"),
        EarbudNoiseWearRequirement.WearBoth => Text("EarbudNoiseWearBoth"),
        EarbudNoiseWearRequirement.WaitingForStatus => Text("EarbudNoiseWaitingForPlacement"),
        _ => null
    };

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
            if (!current && NoiseWearHint() is not null)
            {
                SyncAudioAccessory();
                return;
            }
            EarbudActionHint.Text = Text("EarbudNoiseCancellationFailed");
            EarbudActionHint.Visibility = Visibility.Visible;
        }
    }

    private async void EarbudSpatialAudio_Click(object sender, RoutedEventArgs args)
    {
        var action = ++_earbudSpatialAction;
        var device = _observedAudioOutput;
        var menu = _audioOutputRoot;
        var enable = !ViewModel.IsEarbudSpatialAudioEnabled && !ViewModel.IsEarbudSpatialAudioPending;
        SyncAudioAccessory();
        EarbudActionHint.Visibility = Visibility.Collapsed;
        var applied = false;
        try { applied = await ViewModel.SetEarbudSpatialAudioAsync(enable, CancellationToken.None); }
        catch (Exception error) { AppLog.Error("Unable to apply head-tracked audio.", error); }
        if (!applied && enable && action == _earbudSpatialAction && _audioOutputMenuOpen &&
            _audioOutputRoot == menu && _observedAudioOutput == device)
        {
            EarbudActionHint.Text = Text("EarbudSpatialAudioFailed");
            EarbudActionHint.Visibility = Visibility.Visible;
        }
    }
}
