using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mizon.Windows.Services;
using Mizon.Windows.ViewModels.Items;
using System.Text;
using Windows.Foundation;
using Symbol = FluentIcons.Common.Symbol;

namespace Mizon.Windows.Controls.TrackDetails;

public sealed partial class AudioOutputRow : UserControl
{
    public AudioOutputRow() => InitializeComponent();

    internal void ShowSwitchProgress(bool pending)
    {
        SwitchProgress.IsActive = pending;
        SwitchProgress.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
    }

    internal double MeasureTitleWidth()
    {
        DeviceTitle.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return DeviceTitle.DesiredSize.Width;
    }

    internal string UpdateLabels(AudioDeviceItemViewModel device, LocalizationService language)
    {
        DeviceTitle.Text = device.Title;
        var description = new StringBuilder(device.Title);
        var telemetry = device.DisplayTelemetry;
        var volume = device.OutputVolume;
        string? volumeLabel = volume is { } state
            ? language.Format(state.IsMuted ? "MusicDetails/AudioOutputMutedVolume" : "MusicDetails/AudioOutputVolume", state.Percentage)
            : null;
        var hasSides = telemetry.HasSeparateEarbudBatteries;
        var batteryLabel = hasSides
            ? FormatBud("AudioOutputLeftBattery", "AudioOutputLeftBatteryUnavailable", telemetry.LeftBatteryPercent)
            : telemetry.BatteryPercent is byte battery ? language.Format("MusicDetails/AudioOutputBattery", battery) : null;
        var rightLabel = hasSides
            ? FormatBud("AudioOutputRightBattery", "AudioOutputRightBatteryUnavailable", telemetry.RightBatteryPercent) : null;
        var charging = device.Endpoint.XboxModel is XboxHeadsetModel.Wireless1944 or XboxHeadsetModel.Wireless2065
            && telemetry.DeviceIsCharging == true;
        if (charging)
        {
            var chargingLabel = language.GetString("MusicDetails/EarbudCharging");
            batteryLabel = batteryLabel is null ? chargingLabel : $"{batteryLabel} · {chargingLabel}";
        }

        VolumeIcon.Symbol = volume is { IsSilent: true } ? Symbol.SpeakerMute : Symbol.Speaker2;
        var leftOrWhole = hasSides ? telemetry.LeftBatteryPercent : telemetry.BatteryPercent;
        BatteryIcon.Symbol = charging ? Symbol.Flash : BatterySymbol(leftOrWhole);
        RightBatteryIcon.Symbol = BatterySymbol(telemetry.RightBatteryPercent);
        VolumePercent.Text = FormatPercent(volume?.Percentage);
        BatteryPercent.Text = charging && !leftOrWhole.HasValue ? string.Empty : FormatPercent(leftOrWhole);
        RightBatteryPercent.Text = FormatPercent(telemetry.RightBatteryPercent);
        SetTag(VolumeTag, volumeLabel);
        SetTag(BatteryTag, batteryLabel);
        SetTag(RightBatteryTag, rightLabel);
        Metrics.Visibility = description.Length > device.Title.Length ? Visibility.Visible : Visibility.Collapsed;

        return description.ToString();

        string FormatPercent(int? value) => value.HasValue
            ? language.Format("MusicDetails/AudioOutputPercent", value.Value) : "—";

        string FormatBud(string key, string unavailableKey, byte? percentage) =>
            percentage is byte value ? language.Format($"MusicDetails/{key}", value)
                : language.GetString($"MusicDetails/{unavailableKey}");

        void SetTag(Border tag, string? text)
        {
            tag.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
            if (!Equals(ToolTipService.GetToolTip(tag), text)) ToolTipService.SetToolTip(tag, text);
            if (text is not null) description.Append(" · ").Append(text);
        }
    }

    private static Symbol BatterySymbol(byte? percentage) => percentage switch
    {
        null => Symbol.BatteryWarning,
        0 => Symbol.Battery0,
        < 25 => Symbol.Battery2,
        < 50 => Symbol.Battery4,
        < 75 => Symbol.Battery6,
        < 95 => Symbol.Battery8,
        _ => Symbol.Battery10
    };
}
