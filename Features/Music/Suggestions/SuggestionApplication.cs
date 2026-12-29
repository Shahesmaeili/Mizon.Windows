using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Mizon.API;
using Mizon.API.Client.Operations.Media;
using Mizon.API.Client.Operations.Musics;
using Mizon.API.Client.Responses.Musics;
using Mizon.Windows.Features.Music.Details;
using Mizon.Windows.Features.Music.Library;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Infrastructure.Device;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Infrastructure.Storage;
using Windows.ApplicationModel.Activation;

namespace Mizon.Windows.Features.Music.Suggestions;

internal static class SuggestionApplication
{
    internal static bool IsStandalone { get; private set; }

    internal static int Run()
    {
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        if (activation.Data is not IProtocolActivatedEventArgs protocol ||
            protocol.Uri.OriginalString != SuggestionLaunch.WarmupUri || !HasLauncherLease()) return 1;

        var instance = AppInstance.FindOrRegisterForKey("Mizon.DesktopSongSuggestion");
        if (!instance.IsCurrent) return 0;
        IsStandalone = true;
        try
        {
            Application.Start(_ =>
            {
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                new App();
            });
            return 0;
        }
        finally { instance.UnregisterKey(); }
    }

    internal static void Open(App app) => _ = RunHostAsync(app);

