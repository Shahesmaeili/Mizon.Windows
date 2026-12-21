using System.Linq;
using Mizon.API;
using Mizon.API.Client.Operations.Musics;
using Mizon.API.Client.Responses.Musics;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Infrastructure.Diagnostics;

namespace Mizon.Windows.Features.Music.Details;

public partial class MusicPageViewModel
{
    internal MusicVoiceVariantItem[] VoiceVariants { get; private set; } = [];
    internal MusicVoiceVariantItem? SelectedVoiceVariant { get; private set; }
    private (Guid MusicId, MusicVoiceVariantItem Variant, bool ManualMixer, double Pitch)? _playingVoiceVariant;

    public double VocalPitch { get => field; private set => SetField(ref field, value); }

    internal bool TrySetVocalPitch(Guid musicId, double semitones)
    {
        if (musicId == Guid.Empty || musicId != _musicPublicId || SelectedVoiceVariant is null ||
            _isPlaybackTransitioning || _isStemMixerSwitching || !double.IsFinite(semitones) || Math.Abs(semitones) > 6)
            return false;
        if (HasCurrentTrackSource && _audioPlayerService.AudioPlayerState != AudioPlayerState.Idle &&
            !_audioPlayerService.SetVocalPitch(semitones))
            return false;
        VocalPitch = semitones;
        if (HasCurrentTrackSource && _audioPlayerService.AudioPlayerState != AudioPlayerState.Idle)
            RememberPlayingVoiceVariant(musicId);
        return true;
    }

    public bool HasVoiceVariants { get => field; private set => SetField(ref field, value); }
    public bool IsVoiceVariantLoading { get => field; private set => SetField(ref field, value); }
    public bool HasVoiceVariantError { get => field; private set => SetField(ref field, value); }
    public string? SelectedVoiceName { get => field; private set => SetField(ref field, value); }

    private async Task LoadVoiceVariantsAsync(Guid musicId, CancellationToken token)
    {
        try
        {
            var response = await MizonApi.SendRequestAsync(new MusicVoiceVariantsOperation(new()
            {
                MusicPublicId = musicId
            }), token);
            if (response.IsSuccess && response.Content is { } content && IsCurrentMusicLoad(musicId, token))
            {
                VoiceVariants = content.Items;
                if (HasCurrentTrackSource && _audioPlayerService.AudioPlayerState != AudioPlayerState.Idle &&
                    _playingVoiceVariant is { } playing && playing.MusicId == musicId)
                {
                    SelectedVoiceVariant = playing.Variant;
                    SetStemMixerEnabled(playing.ManualMixer);
                    VocalPitch = playing.Pitch;
                    SelectedVoiceName = playing.Variant.Name;
                    if (!VoiceVariants.Any(item => item.PublicId == playing.Variant.PublicId))
                        VoiceVariants = [playing.Variant, .. content.Items.Take(31)];
                }
                HasVoiceVariants = VoiceVariants.Length != 0;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) { AppLog.Error("Unable to load voice variants.", exception); }
    }

    private void ResetVoiceVariants()
    {
        VoiceVariants = [];
        SelectedVoiceVariant = null;
        VocalPitch = 0;
        HasVoiceVariants = false;
        IsVoiceVariantLoading = false;
        HasVoiceVariantError = false;
        SelectedVoiceName = null;
    }

    internal async Task<bool> SelectVoiceVariantAsync(Guid musicId, Guid? variantId, CancellationToken token = default)
    {
        if (musicId == Guid.Empty || !IsCurrentMusicLoad(musicId, token) ||
            _musicLoadCancellationTokenSource is not { IsCancellationRequested: false } load ||
            _isPlaybackTransitioning || _isStemMixerSwitching || !HasVoiceVariants)
            return false;

        var variant = variantId.HasValue ? VoiceVariants.FirstOrDefault(item => item.PublicId == variantId) : null;
        if (variantId.HasValue && variant is null) return false;
        if (SelectedVoiceVariant?.PublicId == variantId) return true;

        using var request = CancellationTokenSource.CreateLinkedTokenSource(load.Token, token);
        _isPlaybackTransitioning = true;
        IsVoiceVariantLoading = true;
        HasVoiceVariantError = false;
        try
        {
            if (variant is not null || IsStemMixerEnabled)
            {
                var vocalsId = variant?.VocalsMediaPublicId ?? _vocalsMediaPublicId;
                var instrumentalId = variant?.InstrumentalMediaPublicId ?? _instrumentalMediaPublicId;
                if (vocalsId is null || instrumentalId is null)
                    return VoiceLoadFailed(musicId, request.Token);

                var vocals = DownloadStemAsync(vocalsId.Value, request.Token);
                var instrumental = DownloadStemAsync(instrumentalId.Value, request.Token);
                await Task.WhenAll(vocals, instrumental);
                if (await vocals is not { } vocalsPath || await instrumental is not { } instrumentalPath ||
                    string.Equals(vocalsPath, instrumentalPath, StringComparison.OrdinalIgnoreCase))
                    return VoiceLoadFailed(musicId, request.Token);

                if (!IsCurrentMusicLoad(musicId, request.Token)) return false;
                if (HasCurrentTrackSource && _audioPlayerService.AudioPlayerState != AudioPlayerState.Idle)
                    await _audioPlayerService.SwitchStemMixAsync(vocalsPath, instrumentalPath,
                        IsStemMixerEnabled ? StemMixBalance / 100d : 0d, request.Token, variant is null ? null : 0d);
                if (!IsCurrentMusicLoad(musicId, request.Token)) return false;
                _vocalsCachedPath = vocalsPath;
                _instrumentalCachedPath = instrumentalPath;
            }
            else
            {
                if (HasCurrentTrackSource && _audioPlayerService.AudioPlayerState != AudioPlayerState.Idle)
                {
                    var media = await GetMusicMediaAsync(request.Token);
                    if (media is null) return VoiceLoadFailed(musicId, request.Token);
                    if (!IsCurrentMusicLoad(musicId, request.Token)) return false;
                    await _audioPlayerService.SwitchToMainAsync(ResolveTrackSource(media).PlaybackPath, request.Token);
                }
                if (!IsCurrentMusicLoad(musicId, request.Token)) return false;
                _vocalsCachedPath = null;
                _instrumentalCachedPath = null;
            }

            if (!IsCurrentMusicLoad(musicId, request.Token)) return false;
            SelectedVoiceVariant = variant;
            VocalPitch = 0;
            SelectedVoiceName = variant?.Name;
            if (HasCurrentTrackSource && _audioPlayerService.AudioPlayerState != AudioPlayerState.Idle)
                RememberPlayingVoiceVariant(musicId);
            return true;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { return false; }
        catch (Exception exception)
        {
            AppLog.Error("Unable to switch the track vocal rendition.", exception);
            return VoiceLoadFailed(musicId, request.Token);
        }
        finally
        {
            _isPlaybackTransitioning = false;
            if (ReferenceEquals(_musicLoadCancellationTokenSource, load))
                IsVoiceVariantLoading = false;
        }
    }

    private void RememberPlayingVoiceVariant(Guid musicId) =>
        _playingVoiceVariant = SelectedVoiceVariant is { } variant
            ? (musicId, variant, IsStemMixerEnabled, VocalPitch)
            : null;

    private bool VoiceLoadFailed(Guid musicId, CancellationToken token)
    {
        if (IsCurrentMusicLoad(musicId, token)) HasVoiceVariantError = true;
        return false;
    }
}
