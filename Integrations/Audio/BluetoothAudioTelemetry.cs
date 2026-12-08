namespace Mizon.Windows.Integrations.Audio;

internal readonly record struct BluetoothAudioTelemetry(
    byte? BatteryPercent,
    byte? LeftBatteryPercent,
    byte? RightBatteryPercent,
    int? SignalDbm,
    bool HasSeparateEarbudBatteries = false,
    bool? DeviceIsCharging = null)
{
    internal BluetoothAudioTelemetry WithKnownBatteryLayout(BluetoothAudioTelemetry previous) =>
        previous.HasSeparateEarbudBatteries && !HasSeparateEarbudBatteries
            ? this with { BatteryPercent = null, HasSeparateEarbudBatteries = true }
            : this;
}
