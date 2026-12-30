using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using System.Numerics;

namespace Mizon.Windows.Features.Music.Suggestions;

public sealed partial class MusicSuggestionWidget
{
    private MusicSuggestionAudio? _sound;

    private void PrepareSuggestion(object sender, RoutedEventArgs args)
    {
        if (!CanInteract || !_inViewport) return;
        (_sound ??= new(DispatcherQueue)).Prepare();
        if (ResultParking is null && !_prepareQueued)
            _prepareQueued = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                _prepareQueued = false;
                if (CanInteract && _inViewport) EnsureResultView();
            });
    }

    private void PlaySuggestionSound(MusicSuggestionSoundCue cue, float strength = 1, bool center = false)
    {
        if (!CanInteract || !_inViewport) return;
        var sound = _sound ??= new(DispatcherQueue);
        if (center) sound.SetPan(0);
        sound.Play(cue, strength);
    }

    private void UpdateSuggestionPan(Vector2 pointer) =>
        _sound?.SetPan((pointer.X - _press.X) / (float)(MusicSuggestionPull.ActivationDistance * 0.68));

    private void UpdateSuggestionSound(double now, MusicCloudSpring.Sample spring)
    {
        if (!_tracking || _burstStart >= 0 || _sound is null) return;
        var radius = MusicCloudProjection.ProjectionRadius(now, _activity?.Motion.Energy ?? 0);
        _sound.SetPull((float)_pull.Strength, spring.Velocity.Length() / 810, (float)((radius - 38) / 13));
    }

    private void BeginCloudLighting(double now)
    {
        _rgbGesture = Lighting?.BeginCloud(this) == true;
        _lightingReleased = -1;
        var pulse = _inputFeedback ? _feedback.Begin(now) : MusicSuggestionPulse.Alignment;
        // The native adapter plays the first alignment tap as it accepts the device.
        MarkLightingPulse(pulse, now);
        UpdateCloudLighting(now, (float)_illumination, 0, _spring.At(now).Offset);
        UpdateRendering();
    }

    private void HoldFeedback_Tick(DispatcherQueueTimer sender, object args)
    {
        if (!CanInteract || !_tracking || IsSuggestionOpen || _burstStart >= 0) return;
        var now = Time;
        ApplyFeedback(_feedback.Hold(now), now);
    }

    private void ApplyFeedback(MusicSuggestionPulse pulse, double now)
    {
        if (pulse == MusicSuggestionPulse.None) return;
        _haptics.Send(pulse);
        MarkLightingPulse(pulse, now);
    }

    private void MarkLightingPulse(MusicSuggestionPulse pulse, double now)
    {
        if (!_rgbGesture || pulse == MusicSuggestionPulse.None) return;
        var strength = pulse switch
        {
            MusicSuggestionPulse.Alignment => 0.52f,
            MusicSuggestionPulse.LevelChange => 0.95f,
            _ => 0.32f
        };
        // Closely spaced movement ticks feed one light pulse. The tear can still
        // accent the wave immediately while the haptics keep their own cadence.
        if (_pulseStart >= 0 && now - _pulseStart < 0.18 && strength <= _pulseStrength) return;
        _pulseStart = now;
        _pulseStrength = strength;
    }

    private void EndFeedback(double now)
    {
        _holdFeedback.Stop();
        if (_rgbGesture) _lightingReleased = now;
        if (!_inputFeedback) return;
        _inputFeedback = false;
        var pulse = _feedback.End();
        _haptics.End(pulse);
        MarkLightingPulse(pulse, now);
    }

    private void CancelFeedback()
    {
        _holdFeedback.Stop();
        _inputFeedback = false;
        _feedback = default;
        _haptics.Stop();
        EndCloudLighting();
    }

    private void EndCloudLighting()
    {
        if (_rgbGesture) Lighting?.EndCloud(this);
        _rgbGesture = false;
        _pulseStart = _lightingReleased = -1;
    }

    private void UpdateCloudLighting(double now, float illumination, float tension, Vector2 springOffset)
    {
        if (!_rgbGesture) return;
        var pulseAge = _pulseStart < 0 ? -1 : now - _pulseStart;
        var pulsing = pulseAge is >= 0 and < MusicCloudLightFrame.PulseDuration + MusicCloudLightFrame.SettleDuration;
        var age = _burstStart < 0 || _reduced ? -1 : now - _burstStart;
        var waves = age is >= 0 and < MusicCloudShockwave.Delay + MusicCloudLightFrame.WaveDuration + MusicCloudLightFrame.SettleDuration;
        var releasing = _lightingReleased >= 0 && now - _lightingReleased < 0.62;
        if (!_tracking && !waves && !pulsing && !releasing)
        {
            EndCloudLighting();
            return;
        }

        var origin = waves ? _burstTip : springOffset;
        if (_lightingReleased >= 0)
        {
            var fade = 1 - MusicCloudBurst.Smooth(System.Math.Clamp((now - _lightingReleased) / 0.42, 0, 1));
            illumination = 0.42f + (illumination - 0.42f) * (float)fade;
        }
        Lighting?.ShowCloud(this, _reduced ? new(Vector2.Zero, 0, _pulseStrength * 0.65f, pulseAge, -1)
            : MusicCloudLightFrame.Sample(origin, illumination, tension, _pulseStrength, pulseAge, age));
    }
}
