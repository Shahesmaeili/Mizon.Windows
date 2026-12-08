using Mizon.Windows.Features.Music.Discovery;
using Mizon.Windows.Features.Music.Suggestions;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.API.Client.Responses.Musics;
using RGB.NET.Core;
using RGB.NET.Devices.OpenRGB;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Channels;

namespace Mizon.Windows.Features.Music.Playback;

/// <summary>
/// Shares one OpenRGB output between the playback waveform and the music suggestion cloud.
/// </summary>
public sealed class RgbMusicLightingService : IDisposable
{
    private const int TargetFrameIntervalMilliseconds = 33;
    private readonly List<WaveformResponse> _waveforms = [];
    private readonly List<RgbColor> _palette = [];
    private static readonly RgbColor PausedColor = new(230, 255, 13);
    private readonly Lock _outputGate = new();
    private readonly Channel<byte> _outputFrames = Channel.CreateBounded<byte>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropOldest,
        AllowSynchronousContinuations = false
    });
    private RgbColor? _playbackColor;
    private object? _cloudOwner;
    private MusicCloudLightFrame? _cloudFrame;
    private Microsoft.UI.Xaml.Window? _shutdownWindow;
    private volatile bool _isAvailable;
    private int _disposed;
    private float _maximumRms = 1f;
    private float _maximumTransient = 1f;
    private const double MinimumPlaybackBrightness = 0.40d;
    private double _smoothedBrightness = MinimumPlaybackBrightness;
    private long _lastFrameTick;
    private bool _initializationAttempted;
    private bool _outputCompleted;
    private bool _isPaused;

    public bool IsAvailable => _isAvailable && Volatile.Read(ref _disposed) == 0;

    public void Configure(MusicLightingProfileResponse profile, IEnumerable<WaveformResponse> waveforms)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;

        _isPaused = false;
        _waveforms.Clear();
        _waveforms.AddRange(waveforms.OrderBy(x => x.OffsetInMilliseconds));
        _maximumRms = Math.Max(0.0001f, _waveforms.Count == 0 ? 1f : _waveforms.Max(x => Math.Abs(x.RMS)));
        _maximumTransient = Math.Max(0.0001f, _waveforms.Count == 0 ? 1f : _waveforms.Max(x => Math.Abs(x.Transient)));

        _palette.Clear();
        if (TryParseColor(profile.PrimaryColor, out var primaryColor))
            _palette.Add(primaryColor);

        if (_palette.Count == 0)
            _palette.Add(new(0, 180, 255));

        _smoothedBrightness = MinimumPlaybackBrightness;
        EnsureInitialized();
    }

    public void Update(TimeSpan position, bool isPlaying)
    {
        if (!IsAvailable || _isPaused || _palette.Count == 0)
            return;

        var tick = Environment.TickCount64;
        if (tick - _lastFrameTick < TargetFrameIntervalMilliseconds)
            return;

        _lastFrameTick = tick;
        var targetBrightness = isPlaying ? GetTargetBrightness(position) : MinimumPlaybackBrightness;
        // The waveform is produced at roughly 40ms intervals. A fast attack and a
        // noticeably slower release make transients visible instead of averaging them away.
        var smoothing = targetBrightness > _smoothedBrightness ? 0.70d : 0.32d;
        _smoothedBrightness += (targetBrightness - _smoothedBrightness) * smoothing;
        ApplyFrame(GetPrimaryColor(), _smoothedBrightness);
    }

    public void SetIdle()
    {
        _isPaused = false;
        Update(TimeSpan.Zero, isPlaying: false);
    }

    public void Resume()
    {
        _isPaused = false;
        _smoothedBrightness = MinimumPlaybackBrightness;
        _lastFrameTick = 0;
    }

    public void SetPaused()
    {
        _isPaused = true;
        if (Volatile.Read(ref _disposed) != 0 || _palette.Count == 0)
            return;

        _smoothedBrightness = 1d;
        _lastFrameTick = Environment.TickCount64;
        ApplyFrame(PausedColor, 1d);
    }

    internal bool BeginCloud(object owner)
    {
        EnsureInitialized();
        lock (_outputGate)
        {
            if (_outputCompleted || Volatile.Read(ref _disposed) != 0) return false;
            _cloudOwner = owner;
            _cloudFrame = null;
            return true;
        }
    }

    internal void ShowCloud(object owner, MusicCloudLightFrame frame)
    {
        lock (_outputGate)
        {
            if (!ReferenceEquals(_cloudOwner, owner)) return;
            _cloudFrame = frame;
            _outputFrames.Writer.TryWrite(0);
        }
    }

    internal void EndCloud(object owner)
    {
        lock (_outputGate)
        {
            if (!ReferenceEquals(_cloudOwner, owner)) return;
            _cloudOwner = null;
            _cloudFrame = null;
            _outputFrames.Writer.TryWrite(0);
        }
    }

    private void EnsureInitialized()
    {
        lock (_outputGate)
        {
            if (_initializationAttempted || Volatile.Read(ref _disposed) != 0) return;
            _initializationAttempted = true;
            _shutdownWindow = App.MainMizonWindow;
            if (_shutdownWindow is not null) _shutdownWindow.Closed += MainWindow_Closed;
            _ = Task.Run(ProcessOutputFramesAsync);
        }
    }

    private double GetTargetBrightness(TimeSpan position)
    {
        if (_waveforms.Count == 0)
            return 0.75d;

        var index = FindWaveformIndex((int)Math.Max(0d, position.TotalMilliseconds));
        var frame = _waveforms[index];
        var rms = Math.Clamp(Math.Abs(frame.RMS) / _maximumRms, 0f, 1f);
        var transient = Math.Clamp(Math.Abs(frame.Transient) / _maximumTransient, 0f, 1f);
        // Keep a deliberately wide 40-100% envelope. RMS supplies the body of the
        // animation while the strongly weighted transient makes every beat obvious.
        return Math.Clamp(MinimumPlaybackBrightness + (Math.Pow(rms, 1.70d) * 0.28d) + (Math.Pow(transient, 0.60d) * 0.60d), MinimumPlaybackBrightness, 1d);
    }

    private RgbColor GetPrimaryColor()
    {
        return _palette[0];
    }

    private void ApplyFrame(RgbColor color, double brightness)
    {
        if (Volatile.Read(ref _disposed) != 0 || _palette.Count == 0)
            return;

        // Preserve the PrimaryAccentColor hue, but normalize its value so a naturally dark
        // cover color can still drive physical LEDs at the requested 40-100% brightness.
        var maximumChannel = Math.Max(1, Math.Max((int)color.Red, Math.Max((int)color.Green, (int)color.Blue)));
        var colorScale = 255d / maximumChannel;
        var red = (byte)Math.Round(Math.Min(255d, color.Red * colorScale * brightness));
        var green = (byte)Math.Round(Math.Min(255d, color.Green * colorScale * brightness));
        var blue = (byte)Math.Round(Math.Min(255d, color.Blue * colorScale * brightness));
        lock (_outputGate)
        {
            _playbackColor = new(red, green, blue);
            _outputFrames.Writer.TryWrite(0);
        }
    }

    private async Task ProcessOutputFramesAsync()
    {
        RGBSurface? surface = null;
        OpenRGBDeviceProvider? provider = null;
        CloudDevice[]? lights = null;
        var cloudWasShown = false;
        try
        {
            provider = OpenRGBDeviceProvider.Instance;
            provider.ForceAddAllDevices = true;
            provider.AddDeviceDefinition(new() { Ip = "127.0.0.1", Port = 6742, ClientName = "Mizon" });
            provider.Initialize(throwExceptions: false);
            surface = new();
            surface.Attach(provider.Devices.Where(SupportsCloud));
            lights = CaptureLights(surface);
            if (lights.Length == 0) return;
            _isAvailable = true;

            await foreach (var _ in _outputFrames.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                if (Volatile.Read(ref _disposed) != 0) break;

                RgbColor? playback;
                MusicCloudLightFrame? cloud;
                lock (_outputGate)
                {
                    playback = _playbackColor;
                    cloud = _cloudFrame;
                }
                if (playback is null && cloud is null && !cloudWasShown) continue;
                ShowLights(surface, lights, playback, cloud, cloudWasShown);
                cloudWasShown = cloud.HasValue;
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("OpenRGB output failed.", exception);
        }
        finally
        {
            _isAvailable = false;
            RgbColor? playback;
            lock (_outputGate)
            {
                _outputCompleted = true;
                _outputFrames.Writer.TryComplete();
                _cloudOwner = null;
                _cloudFrame = null;
                playback = _playbackColor;
            }
            try
            {
                if (surface is not null && lights is not null && cloudWasShown)
                    ShowLights(surface, lights, playback, null, restoreCloud: true);
                surface?.Dispose();
            }
            catch (Exception exception) { AppLog.Error("OpenRGB surface cleanup failed.", exception); }
            finally
            {
                try { provider?.Dispose(); }
                catch (Exception exception) { AppLog.Error("OpenRGB connection cleanup failed.", exception); }
            }
        }
    }

    private static bool SupportsCloud(IRGBDevice device)
    {
        if (device.DeviceInfo is not OpenRGBDeviceInfo info) return false;
        var source = info.OpenRGBDevice;
        if (SupportsDirect(source)) return true;

        // Some built-in keyboard controllers accept colors in their existing Static mode.
        // Leave fixed/vendor animations alone and keep those controllers out of playback sync.
        return (uint)source.ActiveModeIndex < (uint)source.Modes.Length
            && source.ActiveMode is { Name: "Static" } mode
            && mode.Flags.HasFlag(OpenRGB.NET.ModeFlags.HasPerLedColor);
    }

    private static bool SupportsDirect(OpenRGB.NET.Device device) =>
        Array.Exists(device.Modes, static mode => mode.Name == "Direct");

    private static CloudDevice[] CaptureLights(RGBSurface surface)
    {
        var controllers = new Dictionary<int, CloudDevice>();
        foreach (var device in surface.Devices)
        {
            if (device.DeviceInfo is not OpenRGBDeviceInfo info) continue;
            var leds = device.ToArray();
            if (leds.Length == 0) continue;
            var bounds = new RGB.NET.Core.Rectangle(leds.Select(led => led.AbsoluteBoundary));
            var center = bounds.Center;
            var size = bounds.Size;
            var spatial = leds.Length > 1;
            var source = info.OpenRGBDevice;
            if (!controllers.TryGetValue(source.Index, out var controller))
            {
                var layout = source.Leds.Length <= 1
                    ? MusicCloudLightLayout.SingleZone
                    : info.DeviceType == RGBDeviceType.Keyboard ? MusicCloudLightLayout.PerKeyKeyboard : MusicCloudLightLayout.Peripheral;
                controller = new(SupportsDirect(source), layout);
                controllers.Add(source.Index, controller);
            }
            var original = source.Colors;
            foreach (var led in leds)
            {
                var point = led.AbsoluteBoundary.Center;
                var position = new Vector2((point.X - center.X) * 2 / Math.Max(1f, size.Width),
                    (point.Y - center.Y) * 2 / Math.Max(1f, size.Height));
                var color = led.CustomData is int index && (uint)index < (uint)original.Length
                    ? new RgbColor(original[index].R, original[index].G, original[index].B)
                    : new RgbColor(led.Color.GetR(), led.Color.GetG(), led.Color.GetB());
                controller.Lights.Add(new(led, position, spatial, color));
            }
        }
        return controllers.Values.ToArray();
    }

    private static void ShowLights(RGBSurface surface, CloudDevice[] devices, RgbColor? playback,
        MusicCloudLightFrame? cloud, bool restoreCloud)
    {
        var now = Environment.TickCount64;
        var submitted = false;
        foreach (var device in devices)
        {
            if (!device.Direct && cloud is null && !restoreCloud) continue;
            var seconds = 0f;
            if (cloud is not null && !device.Cadence.TrySubmit(now, device.Layout, out seconds)) continue;

            var sample = cloud?.Resolve(device.Layout);
            if (sample is null) device.Cadence = default;
            foreach (ref var light in CollectionsMarshal.AsSpan(device.Lights))
            {
                var color = device.Direct && playback.HasValue ? playback.Value : light.Original;
                if (sample is { } frame)
                {
                    var desired = frame.BrightnessAt(light.Position, light.Spatial);
                    var gain = light.Gain = MusicCloudLightCadence.Blend(light.Gain, desired, seconds, device.Layout);
                    var target = gain >= 0 ? 255 : 0;
                    var mix = Math.Abs(gain);
                    color = new(
                        (byte)MathF.Round(color.Red + (target - color.Red) * mix),
                        (byte)MathF.Round(color.Green + (target - color.Green) * mix),
                        (byte)MathF.Round(color.Blue + (target - color.Blue) * mix));
                }
                else light.Gain = 0;
                light.Led.Color = new RGB.NET.Core.Color(255, (int)color.Red, (int)color.Green, (int)color.Blue);
            }
            submitted = true;
        }

        if (submitted) surface.Update();
    }

    private void MainWindow_Closed(object? sender, Microsoft.UI.Xaml.WindowEventArgs args) => Dispose();

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _isAvailable = false;
        _outputFrames.Writer.TryComplete();
        var window = _shutdownWindow;
        _shutdownWindow = null;
        if (window is not null)
        {
            if (window.DispatcherQueue.HasThreadAccess)
                window.Closed -= MainWindow_Closed;
            else
                window.DispatcherQueue.TryEnqueue(() => window.Closed -= MainWindow_Closed);
        }
    }

    private int FindWaveformIndex(int offsetInMilliseconds)
    {
        var low = 0;
        var high = _waveforms.Count - 1;
        while (low < high)
        {
            var middle = low + ((high - low + 1) / 2);
            if (_waveforms[middle].OffsetInMilliseconds <= offsetInMilliseconds)
                low = middle;
            else
                high = middle - 1;
        }

        return low;
    }

    private static bool TryParseColor(string? value, out RgbColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var hex = value.Trim().TrimStart('#');
        if (hex.Length == 8)
            hex = hex[2..];
        if (hex.Length != 6 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            return false;

        color = new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return true;
    }

    private sealed class CloudDevice(bool direct, MusicCloudLightLayout layout)
    {
        internal readonly List<CloudLed> Lights = [];
        internal readonly bool Direct = direct;
        internal readonly MusicCloudLightLayout Layout = layout;
        internal MusicCloudLightCadence Cadence;
    }

    private struct CloudLed(Led led, Vector2 position, bool spatial, RgbColor original)
    {
        internal readonly Led Led = led;
        internal readonly Vector2 Position = position;
        internal readonly bool Spatial = spatial;
        internal readonly RgbColor Original = original;
        internal float Gain;
    }
    private readonly record struct RgbColor(byte Red, byte Green, byte Blue);
}
