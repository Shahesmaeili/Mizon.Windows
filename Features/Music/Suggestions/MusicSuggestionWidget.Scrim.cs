using Microsoft.UI.Xaml;

namespace Mizon.Windows.Features.Music.Suggestions;

public sealed partial class MusicSuggestionWidget
{
    private double _scrimStart = -1;
    private double _scrimFrom;
    private bool _scrimOpening;

    private void ShowScrim()
    {
        if (_reduced)
        {
            _scrimStart = -1;
            ResultScrim.Opacity = 1;
            return;
        }

        _scrimOpening = true;
        _scrimFrom = ResultScrim.Opacity;
        _scrimStart = Time;
    }

    private void HideScrim()
    {
        if (_reduced || ResultScrim.Opacity <= 0)
        {
            FinishScrim();
            return;
        }

        _scrimOpening = false;
        _scrimFrom = ResultScrim.Opacity;
        _scrimStart = Time;
    }

    private void AdvanceScrim(double now)
    {
        if (_scrimStart < 0) return;
        var progress = Math.Clamp((now - _scrimStart) / (_scrimOpening ? 0.38 : 0.23), 0, 1);
        var target = _scrimOpening ? 1 : 0;
        ResultScrim.Opacity = _scrimFrom + (target - _scrimFrom) * MusicCloudBurst.Smooth(progress);
        if (progress < 1) return;
        _scrimStart = -1;
        if (!_scrimOpening) FinishScrim();
    }

    private void FinishScrim()
    {
        if (ResultParking is null) return;
        _scrimStart = -1;
        if (IsSuggestionOpen)
        {
            ResultScrim.Opacity = 1;
            return;
        }

        ResultScrim.Opacity = 0;
        ResultLayer.Visibility = Visibility.Collapsed;
        OverlayHost?.Children.Remove(ResultLayer);
    }
}
