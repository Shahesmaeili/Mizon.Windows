using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Mizon.Windows.Controls.TrackDetails;
using Mizon.Windows.Services;
using Mizon.Windows.ViewModels;
using Mizon.Windows.ViewModels.Items;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Windows.Foundation;
using Windows.System;
using Symbol = FluentIcons.Common.Symbol;

namespace Mizon.Windows.Pages;

public sealed partial class MusicsPage
{
    private readonly Dictionary<AudioDeviceItemViewModel, RadioButton> _audioOutputItems = [];
    private AudioDeviceItemViewModel? _observedAudioOutput;
    private bool _syncingOutputSlider;
    private bool _audioOutputMenuOpen;
    private bool _audioOutputFocusPending;
    private bool _observingAudioOutputList;
    private XamlRoot? _audioOutputRoot;
    private AudioOutputPopupPlacement? _audioOutputPlacement;
    private bool _restoreAudioOutputFocus;

    private void AudioOutputExpansionRequested(object? sender, bool expand)
    {
        if (!expand)
        {
            _restoreAudioOutputFocus = true;
            AudioOutputPopup.IsOpen = false;
            return;
        }
        if (_audioOutputMenuOpen || !IsMusicDetailsActive || AudioOutputButton.XamlRoot is not { } root) return;

        _audioOutputMenuOpen = true;
        _audioOutputRoot = AudioOutputPopup.XamlRoot = root;
        _audioOutputPlacement = new(action => DispatcherQueue.TryEnqueue(action.Invoke), UpdateOpenAudioOutputLayout);
        _restoreAudioOutputFocus = false;
        root.Changed += AudioOutputRoot_Changed;
        AudioOutputButton.LayoutUpdated += AudioOutputAnchor_LayoutUpdated;
        AudioOutputButton.ActualThemeChanged += AudioOutputAnchor_ThemeChanged;
        DetailsScroller.ViewChanged += AudioOutputScroller_ViewChanged;
        if (!_observingAudioOutputList)
        {
            ViewModel.AudioDevices.CollectionChanged += AudioDevices_CollectionChanged;
            _observingAudioOutputList = true;
        }
        ViewModel.OutputVolumeChangeFailed += AudioOutputVolumeChangeFailed;
        try
        {
            AudioOutputPresenter.RequestedTheme = AudioOutputButton.ActualTheme;
            AudioOutputPresenter.FlowDirection = AudioOutputButton.FlowDirection;
            ViewModel.SetAudioOutputMenuOpen(true);
            SyncAudioOutputMenu();
            SyncSelectedOutputVolume();
            SyncAudioAccessory();
            SetAudioOutputWidthBounds(root);
            ApplyAudioOutputPosition(root);
            AudioOutputPopup.IsOpen = true;
            AudioOutputButton.SetExpanded(AudioOutputPopup.IsOpen);
        }
        finally
        {
            if (!AudioOutputPopup.IsOpen) CloseAudioOutputMenu();
        }
    }

    private void AudioOutputPopup_Closed(object sender, object args)
    {
        if (AudioOutputPopup.IsOpen) return;
        var restoreFocus = _restoreAudioOutputFocus;
        CloseAudioOutputMenu();
        if (restoreFocus && IsMusicDetailsActive && AudioOutputButton.IsLoaded)
            AudioOutputButton.Focus(FocusState.Programmatic);
    }

    private void AudioOutputPopup_Opened(object sender, object args)
    {
        if (!_audioOutputMenuOpen) return;
        // FlyoutBase normally forwards the styled presenter's acrylic after it
        // enters the tree. The standalone windowed Popup needs the same step.
        AudioOutputPopup.SystemBackdrop = AudioOutputPresenter.SystemBackdrop;
        _audioOutputPlacement?.RequestUpdate();
        _audioOutputFocusPending = true;
        FocusAvailableAudioOutput();
        if (_audioOutputFocusPending) AudioOutputPresenter.Focus(FocusState.Programmatic);
    }

