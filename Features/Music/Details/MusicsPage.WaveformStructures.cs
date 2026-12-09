using System.Linq;
using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Shell.Navigation;
using Windows.System;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private CancellationTokenSource? _waveformStructurePlayback;
    private static readonly TimeSpan WaveformStructureMotionDuration = TimeSpan.FromMilliseconds(150);

    private void WaveformStructure_PointerEntered(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType != PointerDeviceType.Touch && sender is Button button)
            SetWaveformStructureEmphasis(button, true);
    }

    private void WaveformStructure_PointerExited(object sender, PointerRoutedEventArgs args)
    {
        if (sender is Button button)
            SetWaveformStructureEmphasis(button, button.FocusState == FocusState.Keyboard);
    }

    private void WaveformStructure_FocusChanged(object sender, RoutedEventArgs args)
    {
        if (sender is Button button)
            SetWaveformStructureEmphasis(button, button.IsPointerOver || button.FocusState == FocusState.Keyboard);
    }

    private void WaveformStructure_Unloaded(object sender, RoutedEventArgs args)
    {
        if (sender is Button button && !button.IsLoaded)
            SetWaveformStructureEmphasis(button, false);
    }

    private void WaveformStructure_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.KeyStatus.WasKeyDown && args.OriginalKey is VirtualKey.GamepadA or VirtualKey.Enter or VirtualKey.Space)
            args.Handled = true;
    }

    private void SetWaveformStructureEmphasis(Button button, bool emphasized)
    {
        if (button.Content is not Border line) return;
        var animate = button.IsLoaded && CanAnimateTrackLoad;
        if (animate)
        {
            line.ScaleTransition ??= new Vector3Transition { Duration = WaveformStructureMotionDuration };
            line.TranslationTransition ??= new Vector3Transition { Duration = WaveformStructureMotionDuration };
            line.OpacityTransition ??= new ScalarTransition { Duration = WaveformStructureMotionDuration };
        }
        else
        {
            line.ScaleTransition = null;
            line.TranslationTransition = null;
            line.OpacityTransition = null;
        }

        line.CenterPoint = new Vector3(0, 1, 0);
        line.Scale = emphasized ? new Vector3(1, 2, 1) : Vector3.One;
        line.Translation = emphasized ? new Vector3(0, -3, 0) : Vector3.Zero;
        line.Opacity = emphasized ? 1 : .8;
    }

    private async void WaveformStructure_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: MusicFileStructureItemViewModel item } || !ViewModel.WaveformStructures.Contains(item))
            return;

        var track = MusicPublicId;
        try
        {
            if (await PlayWaveformStructureAsync(track, item.Segment.StartTimeInMilliseconds, CancellationToken.None))
                return;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception error)
        {
            AppLog.Error("Unable to play from the selected waveform section.", error);
        }

        if (IsMusicDetailsActive && MusicPublicId == track)
            ((App)App.Current).Services.GetRequiredService<TeachingTipService>()
                .ShowMessage(Text("PlayWaveformStructure"), Text("WaveformStructurePlaybackFailed"), Text("Dismiss"));
    }

    private async Task<bool> PlayWaveformStructureAsync(Guid track, int startTimeInMilliseconds, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsMusicDetailsActive || _isCoverPreviewOpen || MusicPublicId != track ||
            !ViewModel.WaveformStructures.Any(item => item.Segment.StartTimeInMilliseconds == startTimeInMilliseconds))
            return false;

        using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
        _waveformStructurePlayback?.Cancel();
        _waveformStructurePlayback = request;
        try
        {
            return await ViewModel.ActivateMusicAsync(track, MusicActivationAction.Play, request.Token,
                TimeSpan.FromMilliseconds(startTimeInMilliseconds));
        }
        finally
        {
            if (ReferenceEquals(_waveformStructurePlayback, request)) _waveformStructurePlayback = null;
        }
    }
}
