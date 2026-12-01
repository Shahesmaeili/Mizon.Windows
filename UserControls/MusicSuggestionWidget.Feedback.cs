using Microsoft.UI.Dispatching;
using Mizon.Windows.Common;
using System.Numerics;

namespace Mizon.Windows.UserControls;

public sealed partial class MusicSuggestionWidget
{
    private void BeginCloudLighting(double now)
    {
        _rgbGesture = Lighting?.BeginCloud(this) == true;
        var pulse = _inputFeedback ? _feedback.Begin(now) : MusicSuggestionPulse.Alignment;
        // The native adapter plays the first alignment tap as it accepts the device.
        MarkLightingPulse(pulse, now);
        UpdateCloudLighting(now, (float)_illumination, 0);
        UpdateTimer();
    }

    private void HoldFeedback_Tick(DispatcherQueueTimer sender, object args)
    {
        if (!CanInteract || !_tracking || ActiveSuggestion is not null || _burstStart >= 0) return;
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
        _pulseStart = now;
        _pulseStrength = pulse switch
        {
            MusicSuggestionPulse.Alignment => 0.52f,
            MusicSuggestionPulse.LevelChange => 0.95f,
            _ => 0.32f
        };
    }

    private void EndFeedback(double now)
    {
        _holdFeedback.Stop();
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
        _pulseStart = -1;
    }

    private void UpdateCloudLighting(double now, float illumination, float tension)
    {
        if (!_rgbGesture) return;
        var pulseAge = _pulseStart < 0 ? -1 : now - _pulseStart;
        var pulsing = pulseAge is >= 0 and < MusicCloudLightFrame.PulseDuration;
        var age = _burstStart < 0 || _reduced ? -1 : now - _burstStart;
        var waves = age is >= 0 and < MusicCloudShockwave.Delay + MusicCloudLightFrame.WaveDuration;
        if (!_tracking && !waves && !pulsing)
        {
            EndCloudLighting();
            return;
        }

        var origin = waves ? _burstTip : _spring.At(now).Offset;
        Lighting?.ShowCloud(this, _reduced ? new(Vector2.Zero, 0, _pulseStrength * 0.65f, pulseAge, -1)
            : MusicCloudLightFrame.Sample(origin, illumination, tension, _pulseStrength, pulseAge, age));
    }
}
