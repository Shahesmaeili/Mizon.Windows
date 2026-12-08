using System.Runtime.InteropServices;
using Windows.Devices.Haptics;
using Windows.Foundation.Metadata;

namespace Mizon.Windows.Features.Music.Suggestions;

/// <summary>Holds the input device selected at the start of one pointer gesture.</summary>
internal sealed class MusicSuggestionHaptics
{
    private SimpleHapticsController? _controller;
    private SimpleHapticsControllerFeedback? _alignment;
    private SimpleHapticsControllerFeedback? _generic;
    private SimpleHapticsControllerFeedback? _level;
    private static readonly Lazy<bool> ApiPresent = new(() =>
        ApiInformation.IsTypePresent("Windows.Devices.Haptics.InputHapticsManager"));

    internal void Begin()
    {
        try
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100) || !ApiPresent.Value
                || !InputHapticsManager.IsSupported() || !InputHapticsManager.IsHapticDevicePresent())
                return;

            var manager = InputHapticsManager.GetForCurrentThread();
            if (manager.CurrentHapticsControllerDeviceType is not (HapticDeviceType.Touchpad or HapticDeviceType.Mouse)
                || manager.CurrentHapticsController is not { } controller
                || !manager.TrySendHapticWaveform(KnownSimpleHapticsControllerWaveforms.Align, 0))
                return;

            _controller = controller;
            // Keep the accepted device during a stationary hold, when the manager may no
            // longer route single pulses because there has been no recent pointer input.
            var feedback = controller.SupportedFeedback;
            _generic = Find(feedback, KnownSimpleHapticsControllerWaveforms.Hover)
                ?? Find(feedback, KnownSimpleHapticsControllerWaveforms.Step);
            _alignment = Find(feedback, KnownSimpleHapticsControllerWaveforms.Align) ?? _generic;
            _level = Find(feedback, KnownSimpleHapticsControllerWaveforms.Collide) ?? _alignment;
        }
        catch (Exception exception) when (IsDeviceError(exception)) { Clear(); }
    }

    internal void Send(MusicSuggestionPulse pulse)
    {
        var feedback = pulse switch
        {
            MusicSuggestionPulse.Alignment => _alignment,
            MusicSuggestionPulse.Generic => _generic,
            MusicSuggestionPulse.LevelChange => _level,
            _ => null
        };
        if (feedback is null) return;
        try { _controller?.SendHapticFeedback(feedback); }
        catch (Exception exception) when (IsDeviceError(exception)) { Clear(); }
    }

    internal void End(MusicSuggestionPulse pulse)
    {
        Send(pulse);
        Clear();
    }

    internal void Stop()
    {
        try { _controller?.StopFeedback(); }
        catch (Exception exception) when (IsDeviceError(exception)) { }
        finally { Clear(); }
    }

    private void Clear()
    {
        _controller = null;
        _alignment = _generic = _level = null;
    }

    private static SimpleHapticsControllerFeedback? Find(
        System.Collections.Generic.IReadOnlyList<SimpleHapticsControllerFeedback> available, ushort waveform)
    {
        foreach (var feedback in available)
            if (feedback.Waveform == waveform) return feedback;
        return null;
    }

    private static bool IsDeviceError(Exception exception) =>
        exception is COMException or InvalidOperationException or UnauthorizedAccessException or NotSupportedException;
}
