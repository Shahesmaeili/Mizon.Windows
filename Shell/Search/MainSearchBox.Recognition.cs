using Mizon.Windows.Infrastructure.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Mizon.Windows.Shell.Search;

public sealed partial class MainSearchBox
{
    private Button? _microphoneButton;
    private Flyout? _recognitionFlyout;
    private MusicRecognitionPanel? _recognitionPanel;

    private void AttachMicrophone()
    {
        if (_microphoneButton is not { } button)
            return;
        button.Click += Microphone_Click;
        LocalizationService.Current.PropertyChanged += RecognitionLanguageChanged;
        UpdateMicrophoneLabel();
    }

    private void DetachMicrophone()
    {
        if (_microphoneButton is { } button)
        {
            button.Click -= Microphone_Click;
            LocalizationService.Current.PropertyChanged -= RecognitionLanguageChanged;
        }
        if (_recognitionFlyout is { } flyout)
        {
            flyout.Opened -= Recognition_Opened;
            flyout.Closed -= Recognition_Closed;
            flyout.Hide();
            _recognitionFlyout = null;
        }
        if (_recognitionPanel is { } panel)
        {
            panel.EndPresentation();
            panel.ResultChosen -= RecognitionResultChosen;
            panel.DismissRequested -= DismissRecognition;
            _recognitionPanel = null;
        }
    }

    private void RecognitionLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args) =>
        UpdateMicrophoneLabel();

    private void UpdateMicrophoneLabel()
    {
        if (_microphoneButton is not { } button)
            return;
        var label = LocalizationService.Current.GetString("MusicRecognition/Search");
        AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
    }

    private void Microphone_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not Button button)
            return;
        CloseResults();
        if (_recognitionFlyout is null)
        {
            _recognitionPanel = new MusicRecognitionPanel();
            _recognitionPanel.ResultChosen += RecognitionResultChosen;
            _recognitionPanel.DismissRequested += DismissRecognition;
            _recognitionFlyout = new Flyout { Content = _recognitionPanel, Placement = FlyoutPlacementMode.Bottom };
            _recognitionFlyout.Opened += Recognition_Opened;
            _recognitionFlyout.Closed += Recognition_Closed;
        }

        if (XamlRoot is { } root) FitRecognitionPanel(root);
        _recognitionFlyout.ShowAt(button);
    }

    private void FitRecognitionPanel(XamlRoot root)
    {
        if (_recognitionPanel is not { } panel)
            return;
        var available = root.Size;
        panel.Width = Math.Clamp(available.Width - 48, 180, 328);
        panel.MaxHeight = Math.Clamp(available.Height - 122, 132, 385);
    }

    private async void Recognition_Opened(object? sender, object args)
    {
        if (_recognitionPanel is { } panel)
            await panel.StartAsync();
    }

    private void Recognition_Closed(object? sender, object args)
    {
        _recognitionPanel?.EndPresentation();
    }

    private void RecognitionResultChosen(RecognitionTrackRow track)
    {
        _recognitionPanel?.EndPresentation();
        DismissRecognition();
        ResultInvoked?.Invoke(this, new MainSearchMusicItemViewModel
        {
            PublicId = track.PublicId, Title = track.OriginalTitle, PersianTitle = track.PersianTitle,
        });
    }

    private void DismissRecognition()
    {
        _recognitionPanel?.EndPresentation();
        _recognitionFlyout?.Hide();
    }
}
