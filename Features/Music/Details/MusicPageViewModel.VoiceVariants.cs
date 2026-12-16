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
    private string? _selectedVoiceMixPath;
    private (Guid MusicId, MusicVoiceVariantItem Variant, string MixPath)? _playingVoiceVariant;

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
                    _selectedVoiceMixPath = playing.MixPath;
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
        _selectedVoiceMixPath = null;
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
            var mix = variant is null
                ? null
                : await DownloadStemAsync(variant.MixMediaPublicId, request.Token);
            if (variant is not null && mix is null)
                return VoiceLoadFailed(musicId, request.Token);

            if (!IsCurrentMusicLoad(musicId, request.Token)) return false;
            if (HasCurrentTrackSource && _audioPlayerService.AudioPlayerState != AudioPlayerState.Idle)
            {
                if (IsStemMixerActive)
                {
                    var vocalsId = variant?.VocalsMediaPublicId ?? _vocalsMediaPublicId;
                    var instrumentalId = variant?.InstrumentalMediaPublicId ?? _instrumentalMediaPublicId;
                    if (vocalsId is null || instrumentalId is null)
                        return VoiceLoadFailed(musicId, request.Token);

                    var vocals = DownloadStemAsync(vocalsId.Value, request.Token);
                    var instrumental = DownloadStemAsync(instrumentalId.Value, request.Token);
                    await Task.WhenAll(vocals, instrumental);
                    if (await vocals is not { } vocalsPath || await instrumental is not { } instrumentalPath)
                        return VoiceLoadFailed(musicId, request.Token);

                    if (!IsCurrentMusicLoad(musicId, request.Token)) return false;
                    await _audioPlayerService.SwitchStemMixAsync(vocalsPath, instrumentalPath, StemMixBalance / 100d, request.Token);
                }
                else
                {
                    if (mix is null)
                    {
                        var media = await GetMusicMediaAsync(request.Token);
                        if (media is null) return VoiceLoadFailed(musicId, request.Token);
                        mix = ResolveTrackSource(media).PlaybackPath;
                    }
                    if (!IsCurrentMusicLoad(musicId, request.Token)) return false;
                    await _audioPlayerService.SwitchToMainAsync(mix, request.Token);
                }
            }

            if (!IsCurrentMusicLoad(musicId, request.Token)) return false;
            SelectedVoiceVariant = variant;
            _selectedVoiceMixPath = variant is null ? null : mix;
            SelectedVoiceName = variant?.Name;
            if (HasCurrentTrackSource && _audioPlayerService.AudioPlayerState != AudioPlayerState.Idle)
                RememberPlayingVoiceVariant(musicId);
            _vocalsCachedPath = null;
            _instrumentalCachedPath = null;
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
        _playingVoiceVariant = SelectedVoiceVariant is { } variant && _selectedVoiceMixPath is { } path
            ? (musicId, variant, path)
            : null;

    private bool VoiceLoadFailed(Guid musicId, CancellationToken token)
    {
        if (IsCurrentMusicLoad(musicId, token)) HasVoiceVariantError = true;
        return false;
    }
}
