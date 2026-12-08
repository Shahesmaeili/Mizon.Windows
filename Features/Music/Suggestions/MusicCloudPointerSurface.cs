using Mizon.Windows.Features.Authentication;
using Mizon.Windows.Shared.Input;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;

namespace Mizon.Windows.Features.Music.Suggestions;

public sealed partial class MusicCloudPointerSurface : Grid
{
    private InputCursor? _open;
    private InputCursor? _closed;
    private double _cursorScale;
    private bool _inside, _grabbing;

    public MusicCloudPointerSurface()
    {
        PointerEntered += OnPointerEntered;
        PointerExited += OnPointerExited;
        PointerMoved += OnPointerEntered;
        Unloaded += OnUnloaded;
    }

    private void OnPointerEntered(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType != PointerDeviceType.Mouse) return;
        _inside = Contains(args.GetCurrentPoint(this).Position);
        UpdateCursor();
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType != PointerDeviceType.Mouse) return;
        _inside = false;
        UpdateCursor();
    }

    internal void SetGrabbing(bool grabbing, Point? position = null)
    {
        _grabbing = grabbing;
        if (position.HasValue) _inside = Contains(position.Value);
        UpdateCursor();
    }

    private bool Contains(Point point) => point.X >= 0 && point.Y >= 0 && point.X < ActualWidth && point.Y < ActualHeight;

    internal void ClearState()
    {
        _inside = _grabbing = false;
        ProtectedCursor = null;
    }

    private void UpdateCursor()
    {
        if (!_inside && !_grabbing)
        {
            ProtectedCursor = null;
            return;
        }

        var scale = XamlRoot?.RasterizationScale ?? 1;
        if (_cursorScale != scale)
        {
            ReleaseCursors();
            _cursorScale = scale;
        }
        var cursor = _grabbing
            ? _closed ??= GrabCursorFactory.Create(grabbing: true, scale)
            : _open ??= GrabCursorFactory.Create(grabbing: false, scale);
        if (!ReferenceEquals(ProtectedCursor, cursor)) ProtectedCursor = cursor;
    }

    private void ReleaseCursors()
    {
        ProtectedCursor = null;
        _open?.Dispose();
        _closed?.Dispose();
        _open = _closed = null;
    }

    internal void Suspend()
    {
        ClearState();
        ReleaseCursors();
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        if (!IsLoaded) Suspend();
    }
}
