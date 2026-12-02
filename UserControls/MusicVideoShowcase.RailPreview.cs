using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Mizon.Windows.Controls;
using Mizon.Windows.Services;
using System;

namespace Mizon.Windows.UserControls;

public sealed partial class MusicVideoShowcase
{
    private static readonly TimeSpan RailDwell = TimeSpan.FromMilliseconds(460);
    private static readonly TimeSpan RailFrameHold = TimeSpan.FromMilliseconds(860);
    private readonly BitmapImage?[] _railFrames = new BitmapImage?[MusicVideoScenes.Count];
    private DispatcherQueueTimer? _railClock;
    private int _railTile = -1;
    private int _railCut;

    private bool CanSampleRail => CanPresent && !WantsPreviewPlayback && !IsPreviewPlaying &&
        !IsPreviewLoading && _motion.AnimationsEnabled;

    private static bool OwnsRailPreview(FeatureButton tile) => tile.IsPointerOver || tile.FocusState == FocusState.Keyboard;

    private void UpdateRailPreview(FeatureButton? interaction = null)
    {
        var next = -1;
        var canSample = CanSampleRail;
        if (canSample)
        {
            if (interaction is { Tag: int index } && OwnsRailPreview(interaction)) next = index;
            else if (_railTile >= 0 && OwnsRailPreview(_buttons[_railTile])) next = _railTile;
            else next = Array.FindIndex(_buttons, OwnsRailPreview);
        }
        if (next == _railTile) return;

        StopRailSample(animate: canSample);
        if (next < 0) return;
        _railTile = next;
        if (_railClock is null)
        {
            _railClock = DispatcherQueue.CreateTimer();
            _railClock.IsRepeating = false;
            _railClock.Tick += RailTick;
        }
        _railClock.Interval = RailDwell;
        _railClock.Start();
    }

    private void RailTick(DispatcherQueueTimer timer, object args)
    {
        if (_railTile < 0) return;
        if (!CanSampleRail || !OwnsRailPreview(_buttons[_railTile]))
        {
            UpdateRailPreview();
            return;
        }

        var clip = MusicVideoDemoCatalog.Items[_railTile];
        var selectedFrame = _railTile == SelectedIndex ? SceneStrip.GetFrame(_railCut) as BitmapImage : null;
        var frame = selectedFrame ?? (_railFrames[_railCut] ??= new BitmapImage
        {
            DecodePixelWidth = 384, UriSource = MusicVideoScenes.FrameUri(clip, _railCut)
        });
        _sleeves[_railTile].ShowFrame(frame, _railCut, MusicVideoScenes.StartSeconds(clip.Seconds, _railCut));
        _railCut = (_railCut + 1) % MusicVideoScenes.Count;
        timer.Interval = RailFrameHold;
        timer.Start();
    }

    private void StopRailSample(bool animate)
    {
        _railClock?.Stop();
        if (_railTile >= 0) _sleeves[_railTile].EndFilm(animate);
        _railTile = -1;
        _railCut = 0;
        Array.Clear(_railFrames);
    }

    private void ReleaseRailPreview()
    {
        StopRailSample(animate: false);
        if (_railClock is { } timer) timer.Tick -= RailTick;
        _railClock = null;
    }
}
