using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Globalization;
using System.Linq;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;

namespace Mizon.Windows.Integrations.Audio;

internal readonly record struct BluetoothRadioAddress(ulong Value, BluetoothAddressType Type)
{
    internal static bool TryCreate(object? address, object? type, out BluetoothRadioAddress result)
    {
        result = default;
        var addressType = type switch
        {
            byte n => (int)n,
            uint n when n <= 1 => (int)n,
            int n => n,
            _ => -1
        };
        if (addressType is not (0 or 1) || address is not string { Length: 17 } text)
            return false;
        ulong value = 0;
        for (var start = 0; start < text.Length; start += 3)
        {
            if ((start > 0 && text[start - 1] != ':')
                || !byte.TryParse(text.AsSpan(start, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var octet))
                return false;
            value = (value << 8) | octet;
        }
        result = new(value, (BluetoothAddressType)addressType);
        return value != 0;
    }
}

internal static class BluetoothAudioSignalReader
{
    internal static async Task<IReadOnlyDictionary<Guid, int>> SampleAsync(
        Dictionary<BluetoothRadioAddress, Guid> addresses, CancellationToken token)
    {
        var samples = new Dictionary<Guid, int>();
        var targetCount = addresses.Values.Where(id => id != Guid.Empty).Distinct().Count();
        if (targetCount == 0)
            return samples;
        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new object();
        var started = DateTimeOffset.UtcNow;
        bool closed = false;
        var watcher = new BluetoothLEAdvertisementWatcher();
        void Received(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
        {
            if (args.IsAnonymous || !IsFreshSample(args.RawSignalStrengthInDBm, args.Timestamp, started)
                || !addresses.TryGetValue(new(args.BluetoothAddress, args.BluetoothAddressType), out var id)
                || id == Guid.Empty)
                return;
            lock (gate)
            {
                if (closed)
                    return;
                samples[id] = args.RawSignalStrengthInDBm;
                if (samples.Count == targetCount)
                    complete.TrySetResult();
            }
        }

        void Stopped(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementWatcherStoppedEventArgs args) =>
            complete.TrySetResult();

        watcher.Received += Received;
        watcher.Stopped += Stopped;
        try
        {
            var adapter = await BluetoothAdapter.GetDefaultAsync().AsTask(token).ConfigureAwait(false);
            if (adapter is null || !adapter.IsLowEnergySupported)
                return samples;
            watcher.ScanningMode = BluetoothLEScanningMode.Passive;
            watcher.AllowExtendedAdvertisements = adapter.IsExtendedAdvertisingSupported;
            watcher.Start();
            try
            {
                await complete.Task.WaitAsync(TimeSpan.FromMilliseconds(1500), token).ConfigureAwait(false);
            }
            catch (TimeoutException) { } // No matching advertisement is a normal result.
        }
        catch (Exception ex) when (BluetoothBatteryReader.IsDeviceError(ex))
        {
            token.ThrowIfCancellationRequested();
        }
        finally
        {
            lock (gate)
                closed = true;
            watcher.Received -= Received;
            watcher.Stopped -= Stopped;
            if (watcher.Status == BluetoothLEAdvertisementWatcherStatus.Started)
                watcher.Stop();
        }
        return samples;
    }

    internal static bool IsFreshSample(short rssi, DateTimeOffset timestamp, DateTimeOffset started) =>
        rssi is >= -126 and <= 20 && timestamp >= started && timestamp <= DateTimeOffset.UtcNow.AddSeconds(1);
}
