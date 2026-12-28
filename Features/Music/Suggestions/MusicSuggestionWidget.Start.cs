using Microsoft.Graphics.Canvas;
using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Foundation;

namespace Mizon.Windows.Features.Music.Suggestions;

public sealed partial class MusicSuggestionWidget
{
    private bool _preview;
    private long _startGesture;
    private Point _startRelease;
    private CanvasRenderTarget? _startTarget;
    private MusicSuggestionSignal? _startSignal;
    private int _startPixels, _startDips;
    private byte[] _frameBytes = [];
    private global::Windows.Storage.Streams.IBuffer? _frameBuffer;

    // The UWP surface requests one frame at a time. Keep Win2D and the simulation
    // here so the exact same motion state can carry into the desktop result.
    internal bool RenderStartFrame(StartSuggestionAnchor slot, StartSuggestionChannel channel)
    {
        _preview = _inViewport = true;
        _activity ??= new();
        _reduced = !_settings.AnimationsEnabled;
        var tip = new Point(slot.TipX, slot.TipY);
        if (slot.Phase is 1 or 2 && slot.Gesture != _startGesture)
        {
            if (_tracking) StopPull();
            _startGesture = slot.Gesture;
            var origin = PointerPosition(new(slot.OriginX, slot.OriginY));
            var selected = MusicCloudProjection.FindNode(origin, _reduced ? 0 : Time, _reduced ? null : _activity.Motion);
            if (selected >= 0)
            {
                BeginPull(origin, selected);
                if (slot.Phase == 1)
                {
                    _inputFeedback = true;
                    _haptics.Begin();
                    _holdFeedback.Start();
                }
                BeginCloudLighting(Time);
            }
        }
        if (_tracking)
        {
            if (slot.Phase == 3 || _startGesture != slot.Gesture) StopPull();
            else if (slot.Phase == 0)
            {
                if (_burstStart >= 0)
                {
                    _startRelease = tip;
                    return true;
                }
                CompletePull(tip);
            }
            else
            {
                if (_pointerSpot != PointerPosition(tip)) UpdatePull(tip);
                SamplePull(Time);
            }
        }

        var now = Time;
        if (!_frameCadence.TrySchedule(MonotonicTime)) return false;
        var spring = _spring.At(now);
        Project(now, spring.Offset);
        var burst = !_reduced && _burstStart >= 0 && now - _burstStart < MusicSuggestionPull.ExpandedSeconds;
        var tension = _activity.Motion.Tension;
        var moving = !_reduced && (_tracking || burst || _activity.Motion.IsReturning(now) || spring.Offset.LengthSquared() > .0625f);
        var opacity = UpdateIllumination(now, _tracking || burst || tension > .01);
        if (_rgbGesture) UpdateCloudLighting(now, (float)opacity, (float)tension, spring.Offset);
        if (_tracking) UpdateSuggestionSound(now, spring);
        var dips = moving ? Math.Max(_startDips, (int)Math.Ceiling(StretchSide(burst))) : (int)MusicSuggestionPull.Side;
        var pixels = Math.Min(StartSuggestionChannel.MaxSide, (int)Math.Round(dips * slot.Side / MusicSuggestionPull.Side));
        if (_startTarget is null || pixels != _startPixels || dips != _startDips)
        {
            _startTarget?.Dispose();
            var device = CanvasDevice.GetSharedDevice();
            _startSignal ??= new(device);
            _startTarget = new(device, dips, dips, 96f * pixels / dips);
            _startPixels = pixels;
            _startDips = dips;
            _frameBytes = new byte[pixels * pixels * 4];
            _frameBuffer = _frameBytes.AsBuffer();
        }
        using (var draw = _startTarget.CreateDrawingSession())
        {
            draw.Clear(Microsoft.UI.Colors.Transparent);
            _startSignal!.Draw(draw, new(dips / 2f), _dots, _activity, _reduced ? 0 : now,
                Desktop?.Dark ?? IsDark, _reduced, _burstStart < 0 ? -1 : now - _burstStart);
        }
        _startTarget.GetPixelBytes(_frameBuffer);
        channel.Present(_frameBytes, pixels, dips, opacity);
        return false;
    }

    internal void EndStartFrames()
    {
        _preview = false;
        _startTarget?.Dispose();
        _startSignal?.Dispose();
        _startTarget = null;
        _startSignal = null;
        _frameBuffer = null;
        _frameBytes = [];
    }
}
