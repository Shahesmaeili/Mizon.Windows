using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Mizon.Windows.Shell.Search;

public sealed partial class RecognitionRecordButton : Button
{
    private RecognitionPointerGesture _gesture;
    private Pointer? _pointer;

    internal event Action? HoldStarted;
    internal event Action? HoldLocked;
    internal event Action<bool>? HoldReleased;
    internal event Action? HoldCancelled;

    protected override void OnPointerPressed(PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(this);
        if (!IsEnabled || _pointer is not null ||
            args.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed ||
            !CapturePointer(args.Pointer))
            return;

        if (!_gesture.TryBegin(args.Pointer.PointerId, point.Position.X, point.Position.Y))
        {
            ReleasePointerCapture(args.Pointer);
            return;
        }

        _pointer = args.Pointer;
        args.Handled = true;
        Focus(FocusState.Pointer);
        HoldStarted?.Invoke();
    }

    protected override void OnPointerMoved(PointerRoutedEventArgs args)
    {
        if (!_gesture.Owns(args.Pointer.PointerId))
        {
            base.OnPointerMoved(args);
            return;
        }

        args.Handled = true;
        var position = args.GetCurrentPoint(this).Position;
        if (_gesture.Move(args.Pointer.PointerId, position.X, position.Y))
            HoldLocked?.Invoke();
    }

    protected override void OnPointerReleased(PointerRoutedEventArgs args)
    {
        if (!_gesture.Owns(args.Pointer.PointerId))
        {
            base.OnPointerReleased(args);
            return;
        }

        args.Handled = true;
        var position = args.GetCurrentPoint(this).Position;
        if (_gesture.Move(args.Pointer.PointerId, position.X, position.Y))
            HoldLocked?.Invoke();
        var locked = ResetPointer();
        HoldReleased?.Invoke(locked);
    }

    protected override void OnPointerCanceled(PointerRoutedEventArgs args)
    {
        if (_gesture.Owns(args.Pointer.PointerId))
            AbortHold();
        else
            base.OnPointerCanceled(args);
    }

    protected override void OnPointerCaptureLost(PointerRoutedEventArgs args)
    {
        if (_gesture.Owns(args.Pointer.PointerId))
            AbortHold();
        else
            base.OnPointerCaptureLost(args);
    }

    protected override void OnKeyDown(KeyRoutedEventArgs args)
    {
        if (_pointer is not null && args.OriginalKey is (VirtualKey.Escape or VirtualKey.GamepadB or VirtualKey.NavigationCancel))
        {
            args.Handled = true;
            AbortHold();
            return;
        }
        base.OnKeyDown(args);
    }

    internal void ResetHold()
    {
        if (_pointer is not null)
            ResetPointer();
    }

    private void AbortHold()
    {
        ResetPointer();
        HoldCancelled?.Invoke();
    }

    private bool ResetPointer()
    {
        var pointer = _pointer;
        _pointer = null;
        var locked = _gesture.End();
        if (pointer is not null)
            ReleasePointerCapture(pointer);
        return locked;
    }
}
