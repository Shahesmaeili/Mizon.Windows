using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mizon.Windows.Services;
using Mizon.Windows.ViewModels.Items;
using System.Text;

namespace Mizon.Windows.Controls.TrackDetails;

public sealed partial class AudioOutputRow : UserControl
{
    public AudioOutputRow() => InitializeComponent();

    internal string UpdateLabels(AudioDeviceItemViewModel device, LocalizationService language)
    {
        DeviceTitle.Text = device.Title;
        var description = new StringBuilder(device.Title);
        var telemetry = device.Telemetry;
        var volume = device.OutputVolume;
        string? volumeLabel = volume is { } state
            ? language.Format(state.IsMuted ? "MusicDetails/AudioOutputMutedVolume" : "MusicDetails/AudioOutputVolume", state.Percentage)
            : null;
        var hasSides = telemetry.LeftBatteryPercent.HasValue || telemetry.RightBatteryPercent.HasValue;
        var batteryLabel = hasSides ? FormatBattery("AudioOutputLeftBattery", telemetry.LeftBatteryPercent)
            : FormatBattery("AudioOutputBattery", telemetry.BatteryPercent);
        var rightLabel = FormatBattery("AudioOutputRightBattery", telemetry.RightBatteryPercent);
        string? signalLabel = null, signalDetails = null;
        if (telemetry.SignalDbm is int dbm)
        {
            var estimate = BluetoothSignalQuality.EstimatePercentage(dbm);
            var key = estimate switch
            {
                < 30 => "MusicDetails/AudioOutputSignalWeak",
                < 70 => "MusicDetails/AudioOutputSignalFair",
                _ => "MusicDetails/AudioOutputSignalStrong"
            };
            signalLabel = language.Format(key, estimate);
            signalDetails = language.Format("MusicDetails/AudioOutputSignalMeasurement", dbm);
        }

        SetTag(VolumeTag, VolumeText, volumeLabel);
        SetTag(BatteryTag, BatteryText, batteryLabel);
        SetTag(RightBatteryTag, RightBatteryText, rightLabel);
        SetTag(SignalTag, SignalText, signalLabel);
        Metrics.Visibility = description.Length > device.Title.Length ? Visibility.Visible : Visibility.Collapsed;
        if (!Equals(ToolTipService.GetToolTip(SignalTag), signalDetails))
            ToolTipService.SetToolTip(SignalTag, signalDetails);
        if (signalDetails is not null) description.Append(" · ").Append(signalDetails);
        return description.ToString();

        string? FormatBattery(string key, byte? percentage) =>
            percentage is byte value ? language.Format($"MusicDetails/{key}", value) : null;

        void SetTag(Border tag, TextBlock caption, string? text)
        {
            caption.Text = text ?? string.Empty;
            tag.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
            if (text is not null) description.Append(" · ").Append(text);
        }
    }
}
