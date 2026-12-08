using Mizon.Windows.Features.Stories;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Linq;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private StoryViewer? _storyViewer;
    private Button? _storySource;
    private Guid _storySourceId;
    private MainWindow? _storyWindow;
    private ContentDialog? _addStoryPreview;

    private async void TrackStories_StoryRequested(object? sender, StoryRequestedEventArgs args) =>
        await OpenTrackStoryAsync(args.Story.PublicId, args.Source, args.Artwork, CancellationToken.None);

    private async void TrackStories_RefreshRequested(object? sender, EventArgs args) =>
        await ViewModel.RetryTrackStoriesAsync(MusicPublicId, CancellationToken.None);

    private void TrackStories_AddRequested(object? sender, EventArgs args) => ShowTrackStoryPreview();

    private async Task<bool> OpenTrackStoryAsync(Guid storyId, Button? source, Image? artwork, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsMusicDetailsActive || App.MainMizonWindow is not MainWindow window) return false;
        var stories = ViewModel.Stories.ToArray();
        var index = Array.FindIndex(stories, story => story.PublicId == storyId);
        if (index < 0) return false;

        CloseTrackStorySurfaces();
        var transition = MusicCoverTransition.Prepare(artwork);
        var handedOff = false;
        var viewer = new StoryViewer();
        _storyViewer = viewer;
        _storyWindow = window;
        _storySource = source;
        _storySourceId = storyId;
        viewer.CloseRequested += TrackStory_Closed;
        try
        {
            window.ShowWindowOverlay(viewer);
            handedOff = true;
            await viewer.OpenWithTransitionAsync(ViewModel, stories, index, transition, token);
            token.ThrowIfCancellationRequested();
            return ReferenceEquals(_storyViewer, viewer) && IsMusicDetailsActive && !viewer.GetMcpState().HasError;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (ReferenceEquals(_storyViewer, viewer)) CloseTrackStorySurfaces();
            throw;
        }
        catch (Exception exception)
        {
            AppLog.Error("Track story could not be opened.", exception);
            if (ReferenceEquals(_storyViewer, viewer)) CloseTrackStorySurfaces(restoreFocus: true);
            return false;
        }
        finally
        {
            if (!handedOff) transition?.Dispose();
        }
    }

    private void TrackStory_Closed(object? sender, EventArgs args)
    {
        if (ReferenceEquals(sender, _storyViewer)) CloseTrackStorySurfaces(restoreFocus: true);
    }

    private void CloseTrackStorySurfaces(bool restoreFocus = false)
    {
        _addStoryPreview?.Hide();
        var viewer = _storyViewer;
        var source = _storySource;
        var sourceId = _storySourceId;
        var window = _storyWindow;
        _storyViewer = null;
        _storyWindow = null;
        _storySource = null;
        _storySourceId = Guid.Empty;
        if (viewer is null) return;

        viewer.CloseRequested -= TrackStory_Closed;
        try { viewer.Close(); }
        finally { window?.HideWindowOverlay(viewer); }
        if (restoreFocus && IsMusicDetailsActive && source is not null) TrackStories.RestoreFocus(source, sourceId);
    }

    private bool ShowTrackStoryPreview()
    {
        if (!IsMusicDetailsActive || XamlRoot is not { } root) return false;
        if (_addStoryPreview is not null) return true;
        CloseTrackStorySurfaces();
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = ActualTheme,
            DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock { TextWrapping = TextWrapping.Wrap }
        };
        _addStoryPreview = dialog;
        UpdateTrackStoryPreviewLanguage();
        _ = PresentTrackStoryPreviewAsync(dialog);
        return ReferenceEquals(_addStoryPreview, dialog);
    }

    private void UpdateTrackStoryPreviewLanguage()
    {
        if (_addStoryPreview is not { } dialog) return;
        dialog.Title = Localization.GetString("MusicHome/NewStory");
        dialog.CloseButtonText = Localization.GetString("MusicHome/Close");
        dialog.FlowDirection = Localization.FlowDirection;
        dialog.FontFamily = Localization.TextFontFamily;
        dialog.Language = Localization.LanguageTag;
        if (dialog.Content is TextBlock explanation)
            explanation.Text = Localization.GetString("MusicHome/StoryPreviewExplanation");
    }

    private async Task PresentTrackStoryPreviewAsync(ContentDialog dialog)
    {
        try { await dialog.ShowAsync(); }
        catch (Exception exception) { AppLog.Error("Track story preview could not be opened.", exception); }
        finally { if (ReferenceEquals(_addStoryPreview, dialog)) _addStoryPreview = null; }
    }
}
