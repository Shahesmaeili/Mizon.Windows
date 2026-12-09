using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.Shell.Search;

internal sealed class RecognitionMicrophoneHalo(FrameworkElement anchor) : IDisposable
{
    private const float Extent = 96;
    private const int Points = 24;
    private static readonly Vector2 Center = new(Extent);
    private static readonly Vector2[] Directions = CreateDirections();
    private readonly UISettings _uiSettings = new();
    private readonly AccessibilitySettings _accessibility = new();
    private RecognitionLevelMeter? _meter;
    private Popup? _popup;
    private CanvasControl? _surface;
    private Point _origin;
    private long _lastFrame;
    private long _nextPreferenceRead;
    private float _level;
    private float _visibility;
    private float _time;
    private bool _rendering;
    private bool _unavailable;
    private bool _reducedMotion;
    private bool _highContrast;
    private RecognitionCaptureMode _mode;

    internal void Present(RecognitionLevelMeter? meter, RecognitionCaptureMode mode)
    {
        _meter = meter;
        _mode = mode;
        if (_unavailable || _rendering || meter is null)
            return;
        _lastFrame = Stopwatch.GetTimestamp();
        _rendering = true;
        CompositionTarget.Rendering += Render;
    }

    internal void SetMode(RecognitionCaptureMode mode) => _mode = mode;

    private void Render(object? sender, object args)
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = (float)Stopwatch.GetElapsedTime(_lastFrame, now).TotalSeconds;
        if (elapsed < 0.012f)
            return;
        _lastFrame = now;

        if (anchor.XamlRoot is not { IsHostVisible: true } root || !anchor.IsLoaded ||
            anchor.ActualWidth <= 0 || anchor.ActualHeight <= 0)
        {
            Dispose();
            return;
        }

        var recording = _meter is { IsRecording: true };
        if (now >= _nextPreferenceRead)
        {
            _highContrast = _accessibility.HighContrast;
            _reducedMotion = !_uiSettings.AnimationsEnabled || _highContrast;
            _nextPreferenceRead = now + Stopwatch.Frequency / 4;
        }
        var level = recording ? _meter!.Level : 0f;
        _level = _reducedMotion ? 0f : RecognitionLevelMeter.Smooth(_level, level, elapsed);
        _visibility = _reducedMotion ? (recording ? 1f : 0f)
            : RecognitionLevelMeter.Smooth(_visibility, recording ? 1f : 0f, elapsed);
        if (!recording && _visibility < 0.02f)
        {
            CloseSurface();
            if (_meter is null) StopRendering();
            return;
        }
        _time += Math.Min(elapsed, 0.05f);