    private void AudioOutputPresenter_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.OriginalKey is not (VirtualKey.Escape or VirtualKey.GamepadB or VirtualKey.NavigationCancel)) return;
        args.Handled = true;
        if (!args.KeyStatus.WasKeyDown) AudioOutputExpansionRequested(this, false);
    }

    private void FocusAvailableAudioOutput()
    {
        if (!_audioOutputFocusPending) return;

        var firstChoice = _audioOutputItems.Values.FirstOrDefault(item => item.IsEnabled && item.IsChecked == true)
            ?? _audioOutputItems.Values.FirstOrDefault(item => item.IsEnabled);
        if (firstChoice?.Focus(FocusState.Programmatic) == true ||
            (AudioOutputSlider.IsEnabled && AudioOutputSlider.Focus(FocusState.Programmatic)))
            _audioOutputFocusPending = false;
    }

    private void AudioOutputItem_Loaded(object sender, RoutedEventArgs args) => FocusAvailableAudioOutput();

    private void CloseAudioOutputMenu()
    {
        // A dismissed popup keeps its existing controls. The cached track page
        // releases endpoint references and handlers when it leaves the window.
        if (!_pageActive && _observingAudioOutputList)
        {
            ViewModel.AudioDevices.CollectionChanged -= AudioDevices_CollectionChanged;
            _observingAudioOutputList = false;
            foreach (var device in _audioOutputItems.Keys.ToArray())
                RemoveAudioOutputRow(device);
        }
        if (!_audioOutputMenuOpen) return;

        _audioOutputMenuOpen = false;
        _audioOutputPlacement?.Close();
        _audioOutputPlacement = null;
        _earbudSpatialAction++;
        _audioOutputFocusPending = false;
        _restoreAudioOutputFocus = false;
        AudioOutputButton.SetExpanded(false);
        AudioOutputButton.LayoutUpdated -= AudioOutputAnchor_LayoutUpdated;
        AudioOutputButton.ActualThemeChanged -= AudioOutputAnchor_ThemeChanged;
        DetailsScroller.ViewChanged -= AudioOutputScroller_ViewChanged;
        if (_audioOutputRoot is not null) _audioOutputRoot.Changed -= AudioOutputRoot_Changed;
        _audioOutputRoot = null;
        ViewModel.SetAudioOutputMenuOpen(false);
        AudioOutputDiscoveryProgress.IsActive = false;
        AudioOutputVolumeProgress.IsActive = false;
        AudioOutputVolumeWriteProgress.IsActive = false;
        EarbudCommandProgress.IsActive = false;
        EarbudSpatialProgress.IsActive = false;
        EarbudActionHint.Visibility = Visibility.Collapsed;
        ViewModel.OutputVolumeChangeFailed -= AudioOutputVolumeChangeFailed;
        foreach (var item in _audioOutputItems.Values)
            ((AudioOutputRow)item.Content).ShowSwitchProgress(false);
    }

    private void AudioDevices_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (args.Action is NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Replace or NotifyCollectionChangedAction.Reset)
            foreach (var device in _audioOutputItems.Keys.Where(device => !ViewModel.AudioDevices.Contains(device)).ToArray())
                RemoveAudioOutputRow(device);
        SyncAudioOutputMenu();
    }

    private void RemoveAudioOutputRow(AudioDeviceItemViewModel device)
    {
        if (!_audioOutputItems.Remove(device, out var item)) return;
        device.PropertyChanged -= AudioDevice_PropertyChanged;
        item.Click -= AudioOutputItem_Click;
        item.Loaded -= AudioOutputItem_Loaded;
        ((AudioOutputRow)item.Content).ShowSwitchProgress(false);
        if (_pageActive && _audioOutputMenuOpen && item.XamlRoot is { } root && ReferenceEquals(FocusManager.GetFocusedElement(root), item))
            _audioOutputFocusPending = true;
        AudioOutputItemsPanel.Children.Remove(item);
    }

    private void AudioDevice_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!_audioOutputMenuOpen || args.PropertyName is not (nameof(AudioDeviceItemViewModel.Title) or
            nameof(AudioDeviceItemViewModel.OutputVolume) or nameof(AudioDeviceItemViewModel.Telemetry) or
            nameof(AudioDeviceItemViewModel.AccessoryDetails)))
            return;

        if (sender is AudioDeviceItemViewModel device && _audioOutputItems.TryGetValue(device, out var item))
            UpdateAudioOutputItem(device, item);
    }

    private void SyncAudioOutputMenu()
    {
        if (!_audioOutputMenuOpen) return;

        var menu = AudioOutputItemsPanel.Children;
        var empty = ViewModel.AudioDevices.Count == 0;
        var discovering = empty && !ViewModel.IsAudioDeviceListReady;
        AudioOutputDiscoveryProgress.IsActive = discovering;
        AudioOutputDiscoveryProgress.Visibility = discovering ? Visibility.Visible : Visibility.Collapsed;
        NoAudioOutputsText.Visibility = empty && !discovering ? Visibility.Visible : Visibility.Collapsed;

        foreach (var device in ViewModel.AudioDevices)
        {
            if (!_audioOutputItems.TryGetValue(device, out var item))
            {
                item = new RadioButton
                {
                    Tag = device,
                    Content = new AudioOutputRow(),
                    GroupName = "MizonTrackAudioOutputs",
                    UseSystemFocusVisuals = true,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Margin = new Thickness(0, 4, 0, 4),
                    MinHeight = 36
                };
                item.Click += AudioOutputItem_Click;
                item.Loaded += AudioOutputItem_Loaded;
                device.PropertyChanged += AudioDevice_PropertyChanged;
                _audioOutputItems.Add(device, item);
                menu.Add(item);
            }
            UpdateAudioOutputItem(device, item);
        }
        _audioOutputPlacement?.RequestUpdate();
        FocusAvailableAudioOutput();
    }

    private void AudioOutputRoot_Changed(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (!sender.IsHostVisible) { AudioOutputPopup.IsOpen = false; return; }
        _audioOutputPlacement?.RequestUpdate();
    }

    private void AudioOutputAnchor_LayoutUpdated(object? sender, object args)
    {
        // The layout notification is global. Read the anchor here to detect
        // moves without a resize, but never mutate popup layout in this pass.
        if (!AudioOutputPopup.IsOpen || _audioOutputRoot is not { } root || AudioOutputButton.XamlRoot != root) return;
        var (x, y) = GetAudioOutputPosition(root);
        if (!AudioOutputPopupPlacement.SamePixel(x, AudioOutputPopup.HorizontalOffset, root.RasterizationScale) ||
            !AudioOutputPopupPlacement.SamePixel(y, AudioOutputPopup.VerticalOffset, root.RasterizationScale))
            _audioOutputPlacement?.RequestUpdate();
    }
    private void AudioOutputAnchor_ThemeChanged(FrameworkElement sender, object args) =>
        AudioOutputPresenter.RequestedTheme = sender.ActualTheme;
    private void AudioOutputScroller_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs args) => _audioOutputPlacement?.RequestUpdate();
    private void AudioOutputPresenter_SizeChanged(object sender, SizeChangedEventArgs args) => _audioOutputPlacement?.RequestUpdate();

    private void UpdateOpenAudioOutputLayout()
    {
        if (!AudioOutputPopup.IsOpen || _audioOutputRoot is not { } root || AudioOutputButton.XamlRoot != root) return;
        SetAudioOutputWidthBounds(root);
        ApplyAudioOutputPosition(root);
    }

    private (double X, double Y) GetAudioOutputPosition(XamlRoot root)
    {
        var bounds = AudioOutputButton.TransformToVisual(null).TransformBounds(
            new Rect(0, 0, AudioOutputButton.ActualWidth, AudioOutputButton.ActualHeight));
        var width = AudioOutputPresenter.ActualWidth > 0 ? AudioOutputPresenter.ActualWidth : AudioOutputMenuPanel.MinWidth;
        return AudioOutputPopupPlacement.Below(bounds.X, bounds.Bottom, bounds.Width, width, root.Size.Width, root.RasterizationScale);
    }

    private void ApplyAudioOutputPosition(XamlRoot root)
    {
        var (x, y) = GetAudioOutputPosition(root);
        if (!AudioOutputPopupPlacement.SamePixel(x, AudioOutputPopup.HorizontalOffset, root.RasterizationScale))
            AudioOutputPopup.HorizontalOffset = x;
        if (!AudioOutputPopupPlacement.SamePixel(y, AudioOutputPopup.VerticalOffset, root.RasterizationScale))
            AudioOutputPopup.VerticalOffset = y;
    }

    private void SetAudioOutputWidthBounds(XamlRoot root)
    {
        var maximum = Math.Clamp(root.Size.Width - 40, 0, 640);
        var minimum = Math.Min(maximum, ViewModel.SelectedAudioDevice?.Endpoint.HasSeparateEarbudBatteries == true ? 328 : 252);
        if (AudioOutputMenuPanel.MinWidth != minimum) AudioOutputMenuPanel.MinWidth = minimum;
        if (AudioOutputMenuPanel.MaxWidth != maximum) AudioOutputMenuPanel.MaxWidth = maximum;
    }

    private void ApplyAudioMenuLanguage(Control item)
    {
        item.Language = Localization.LanguageTag;
        item.FontFamily = Localization.TextFontFamily;
    }

    private void UpdateAudioOutputItem(AudioDeviceItemViewModel device, RadioButton item)
    {
        item.IsChecked = ViewModel.SelectedAudioDevice?.Id == device.Id;
        ApplyAudioMenuLanguage(item);
        var row = (AudioOutputRow)item.Content;
        var switching = ViewModel.PendingAudioDevice == device;
        row.ShowSwitchProgress(switching);
        AutomationProperties.SetName(item, row.UpdateLabels(device, Localization));
        AutomationProperties.SetItemStatus(item, switching ? Text("AudioOutputSwitching") : string.Empty);
    }

    private string OutputStateLabel(AudioEndpointVolumeState state) =>
        state.IsMuted ? Text("AudioOutputMuted") : state.Percentage == 0 ? Text("AudioOutputSilent") :
            Localization.Format("MusicDetails/AudioOutputVolume", state.Percentage);

    private void ObserveSelectedAudioOutput()
    {
        UnobserveSelectedAudioOutput();
        _observedAudioOutput = ViewModel.SelectedAudioDevice;
        if (_observedAudioOutput is not null)
            _observedAudioOutput.PropertyChanged += SelectedAudioOutput_PropertyChanged;
        SyncSelectedOutputVolume();
        if (_audioOutputMenuOpen) EarbudActionHint.Visibility = Visibility.Collapsed;
        SyncAudioAccessory();
    }

    private void UnobserveSelectedAudioOutput()
    {
        if (_observedAudioOutput is not null)
            _observedAudioOutput.PropertyChanged -= SelectedAudioOutput_PropertyChanged;
        _observedAudioOutput = null;
    }

    private void SelectedAudioOutput_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(AudioDeviceItemViewModel.OutputVolume) or nameof(AudioDeviceItemViewModel.IsVolumeUnavailable))
            SyncSelectedOutputVolume();
        if (args.PropertyName is nameof(AudioDeviceItemViewModel.AccessoryDetails) or nameof(AudioDeviceItemViewModel.DisplayCaseCharge)
            or nameof(AudioDeviceItemViewModel.DisplayCaseIsCharging) or nameof(AudioDeviceItemViewModel.Telemetry)
            or nameof(AudioDeviceItemViewModel.OutputVolume))
            SyncAudioAccessory();
    }

    private void SyncSelectedOutputVolume()
    {
        var state = _observedAudioOutput?.OutputVolume;
        var silent = state is { IsSilent: true };
        var alert = silent ? OutputStateLabel(state!.Value) : string.Empty;
        AudioOutputWarning.Text = alert;
        AudioOutputWarning.Visibility = silent ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(AudioOutputButton, silent ? $"{Text("AudioOutput")} · {alert}" : Text("AudioOutput"));

        if (!_audioOutputMenuOpen) return;

        _syncingOutputSlider = true;
        try
        {
            var pending = _observedAudioOutput is { IsVolumeUnavailable: false } && !state.HasValue;
            var requestedVolume = ViewModel.PendingAudioOutputVolume;
            var writing = requestedVolume.HasValue;
            AudioOutputVolumeSection.Visibility = _observedAudioOutput is null ? Visibility.Collapsed : Visibility.Visible;
            AudioOutputVolumeProgress.IsActive = pending;
            AudioOutputVolumeProgress.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
            AudioOutputSlider.IsEnabled = state.HasValue && !ViewModel.IsAudioDeviceSwitchPending;
            AudioOutputSliderSlot.Visibility = state.HasValue || pending ? Visibility.Visible : Visibility.Collapsed;
            AudioOutputSlider.Visibility = state.HasValue ? Visibility.Visible : Visibility.Collapsed;
            AudioOutputVolumeTag.Visibility = state.HasValue ? Visibility.Visible : Visibility.Collapsed;
            AudioOutputVolumeWriteProgress.IsActive = writing;
            AudioOutputVolumeWriteProgress.Visibility = writing ? Visibility.Visible : Visibility.Collapsed;
            AudioOutputVolumeIcon.Opacity = writing ? 0 : 1;
            AutomationProperties.SetItemStatus(AudioOutputSlider, writing ? Text("AudioOutputVolumeApplying") : string.Empty);
            if (state is { } current)
            {
                var displayedVolume = requestedVolume ?? current.Percentage;
                AudioOutputSlider.Value = displayedVolume;
                AudioOutputVolumeIcon.Symbol = silent ? Symbol.SpeakerMute : Symbol.Speaker2;
                AudioOutputSelectedPercent.Text = Localization.Format("MusicDetails/AudioOutputPercent", displayedVolume);
                ToolTipService.SetToolTip(AudioOutputVolumeTag, writing ? Text("AudioOutputVolumeApplying") : OutputStateLabel(current));
            }
            AudioOutputVolumeHint.Text = _observedAudioOutput?.IsVolumeUnavailable == true ? Text("AudioOutputVolumeUnavailable") : alert;
            AudioOutputVolumeHint.Visibility = string.IsNullOrEmpty(AudioOutputVolumeHint.Text) ? Visibility.Collapsed : Visibility.Visible;
        }
        finally { _syncingOutputSlider = false; }
    }

    private void AudioOutputSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs args)
    {
        if (!_audioOutputMenuOpen || _syncingOutputSlider || !AudioOutputSlider.IsEnabled) return;

        var percentage = (int)Math.Round(args.NewValue);
        AudioOutputSelectedPercent.Text = Localization.Format("MusicDetails/AudioOutputPercent", percentage);
        ToolTipService.SetToolTip(AudioOutputVolumeTag, Localization.Format("MusicDetails/AudioOutputVolume", percentage));
        ViewModel.QueueSelectedOutputVolume(percentage);
    }

    private void AudioOutputVolumeChangeFailed(object? sender, EventArgs args)
    {
        if (!_audioOutputMenuOpen) return;

        SyncSelectedOutputVolume();
        AudioOutputVolumeHint.Text = Text("AudioOutputVolumeFailed");
        AudioOutputVolumeHint.Visibility = Visibility.Visible;
    }

    private async void AudioOutputItem_Click(object sender, RoutedEventArgs args)
    {
        if (!IsMusicDetailsActive || sender is not RadioButton { Tag: AudioDeviceItemViewModel device }) return;
        if (ViewModel.IsAudioDeviceSwitchPending)
        {
            SyncAudioOutputMenu();
            return;
        }

        var musicId = MusicPublicId;
        _airPodsRouteSetup?.Cancel();
        if (!await Services.AirPods.AirPodsPlaybackRoute.StopForUserSelectionAsync(device.Id))
            await ShowRadioRestoreFailureAsync();
        if (!IsMusicDetailsActive || MusicPublicId != musicId) return;
        if (!await ViewModel.SelectAudioDeviceAsync(device) && IsMusicDetailsActive && MusicPublicId == musicId &&
            ViewModel.AudioDevices.Contains(device))
            ((App)Application.Current).Services.GetRequiredService<TeachingTipService>()
                .ShowMessage(Text("AudioOutput"), Text("AudioOutputFailed"), Text("Dismiss"));
    }

    private void TrackDetailsLanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(LocalizationService.Revision)) return;
        RefreshTrackTitle();
        RefreshTrackDownloadButton();
        RefreshTrackAudience();
        SyncAudioOutputMenu();
        SyncSelectedOutputVolume();
        SyncAudioAccessory();
        if (CommentNavigationNotice.IsOpen && _commentNoticeKey is { } key)
            CommentNavigationNotice.Message = Text(key);
        ApplyDiscussionComposerLanguage();

        foreach (var item in MusicPlaylistsMenuFlyout.Items.OfType<MenuFlyoutItem>())
        {
            ApplyAudioMenuLanguage(item);
            if (item.DataContext is MusicPlaylistItemViewModel playlist)
                playlist.RefreshLanguage();
        }
    }
}
