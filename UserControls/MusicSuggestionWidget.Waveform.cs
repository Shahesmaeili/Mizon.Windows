using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Mizon.Windows.Services;
using System;
using Windows.System;

namespace Mizon.Windows.UserControls;

public sealed partial class MusicSuggestionWidget
{
    private Pointer? _seekPointer;
    private double? _seekPreview, _cuedPosition;
    private bool _syncingSeek;

    internal bool CanSeekSuggestion => IsSuggestionOpen && HasSuggestionWaveform &&
        _suggestionPlayer is not null && !_changingPlayback;

    internal bool SeekSuggestion(double seconds)
    {
        if (!CanSeekSuggestion || ActiveSuggestion is not { } track || _suggestionPlayer is not { } player ||
            !double.IsFinite(seconds) || seconds < 0 || seconds > track.Duration.TotalSeconds) return false;

        if (player.SuggestionPlaybackState(track.MusicPublicId) == AudioPlayerState.Idle)
            _cuedPosition = seconds;
        else if (!player.SeekSuggestionPlayback(track.MusicPublicId, TimeSpan.FromSeconds(seconds)))
            return false;

        UpdatePlaybackPresentation();
        return true;
    }

    private void UpdateSeekControl(double position, double duration)
    {
        var enabled = CanSeekSuggestion;
        WaveformSeek.IsEnabled = enabled;
        WaveformInput.IsHitTestVisible = enabled;
        var maximum = duration > 0 ? duration : 1;
        _syncingSeek = true;
        try
        {
            if (WaveformSeek.Maximum != maximum) WaveformSeek.Maximum = maximum;
            if (WaveformSeek.Value != position) WaveformSeek.Value = position;
        }
        finally { _syncingSeek = false; }
    }

    private void WaveformSeek_ValueChanged(object sender, RangeBaseValueChangedEventArgs args)
    {
        if (_syncingSeek || _seekPointer is not null) return;
        if (!SeekSuggestion(args.NewValue)) UpdatePlaybackPresentation();
    }

    private void WaveformSeek_GotFocus(object sender, RoutedEventArgs args) =>
        WaveformFocus.Visibility = Visibility.Visible;

    private void WaveformSeek_LostFocus(object sender, RoutedEventArgs args) =>
        WaveformFocus.Visibility = Visibility.Collapsed;

    private bool TryHandleWaveformController(KeyRoutedEventArgs args)
    {
        if (!CanSeekSuggestion || WaveformSeek.FocusState == FocusState.Unfocused ||
            ActiveSuggestion is not { } track) return false;
        var key = args.OriginalKey == VirtualKey.None ? args.Key : args.OriginalKey;
        var delta = key switch
        {
            VirtualKey.GamepadLeftShoulder => -5,
            VirtualKey.GamepadRightShoulder => 5,
            _ => 0
        };
        return delta != 0 && SeekSuggestion(Math.Clamp(SuggestionPosition + delta, 0, track.Duration.TotalSeconds));
    }

    private void Waveform_Pressed(object sender, PointerRoutedEventArgs args)
    {
        if (!CanInteract || !CanSeekSuggestion || _seekPointer is not null) return;
        var point = args.GetCurrentPoint(WaveformInput);
        if (args.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed) return;
        if (WaveformInput.ActualWidth <= 0 || !WaveformInput.CapturePointer(args.Pointer)) return;
        _seekPointer = args.Pointer;
        WaveformSeek.Focus(FocusState.Pointer);
        PreviewWaveformPosition(point.Position.X);
        args.Handled = true;
    }

    private void Waveform_Moved(object sender, PointerRoutedEventArgs args)
    {
        if (_seekPointer?.PointerId != args.Pointer.PointerId) return;
        PreviewWaveformPosition(args.GetCurrentPoint(WaveformInput).Position.X);
        args.Handled = true;
    }

    private void PreviewWaveformPosition(double x)
    {
        if (ActiveSuggestion is not { } track ||
            MusicWaveformTimeline.GetTimestamp(x, track.Duration, WaveformInput.ActualWidth) is not { } position) return;
        _seekPreview = position.TotalSeconds;
        UpdatePlaybackPresentation();
    }

    private void Waveform_Released(object sender, PointerRoutedEventArgs args)
    {
        if (_seekPointer?.PointerId != args.Pointer.PointerId) return;
        PreviewWaveformPosition(args.GetCurrentPoint(WaveformInput).Position.X);
        var position = _seekPreview;
        CancelWaveformPreview();
        if (!position.HasValue || !SeekSuggestion(position.Value)) UpdatePlaybackPresentation();
        args.Handled = true;
    }

    private void Waveform_Canceled(object sender, PointerRoutedEventArgs args)
    {
        if (_seekPointer?.PointerId != args.Pointer.PointerId) return;
        CancelWaveformPreview();
        UpdatePlaybackPresentation();
    }

    private void CancelWaveformPreview()
    {
        var pointer = _seekPointer;
        _seekPointer = null;
        _seekPreview = null;
        if (pointer is not null) WaveformInput.ReleasePointerCapture(pointer);
    }
}
