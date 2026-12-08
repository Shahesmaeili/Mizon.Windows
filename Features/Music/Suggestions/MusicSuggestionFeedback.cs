
using System;
namespace Mizon.Windows.Features.Music.Suggestions;

internal enum MusicSuggestionPulse
{
    None,
    Alignment,
    Generic,
    LevelChange
}

// Matches MusicSuggestionFeedback on macOS, with a monotonic timestamp in seconds.
internal struct MusicSuggestionFeedback
{
    private float _strength;
    private int _step;
    private double _lastPulse;

    internal MusicSuggestionPulse Begin(double time)
    {
        this = default;
        _lastPulse = time;
        return MusicSuggestionPulse.Alignment;
    }

    internal MusicSuggestionPulse Move(double strength, double time)
    {
        _strength = (float)strength;
        var next = (int)(MathF.Pow(Math.Clamp(_strength, 0, 1), 1.6f) * 14);
        if (next == _step) return MusicSuggestionPulse.None;
        _step = next;
        if (time - _lastPulse <= 0.03) return MusicSuggestionPulse.None;
        _lastPulse = time;
        return MusicSuggestionPulse.Alignment;
    }

    internal MusicSuggestionPulse Hold(double time)
    {
        if (_strength is <= 0.45f or >= 1) return MusicSuggestionPulse.None;
        var interval = 0.42 - 0.34 * ((_strength - 0.45f) / 0.55f);
        if (time - _lastPulse < interval) return MusicSuggestionPulse.None;
        _lastPulse = time;
        return MusicSuggestionPulse.Generic;
    }

    internal MusicSuggestionPulse Tear(double time)
    {
        this = default;
        _lastPulse = time;
        return MusicSuggestionPulse.LevelChange;
    }

    internal MusicSuggestionPulse End()
    {
        var pulse = _strength is > 0.15f and < 1 ? MusicSuggestionPulse.Generic : MusicSuggestionPulse.None;
        this = default;
        return pulse;
    }
}