        try
        {
            var origin = anchor.TransformToVisual(null).TransformPoint(new Point(anchor.ActualWidth / 2, anchor.ActualHeight / 2));
            if (_popup is null)
                OpenSurface(root, origin);
            else if (_origin != origin)
                Place(origin);
            _surface?.Invalidate();
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or ArgumentException)
        {
            _unavailable = true;
            Dispose();
        }
    }

    private void OpenSurface(XamlRoot root, Point origin)
    {
        var surface = new CanvasControl
        {
            Width = Extent * 2, Height = Extent * 2, IsHitTestVisible = false, AllowFocusOnInteraction = false,
        };
        AutomationProperties.SetAccessibilityView(surface, AccessibilityView.Raw);
        surface.Draw += Draw;
        _surface = surface;
        _popup = new Popup
        {
            XamlRoot = root, Child = surface, IsHitTestVisible = false, AllowFocusOnInteraction = false,
            IsLightDismissEnabled = false, ShouldConstrainToRootBounds = false,
        };
        Place(origin);
        _popup.IsOpen = true;
    }

    private void Place(Point origin)
    {
        _origin = origin;
        _popup!.HorizontalOffset = origin.X - Extent;
        _popup.VerticalOffset = origin.Y - Extent;
    }

    private void Draw(CanvasControl surface, CanvasDrawEventArgs args)
    {
        var ds = args.DrawingSession;
        bool dark = anchor.ActualTheme != ElementTheme.Light;
        var cyan = dark ? Color.FromArgb(255, 81, 219, 255) : Color.FromArgb(255, 0, 111, 172);
        var violet = dark ? Color.FromArgb(255, 152, 144, 255) : Color.FromArgb(255, 93, 73, 176);
        var radius = 23f + 36f * _level;
        if (_reducedMotion)
        {
            var color = _highContrast ? _uiSettings.GetColorValue(UIColorType.Foreground) : cyan;
            ds.DrawCircle(Center, radius, color, 1.5f);
        }
        else
        {
            using var back = Blob(ds, radius + 3f, _time * 1.6f, .8f + 3.8f * _level);
            using var front = Blob(ds, radius, -_time * 2.2f, 1.3f + 3.1f * _level);
            ds.DrawGeometry(back, Fade(violet, 0.13f), 12f);
            ds.DrawGeometry(back, Fade(violet, 0.45f), 2f);
            ds.DrawGeometry(front, Fade(cyan, 0.22f), 9f);
            ds.DrawGeometry(front, Fade(cyan, 0.88f), 1.6f);
        }

        if (_mode is RecognitionCaptureMode.Holding)
        {
            var tip = Center + new Vector2(0, 76);
            var guide = Fade(cyan, 0.85f);
            ds.DrawLine(tip + new Vector2(-4, -2), tip + new Vector2(0, 2), guide, 1.4f);
            ds.DrawLine(tip + new Vector2(0, 2), tip + new Vector2(4, -2), guide, 1.4f);
        }
        else if (_mode is RecognitionCaptureMode.Locked)
        {
            var icon = Center + new Vector2(0, Math.Max(32, radius + 9));
            ds.FillCircle(icon, 7f, Fade(cyan, 0.89f));
            var ink = Fade(dark ? Color.FromArgb(255, 14, 30, 45) : Color.FromArgb(255, 252, 252, 255), 1);
            ds.DrawRoundedRectangle(icon.X - 2.5f, icon.Y - 0.3f, 5f, 3.6f, .6f, .6f, ink, 1f);
            ds.DrawRoundedRectangle(icon.X - 1.6f, icon.Y - 3.1f, 3.2f, 3.2f, 1.4f, 1.4f, ink, 1f);
        }
    }

    private Color Fade(Color color, float alpha)
    {
        color.A = (byte)(255 * alpha * _visibility);
        return color;
    }

    private static CanvasGeometry Blob(ICanvasResourceCreator resource, float radius, float phase, float wobble)
    {
        Span<Vector2> points = stackalloc Vector2[Points];
        for (var index = 0; index < Points; index++)
        {
            var angle = index * (MathF.Tau / Points);
            var offset = wobble * (0.66f * MathF.Sin(3 * angle + phase) + 0.34f * MathF.Sin(5 * angle - phase * 0.63f));
            points[index] = Center + Directions[index] * (radius + offset);
        }

        using var path = new CanvasPathBuilder(resource);
        path.BeginFigure(points[0]);
        for (var index = 0; index < Points; index++)
        {
            var previous = points[(index + Points - 1) % Points];
            var current = points[index];
            var next = points[(index + 1) % Points];
            var following = points[(index + 2) % Points];
            path.AddCubicBezier(current + (next - previous) / 6f, next - (following - current) / 6f, next);
        }
        path.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(path);
    }

    private static Vector2[] CreateDirections()
    {
        var directions = new Vector2[Points];
        for (var index = 0; index < Points; index++)
        {
            var (sin, cos) = MathF.SinCos(index * (MathF.Tau / Points));
            directions[index] = new(cos, sin);
        }
        return directions;
    }

    private void StopRendering()
    {
        if (!_rendering)
            return;
        CompositionTarget.Rendering -= Render;
        _rendering = false;
    }

    private void CloseSurface()
    {
        if (_popup is { } popup)
        {
            _popup = null;
            popup.IsOpen = false;
            popup.Child = null;
        }
        if (_surface is { } surface)
        {
            _surface = null;
            surface.Draw -= Draw;
            surface.RemoveFromVisualTree();
        }
    }

    public void Dispose()
    {
        _meter = null;
        StopRendering();
        CloseSurface();
        _visibility = 0;
        _level = 0;
    }
}
