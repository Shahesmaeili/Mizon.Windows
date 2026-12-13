using System.Linq;
using Mizon.Windows.Features.Music.Details.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Mizon.Windows.Features.Profiles.Mood;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Shell;
using Windows.Foundation;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private CancellationTokenSource? _reactionEffectRequest;

    private async void TrackReaction_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not ToggleButton { DataContext: MusicReactionItemViewModel reaction } button ||
            !IsMusicDetailsActive) return;

        if (reaction.IsSaving)
        {
            button.IsChecked = reaction.ReactedByMe;
            return;
        }

        var track = MusicPublicId;
        if (!reaction.ReactedByMe) _ = PlayTrackReactionEffectAsync(button, reaction, track);
        if (!await ViewModel.ToggleTrackReactionAsync(reaction) && IsMusicDetailsActive && MusicPublicId == track &&
            ReferenceEquals(button.DataContext, reaction))
            button.IsChecked = reaction.ReactedByMe;
    }

    private async Task PlayTrackReactionEffectAsync(ToggleButton button, MusicReactionItemViewModel reaction, Guid track)
    {
        if (!_waveformAnimations.AnimationsEnabled || XamlRoot is not { IsHostVisible: true } root) return;

        _reactionEffectRequest?.Cancel();
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        _reactionEffectRequest = request;
        var token = request.Token;
        Popup? popup = null;
        AnimatedMoodEmoji? player = null;
        try
        {
            var model = ((App)App.Current).Services.GetRequiredService<HomePageViewModel>();
            var catalog = await model.GetMoodTypesAsync(token);
            var emojiKey = ReactionEmoji.Key(reaction.Emoji);
            var effects = catalog.FirstOrDefault(item => ReactionEmoji.Key(item.Emoji) == emojiKey)?.EffectMediaPublicIds;
            if (effects is not { Count: > 0 }) return;

            var path = await model.GetMoodMediaPathAsync(effects[Random.Shared.Next(effects.Count)], token);
            token.ThrowIfCancellationRequested();
            player = new AnimatedMoodEmoji { IsLooping = false, RetainSourceOnUnload = true, Width = 208, Height = 208 };
            await player.PrepareAsync(path, token);
            token.ThrowIfCancellationRequested();
            if (!IsMusicDetailsActive || MusicPublicId != track || !button.IsLoaded ||
                !ReferenceEquals(button.DataContext, reaction) || !root.IsHostVisible || !_waveformAnimations.AnimationsEnabled) return;

            var center = button.TransformToVisual(null).TransformPoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
            popup = new Popup
            {
                XamlRoot = root, ShouldConstrainToRootBounds = false, IsHitTestVisible = false,
                HorizontalOffset = center.X - player.Width / 2, VerticalOffset = center.Y - player.Height / 2,
                Child = player
            };
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            RoutedEventHandler onLoaded = (_, _) => loaded.TrySetResult();
            player.Loaded += onLoaded;
            try
            {
                popup.IsOpen = true;
                if (!player.IsLoaded) await loaded.Task.WaitAsync(token);
            }
            finally { player.Loaded -= onLoaded; }
            await player.PlayOnceAsync(path, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { AppLog.Error("Track reaction effect could not play.", error); }
        finally
        {
            if (popup is not null) { popup.IsOpen = false; popup.Child = null; }
            player?.Dispose();
            if (ReferenceEquals(_reactionEffectRequest, request)) _reactionEffectRequest = null;
        }
    }
}
