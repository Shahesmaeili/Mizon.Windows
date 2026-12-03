namespace Mizon.Windows.Services;

internal readonly record struct BluetoothAudioTelemetry(
    byte? BatteryPercent,
    byte? LeftBatteryPercent,
    byte? RightBatteryPercent,
    int? SignalDbm);
