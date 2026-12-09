using Mizon.Windows.Infrastructure.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Mizon.Windows.Shell.Search;

public sealed partial class MainSearchBox
{
    private RecognitionRecordButton? _microphoneButton;
    private Flyout? _recognitionFlyout;
    private MusicRecognitionPanel? _recognitionPanel;
    private RecognitionMicrophoneHalo? _recognitionHalo;
    private RecognitionCaptureMode _recognitionMode;
    private bool _recognitionShowing;

    private void AttachMicrophone()
    {
        if (_microphoneButton is not { } button)
            return;
        button.Click += Microphone_Click;
        button.HoldStarted += Microphone_HoldStarted;
        button.HoldLocked += Microphone_HoldLocked;
        button.HoldReleased += Microphone_HoldReleased;
        button.HoldCancelled += DismissRecognition;
        LocalizationService.Current.PropertyChanged += RecognitionLanguageChanged;
        UpdateMicrophoneLabel();
    }

    private void DetachMicrophone()
    {
        if (_microphoneButton is { } button)
        {
            button.Click -= Microphone_Click;
            button.HoldStarted -= Microphone_HoldStarted;
            button.HoldLocked -= Microphone_HoldLocked;
            button.HoldReleased -= Microphone_HoldReleased;
            button.HoldCancelled -= DismissRecognition;
            button.ResetHold();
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
            panel.CaptureMeterChanged -= RecognitionMeterChanged;
            _recognitionPanel = null;
        }
        _recognitionShowing = false;
        _recognitionHalo?.Dispose();
        _recognitionHalo = null;
    }

    private void RecognitionLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args) =>
        UpdateMicrophoneLabel();

    private void UpdateMicrophoneLabel()
    {
        if (_microphoneButton is not { } button)
            return;
        var label = LocalizationService.Current.GetString("MusicRecognition/Search");
        var hint = LocalizationService.Current.GetString("MusicRecognition/RecordingHint");
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetHelpText(button, hint);
        ToolTipService.SetToolTip(button, hint);
    }

    private async void Microphone_Click(object sender, RoutedEventArgs args)
    {
        if (_recognitionShowing || _microphoneButton is not { } button)
            return;

        PrepareRecognition(button);
        _recognitionMode = RecognitionCaptureMode.HandsFree;
        var recording = _recognitionPanel!.StartAsync(_recognitionMode);
        ShowRecognition(button);
        await recording;
    }

    private async void Microphone_HoldStarted()
    {
        if (_recognitionShowing || _microphoneButton is not { } button)
            return;

        PrepareRecognition(button);
        _recognitionMode = RecognitionCaptureMode.Holding;
        await _recognitionPanel!.StartAsync(_recognitionMode);
    }

    private void Microphone_HoldLocked()
    {
        _recognitionMode = RecognitionCaptureMode.Locked;
        _recognitionPanel?.SetLocked();
        _recognitionHalo?.SetMode(_recognitionMode);
    }

    private void Microphone_HoldReleased(bool locked)
    {
        if (_recognitionShowing || _recognitionPanel is not { } panel || _microphoneButton is not { } button)
            return;
        if (!locked)
        {
            _recognitionMode = RecognitionCaptureMode.Finishing;
            panel.FinishCapture();
        }
        ShowRecognition(button);
    }

    private void PrepareRecognition(RecognitionRecordButton button)
    {
        CloseResults();
        if (_recognitionFlyout is null)
        {
            _recognitionPanel = new MusicRecognitionPanel();
            _recognitionPanel.ResultChosen += RecognitionResultChosen;
            _recognitionPanel.DismissRequested += DismissRecognition;
            _recognitionPanel.CaptureMeterChanged += RecognitionMeterChanged;
            _recognitionHalo = new RecognitionMicrophoneHalo(button);
            _recognitionFlyout = new Flyout { Content = _recognitionPanel, Placement = FlyoutPlacementMode.Bottom };
            _recognitionFlyout.Opened += Recognition_Opened;
            _recognitionFlyout.Closed += Recognition_Closed;
        }
    }

    private void ShowRecognition(RecognitionRecordButton button)
    {
        if (XamlRoot is { } root) FitRecognitionPanel(root);
        _recognitionShowing = true;
        _recognitionFlyout!.ShowAt(button);
    }

    private void RecognitionMeterChanged(RecognitionLevelMeter? meter) =>
        _recognitionHalo?.Present(meter, _recognitionMode);

    private void FitRecognitionPanel(XamlRoot root)
    {
        if (_recognitionPanel is not { } panel)
            return;
        var available = root.Size;
        panel.Width = Math.Clamp(available.Width - 48, 180, 328);
        panel.MaxHeight = Math.Clamp(available.Height - 122, 132, 385);
    }

    private void Recognition_Opened(object? sender, object args) => _recognitionPanel?.FocusPrimary();

    private void Recognition_Closed(object? sender, object args)
    {
        _recognitionShowing = false;
        _recognitionPanel?.EndPresentation();
        _recognitionHalo?.Dispose();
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
        _microphoneButton?.ResetHold();
        _recognitionPanel?.EndPresentation();
        _recognitionHalo?.Dispose();
        _recognitionFlyout?.Hide();
    }
}
