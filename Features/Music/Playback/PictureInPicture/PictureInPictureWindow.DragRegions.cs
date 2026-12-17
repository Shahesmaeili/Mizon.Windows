using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Shell;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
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
            foreach (var control in _dragExceptions)
            {
                if (control.Visibility == Visibility.Visible &&
                    TitleBarRegions.GetPixelBounds(control) is { } bounds &&
                    TitleBarRegions.Intersect(bounds, clientBounds) is { } clipped)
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
        foreach (var control in _dragExceptions) control.SizeChanged -= DragControl_SizeChanged;
        _dragExceptions = [];
        if (_dragXamlRoot is not null) _dragXamlRoot.Changed -= DragXamlRoot_Changed;
        _dragXamlRoot = null;
        try { _dragPointerSource?.ClearRegionRects(NonClientRegionKind.Passthrough); }
        catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException) { }
        _registeredDragExceptions = [];
        _dragPointerSource = null;
    }
}
