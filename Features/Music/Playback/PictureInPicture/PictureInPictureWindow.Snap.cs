using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Shell;
using System.Diagnostics;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;
using System.Runtime.InteropServices;
using Windows.Graphics;

namespace Mizon.Windows.Features.Music.Playback.PictureInPicture;

public sealed partial class PictureInPictureWindow
{
    private DispatcherQueueTimer? _cornerSnapTimer;
    private PointInt32? _dragStart;
    private int _snapRevision;
    private CornerMotion? _cornerMotion;
    private FloatingPlayerSnapTarget? _snappedTarget;

    private readonly record struct CornerMotion(Point From, FloatingPlayerSnapTarget Target,
        PointInt32 LastPosition, SizeInt32 Size, uint Dpi, long Started);

    internal FloatingPlayerCorner? ReadSnappedCorner(Guid musicId) =>
        !_closed && _session is { IsVideo: false } session && Equals(session.MediaIdentity, musicId)
        && _snappedTarget is { } target && PointEquals(AppWindow.Position, target.Position) ? target.Corner : null;

    private void DragPointer_EnteredMoveSize(InputNonClientPointerSource sender, EnteredMoveSizeEventArgs args)
    {
        CancelCornerMotion();
        _snappedTarget = null;
        _dragStart = args.MoveSizeOperation == MoveSizeOperation.Move ? AppWindow.Position : null;
    }

    private void DragPointer_ExitedMoveSize(InputNonClientPointerSource sender, ExitedMoveSizeEventArgs args)
    {
        var start = _dragStart;
        _dragStart = null;
        if (_closed || args.MoveSizeOperation != MoveSizeOperation.Move || start is null) return;

        // Measure after Windows has completed both the move and crossing the DPI boundary.
        var revision = _snapRevision;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (_closed || revision != _snapRevision || AppWindow.Position.Equals(start.Value)) return;
            TrySnapWindow();
        });
    }

    private void TrySnapWindow()
    {
        try
        {
            if (AppWindow.Presenter.Kind != AppWindowPresenterKind.CompactOverlay ||
                DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest) is not { } display) return;

            var position = AppWindow.Position;
            var size = AppWindow.Size;
            var dpi = WindowNativeInterop.GetWindowDpi(this);
            var scale = dpi > 0 ? dpi / 96d : Root.XamlRoot?.RasterizationScale ?? 1;
            var window = new Rectangle(position.X, position.Y, size.Width, size.Height);
            var target = FloatingPlayerSnapGeometry.FindTarget(ToRectangle(display.OuterBounds),
                ToRectangle(display.WorkArea), window, WindowNativeInterop.GetVisibleFrameBounds(this), scale);
            if (target is not { } snap) return;

            if (!_settings.AnimationsEnabled || window.Location == snap.Position)
            {
                CompleteSnap(snap);
                return;
            }

            _cornerMotion = new(window.Location, snap, position, size, dpi, Stopwatch.GetTimestamp());
            if (_cornerSnapTimer is null)
            {
                _cornerSnapTimer = DispatcherQueue.CreateTimer();
                _cornerSnapTimer.Interval = TimeSpan.FromMilliseconds(16);
                _cornerSnapTimer.Tick += CornerSnap_Tick;
            }
            _cornerSnapTimer.Start();
        }
        catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException)
        {
            CancelCornerMotion();
            AppLog.Information($"Floating player could not align to a corner ({error.GetType().Name}).");
        }
    }

    private void CornerSnap_Tick(DispatcherQueueTimer sender, object args)
    {
        try
        {
            if (_closed || _cornerMotion is not { } motion ||
                !AppWindow.Position.Equals(motion.LastPosition) || !AppWindow.Size.Equals(motion.Size) ||
                WindowNativeInterop.GetWindowDpi(this) != motion.Dpi)
            {
                CancelCornerMotion();
                return;
            }

            var elapsed = Stopwatch.GetElapsedTime(motion.Started).TotalMilliseconds;
            var next = FloatingPlayerSnapGeometry.Ease(motion.From, motion.Target.Position, elapsed);
            if (!_settings.AnimationsEnabled || next == motion.Target.Position)
            {
                CompleteSnap(motion.Target);
                return;
            }

            if (!PointEquals(motion.LastPosition, next))
            {
                AppWindow.Move(new PointInt32(next.X, next.Y));
                _cornerMotion = motion with { LastPosition = AppWindow.Position };
            }
        }
        catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException)
        {
            CancelCornerMotion();
            AppLog.Information($"Floating player corner motion stopped ({error.GetType().Name}).");
        }
    }

    private void CompleteSnap(FloatingPlayerSnapTarget target)
    {
        CancelCornerMotion();
        if (!PointEquals(AppWindow.Position, target.Position))
            AppWindow.Move(new PointInt32(target.Position.X, target.Position.Y));
        _snappedTarget = target;
    }

    private void CancelCornerMotion()
    {
        ++_snapRevision;
        _cornerMotion = null;
        _cornerSnapTimer?.Stop();
    }

    private void DetachCornerSnap()
    {
        CancelCornerMotion();
        _dragStart = null;
        _snappedTarget = null;
        if (_cornerSnapTimer is not { } timer) return;
        timer.Tick -= CornerSnap_Tick;
        _cornerSnapTimer = null;
    }

    private static Rectangle ToRectangle(RectInt32 bounds) => new(bounds.X, bounds.Y, bounds.Width, bounds.Height);
    private static bool PointEquals(PointInt32 native, Point point) => native.X == point.X && native.Y == point.Y;
}
