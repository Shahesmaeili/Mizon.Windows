using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls.Primitives;
using Mizon.Windows.Common;
using Mizon.Windows.Controls;
using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Windows.Foundation;

namespace Mizon.Windows.UserControls;

public sealed partial class MusicSuggestionWidget
{
    private const float MaximumSignalReach = 364;
    private Popup? _overflowPopup;
    private CanvasControl? _overflowSurface;
    private MusicSuggestionSignal? _overflowRenderer;
    private Rect _overflowBounds;
    private double _overflowTime;
    private bool _overflowUnavailable;
    private CanvasGeometry? _overflowClip;
    private Rect _clipBounds;
    private Size _clipRoot;

    private static Vector2 BoundedSignalPoint(Vector2 point) =>
        Vector2.Clamp(point, new(-MaximumSignalReach), new(MaximumSignalReach));

    private double StretchSide(bool bursting)
    {
        var minimum = MusicSuggestionPull.Side * (bursting ? 4.4 : 3.2);
        if (!bursting || _pointerSpot is not { } raw) return minimum;
        var point = Vector2.Abs(BoundedSignalPoint(raw));
        return Math.Max(minimum, Math.Ceiling((Math.Max(point.X, point.Y) + 52) / 32) * 64);
    }

    private Vector2 CloudCenterInRoot() => AsVector(OpenButton.TransformToVisual(null)
        .TransformPoint(new(MusicSuggestionPull.Side / 2, MusicSuggestionPull.Side / 2)));

    private Rect CardBoundsInRoot() => ResultCard.TransformToVisual(null)
        .TransformBounds(new(0, 0, ResultCard.ActualWidth, ResultCard.ActualHeight));

    private bool MayDrawArrivalOutside => _arrivalSurface is not null && _arrivalOffset != Vector2.Zero;

    private void UpdateOverflow(double now, bool bursting)
    {
        if (_overflowUnavailable || _reduced || !CanInteract || !_inViewport || _root is not { } root
            || (_stretchSurface is null && !MayDrawArrivalOutside))
        {
            CloseOverflow();
            return;
        }

        _overflowTime = now;
        var center = CloudCenterInRoot();
        var effects = Rect.Empty;
        if (_stretchSurface is not null)
        {
            var half = StretchSide(bursting) / 2;
            effects = new(center.X - half, center.Y - half, half * 2, half * 2);
        }
        if (MayDrawArrivalOutside && ResultCard.ActualWidth > 0 && ResultCard.ActualHeight > 0)
        {
            var card = CardBoundsInRoot();
            var end = center + _arrivalOffset;
            var left = Math.Min(card.Left, Math.Min(center.X, end.X));
            var top = Math.Min(card.Top, Math.Min(center.Y, end.Y));
            var right = Math.Max(card.Right, Math.Max(center.X, end.X));
            var bottom = Math.Max(card.Bottom, Math.Max(center.Y, end.Y));
            const double padding = 66;
            effects.Union(new Rect(left - padding, top - padding, right - left + padding * 2, bottom - top + padding * 2));
        }

        var exterior = OutsideRoot(effects, root.Size);
        if (exterior.IsEmpty)
        {
            CloseOverflow();
            return;
        }

        if (_overflowPopup is not { } popup)
        {
            var surface = new CanvasControl { IsHitTestVisible = false, AllowFocusOnInteraction = false };
            AutomationProperties.SetAccessibilityView(surface, AccessibilityView.Raw);
            surface.CreateResources += Overflow_CreateResources;
            surface.Draw += Overflow_Draw;
            popup = new Popup
            {
                XamlRoot = root,
                ShouldConstrainToRootBounds = false,
                IsHitTestVisible = false,
                AllowFocusOnInteraction = false,
                IsLightDismissEnabled = false,
                Child = surface
            };
            _overflowSurface = surface;
            _overflowPopup = popup;
            popup.Closed += Overflow_Closed;
        }

        var canvas = _overflowSurface!;
        if (!_overflowBounds.Equals(exterior))
        {
            _overflowBounds = exterior;
            popup.HorizontalOffset = exterior.X;
            popup.VerticalOffset = exterior.Y;
            canvas.Width = exterior.Width;
            canvas.Height = exterior.Height;
        }

        if (!popup.IsOpen)
        {
            try { popup.IsOpen = true; }
            catch (Exception exception) when (exception is COMException or InvalidOperationException or ArgumentException)
            {
                _overflowUnavailable = true;
                CloseOverflow();
                return;
            }
        }

        canvas.Invalidate();
    }

