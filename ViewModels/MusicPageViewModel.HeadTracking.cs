using Mizon.Windows.Services;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.ViewModels;

public partial class MusicPageViewModel
{
    private HeadTrackingPose? _earbudHeadPose;
    private CancellationTokenSource? _headTrackingActivation;
    private string? _spatialOutputId;

    internal bool IsEarbudSpatialAudioAvailable => SelectedAudioDevice is { } device &&
        SamsungBudsProtocol.SupportsHeadTracking(device.AccessoryDetails?.Model ?? device.ReportedEarbudFinish?.Model ??
            GalaxyBudsModels.FromDeviceName(device.Title)) &&
        _audioPlayerService.CanRenderHeadTrackedAudio(device.Id);

    internal bool IsEarbudSpatialAudioEnabled { get => field; private set => SetField(ref field, value); }
    internal bool IsEarbudSpatialAudioPending { get => field; private set => SetField(ref field, value); }

    internal async Task<bool> SetEarbudSpatialAudioAsync(bool enabled, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!_audioOutputMenuOpen || IsAudioDeviceSwitchPending) return false;
        if (!enabled)
        {
            StopEarbudHeadTracking();
            return true;
        }
        if (IsEarbudSpatialAudioEnabled) return true;
        if (IsEarbudSpatialAudioPending || _earbudCommand is not null || !IsEarbudSpatialAudioAvailable ||
            SelectedAudioDevice is not { } device || _audioRenderLifetime is not { } lifetime)
            return false;

        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, token);
        request.CancelAfter(TimeSpan.FromSeconds(7));
        var pose = new HeadTrackingPose();
        _headTrackingActivation = request;
        _earbudHeadPose = pose;
        _spatialOutputId = device.Id;
        IsEarbudSpatialAudioPending = true;
        CancelAccessoryWatch();
        RefreshAccessoryIfDue();
        try
        {
            await pose.FirstSample.Task.WaitAsync(request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (_earbudHeadPose != pose || SelectedAudioDevice != device || !_audioPlayerService.SetHeadTracking(device.Id, pose))
                return false;
            IsEarbudSpatialAudioEnabled = true;
            return true;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
        finally
        {
            if (_headTrackingActivation == request)
            {
                _headTrackingActivation = null;
                IsEarbudSpatialAudioPending = false;
                if (!IsEarbudSpatialAudioEnabled) StopEarbudHeadTracking();
            }
        }
    }

    private void StopEarbudHeadTracking()
    {
        if (_earbudHeadPose is null) return;
        _earbudHeadPose = null;
        _headTrackingActivation?.Cancel();
        _headTrackingActivation = null;
        if (_spatialOutputId is { } outputId) _audioPlayerService.SetHeadTracking(outputId, null);
        _spatialOutputId = null;
        IsEarbudSpatialAudioPending = false;
        IsEarbudSpatialAudioEnabled = false;
        CancelAccessoryWatch();
    }
}
