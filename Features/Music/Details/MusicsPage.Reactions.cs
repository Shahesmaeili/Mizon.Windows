using System.Linq;
using Mizon.Windows.Features.Music.Details.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Mizon.Windows.Features.Profiles.Mood;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Shell;
using Windows.Foundation;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private CancellationTokenSource? _reactionEffectRequest;

    private WarmReaction? _warmReaction;

    private void TrackReaction_Loaded(object sender, RoutedEventArgs args)
    {
        if (_warmReaction is null) WarmTrackReaction(sender);
    }

    private void TrackReaction_GotFocus(object sender, RoutedEventArgs args) => WarmTrackReaction(sender);
    private void TrackReaction_PointerEntered(object sender, PointerRoutedEventArgs args) => WarmTrackReaction(sender);

    private void WarmTrackReaction(object sender)
    {
        if (!_waveformAnimations.AnimationsEnabled || !IsMusicDetailsActive ||
            sender is not ToggleButton { DataContext: MusicReactionItemViewModel reaction }) return;

        var key = ReactionEmoji.Key(reaction.Emoji);
        if (_warmReaction is { } current && current.Track == MusicPublicId && current.Key == key &&
            !current.Cancellation.IsCancellationRequested) return;
        ReleaseWarmReaction();
        _warmReaction = new(MusicPublicId, key);
    }

    private void ReleaseWarmReaction()
    {
        _warmReaction?.Dispose();
        _warmReaction = null;
    }

    private sealed class WarmReaction : IDisposable
    {
        internal readonly CancellationTokenSource Cancellation = new(TimeSpan.FromSeconds(15));
        internal readonly AnimatedMoodEmoji Player = new()
        {
            IsLooping = false, RetainSourceOnUnload = true, Width = 208, Height = 208
        };

        internal Guid Track { get; }
        internal string Key { get; }
        internal Task<string?> Preparation { get; }

        internal WarmReaction(Guid track, string key)
        {
            Track = track;
            Key = key;
            Preparation = PrepareAsync();
        }

        private async Task<string?> PrepareAsync()
        {
            var token = Cancellation.Token;
            try
            {
                var model = ((App)App.Current).Services.GetRequiredService<HomePageViewModel>();
                var catalog = await model.GetMoodTypesAsync(token);
                var effects = catalog.FirstOrDefault(item => ReactionEmoji.Key(item.Emoji) == Key)?.EffectMediaPublicIds;
                if (effects is not { Count: > 0 }) return null;

                var path = await model.GetMoodMediaPathAsync(effects[Random.Shared.Next(effects.Count)], token);
                await Player.PrepareAsync(path, token);
                return path;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
            catch (Exception error)
            {
                AppLog.Error("Track reaction effect could not prepare.", error);
                return null;
            }
        }

        public void Dispose()
        {
            Cancellation.Cancel();
            Player.Dispose();
            Cancellation.Dispose();
        }
    }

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
        var key = ReactionEmoji.Key(reaction.Emoji);
        var warm = _warmReaction;
        if (warm is not null && warm.Track == track && warm.Key == key &&
            (warm.Preparation.IsCompletedSuccessfully && warm.Preparation.Result is not null ||
             !warm.Preparation.IsCompleted && !warm.Cancellation.IsCancellationRequested))
            _warmReaction = null;
        else
            warm = new WarmReaction(track, key);
        using var prepared = warm;
        var player = prepared.Player;
        try
        {
            var path = await prepared.Preparation.WaitAsync(token);
            if (path is null) return;
            token.ThrowIfCancellationRequested();
            if (!IsMusicDetailsActive || MusicPublicId != track || !button.IsLoaded ||
                !ReferenceEquals(button.DataContext, reaction) || !root.IsHostVisible || !_waveformAnimations.AnimationsEnabled) return;

            if (!ReferenceEquals(button.XamlRoot, TrackReactionEffectLayer.XamlRoot)) return;
            var center = button.TransformToVisual(TrackReactionEffectLayer)
                .TransformPoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
            Canvas.SetLeft(player, center.X - player.Width / 2);
            Canvas.SetTop(player, center.Y - player.Height / 2);
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            RoutedEventHandler onLoaded = (_, _) => loaded.TrySetResult();
            player.Loaded += onLoaded;
            try
            {
                TrackReactionEffectLayer.Children.Add(player);
                if (!player.IsLoaded) await loaded.Task.WaitAsync(token);
            }
            finally { player.Loaded -= onLoaded; }
            await player.PlayOnceAsync(path, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { AppLog.Error("Track reaction effect could not play.", error); }
        finally
        {
            try { TrackReactionEffectLayer.Children.Remove(player); }
            catch (Exception error) { AppLog.Error("Track reaction effect could not detach.", error); }
            if (ReferenceEquals(_reactionEffectRequest, request)) _reactionEffectRequest = null;
        }
    }
}
