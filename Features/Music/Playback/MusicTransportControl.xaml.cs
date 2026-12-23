using Mizon.Windows.Features.Music.Details;
using Mizon.Windows.Features.Music.Library;
using Microsoft.Extensions.DependencyInjection;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Infrastructure.Localization;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using System.Numerics;

namespace Mizon.Windows.Features.Music.Playback;

public sealed partial class MusicTransportControl : UserControl
{
    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(
        nameof(Model), typeof(MusicPageViewModel), typeof(MusicTransportControl), new PropertyMetadata(null, OnModelChanged));

    public MusicPageViewModel? Model
    {
        get => (MusicPageViewModel?)GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    private static void OnModelChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var control = (MusicTransportControl)sender;
        if (control.IsLoaded && args.NewValue is MusicPageViewModel model)
            model.SetWaveformTransportProgress(control.PlaybackGlyph.Progress);
        control.RefreshQueueButtons();
    }

    internal void SetNextAccent(Microsoft.UI.Xaml.Media.Brush brush) => NextTrackAccentBorder.BorderBrush = brush;

    private void OnMorphProgress(float value) => Model?.SetWaveformTransportProgress(value);

    private TimeSpan PlaybackMorphDuration => MusicTransportMotion.TransitionDuration;

    public LocalizationService Localization => LocalizationService.Current;
    private MusicPlaylistPlaybackService? _queue;
    private CompositionGeometricClip? _clip;
    private CompositionPathGeometry? _path;
    private CanvasGeometry? _notchedSurface;

    public MusicTransportControl()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private string PlaybackLabel(bool playing, int revision) =>
        Localization.GetString(playing ? "MusicDetails/Pause" : "MusicDetails/Play", revision);

    private string RepeatLabel(AudioPlayeRepeatMode mode, int revision) => Localization.GetString(mode switch
    {
        AudioPlayeRepeatMode.RepeatOne => "MusicDetails/RepeatOne",
        AudioPlayeRepeatMode.RepeatAll => "MusicDetails/RepeatAll",
        _ => "MusicDetails/RepeatOff"
    }, revision);

    private FluentIcons.Common.Symbol RepeatSymbol(AudioPlayeRepeatMode mode) => mode switch
    {
        AudioPlayeRepeatMode.RepeatOne => FluentIcons.Common.Symbol.ArrowRepeat1,
        AudioPlayeRepeatMode.RepeatAll => FluentIcons.Common.Symbol.ArrowRepeatAll,
        _ => FluentIcons.Common.Symbol.ArrowRepeatAllOff
    };

    private void Repeat_Click(object sender, RoutedEventArgs args) => Model?.CycleRepeatMode();

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        PlaybackGlyph.ProgressChanged += OnMorphProgress;
        OnMorphProgress(PlaybackGlyph.Progress);
        _queue = ((App)App.Current).Services.GetRequiredService<MusicPlaylistPlaybackService>();
        _queue.PlaybackNavigationChanged += QueueNavigationChanged;
        RefreshQueueButtons();
        if (_clip is not null) return;
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(PlaybackButton);
            var device = CanvasDevice.GetSharedDevice();
            // Match the fixed control template so resize never recreates the clip.
            using var face = CanvasGeometry.CreateRectangle(device, 0, 0, 60, 60);
            using var notch = CanvasGeometry.CreateCircle(device, 51, 57, 22);
            using var previousNotch = CanvasGeometry.CreateCircle(device, 4, 5, 16);
            using var nextNotch = CanvasGeometry.CreateCircle(device, 61, 5, 19);
            using var repeatCut = face.CombineWith(notch, Matrix3x2.Identity, CanvasGeometryCombine.Exclude);
            using var previousCut = repeatCut.CombineWith(previousNotch, Matrix3x2.Identity, CanvasGeometryCombine.Exclude);
            _notchedSurface = previousCut.CombineWith(nextNotch, Matrix3x2.Identity, CanvasGeometryCombine.Exclude);
            _path = visual.Compositor.CreatePathGeometry();
            _path.Path = new CompositionPath(_notchedSurface);
            var clip = visual.Compositor.CreateGeometricClip(_path);
            try { visual.Clip = clip; }
            catch
            {
                clip.Dispose();
                throw;
            }
            _clip = clip;
        }
        catch (Exception error)
        {
            ReleaseNotch();
            AppLog.Error("The music transport notch could not be rendered.", error);
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        PlaybackGlyph.ProgressChanged -= OnMorphProgress;
        if (_queue is not null) _queue.PlaybackNavigationChanged -= QueueNavigationChanged;
        _queue = null;
        ReleaseNotch();
    }

    internal bool CanStep(bool forward) =>
        Model is { } model && _queue?.CanStepFrom(model.CurrentMusicPublicId, forward) == true;

    internal Task<bool> StepAsync(Guid musicId, bool forward) =>
        Model?.CurrentMusicPublicId == musicId && _queue is { } queue
            ? queue.TryStepFromAsync(musicId, forward)
            : Task.FromResult(false);

    private void QueueNavigationChanged(object? sender, EventArgs args) => RefreshQueueButtons();

    private void RefreshQueueButtons()
    {
        if (PreviousTrackButton is not null) PreviousTrackButton.IsEnabled = CanStep(false);
        if (NextTrackButton is not null) NextTrackButton.IsEnabled = CanStep(true);
    }

    private async void PreviousTrack_Click(object sender, RoutedEventArgs args)
    {
        if (Model is { } model) await StepAsync(model.CurrentMusicPublicId, false);
    }

    private void NextTrack_PointerEntered(object sender, PointerRoutedEventArgs args) =>
        NextTrackHoverTint.Opacity = NextTrackButton.IsEnabled ? 1 : 0;

    private void NextTrack_PointerExited(object sender, PointerRoutedEventArgs args) =>
        NextTrackHoverTint.Opacity = 0;

    private void NextTrack_IsEnabledChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (NextTrackAccentBorder is { } border)
            border.Visibility = args.NewValue is true ? Visibility.Visible : Visibility.Collapsed;
        if (args.NewValue is false && NextTrackHoverTint is { } tint)
            tint.Opacity = 0;
    }

    private async void NextTrack_Click(object sender, RoutedEventArgs args)
    {
        if (Model is { } model) await StepAsync(model.CurrentMusicPublicId, true);
    }

    private void ReleaseNotch()
    {
        if (_clip is not null)
        {
            ElementCompositionPreview.GetElementVisual(PlaybackButton).Clip = null;
            _clip.Dispose();
        }
        _path?.Dispose();
        _notchedSurface?.Dispose();
        _clip = null;
        _path = null;
        _notchedSurface = null;
    }
}