    private static async Task RunHostAsync(App app)
    {
        using var shutdown = new CancellationTokenSource();
        var watch = DispatcherQueue.GetForCurrentThread().CreateTimer();
        watch.Interval = TimeSpan.FromMilliseconds(500);
        watch.Tick += (_, _) =>
        {
            if (!HasLauncherLease()) shutdown.Cancel();
        };
        try
        {
            var api = app.Services.GetRequiredService<MizonApi>();
            var prepare = Task.Run(() => api.SetDeviceInformation(DeviceInformations.GetOsVersion(),
                DeviceInformations.GetDeviceIdentifier(), DeviceInformations.GetDeviceModel(),
                DeviceInformations.GetDeviceName(), DeviceInformations.GetDeviceUsername(), MizonVersions.CurrentVersion));
            watch.Start();
            while (!shutdown.IsCancellationRequested)
            {
                using var pipe = SuggestionLaunchPipe.Listen();
                await pipe.WaitForConnectionAsync(shutdown.Token);
                var session = new CardSession(app.Services, api, prepare);
                try { await session.RunAsync(pipe, shutdown.Token); }
                catch (IOException) { }
                catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { }
                catch (Exception error) { AppLog.Error("Start song suggestion session failed.", error); }
                finally { await session.EndAsync(); }
            }
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { }
        catch (Exception error) { AppLog.Error("Start song suggestion host failed.", error); }
        finally
        {
            watch.Stop();
            app.Exit();
        }
    }

    private static bool HasLauncherLease()
    {
        if (!EventWaitHandle.TryOpenExisting(SuggestionLaunch.LauncherLease, out var lease)) return false;
        lease.Dispose();
        return true;
    }

    private sealed class CardSession(IServiceProvider services, MizonApi api, Task prepare)
    {
        private readonly LocalStorageService _storage = services.GetRequiredService<LocalStorageService>();
        private MusicPageViewModel? _player;
        private MusicSuggestionResponse? _track;
        private Guid? _lastSuggestion;
        private string? _coverPath;
        private double _cue;

        internal async Task RunAsync(Stream pipe, CancellationToken shutdown)
        {
            var account = _storage.ReadSessionToken();
            if (string.IsNullOrWhiteSpace(account)) api.ClearToken();
            else api.SetToken(account);
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
            var accountWatch = DispatcherQueue.GetForCurrentThread().CreateTimer();
            accountWatch.Interval = TimeSpan.FromMilliseconds(500);
            accountWatch.Tick += (_, _) =>
            {
                if (_storage.ReadSessionToken() != account) lifetime.Cancel();
            };
            accountWatch.Start();
            try
            {
                while (!lifetime.IsCancellationRequested)
                {
                    var command = await SuggestionLaunchPipe.ReadCommandAsync(pipe, lifetime.Token);
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                    deadline.CancelAfter(TimeSpan.FromSeconds(12));
                    SuggestionCardState state;
                    try
                    {
                        state = string.IsNullOrWhiteSpace(account)
                            ? new(Error: "signin")
                            : await ExecuteAsync(command, deadline.Token);
                    }
                    catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { break; }
                    catch (Exception error)
                    {
                        AppLog.Error("Start song suggestion command failed.", error);
                        state = Snapshot("unavailable");
                    }
                    await SuggestionLaunchPipe.WriteStateAsync(pipe, state, lifetime.Token);
                }
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            finally { accountWatch.Stop(); }
        }

        private async Task<SuggestionCardState> ExecuteAsync(SuggestionCommand command, CancellationToken token)
        {
            switch (command.Action)
            {
                case SuggestionAction.Next:
                    await prepare.WaitAsync(token);
                    var response = await api.SendRequestAsync(new MusicSuggestionOperation(new()
                    {
                        ExcludeMusicPublicId = _lastSuggestion
                    }), token);
                    if (!response.IsSuccess || response.Content is not { } track || track.MusicPublicId == Guid.Empty ||
                        track.AudioMediaPublicId == Guid.Empty || track.Duration <= TimeSpan.Zero)
                    {
                        AppLog.Information($"Start suggestion endpoint returned no playable song (code {response.Error?.Code}, result present: {response.Content is not null}).");
                        return Snapshot(response.Error?.Code == 10000 ? "empty" : "unavailable");
                    }

                    await StopPlaybackAsync();
                    _track = track;
                    _lastSuggestion = track.MusicPublicId;
                    _cue = 0;
                    _coverPath = null;
                    if (track.CoverMediaPublicId is Guid cover && cover != Guid.Empty)
                        await LoadCoverAsync(cover, token);
                    return Snapshot();

                case SuggestionAction.TogglePlayback when _track is { } current:
                    _player ??= services.GetRequiredService<MusicPageViewModel>();
                    var play = _player.SuggestionPlaybackState(current.MusicPublicId) != AudioPlayerState.Playing;
                    var success = await _player.SetSuggestionPlaybackAsync(current, play, current.Title ?? string.Empty,
                        _coverPath, TimeSpan.FromSeconds(_cue), services.GetRequiredService<MusicPlaylistPlaybackService>().Cancel,
                        token);
                    return Snapshot(success ? null : "playback");

                case SuggestionAction.Seek when _track is { } song && double.IsFinite(command.Position):
                    var position = Math.Clamp(command.Position, 0, song.Duration.TotalSeconds);
                    if (_player is null || _player.SuggestionPlaybackState(song.MusicPublicId) == AudioPlayerState.Idle)
                        _cue = position;
                    else if (!_player.SeekSuggestionPlayback(song.MusicPublicId, TimeSpan.FromSeconds(position)))
                        return Snapshot("playback");
                    return Snapshot();

                case SuggestionAction.Status:
                    return Snapshot();

                default:
                    return Snapshot("unavailable");
            }
        }

        private async Task LoadCoverAsync(Guid cover, CancellationToken cancellation)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(1));
            try
            {
                var response = await api.SendRequestAsync(new MediaOperation(new() { MediaPublicId = cover }), deadline.Token);
                if (response.IsSuccess && response.Content is { } media &&
                    Uri.TryCreate(media.StoragePath, UriKind.Absolute, out var uri))
                    _coverPath = await services.GetRequiredService<MediaDownloader>()
                        .DownloadToCacheAsync(media, uri, cancellationToken: deadline.Token);
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                AppLog.Error("Unable to load the Start suggestion artwork.", error);
            }
        }

        private SuggestionCardState Snapshot(string? error = null)
        {
            if (_track is not { } track) return new(Error: error);
            var state = _player?.SuggestionPlaybackState(track.MusicPublicId) ?? AudioPlayerState.Idle;
            var position = state == AudioPlayerState.Idle ? _cue :
                _player!.SuggestionPlaybackPosition(track.MusicPublicId).TotalSeconds;
            var waveform = track.Waveform is { Length: > 0 and <= 48 } bars
                ? Array.ConvertAll(bars, value => float.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0) : null;
            return new(track.MusicPublicId, track.Title, track.PersianTitle, track.Artist, track.GenreTitle,
                track.PersianGenreTitle, track.Duration.TotalSeconds, position, state == AudioPlayerState.Playing,
                _coverPath, waveform, error);
        }

        private Task StopPlaybackAsync() => _player is null
            ? Task.CompletedTask : services.GetRequiredService<IAudioPlayerService>().StopAsync();

        internal async Task EndAsync()
        {
            try { await StopPlaybackAsync(); }
            catch (Exception error) { AppLog.Error("Could not stop the Start song preview.", error); }
            finally { api.ClearToken(); }
        }
    }
}
