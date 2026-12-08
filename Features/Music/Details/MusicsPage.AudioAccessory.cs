using Mizon.Windows.Features.Music.Details.Controls;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Integrations.Audio;
using Mizon.Windows.Integrations.Audio.AirPods;
using Mizon.Windows.Integrations.Audio.GalaxyBuds;
using Mizon.Windows.Integrations.Audio.Xbox;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Linq;
using Symbol = FluentIcons.Common.Symbol;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private long _earbudSpatialAction;
    private bool _syncingListeningMode;
    private IPlaybackAccessoryDriver? _listeningModeSource;
    private int _listeningModeLanguage = -1;

    private void SyncAudioAccessory()
    {
        if (!_audioOutputMenuOpen) return;
        var device = _observedAudioOutput;
        SyncXboxHeadset(device);
        var show = device?.Telemetry.HasSeparateEarbudBatteries == true || device?.Endpoint.AirPods.HasValue == true;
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
        AppleEarbudsModelLabel.Visibility = device.Endpoint.AirPods is not null && batteries.HasSeparateEarbudBatteries
            ? Visibility.Visible : Visibility.Collapsed;
        AppleEarbudsModelLabel.Text = device.Endpoint.AirPods is { } apple ? AirPodsModels.Name(apple) : string.Empty;
        EarbudMetricsLayout.Visibility = batteries.HasSeparateEarbudBatteries ? Visibility.Visible : Visibility.Collapsed;
        var combined = device.Endpoint.AirPods.HasValue && batteries.BatteryPercent is byte combinedCharge &&
            batteries.LeftBatteryPercent is null && batteries.RightBatteryPercent is null && batteries.HasSeparateEarbudBatteries
            ? Localization.Format("MusicDetails/AudioOutputBattery", combinedCharge) : null;
        EarbudCombinedCharge.Update(BatterySymbol(batteries.BatteryPercent), combined, combined ?? string.Empty, Localization.TextFontFamily);
        var listeningDriver = device.Endpoint.AccessoryDriver is { ListeningModes.Count: > 0 } driver ? driver : null;
        SyncListeningMode(listeningDriver, details?.ListeningMode, pending);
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

        EarbudNoiseCancellationButton.Visibility = listeningDriver is null && (pending || details?.NoiseCancellation.HasValue == true)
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
            GalaxyBudsModel.Buds4 or GalaxyBudsModel.Buds4Pro ||
            device.Endpoint.AirPods is AirPodsModel.AirPodsPro2Lightning or AirPodsModel.AirPodsPro2UsbC ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumn(EarbudSpatialAudioTile, EarbudNoiseCancellationButton.Visibility == Visibility.Visible ? 1 : 0);
        Grid.SetColumnSpan(EarbudSpatialAudioTile, EarbudNoiseCancellationButton.Visibility == Visibility.Visible ? 1 : 2);
        Grid.SetColumnSpan(EarbudNoiseCancellationButton, EarbudSpatialAudioTile.Visibility == Visibility.Visible ? 1 : 2);
        var spatialAvailable = ViewModel.IsEarbudSpatialAudioAvailable;
        var spatialPending = ViewModel.IsEarbudSpatialAudioPending;
        EarbudSpatialAudioTile.IsEnabled = (spatialAvailable || spatialPending || ViewModel.IsEarbudSpatialAudioEnabled) &&
            !ViewModel.IsAudioDeviceSwitchPending && !pending;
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
        var max = device?.Endpoint.AirPods is { } apple && AirPodsModels.IsHeadphone(apple) ? apple : (AirPodsModel?)null;
        XboxHeadsetDetails.Visibility = model.HasValue || max.HasValue ? Visibility.Visible : Visibility.Collapsed;
        if (device is null || model is null && max is null) return;

        XboxHeadsetName.Text = max is { } headphones ? AirPodsModels.Name(headphones) : XboxHeadsetModels.Name(model!.Value);
        XboxHeadsetName.FontFamily = Localization.TextFontFamily;
        UpdateEarbudProductImage(XboxHeadsetImage, max.HasValue ? AirPodsModels.HeadphonePhoto : XboxHeadsetModels.Photo(model!.Value));
        var volume = device.OutputVolume;
        var volumeLabel = volume is { } state ? OutputStateLabel(state) : Text("AudioOutputVolumeUnavailable");
        XboxHeadsetVolume.Update(volume?.IsSilent == true ? Symbol.SpeakerMute : Symbol.Speaker2,
            volumeLabel, volumeLabel, Localization.TextFontFamily);
        var telemetry = device.DisplayTelemetry;
        var chargeLabel = model != XboxHeadsetModel.Stereo1984 && telemetry.BatteryPercent is byte charge
            ? Localization.Format("MusicDetails/AudioOutputBattery", charge) : null;
        var charging = model != XboxHeadsetModel.Stereo1984 && telemetry.DeviceIsCharging == true;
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

    private void SyncListeningMode(IPlaybackAccessoryDriver? driver, HeadsetListeningMode? confirmed, bool pending)
    {
        HeadsetListeningModesPanel.Visibility = driver is null ? Visibility.Collapsed : Visibility.Visible;
        _syncingListeningMode = true;
        try
        {
            if (!ReferenceEquals(driver, _listeningModeSource) || _listeningModeLanguage != Localization.Revision)
            {
                _listeningModeSource = driver;
                _listeningModeLanguage = Localization.Revision;
                HeadsetListeningModePicker.ItemsSource = driver?.ListeningModes.Select(mode => Text(mode switch
                {
                    HeadsetListeningMode.Off => "EarbudNoiseOff",
                    HeadsetListeningMode.NoiseCancellation => "EarbudNoiseCancellation",
                    HeadsetListeningMode.Transparency => "HeadsetTransparency",
                    _ => "HeadsetAdaptive"
                })).ToArray();
            }
            var selected = -1;
            if (driver is not null && confirmed is { } mode)
                for (var index = 0; index < driver.ListeningModes.Count; index++)
                    if (mode == driver.ListeningModes[index]) { selected = index; break; }

            HeadsetListeningModePicker.SelectedIndex = selected;
            HeadsetListeningModePicker.IsEnabled = confirmed.HasValue && !pending && !ViewModel.IsAudioDeviceSwitchPending;
            HeadsetListeningModeProgress.IsActive = pending && driver is not null;
            HeadsetListeningModeProgress.Visibility = HeadsetListeningModeProgress.IsActive ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetItemStatus(HeadsetListeningModePicker,
                pending ? Text("EarbudApplyingNoiseCancellation") : confirmed is null ? Text("HeadsetListeningModeUnavailable") : "");
        }
        finally { _syncingListeningMode = false; }
    }

    private async void HeadsetListeningMode_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        var index = HeadsetListeningModePicker.SelectedIndex;
        if (_syncingListeningMode || !_audioOutputMenuOpen || _listeningModeSource is not { } driver ||
            index < 0 || index >= driver.ListeningModes.Count)
            return;
        var music = MusicPublicId;
        var applied = await ViewModel.SetSelectedListeningModeAsync(driver.ListeningModes[index], CancellationToken.None);
        if (MusicPublicId != music || !IsMusicDetailsActive || !_audioOutputMenuOpen) return;
        SyncAudioAccessory();
        if (!applied)
        {
            EarbudActionHint.Text = Text("EarbudNoiseCancellationFailed");
            EarbudActionHint.Visibility = Visibility.Visible;
        }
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