    private static Rect OutsideRoot(Rect content, Size root)
    {
        if (content.IsEmpty) return Rect.Empty;

        // Put only the exterior in the native window. Tile size keeps the backing
        // surface stable between adjacent pointer samples and across fractional DPI.
        var outside = Rect.Empty;
        if (content.Left < 0)
            outside.Union(new Rect(content.Left, content.Top, Math.Min(content.Right, 0) - content.Left, content.Height));
        if (content.Right > root.Width)
        {
            var left = Math.Max(root.Width, content.Left);
            outside.Union(new Rect(left, content.Top, content.Right - left, content.Height));
        }
        if (content.Top < 0)
            outside.Union(new Rect(content.Left, content.Top, content.Width, Math.Min(content.Bottom, 0) - content.Top));
        if (content.Bottom > root.Height)
        {
            var top = Math.Max(root.Height, content.Top);
            outside.Union(new Rect(content.Left, top, content.Width, content.Bottom - top));
        }

        if (outside.IsEmpty) return outside;
        const double tile = 32;
        var x = Math.Floor(outside.Left / tile) * tile;
        var y = Math.Floor(outside.Top / tile) * tile;
        return new Rect(x, y, Math.Ceiling(outside.Right / tile) * tile - x,
            Math.Ceiling(outside.Bottom / tile) * tile - y);
    }

    private void Overflow_CreateResources(CanvasControl canvas, CanvasCreateResourcesEventArgs args)
    {
        _overflowClip?.Dispose();
        _overflowClip = null;
        _overflowRenderer?.Dispose();
        _overflowRenderer = new(canvas);
    }

    private void Overflow_Draw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (_overflowRenderer is not { } renderer || _root is not { } root) return;
        var drawing = args.DrawingSession;
        var world = _overflowBounds;
        var rootSize = root.Size;
        if (_overflowClip is null || !_clipBounds.Equals(world) || !_clipRoot.Equals(rootSize))
        {
            _overflowClip?.Dispose();
            using var outer = CanvasGeometry.CreateRectangle(drawing, 0, 0, (float)world.Width, (float)world.Height);
            using var inner = CanvasGeometry.CreateRectangle(drawing, (float)-world.X, (float)-world.Y,
                (float)rootSize.Width, (float)rootSize.Height);
            _overflowClip = outer.CombineWith(inner, Matrix3x2.Identity, CanvasGeometryCombine.Exclude);
            _clipBounds = world;
            _clipRoot = rootSize;
        }
        using var visible = drawing.CreateLayer(1, _overflowClip);
        var original = drawing.Transform;
        drawing.Transform = Matrix3x2.CreateTranslation(-(float)world.X, -(float)world.Y);
        try
        {
            var center = CloudCenterInRoot();
            if (_stretchSurface is not null && _activity is { } activity)
            {
                using var opacity = drawing.CreateLayer((float)_illumination);
                renderer.Draw(drawing, center, _dots, activity, _frameTime, IsDark, false,
                    _burstStart < 0 ? -1 : _frameTime - _burstStart);
            }

            if (MayDrawArrivalOutside && ResultCard.ActualWidth > 0 && ResultCard.ActualHeight > 0)
                renderer.DrawArrival(drawing, center, center + _arrivalOffset, CardBoundsInRoot(), _overflowTime - _arrivalStart, IsDark);
        }
        finally { drawing.Transform = original; }
    }

    private void Overflow_Closed(object? sender, object args)
    {
        if (ReferenceEquals(sender, _overflowPopup)) CloseOverflow();
    }

    private void CloseOverflow()
    {
        if (_overflowPopup is not { } popup) return;
        _overflowPopup = null;
        popup.Closed -= Overflow_Closed;
        popup.IsOpen = false;
        popup.Child = null;
        if (_overflowSurface is { } canvas)
        {
            _overflowSurface = null;
            canvas.CreateResources -= Overflow_CreateResources;
            canvas.Draw -= Overflow_Draw;
            canvas.RemoveFromVisualTree();
        }

        _overflowClip?.Dispose();
        _overflowClip = null;
        _overflowRenderer?.Dispose();
        _overflowRenderer = null;
        _overflowBounds = Rect.Empty;
    }
}
