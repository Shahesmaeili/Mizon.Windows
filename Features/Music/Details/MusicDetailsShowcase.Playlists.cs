using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Mizon.API.Client.Responses.Musics;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicDetailsShowcase
{
    private readonly UISettings _playlistMotionSettings = new();
    private MusicPlaylistInsightItem[] _orbitPlaylists = [];
    private int _orbitIndex;
    private Storyboard? _orbitMotion;

    internal IReadOnlyList<MusicPlaylistInsightItem> RecentInsightPlaylists => _orbitPlaylists;

    private void ResetOrbitPlaylists()
    {
        _orbitMotion?.Stop();
        _orbitMotion = null;
        _orbitPlaylists = [];
        _orbitIndex = 0;
        PlaylistOrbit.Visibility = Visibility.Collapsed;
        _popupPlaylists?.Children.Clear();
    }

    private void RenderOrbitPlaylists()
    {
        var selected = _orbitPlaylists.Length > _orbitIndex ? _orbitPlaylists[_orbitIndex].PublicId : Guid.Empty;
        var result = Playlists.Result;
        _orbitPlaylists = result?.Recent is { Length: > 0 } recent ? recent.Take(5).ToArray()
            : result?.Latest is { } latest ? [latest] : [];
        _orbitIndex = Math.Max(0, Array.FindIndex(_orbitPlaylists, row => row.PublicId == selected));
        PlaylistOrbit.Visibility = _orbitPlaylists.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (_orbitPlaylists.Length == 0) return;
        PlaylistOrbitPaging.Visibility = _orbitPlaylists.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        PlaylistNearCard.Visibility = PlaylistOrbitPaging.Visibility;
        PlaylistFarCard.Visibility = _orbitPlaylists.Length > 2 ? Visibility.Visible : Visibility.Collapsed;
        RenderOrbitCard();
    }

    private void RenderOrbitCard()
    {
        var card = _orbitPlaylists[_orbitIndex];
        var label = Format("PlaylistCardPosition", card.Title, _orbitIndex + 1, _orbitPlaylists.Length);
        LatestPlaylistTitle.Text = card.Title;
        AutomationProperties.SetName(LatestPlaylistButton, label);
        ToolTipService.SetToolTip(LatestPlaylistButton, label);
    }

    private void PreviousOrbitPlaylist_Click(object sender, RoutedEventArgs args) => RotateOrbitPlaylist(-1);
    private void NextOrbitPlaylist_Click(object sender, RoutedEventArgs args) => RotateOrbitPlaylist(1);

    private void RotateOrbitPlaylist(int direction)
    {
        if (_orbitPlaylists.Length < 2) return;
        _orbitIndex = (_orbitIndex + direction + _orbitPlaylists.Length) % _orbitPlaylists.Length;
        RenderOrbitCard();
        _orbitMotion?.Stop();
        _orbitMotion = null;
        if (!_playlistMotionSettings.AnimationsEnabled) return;
        var movement = new DoubleAnimation
        {
            From = direction * 11, To = 0, Duration = new Duration(TimeSpan.FromMilliseconds(225)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var fade = new DoubleAnimation { From = .35, To = 1, Duration = movement.Duration };
        Storyboard.SetTarget(movement, PlaylistCardMotion);
        Storyboard.SetTargetProperty(movement, "TranslateY");
        var tilt = new DoubleAnimation { From = direction * 4, To = 0, Duration = movement.Duration };
        Storyboard.SetTarget(tilt, PlaylistCardMotion);
        Storyboard.SetTargetProperty(tilt, "Rotation");
        Storyboard.SetTarget(fade, PlaylistCardFace);
        Storyboard.SetTargetProperty(fade, "Opacity");
        _orbitMotion = new Storyboard();
        _orbitMotion.Children.Add(movement);
        _orbitMotion.Children.Add(tilt);
        _orbitMotion.Children.Add(fade);
        _orbitMotion.Begin();
    }

    private void OrbitPlaylist_Click(object sender, RoutedEventArgs args)
    {
        if (_orbitPlaylists.Length > _orbitIndex) OpenRecentPlaylist(_orbitPlaylists[_orbitIndex].PublicId);
    }

    internal bool OpenRecentPlaylist(Guid id)
    {
        if (_viewModel is not { } model || !IsLoaded || !_orbitPlaylists.Any(row => row.PublicId == id)) return false;
        var opened = model.OpenInsightPlaylist(_track, id);
        if (opened) _details?.Hide();
        return opened;
    }

    private void RenderOrbitPlaylistPanel(bool visible)
    {
        if (_popupPlaylists is not { } list) return;
        list.Children.Clear();
        list.Visibility = visible && _orbitPlaylists.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (list.Visibility != Visibility.Visible) return;
        foreach (var card in _orbitPlaylists)
        {
            var button = new Button
            {
                Content = new TextBlock { Text = card.Title, TextWrapping = TextWrapping.Wrap },
                FontFamily = Localization.TextFontFamily, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, MinHeight = 38, UseSystemFocusVisuals = true
            };
            AutomationProperties.SetName(button, card.Title);
            button.Click += (_, _) => OpenRecentPlaylist(card.PublicId);
            list.Children.Add(button);
        }
    }
}
