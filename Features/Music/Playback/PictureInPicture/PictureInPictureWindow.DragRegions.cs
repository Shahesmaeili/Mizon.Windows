using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Shell;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using System.Runtime.InteropServices;
using Windows.Graphics;

namespace Mizon.Windows.Features.Music.Playback.PictureInPicture;

public sealed partial class PictureInPictureWindow
{
    private InputNonClientPointerSource? _dragPointerSource;
    private FrameworkElement[] _dragExceptions = [];
    private RectInt32[] _registeredDragExceptions = [];
    private XamlRoot? _dragXamlRoot;
    private bool _dragUpdateQueued;
    private bool _dragRegionsAttached;

    private void AttachDragRegions()
    {
        if (_dragRegionsAttached || _closed) return;
        _dragRegionsAttached = true;

        try
        {
            _dragPointerSource = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            _dragPointerSource.RegionsChanged += DragPointer_RegionsChanged;
            _dragPointerSource.EnteredMoveSize += DragPointer_EnteredMoveSize;
            _dragPointerSource.ExitedMoveSize += DragPointer_ExitedMoveSize;
            // Keep the entire singer viewport in client input so touch and pen
            // can scroll between people even when starting between two chips.
            _dragExceptions = [ReturnButton, VolumeButton, SingerScroll, PreviousButton, PlayButton, NextButton, SeekZone];
            foreach (var control in _dragExceptions) control.SizeChanged += DragControl_SizeChanged;
            _dragXamlRoot = Root.XamlRoot;
            if (_dragXamlRoot is not null) _dragXamlRoot.Changed += DragXamlRoot_Changed;
            QueueDragRegionsUpdate();
        }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
            AppLog.Information($"Floating player caption input is unavailable ({error.GetType().Name}).");
            DetachDragRegions();
        }
    }

    private RectInt32? GetNativeCloseBounds()
    {
        if (_dragPointerSource is not { } pointer) return null;
        try
        {
            foreach (var bounds in pointer.GetRegionRects(NonClientRegionKind.Close))
                if (bounds.Width > 0 && bounds.Height > 0) return bounds;
        }
        catch (Exception error) when (error is COMException or InvalidOperationException) { }
        return null;
    }

    private void DragPointer_RegionsChanged(InputNonClientPointerSource sender, NonClientRegionsChangedEventArgs args)
    {
        foreach (var kind in args.ChangedRegions)
        {
            if (kind != NonClientRegionKind.Close) continue;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!_closed) UpdateCaptionInset();
            });
            return;
        }
    }

    private void Return_PointerEntered(object sender, PointerRoutedEventArgs args)
    {
        if (!_closed && args.Pointer.PointerDeviceType == PointerDeviceType.Mouse)
            WindowNativeInterop.ClearCaptionHover(this);
    }

    private void DragControl_SizeChanged(object sender, SizeChangedEventArgs args) => QueueDragRegionsUpdate();
    private void DragXamlRoot_Changed(XamlRoot sender, XamlRootChangedEventArgs args) => UpdateCaptionInset();

    private void QueueDragRegionsUpdate()
    {
        if (_dragPointerSource is null || _closed || _dragUpdateQueued) return;
        _dragUpdateQueued = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, UpdateDragRegions);
    }

    private void UpdateDragRegions()
    {
        _dragUpdateQueued = false;
        if (_closed || _dragPointerSource is not { } pointer || !Root.IsLoaded ||
            TitleBarRegions.GetPixelBounds(Root) is not { } clientBounds) return;

        try
        {
            var regions = new List<RectInt32>(_dragExceptions.Length);
            var scale = Root.XamlRoot?.RasterizationScale ?? 1;
            var captionLeft = (int)Math.Ceiling(LeftCaptionInset.Width.Value * scale);
            var captionRight = (int)Math.Ceiling(RightCaptionInset.Width.Value * scale);
            var customCaptionBounds = new RectInt32(clientBounds.X + captionLeft, clientBounds.Y,
                Math.Max(0, clientBounds.Width - captionLeft - captionRight), clientBounds.Height);
            foreach (var control in _dragExceptions)
            {
                if (control.Visibility == Visibility.Visible &&
                    TitleBarRegions.GetPixelBounds(control) is { } bounds &&
                    TitleBarRegions.Intersect(bounds,
                        ReferenceEquals(control, ReturnButton) ? customCaptionBounds : clientBounds) is { } clipped)
                    regions.Add(clipped);
            }

            // WinUI continues to own the caption and its system buttons. Only
            // the interactive holes in the full-surface title bar are registered.
            if (!_registeredDragExceptions.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(regions)))
            {
                var rectangles = regions.ToArray();
                if (_registeredDragExceptions.Length == 0) SetTitleBar(FullWindowDragRegion);
                pointer.SetRegionRects(NonClientRegionKind.Passthrough, rectangles);
                _registeredDragExceptions = rectangles;
            }
        }
        catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException)
        {
            AppLog.Information($"Floating player caption input could not refresh ({error.GetType().Name}).");
            SetTitleBar(DragRegion);
            DetachDragRegions();
        }
    }

    private void DetachDragRegions()
    {
        DetachCornerSnap();
        foreach (var control in _dragExceptions) control.SizeChanged -= DragControl_SizeChanged;
        _dragExceptions = [];
        if (_dragXamlRoot is not null) _dragXamlRoot.Changed -= DragXamlRoot_Changed;
        _dragXamlRoot = null;
        try
        {
            if (_dragPointerSource is { } pointer)
            {
                pointer.RegionsChanged -= DragPointer_RegionsChanged;
                pointer.EnteredMoveSize -= DragPointer_EnteredMoveSize;
                pointer.ExitedMoveSize -= DragPointer_ExitedMoveSize;
                pointer.ClearRegionRects(NonClientRegionKind.Passthrough);
            }
        }
        catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException) { }
        _registeredDragExceptions = [];
        _dragPointerSource = null;
    }
}
