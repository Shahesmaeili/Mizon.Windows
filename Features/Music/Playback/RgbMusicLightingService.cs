using System.IO;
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
    private static readonly RgbColor DefaultColor = new(0, 180, 255);
    private RgbColor? _primaryColor;
    private Guid _trackId;
    private const int TransitionMilliseconds = 520;
    private static readonly RgbColor PausedColor = new(230, 255, 13);
    private readonly Lock _outputGate = new();
    private readonly Channel<byte> _outputFrames = Channel.CreateBounded<byte>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropOldest,
        AllowSynchronousContinuations = false
    });
    private RgbColor? _playbackColor;
    private double _playbackBrightness = 1;
    private int _transitionVersion;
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

    internal int? GetBrightnessPercent(Guid trackId) =>
        trackId == _trackId && IsAvailable && _primaryColor is not null
            ? _isPaused ? 100 : (int)Math.Round(_smoothedBrightness * 100)
            : null;

    internal bool IsPauseColor(Guid trackId) => trackId == _trackId && IsAvailable && _isPaused;

    public void PreviewTrack(Guid trackId, string? primaryColor)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        var color = TryParseColor(primaryColor, out var accent) ? accent : DefaultColor;
        if (_trackId == trackId)
        {
            if (_primaryColor == color) return;
            _primaryColor = color;
            if (!_isPaused) ApplyFrame(color, _smoothedBrightness, transition: true);
            return;
        }
        _trackId = trackId;
        _primaryColor = color;
        _waveforms.Clear();
        _isPaused = false;
        _smoothedBrightness = 1;
        _lastFrameTick = 0;
        ApplyFrame(color, 1, transition: true);
        EnsureInitialized();
    }

    public void ConfigureWaveform(IReadOnlyCollection<WaveformResponse> waveforms)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        _waveforms.Clear();
        _waveforms.AddRange(waveforms);
        _maximumRms = Math.Max(0.0001f, _waveforms.Count == 0 ? 1f : _waveforms.Max(x => Math.Abs(x.RMS)));
        _maximumTransient = Math.Max(0.0001f, _waveforms.Count == 0 ? 1f : _waveforms.Max(x => Math.Abs(x.Transient)));
    }

    public void Update(Guid trackId, TimeSpan position, bool isPlaying)
    {
        if (trackId != _trackId || !IsAvailable || !isPlaying || _isPaused || _primaryColor is not { } color)
            return;

        var tick = Environment.TickCount64;
        var elapsed = _lastFrameTick == 0 ? TargetFrameIntervalMilliseconds : tick - _lastFrameTick;
        if (elapsed < TargetFrameIntervalMilliseconds) return;
        _lastFrameTick = tick;

        var target = GetTargetBrightness(position);
        var response = target > _smoothedBrightness ? 75d : 150d;
        _smoothedBrightness += (target - _smoothedBrightness) * (1 - Math.Exp(-Math.Min(elapsed, 200) / response));
        ApplyFrame(color, _smoothedBrightness);
    }

    public void SetIdle()
    {
        _isPaused = false;
        _smoothedBrightness = 1d;
        if (_primaryColor is { } color)
            ApplyFrame(color, 1d, transition: true);
    }

    public void Resume()
    {
        var wasPaused = _isPaused;
        _isPaused = false;
        _lastFrameTick = 0;
        if (wasPaused && _primaryColor is { } color)
            ApplyFrame(color, _smoothedBrightness, transition: true);
    }

    public void SetPaused()
    {
        if (_isPaused || _primaryColor is null) return;
        _isPaused = true;
        ApplyFrame(PausedColor, 1d, transition: true);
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
            return 1d;

        var offset = Math.Max(0d, position.TotalMilliseconds);
        var index = FindWaveformIndex((int)Math.Min(int.MaxValue, offset));
        var frame = _waveforms[index];
        var brightness = GetFrameBrightness(frame);
        if (index + 1 == _waveforms.Count) return brightness;

        var next = _waveforms[index + 1];
        var span = next.OffsetInMilliseconds - frame.OffsetInMilliseconds;
        if (span <= 0) return brightness;
        var progress = Math.Clamp((offset - frame.OffsetInMilliseconds) / span, 0d, 1d);
        return brightness + (GetFrameBrightness(next) - brightness) * progress;
    }

    private double GetFrameBrightness(WaveformResponse frame)
    {
        var rms = Math.Clamp(Math.Abs(frame.RMS) / _maximumRms, 0f, 1f);
        var transient = Math.Clamp(Math.Abs(frame.Transient) / _maximumTransient, 0f, 1f);
        return Math.Clamp(MinimumPlaybackBrightness + (rms * 0.35d) + (transient * 0.37d), MinimumPlaybackBrightness, 1d);
    }

    private void ApplyFrame(RgbColor color, double brightness, bool transition = false)
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        // Preserve the PrimaryAccentColor hue, but normalize its value so a naturally dark
        // cover color can still drive physical LEDs at the requested 40-100% brightness.
        var maximumChannel = Math.Max(1, Math.Max((int)color.Red, Math.Max((int)color.Green, (int)color.Blue)));
        var colorScale = 255d / maximumChannel;
        var red = (byte)Math.Round(Math.Min(255d, color.Red * colorScale));
        var green = (byte)Math.Round(Math.Min(255d, color.Green * colorScale));
        var blue = (byte)Math.Round(Math.Min(255d, color.Blue * colorScale));
        lock (_outputGate)
        {
            var next = new RgbColor(red, green, blue);
            if (_playbackColor == next && Math.Abs(_playbackBrightness - brightness) < 0.002 && !transition) return;
            _playbackColor = next;
            _playbackBrightness = brightness;
            if (transition) _transitionVersion++;
            _outputFrames.Writer.TryWrite(0);
        }
    }

    private async Task ProcessOutputFramesAsync()
    {
        RGBSurface? surface = null;
        OpenRGBDeviceProvider? provider = null;
        CloudDevice[]? lights = null;
        OpenRgbBrightnessConnection? hardware = null;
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
            if (Array.Exists(lights, device => device.Brightness is not null))
            {
                try { hardware = new(); }
                catch (Exception exception) when (exception is IOException or System.Net.Sockets.SocketException or OperationCanceledException)
                {
                    AppLog.Error("OpenRGB hardware brightness is unavailable.", exception);
                }
            }
            _isAvailable = true;

            RgbColor? current = null;
            RgbColor? transitionSource = null;
            double brightness = 1;
            double transitionBrightness = 1;
            var version = 0;
            long transitionStart = 0;
            while (await _outputFrames.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                double mix;
                do
                {
                    if (Volatile.Read(ref _disposed) != 0) return;
                    _outputFrames.Reader.TryRead(out _);
                    RgbColor? target;
                    MusicCloudLightFrame? cloud;
                    double targetBrightness;
                    var now = Environment.TickCount64;
                    lock (_outputGate)
                    {
                        target = _playbackColor;
                        targetBrightness = _playbackBrightness;
                        cloud = _cloudFrame;
                        if (version != _transitionVersion)
                        {
                            version = _transitionVersion;
                            transitionStart = now;
                            transitionSource = current;
                            transitionBrightness = brightness;
                        }
                    }

                    var progress = transitionStart == 0 ? 1d : Math.Clamp((now - transitionStart) / (double)TransitionMilliseconds, 0d, 1d);
                    mix = progress * progress * (3 - 2 * progress);
                    current = transitionSource is { } source && target is { } end ? Blend(source, end, mix) : target;
                    var initialMix = transitionSource is null ? mix : 1d;
                    brightness = transitionBrightness + (targetBrightness - transitionBrightness) * mix;
                    var settling = progress >= 1 && transitionStart != 0;
                    if (hardware is not null && current is not null)
                    {
                        try
                        {
                            foreach (var device in lights)
                            {
                                if (device.Brightness is not { } level) continue;
                                double targetLevel = transitionSource is null
                                    ? level.OriginalFraction + (targetBrightness - level.OriginalFraction) * mix
                                    : brightness;
                                if (level.Apply(hardware, targetLevel, now, settling))
                                    device.InvalidateColors();
                            }
                        }
                        catch (Exception exception) when (exception is IOException or System.Net.Sockets.SocketException)
                        {
                            AppLog.Error("OpenRGB hardware brightness connection was lost.", exception);
                            hardware.Dispose();
                            hardware = null;
                        }
                    }
                    ShowLights(surface, lights, current, cloud, cloudWasShown, initialMix, settling,
                        brightness, hardware is not null);
                    cloudWasShown = cloud.HasValue;
                    if (progress >= 1) transitionStart = 0;
                    if (mix < 1)
                        await Task.Delay(TargetFrameIntervalMilliseconds).ConfigureAwait(false);
                }
                while (mix < 1);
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
                if (hardware is not null && lights is not null)
                {
                    foreach (var device in lights)
                    {
                        try { device.Brightness?.Restore(hardware); }
                        catch (Exception exception) when (exception is IOException or System.Net.Sockets.SocketException)
                        {
                            AppLog.Error("OpenRGB brightness could not be restored.", exception);
                        }
                    }
                }
                if (surface is not null && lights is not null && cloudWasShown)
                    ShowLights(surface, lights, playback, null, restoreCloud: true);
                surface?.Dispose();
            }
            catch (Exception exception) { AppLog.Error("OpenRGB surface cleanup failed.", exception); }
            finally
            {
                hardware?.Dispose();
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
                var mode = (uint)source.ActiveModeIndex < (uint)source.Modes.Length ? source.ActiveMode : null;
                var brightness = mode is { SupportsBrightness: true } && mode.BrightnessMax > mode.BrightnessMin
                    ? new OpenRgbBrightnessLevel(source.Index, mode)
                    : null;
                controller = new(layout, brightness);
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
        MusicCloudLightFrame? cloud, bool restoreCloud, double initialMix = 1, bool settling = false,
        double brightness = 1, bool hardwareAvailable = false)
    {
        var now = Environment.TickCount64;
        var submitted = false;
        foreach (var device in devices)
        {
            if (cloud is null && playback is null && !restoreCloud) continue;
            if (cloud is null && !restoreCloud && !settling &&
                !device.PlaybackCadence.TrySubmit(now, device.Layout, out _)) continue;
            var seconds = 0f;
            if (cloud is not null && !device.Cadence.TrySubmit(now, device.Layout, out seconds)) continue;

            var sample = cloud?.Resolve(device.Layout);
            if (sample is null) device.Cadence = default;
            foreach (ref var light in CollectionsMarshal.AsSpan(device.Lights))
            {
                var color = playback is { } active
                    ? Blend(light.Original, hardwareAvailable && device.Brightness is { UsesColorDimming: false }
                        ? active : Blend(default, active, brightness), initialMix)
                    : light.Original;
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
                if (light.LastColor == color) continue;
                light.LastColor = color;
                light.Led.Color = new RGB.NET.Core.Color(255, (int)color.Red, (int)color.Green, (int)color.Blue);
                submitted = true;
            }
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

    private static RgbColor Blend(RgbColor from, RgbColor to, double progress) =>
        new(BlendChannel(from.Red, to.Red, progress), BlendChannel(from.Green, to.Green, progress),
            BlendChannel(from.Blue, to.Blue, progress));

    private static byte BlendChannel(byte from, byte to, double progress) =>
        (byte)Math.Round(from + (to - from) * progress);

    private sealed class CloudDevice(MusicCloudLightLayout layout, OpenRgbBrightnessLevel? brightness)
    {
        internal readonly List<CloudLed> Lights = [];
        internal MusicCloudLightCadence PlaybackCadence;
        internal readonly MusicCloudLightLayout Layout = layout;
        internal readonly OpenRgbBrightnessLevel? Brightness = brightness;

        internal void InvalidateColors()
        {
            foreach (ref var light in CollectionsMarshal.AsSpan(Lights))
                light.LastColor = null;
        }
        internal MusicCloudLightCadence Cadence;
    }

    private struct CloudLed(Led led, Vector2 position, bool spatial, RgbColor original)
    {
        internal readonly Led Led = led;
        internal readonly Vector2 Position = position;
        internal readonly bool Spatial = spatial;
        internal readonly RgbColor Original = original;
        internal float Gain;
        internal RgbColor? LastColor;
    }
    private readonly record struct RgbColor(byte Red, byte Green, byte Blue);
}
