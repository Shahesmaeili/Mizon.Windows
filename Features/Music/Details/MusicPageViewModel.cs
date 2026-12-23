using Mizon.Windows.Features.Music.Catalog;
using Mizon.Windows.Features.Music.Discovery;
using Mizon.Windows.Features.Music.Library;
using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Features.Stories;
using Mizon.Windows.Infrastructure.Diagnostics;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Integrations.Explorer;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Shared.Imaging;
using Mizon.Windows.Shared.Mvvm;
using Mizon.Windows.Shell;
using Mizon.Windows.Shell.Navigation;
using FluentIcons.Common;
using Microsoft.UI.Dispatching;
using Symbol = FluentIcons.Common.Symbol;
using Mizon.API;
using Mizon.API.Client.Operations.Musics;
using Mizon.API.Client.Requests.Musics;
using Mizon.API.Client.Responses.Musics;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using Windows.ApplicationModel.DataTransfer;
using Color = Windows.UI.Color;
using SolidColorBrush = Microsoft.UI.Xaml.Media.SolidColorBrush;
using Mizon.API.Client.Operations.Media;
using Mizon.API.Client.Responses.Media;
using System.IO;
using System.Buffers;
using Mizon.API.Client.Requests.Media;
using Mizon.API.Client.Operations.Stories;
using Mizon.API.Client.Requests.Stories;
using WaveformResponse = Mizon.API.Client.Responses.Musics.WaveformResponse;

namespace Mizon.Windows.Features.Music.Details;

public enum PlayState
{
    Playing, Paused, Idle,
}

public partial class MusicPageViewModel : MainViewModel
{
    private readonly TeachingTipService _teachingTipService;
    private readonly IShortcutService _shortcutService;
    private bool _isCreatingDesktopShortcut;
    private readonly Mizon.API.Client.Operations.Media.MediaDownloader _mediaDownloader;
    private readonly RgbMusicLightingService _rgbMusicLightingService;

    private readonly DispatcherQueueTimer _musicListenerPositionTimer;
    private readonly HashSet<Guid> _musicListenerAvatarMediaIds = [];
    private readonly Dictionary<Guid, string> _musicListenerAvatarPaths = [];
    private long _lastMusicPresencePublishTick;
    private TimeSpan _lastMusicPosition;
    public RelayCommand PlayCommand { get; }
    public RelayCommand CopyLinkCommand { get; }
    public RelayCommand DesktopShortcutCommand { get; }



    private readonly DispatcherQueue _dispatcherQueue;

    private Guid _musicPublicId { get; set; }
    private CancellationTokenSource? _musicLoadCancellationTokenSource;
    private Guid _musicFilePublicId { get; set; }
    private Guid _musicMediaPublicId { get; set; }
    private TimeSpan _musicDuration;
    private MediaResponse? _musicMediaResponse;
    private bool _isPlaybackTransitioning;
    private bool _isStemMixerSwitching;
    private Guid? _vocalsMediaPublicId;
    private Guid? _instrumentalMediaPublicId;
    private string? _vocalsCachedPath;
    private string? _instrumentalCachedPath;
    private readonly SemaphoreSlim _musicPlaylistMembershipLock = new(1, 1);

    public ObservableCollection<StoryItemViewModel> Stories { get; } = [];
    public bool IsTrackStoriesLoading { get => field; private set => SetField(ref field, value); }
    public bool TrackStoriesLoadFailed { get => field; private set => SetField(ref field, value); }
    public ObservableCollection<StoryItemViewModel> HomeStories { get; } = [];
    public bool IsHomeStoriesLoading { get => field; private set => SetField(ref field, value); } = true;
    public string HomeStoriesMessage { get => string.IsNullOrEmpty(field) ? string.Empty : LocalizationService.Current.GetString(field); private set => SetField(ref field, value); } = string.Empty;

    public bool IsMusicDownloading
    {
        get => field;
        set => SetField(ref field, value);
    }

    public double MusicDownloadProgress
    {
        get => field;
        set => SetField(ref field, value);
    }

    public string Title
    {
        get => field;
        set => SetField(ref field, value);
    } = string.Empty;

    public string? PersianTitle
    {
        get => field;
        set => SetField(ref field, value);
    }

    public string? AlbumTitle
    {
        get => field;
        set => SetField(ref field, value);
    }

    public Guid? AlbumPublicId
    {
        get => field;
        set => SetField(ref field, value);
    }

    private string? _coverImagePath;
    public string? CoverImagePath
    {
        get => _coverImagePath;
        set => SetField(ref _coverImagePath, value);
    }

    private const uint DefaultWaveformDemoAccent = 0x52C8BC;

    public LinearGradientBrush WaveformDemoBrush { get; } = new()
    {
        StartPoint = new(0, 1),
        EndPoint = new(0, 0),
        GradientStops =
        {
            new() { Offset = 0, Color = WaveformDemoColor(DefaultWaveformDemoAccent, 240) },
            new() { Offset = .55, Color = WaveformDemoColor(DefaultWaveformDemoAccent, 177) },
            new() { Offset = 1, Color = WaveformDemoColor(DefaultWaveformDemoAccent, 0) }
        }
    };

    public string? PrimaryAccentColor
    {
        get => field;
        private set
        {
            if (!SetField(ref field, value)) return;
            var rgb = value is { Length: 7 } && value[0] == '#' &&
                uint.TryParse(value.AsSpan(1), System.Globalization.NumberStyles.AllowHexSpecifier,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                ? parsed : DefaultWaveformDemoAccent;
            foreach (var stop in WaveformDemoBrush.GradientStops)
                stop.Color = WaveformDemoColor(rgb, stop.Color.A);
        }
    }

    private static Color WaveformDemoColor(uint rgb, byte alpha) =>
        Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private double _coverDownloadProgress;
    public double CoverDownloadProgress
    {
        get => _coverDownloadProgress;
        set => SetField(ref _coverDownloadProgress, value);
    }

    private double _coverDownloadSpeed;
    public double CoverDownloadSpeed
    {
        get => _coverDownloadSpeed;
        set => SetField(ref _coverDownloadSpeed, value);
    }

    public Guid? LablePublicId
    {
        get => field;
        set => SetField(ref field, value);
    }


    public string? LableTitle
    {
        get => field;
        set => SetField(ref field, value);
    }

    public int ViewsCount
    {
        get => field;
        set => SetField(ref field, value);
    }

    public int LiveViewsCount
    {
        get => field;
        set => SetField(ref field, value);
    }

    public int LikesCount
    {
        get => field;
        set => SetField(ref field, value);
    }

    public PlayState PlayType
    {
        get => field;
        set => SetField(ref field, value);
    } = PlayState.Idle;

    public bool IsPlaying
    {
        get => field;
        set => SetField(ref field, value);
    }

    public string CurrentPosition
    {
        get => field;
        set => SetField(ref field, value);
    } = "0:00:00";

    public string Duration
    {
        get => field;
        set => SetField(ref field, value);
    } = string.Empty;

    public float ServerWaveformIntensity
    {
        get => field;
        set => SetField(ref field, value);
    }

    public double Volume
    {
        get => field;
        set
        {
            if (SetField(ref field, value))
                _audioPlayerService.Volume = value / 100d;
        }
    } = 100;

    public MusicVideoResponse? MusicVideo
    {
        get => field;
        private set
        {
            if (SetField(ref field, value))
                OnPropertyChanged(nameof(HasMusicVideo));
        }
    }

    public bool HasMusicVideo => MusicVideo is { } video && video.PublicId != Guid.Empty && video.MediaPublicId != Guid.Empty;

    public ImageSource? MusicVideoCover
    {
        get => field;
        private set => SetField(ref field, value);
    }

    public bool IsStemMixAvailable
    {
        get => field;
        private set
        {
            if (!SetField(ref field, value)) return;
            OnPropertyChanged(nameof(CanToggleStemMixer));
        }
    }

    public bool IsStemMixerLoading
    {
        get => field;
        private set
        {
            if (SetField(ref field, value))
                OnPropertyChanged(nameof(CanToggleStemMixer));
        }
    }

    public bool CanToggleStemMixer => IsStemMixAvailable && !IsStemMixerLoading;

    private bool HasCurrentTrackSource => _musicPublicId != Guid.Empty && _playingMusicPublicId == _musicPublicId;
    private bool HasLoadedTrackSource => HasCurrentTrackSource &&
        _audioPlayerService.AudioPlayerState is AudioPlayerState.Playing or AudioPlayerState.Paused;
    private TimeSpan SeekDuration => HasLoadedTrackSource && _audioPlayerService.TrackDuration > TimeSpan.Zero
        ? _audioPlayerService.TrackDuration : _musicDuration;
    private TimeSpan TrackCursor => HasLoadedTrackSource
        ? _audioPlayerService.Position : _playbackSelection.PendingStart ?? _lastMusicPosition;
    private MusicPlaybackSelection _playbackSelection;
    internal bool CanSeekPlayback => _musicPublicId != Guid.Empty && SeekDuration > TimeSpan.Zero &&
        !_isPlaybackTransitioning && !_isStemMixerSwitching;
    internal int PlaybackPositionInMilliseconds => (int)TrackCursor.TotalMilliseconds;
    internal bool IsStemMixerActive => HasCurrentTrackSource && _audioPlayerService.IsStemMixing &&
        _audioPlayerService.AudioPlayerState != AudioPlayerState.Idle;

    private bool _isStemMixerEnabled;
    public bool IsStemMixerEnabled
    {
        get => _isStemMixerEnabled;
        set
        {
            if (value == _isStemMixerEnabled)
                return;

            if (!CanToggleStemMixer || _isPlaybackTransitioning || _isStemMixerSwitching)
            {
                OnPropertyChanged(nameof(IsStemMixerEnabled));
                return;
            }

            SetStemMixerEnabled(value);
            if (HasCurrentTrackSource && _audioPlayerService.AudioPlayerState != AudioPlayerState.Idle)
                _ = SwitchStemMixerAsync(value, _musicPublicId, _musicLoadCancellationTokenSource?.Token ?? CancellationToken.None);
        }
    }

    private void SetStemMixerEnabled(bool value) => SetField(ref _isStemMixerEnabled, value, nameof(IsStemMixerEnabled));

    public double StemMixBalance
    {
        get => field;
        set
        {
            if (double.IsFinite(value) && SetField(ref field, Math.Clamp(value, -100d, 100d)) &&
                IsStemMixerEnabled && IsStemMixerActive)
                _audioPlayerService.StemMixBalance = field / 100d;
        }
    }

    public bool IsReverbEffectDefinitionEnabled
    {
        get => field;
        set
        {
            if (SetField(ref field, value))
            {
                if (value)
                    _audioPlayerService.AddReverbEffectDefinition();
                else
                    _audioPlayerService.RemoveReverbEffectDefinition();
            }
        }
    } = false;

    public AudioPlayeRepeatMode RepeatMode
    {
        get => field;
        set
        {
            if (!SetField(ref field, value)) return;
            _audioPlayerService.AudioPlayeRepeatMode = value;
        }
    }

    internal void CycleRepeatMode() => RepeatMode = RepeatMode switch
    {
        AudioPlayeRepeatMode.Off => AudioPlayeRepeatMode.RepeatOne,
        AudioPlayeRepeatMode.RepeatOne => AudioPlayeRepeatMode.RepeatAll,
        _ => AudioPlayeRepeatMode.Off
    };

    private readonly MusicPlaybackActivityService _playbackActivity;

    public MusicPageViewModel(MizonApi mizonApi,
        Lazy<MizonSocket> mizonSocket,
        NavigationService navigationService,
        DispatcherQueue dispatcherQueue,
        IAudioPlayerService audioPlayerService,
        Mizon.API.Client.Operations.Media.MediaDownloader downloader,
        RgbMusicLightingService rgbMusicLightingService,
        IShortcutService shortcutService,
        TeachingTipService teachingTipService,
        MusicPlaybackActivityService playbackActivity)
        : base(mizonApi, mizonSocket, navigationService, audioPlayerService)
    {
        _mediaDownloader = downloader;
        _playbackActivity = playbackActivity;
        _rgbMusicLightingService = rgbMusicLightingService;
        _dispatcherQueue = dispatcherQueue;
        _audioDeviceDetailsTimer = _dispatcherQueue.CreateTimer();
        _audioDeviceDetailsTimer.Interval = TimeSpan.FromSeconds(1);
        _audioDeviceDetailsTimer.Tick += AudioDeviceDetailsTimer_Tick;
        _musicListenerPositionTimer = _dispatcherQueue.CreateTimer();
        _musicListenerPositionTimer.Interval = TimeSpan.FromMilliseconds(50);
        _musicListenerPositionTimer.Tick += MusicListenerPositionTimer_Tick;
        NavigationService.InternalNavigationChanged += NavigationService_NavigationChanged;
        MizonSocket.EntityViewersCountChanged += MizonSocket_EntityViewersCountChanged;
        MizonSocket.MusicListenersSnapshotReceived += MizonSocket_MusicListenersSnapshotReceived;
        MizonSocket.MusicListenerUpdated += MizonSocket_MusicListenerUpdated;
        MizonSocket.MusicListenerRemoved += MizonSocket_MusicListenerRemoved;
        PlayCommand = new RelayCommand(PlayAsync);
        CopyLinkCommand = new RelayCommand(CopyLinkAsync);
        DesktopShortcutCommand = new RelayCommand(DesktopShortcutAsync, (_, _) => !_isCreatingDesktopShortcut);

        _audioPlayerService.PositionUpdated += AudioPlayerService_PositionUpdated;
        _audioPlayerService.StateUpdated += AudioPlayerService_StateUpdated;
        _teachingTipService = teachingTipService;
        _shortcutService = shortcutService;
    }

    private void AudioPlayerService_StateUpdated(object? sender, StateUpdatedEventArgs e)
    {
        PublishMusicPlaybackPresence(_lastMusicPosition, force: true);

        _dispatcherQueue.TryEnqueue(() =>
        {
            if (e.AudioPlayerState == AudioPlayerState.Idle && _audioPlayerService.AudioPlayerState == AudioPlayerState.Idle)
                FinishStreamingCache();
            if (e.AudioPlayerState == AudioPlayerState.Playing)
            {
                if (HasCurrentTrackSource) _rgbMusicLightingService.Resume();
                _lastPositionSecond = -1;
            }
            else
            {
                ServerWaveformIntensity = 0f;

                if (HasCurrentTrackSource && e.AudioPlayerState == AudioPlayerState.Paused)
                    _rgbMusicLightingService.SetPaused();
                else if (e.AudioPlayerState == AudioPlayerState.Idle)
                    _rgbMusicLightingService.SetIdle();
            }

            UpdateTrackPlaybackPresentation();
        });

    }

    internal int? RgbBrightnessPercent => _rgbMusicLightingService.GetBrightnessPercent(_musicPublicId);
    internal bool RgbPauseColorActive => _rgbMusicLightingService.IsPauseColor(_musicPublicId);

    private int _paintedPlayedBar = -1;
    private double _playedBarFraction;
    private bool _animateWaveformProgress;
    private SolidColorBrush? _currentBarBrush;
    private int _paintedHoverBar = -1;
    private int _paintedBottomHoverBar = -1;
    private int _lastPositionSecond = -1;
    private int _lastLyricPositionInMilliseconds = -1;
    private MusicLyricLineItemViewModel? _activeLyricLine;
    private MusicLyricWordItemViewModel? _activeLyricWord;

    private void AudioPlayerService_PositionUpdated(object? sender, PositionUpdatedEventArgs e)
    {
        if (_dispatcherQueue.HasThreadAccess)
        {
            UpdatePlaybackPosition(e.Position);
            return;
        }

        var musicId = _musicPublicId;
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (_musicPublicId == musicId)
                UpdatePlaybackPosition(_audioPlayerService.Position);
        });
    }

    private void UpdatePlaybackPosition(TimeSpan position, bool forceLyrics = false)
    {
        if (!HasLoadedTrackSource)
            return;

        _rgbMusicLightingService.Update(_musicPublicId, position, IsPlaying);
        UpdateCoverPulseFromServerWaveform(position);
        PublishMusicPlaybackPresence(position, force: false);
        PresentPlaybackPosition(position, forceLyrics);
    }

    private void PresentPlaybackPosition(TimeSpan position, bool forceLyrics = false)
    {
        _lastMusicPosition = position;
        var positionMilliseconds = (int)Math.Max(0, position.TotalMilliseconds);
        if (forceLyrics || Math.Abs(positionMilliseconds - _lastLyricPositionInMilliseconds) >= 50)
        {
            _lastLyricPositionInMilliseconds = positionMilliseconds;
            UpdateLyricPlaybackState(positionMilliseconds);
        }

        UpdatePlayedPosition(position);
        var second = (int)position.TotalSeconds;
        if (_lastPositionSecond != second)
        {
            _lastPositionSecond = second;
            CurrentPosition = position.ToString(@"h\:mm\:ss");
        }
    }
    private const double WaveformContentWidth = MusicWaveformTimeline.Width;

    private const double MusicListenerMarkerSize = 28d;
    private const double TopBarMarkerCanvasTop = 22d;

    private void PublishMusicPlaybackPresence(TimeSpan position, bool force)
    {
        if (_musicPublicId == Guid.Empty)
            return;

        var nowTick = Environment.TickCount64;
        if (!force && nowTick - _lastMusicPresencePublishTick < 350)
            return;

        _lastMusicPresencePublishTick = nowTick;
        _ = MizonSocket.PublishMusicPlaybackAsync(
            _musicPublicId,
            position,
            _audioPlayerService.AudioPlayerState == AudioPlayerState.Playing);
    }
    public ObservableCollection<EqualizerBarItemViewModel> Bars { get; } = [];
    public ObservableCollection<EqualizerCommentItemViewModel> EqualizerComments { get; } = [];
    private readonly Dictionary<TimeSpan, int> _commentStacks = [];
    public ObservableCollection<MusicListenerMarkerItemViewModel> MusicListeners { get; } = [];
    public IReadOnlyList<MusicFileStructureItemViewModel> WaveformStructures
    {
        get => field;
        private set => SetField(ref field, value);
    } = [];

    public bool IsWaveformStructureLoading { get => field; private set => SetField(ref field, value); }
    public ObservableCollection<MusicGenreItemViewModel> Genres { get; } = [];
    public ObservableCollection<MusicGenreTypeItemViewModel> MusicGenreTypes { get; } = [];
    // The home page's existing preview data, shared by one card template.
    public IReadOnlyList<RecentlyPlayedMusicItemViewModel> RecentlyPlayedMusics { get; } =
    [
        new() { Title = "In The Dark", Artist = "Dua Lipa", DurationText = "3:42", CoverImagePath = "/Assets/image1.jpeg", LikesCount = 12480,
            Contributors = [new() { DisplayName = "Dua Lipa" }] },
        new() { Title = "After Hours", Artist = "The Weeknd", DurationText = "4:01", CoverImagePath = "/Assets/image2.jpeg", LikesCount = 28640,
            Contributors = [new() { DisplayName = "The Weeknd" }] },
        new() { Title = "Midnight City", Artist = "M83", DurationText = "4:04", CoverImagePath = "/Assets/image3.jpeg", LikesCount = 8952,
            Contributors = [new() { DisplayName = "M83" }] },
        new() { Title = "One More Night", Artist = "Maroon 5", DurationText = "3:39", CoverImagePath = "/Assets/image4.jpeg", LikesCount = 18320,
            Contributors = [new() { DisplayName = "Maroon 5" }] }
    ];
    public IReadOnlyList<MusicRecommendationItemViewModel> MusicRecommendations { get; } =
    [
        new() { Title = "ترندهای امروز", Description = "۲۴ آهنگ تازه", IconSymbol = Symbol.Fire, AccentBrush = new(Color.FromArgb(255, 251, 146, 90)) },
        new() { Title = "Focus Session", Description = "برای تمرکز امروز", IconSymbol = Symbol.Headphones, AccentBrush = new(Color.FromArgb(255, 86, 211, 174)) },
        new() { Title = "Mood: Dreamy", Description = "براساس سلیقهٔ تو", IconSymbol = Symbol.Heart, AccentBrush = new(Color.FromArgb(255, 192, 151, 245)) }
    ];
    public ObservableCollection<MusicDetailsCommentItemViewModel> MusicDetailsComments { get; } = [];

    public ObservableCollection<MusicReactionItemViewModel> Reactions { get; } = [];
    public ObservableCollection<MusicContributorItemViewModel> Contributors { get; } = new();
    public ObservableCollection<MusicPlaylistItemViewModel> MusicPlaylists { get; } = [];
    public bool IsTrackContributorsLoading { get => field; private set => SetField(ref field, value); }
    public ObservableCollection<MusicLyricLineItemViewModel> Lyrics { get; } = [];

    internal LyricHeaderTimeline? LyricHeader
    {
        get => field;
        private set => SetField(ref field, value);
    }

    internal int ActiveLyricHeaderGrapheme
    {
        get => field;
        private set => SetField(ref field, value);
    } = -1;

    private const int BarCount = 250;
    private const int MaxHeight = 70;
    private const int MinHeight = 7;

    private static readonly Color NormalColor = Color.FromArgb(120, 255, 255, 255);
    private static readonly SolidColorBrush NormalBrush = new(NormalColor);
    private static readonly Color PlayedColor = Color.FromArgb(255, 0, 180, 255);
    private static readonly Color PausedColor = Color.FromArgb(180, 230, 255, 13);
    private readonly SolidColorBrush _playedWaveformBrush = new(PausedColor);
    private Color _playedWaveformColor = PausedColor;

    private static readonly SolidColorBrush HoverBrush =
        new(Color.FromArgb(180, 30, 144, 255));  // آبی پررنگ‌تر

    private static readonly SolidColorBrush BottomNormalBrush =
        new(Color.FromArgb(50, 255, 255, 255));

    private static readonly SolidColorBrush BottomHoverBrush =
        new(Color.FromArgb(220, 255, 77, 109));

    // Cached waveform frames fetched from server (used to map play position to bar index)
    private List<WaveformResponse> _waveforms = [];
    private long _lastCoverPulseUpdateTick;

    private void UpdateCoverPulseFromServerWaveform(TimeSpan position)
    {
        if (!IsPlaying || _waveforms is not { Count: > 0 } waveforms)
            return;

        var tick = Environment.TickCount64;
        if (tick - _lastCoverPulseUpdateTick < 33)
            return;

        _lastCoverPulseUpdateTick = tick;
        var waveform = waveforms[FindWaveformIndex(waveforms, (int)Math.Max(0d, position.TotalMilliseconds))];
        // Keep the original cover-motion amplitude: it was driven by a raw RMS value.
        // Only the source changed; it now comes from the server waveform frame.
        var intensity = Math.Clamp(Math.Abs(waveform.RMS), 0f, 1f);

        ServerWaveformIntensity = intensity;
    }

    private static int FindWaveformIndex(List<WaveformResponse> waveforms, int offsetInMilliseconds)
    {
        var low = 0;
        var high = waveforms.Count - 1;
        while (low < high)
        {
            var middle = low + ((high - low + 1) / 2);
            if (waveforms[middle].OffsetInMilliseconds <= offsetInMilliseconds)
                low = middle;
            else
                high = middle - 1;
        }

        return low;
    }



    private double[] CreateWaveformDemoSamples()
    {
        // Keep the mock pattern stable for a track across waveform reloads.
        var random = new Random(_musicPublicId.GetHashCode());
        var samples = new double[10];
        for (var index = 0; index < samples.Length; index++) samples[index] = random.NextDouble();
        return samples;
    }

    private static double WaveformDemoHeight(double[] samples, int barIndex, int barHeight)
    {
        var position = (double)barIndex * (samples.Length - 1) / (BarCount - 1);
        var segment = Math.Min((int)position, samples.Length - 2);
        var fraction = position - segment;
        var eased = fraction * fraction * (3 - 2 * fraction);
        var value = samples[segment] + (samples[segment + 1] - samples[segment]) * eased;
        return barHeight * (.10 + .62 * value);
    }

    private void GenerateFallbackBars()
    {
        ClearWaveformBars();
        var random = new Random();
        var demoSamples = CreateWaveformDemoSamples();

        for (int i = 0; i < BarCount; i++)
        {
            int topHeight = random.Next(MinHeight, MaxHeight);

            Bars.Add(new EqualizerBarItemViewModel
            {
                TopHeight = topHeight,
                BottomHeight = (int)(topHeight * 0.5),
                TopColor = NormalBrush,
                DemoIntensityBrush = WaveformDemoBrush,
                DemoIntensityHeight = WaveformDemoHeight(demoSamples, i, topHeight),
                BottomColor = BottomNormalBrush
            });
        }
        UpdatePlayedPosition(TrackCursor);
    }


    // The transport icon supplies its actual eased morph position. All completed
    // bars share this brush, including when a second command reverses the morph.
    internal void SetWaveformTransportProgress(double value)
    {
        var color = MixWaveformColor(PausedColor, PlayedColor, Math.Clamp(value, 0, 1));
        if (_playedWaveformColor == color) return;
        _playedWaveformColor = color;
        _playedWaveformBrush.Color = color;
        UpdateCurrentBarBrush();
    }

    private void RefreshBarColor(int index) =>
        Bars[index].TopColor = index <= _paintedHoverBar ? HoverBrush :
            index > _paintedPlayedBar ? NormalBrush :
            index == _paintedPlayedBar && _currentBarBrush is not null ? _currentBarBrush : _playedWaveformBrush;

    private static Color MixWaveformColor(Color from, Color to, double value) => Color.FromArgb(
        Mix(from.A, to.A, value), Mix(from.R, to.R, value), Mix(from.G, to.G, value), Mix(from.B, to.B, value));

    private static byte Mix(byte from, byte to, double value) => (byte)Math.Round(from + (to - from) * value);

    private void RefreshChangedBars(int previous, int current)
    {
        for (var index = Math.Min(previous, current) + 1; index <= Math.Max(previous, current); index++)
            RefreshBarColor(index);
    }

    internal void UpdateWaveformHover(double contentX, bool commentLane)
    {
        var index = MusicWaveformTimeline.GetHoverBarIndex(contentX, Bars.Count);
        SetTopBarHover(commentLane ? -1 : index);
        SetBottomBarHover(commentLane ? index : -1);
    }

    internal void ClearWaveformHover()
    {
        SetTopBarHover(-1);
        SetBottomBarHover(-1);
    }

    private void SetTopBarHover(int index)
    {
        var oldIndex = _paintedHoverBar;
        _paintedHoverBar = index;
        RefreshChangedBars(oldIndex, index);
    }

    private void SetBottomBarHover(int index)
    {
        if (index == _paintedBottomHoverBar) return;

        if (_paintedBottomHoverBar >= 0)
            Bars[_paintedBottomHoverBar].BottomColor = BottomNormalBrush;
        if (index >= 0)
            Bars[index].BottomColor = BottomHoverBrush;
        _paintedBottomHoverBar = index;
    }

    internal TimeSpan? GetWaveformCommentTimestamp(double contentX) =>
        MusicWaveformTimeline.GetTimestamp(contentX, _musicDuration);

    internal async Task<Guid?> PostMusicDiscussionCommentAsync(Guid musicPublicId, string text, TimeSpan? timestamp,
        ImageSource? avatar, Guid? parentId, List<MusicCommentTagRequest>? tags, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, TrackCommentToken);
        var token = linked.Token;
        var trimmedText = text.Trim();
        if (!IsCurrentMusicLoad(musicPublicId, token) || musicPublicId == Guid.Empty ||
            trimmedText.Length is < 1 or > 2000 ||
            (timestamp is TimeSpan position && (position < TimeSpan.Zero || position > _musicDuration)))
            return null;

        var response = await MizonApi.SendRequestAsync(new MusicCommentCreateOperation(new()
        {
            MusicPublicId = musicPublicId,
            Text = trimmedText,
            Timestamp = timestamp,
            ParentMusicCommentPublicId = parentId,
            Tags = tags
        }), token);

        if (!response.IsSuccess || response.Content is not { } created || !IsCurrentMusicLoad(musicPublicId, token))
            return null;

        // Place the confirmed comment immediately, even if the list or avatar request is slow.
        if (timestamp.HasValue && !EqualizerComments.Any(marker => marker.PublicId == created.MusicCommentPublicId))
        {
            var marker = AddWaveformComment(created.MusicCommentPublicId, timestamp, trimmedText, isOwnComment: true);
            marker.ImageSource = avatar;
            if (avatar is null)
                _ = LoadPostedCommentAvatarAsync(musicPublicId, marker, token);
        }
        return created.MusicCommentPublicId;
    }

    internal bool SeekRelative(int seconds)
    {
        if (!CanSeekPlayback) return false;

        var position = HasLoadedTrackSource ? _audioPlayerService.Position : _playbackSelection.GetStartPosition();
        var ticks = Math.Clamp(position.Ticks + seconds * TimeSpan.TicksPerSecond, 0, SeekDuration.Ticks);
        return TrySelectPlaybackPosition(TimeSpan.FromTicks(ticks));
    }

    internal void SeekWaveform(double contentX)
    {
        if (MusicWaveformTimeline.GetBarIndex(contentX, Bars.Count) >= 0 &&
            MusicWaveformTimeline.GetTimestamp(contentX, SeekDuration) is { } target)
            TrySelectPlaybackPosition(target);
    }

    internal bool TrySelectPlaybackPosition(TimeSpan position)
    {
        var sourceLoaded = HasLoadedTrackSource;
        if (!CanSeekPlayback || !_playbackSelection.TrySelect(position, SeekDuration, sourceLoaded))
            return false;

        if (sourceLoaded)
            ApplyMusicSeek(position);
        else
            PresentPlaybackPosition(position, forceLyrics: true);
        return true;
    }

    private void ApplyMusicSeek(TimeSpan position)
    {
        _audioPlayerService.SeekTo(position);
        UpdatePlaybackPosition(_audioPlayerService.Position, forceLyrics: true);
    }

    private void UpdatePlayedPosition(TimeSpan position)
    {
        var duration = SeekDuration;
        double trackFraction;
        if (duration > TimeSpan.Zero) trackFraction = (double)position.Ticks / duration.Ticks;
        else if (_waveforms is { Count: > 0 } samples)
        {
            var milliseconds = Math.Max(0, position.TotalMilliseconds);
            int frame = FindWaveformIndex(samples, (int)milliseconds);
            var start = samples[frame].OffsetInMilliseconds;
            var interval = frame + 1 < samples.Count ? samples[frame + 1].OffsetInMilliseconds - start :
                frame > 0 ? start - samples[frame - 1].OffsetInMilliseconds : 0;
            var withinFrame = interval > 0 ? Math.Clamp((milliseconds - start) / interval, 0, 1) : 0;
            trackFraction = (frame + withinFrame) / samples.Count;
        }
        else trackFraction = double.NaN;

        var oldIndex = _paintedPlayedBar;
        (_paintedPlayedBar, _playedBarFraction) = MusicWaveformTimeline.GetPlaybackBar(trackFraction, Bars.Count);
        if (_paintedPlayedBar == oldIndex)
        {
            UpdateCurrentBarBrush();
            return;
        }
        // A previous brush may still be fading out after a pointer exit or a
        // seek. Give the new bar its own brush once, never once per clock tick.
        SetCurrentBarBrush();
        int first = Math.Max(0, Math.Min(oldIndex, _paintedPlayedBar));
        for (int i = first; i <= Math.Max(oldIndex, _paintedPlayedBar); i++) RefreshBarColor(i);
    }

    internal void SetWaveformProgressMotion(bool animate)
    {
        if (_animateWaveformProgress == animate) return;
        _animateWaveformProgress = animate;
        SetCurrentBarBrush();
        if (_paintedPlayedBar >= 0) RefreshBarColor(_paintedPlayedBar);
    }

    private void SetCurrentBarBrush()
    {
        _currentBarBrush = _animateWaveformProgress && _paintedPlayedBar >= 0
            ? new(MixWaveformColor(NormalColor, _playedWaveformColor, _playedBarFraction)) : null;
    }

    private void UpdateCurrentBarBrush()
    {
        if (_currentBarBrush is not { } brush) return;
        var color = MixWaveformColor(NormalColor, _playedWaveformColor, _playedBarFraction);
        if (brush.Color != color) brush.Color = color;
    }

    private void ClearWaveformBars()
    {
        _paintedPlayedBar = _paintedHoverBar = _paintedBottomHoverBar = -1;
        _currentBarBrush = null;
        _playedBarFraction = 0;
        Bars.Clear();
    }

    private void NavigationService_NavigationChanged(object? sender, NavigationChangedEventArgs e)
    {
        if (e.IsEnteringPage)
        {
            if (e.ToPageType == typeof(MusicPage))
            {
                // The home page owns and cancels widget requests in its Loaded/Unloaded lifecycle.
                return;
            }

            if (e.ToPageType == typeof(MusicsPage))
            {
                if (e.Parameter?.TryGetValue(PageConstants.MUSIC_ID, out object? music_public_id) == true)
                {
                    if (Guid.TryParse(music_public_id?.ToString(), out Guid musicPublicId))
                    {
                        // The page/view-model is cached. Navigating to the same
                        // song again must not reset playback or re-fetch data.
                        if (musicPublicId == _musicPublicId && _musicLoadCancellationTokenSource?.IsCancellationRequested == false)
                            return;

                        BeginMusicLoad(musicPublicId);
                    }
                    else
                    {
                        NavigationService.InternalGoBack();
                        return;
                    }
                }
                else
                {
                    NavigationService.InternalGoBack();
                    return;
                }

            }
        }
        else if (e.FromPageType == typeof(MusicsPage))
        {
            // Library/list navigation must not cancel a background queue's song load.
            _musicLoadCancellationTokenSource?.Cancel();
            LeaveMusicPresence();
            MusicListeners.Clear();
            _musicListenerAvatarMediaIds.Clear();
            _musicListenerAvatarPaths.Clear();
        }
    }

    private void LeaveMusicPresence()
    {
        _musicListenerPositionTimer.Stop();
        _ = MizonSocket.LeaveEntityAsync();
    }

    private async Task LoadMusicAsync(Guid musicPublicId, CancellationToken cancellationToken, TaskCompletionSource fileReady)
    {
        try
        {
            _ = GetMusicContributorsAsync(musicPublicId, cancellationToken);
            _ = GetMusicLyricsAsync(musicPublicId, cancellationToken);
            _ = GetMusicReactionsAsync(musicPublicId, cancellationToken);
            _ = LoadVoiceVariantsAsync(musicPublicId, cancellationToken);
            _ = GetMusicStoriesAsync(musicPublicId, cancellationToken);
            _viewRecording = (musicPublicId, ViewAsync(musicPublicId, cancellationToken));

            await GetMusicFileAsync(musicPublicId, cancellationToken);
            fileReady.TrySetResult();
            if (!IsCurrentMusicLoad(musicPublicId, cancellationToken))
                return;

            if (_musicFilePublicId != Guid.Empty)
                _ = LoadWaveformStructuresAsync(musicPublicId, _musicFilePublicId, cancellationToken);

            await GetMusicStemMixAsync(musicPublicId, cancellationToken);
            if (!IsCurrentMusicLoad(musicPublicId, cancellationToken))
                return;

            await GetMusicFileWaveformAsync(musicPublicId, _musicFilePublicId, cancellationToken);
            if (!IsCurrentMusicLoad(musicPublicId, cancellationToken))
                return;
            IsTrackWaveformLoading = false;

            PresentPlaybackPosition(TrackCursor, forceLyrics: true);

            await GetMusicCommentsAsync(musicPublicId, cancellationToken);
            if (IsCurrentMusicLoad(musicPublicId, cancellationToken) && NavigationService.CurrentInternalPage is MusicsPage)
                _musicListenerPositionTimer.Start();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A newer music navigation superseded this load session.
        }
        catch (Exception exception)
        {
            AppLog.Error($"Music page load failed. MusicPublicId='{musicPublicId}'.", exception);
        }
        finally
        {
            fileReady.TrySetResult();
            FinishTrackTimelineLoad(musicPublicId, cancellationToken);
        }
    }

    internal async Task LoadMusicDetailsCommentProfileAsync(MusicDetailsCommentItemViewModel comment, Guid mediaPublicId, CancellationToken token)
    {
        var profile = await ProfileImageLoader.LoadAsync(MizonApi, _mediaDownloader, mediaPublicId, token, decodePixelWidth: 96);
        token.ThrowIfCancellationRequested();
        comment.SetProfileImage(profile.Image);
    }

    private bool IsCurrentMusicLoad(Guid musicPublicId, CancellationToken cancellationToken) =>
        !cancellationToken.IsCancellationRequested && _musicPublicId == musicPublicId;

    private void ResetMusicPresentation(bool retainRelatedTab)
    {
        _nowPlayingDetailsTrack = Guid.Empty;
        _nowPlayingArtworkReady = _nowPlayingCreditsReady = _nowPlayingPublished = false;
        ResetVoiceVariants();
        IsMusicDownloading = false;
        HasDownloadedMusic = false;
        MusicDownloadProgress = 0;
        MusicVideo = null;
        MusicVideoCover = null;
        _musicFilePublicId = Guid.Empty;
        _musicMediaPublicId = Guid.Empty;
        _musicDuration = TimeSpan.Zero;
        _musicMediaResponse = null;
        _vocalsMediaPublicId = null;
        _instrumentalMediaPublicId = null;
        _vocalsCachedPath = null;
        _instrumentalCachedPath = null;
        IsStemMixAvailable = false;
        SetStemMixerEnabled(false);
        IsStemMixerLoading = false;
        StemMixBalance = 0;
        // Playback callbacks may still be reading the previous track's samples.
        _waveforms = [];
        _lastPositionSecond = -1;
        _lastLyricPositionInMilliseconds = -1;
        _lastMusicPosition = TimeSpan.Zero;
        _playbackSelection.Clear();
        _lastMusicPresencePublishTick = 0;

        Title = string.Empty;
        PersianTitle = null;
        AlbumTitle = null;
        AlbumPublicId = null;
        LableTitle = null;
        LablePublicId = null;
        CoverImagePath = null;
        PrimaryAccentColor = null;
        CoverDownloadProgress = 0;
        CoverDownloadSpeed = 0;
        Duration = string.Empty;
        CurrentPosition = "0:00:00";

        ViewsCount = 0;
        LiveViewsCount = 0;
        LikesCount = 0;
        ServerWaveformIntensity = 0;

        IsTrackStoriesLoading = true;
        TrackStoriesLoadFailed = false;
        Stories.Clear();
        Genres.Clear();
        MusicDetailsComments.Clear();
        HasFocusedMusicComment = false;
        ResetMusicDiscussion();
        ResetRelatedSections(retainRelatedTab);
        Contributors.Clear();
        Reactions.Clear();
        MusicPlaylists.Clear();
        LyricTranslations.Clear();
        Lyrics.Clear();
        ActiveLyricHeaderGrapheme = -1;
        LyricHeader = null;
        _activeLyricLine = null;
        _activeLyricWord = null;
        ClearWaveformBars();
        _commentStacks.Clear();
        EqualizerComments.Clear();
        MusicListeners.Clear();
        WaveformStructures = [];
        IsWaveformStructureLoading = false;
        _musicListenerAvatarMediaIds.Clear();
        _musicListenerAvatarPaths.Clear();
    }

    public async Task<bool> MarkStoryAsViewedAsync(StoryItemViewModel story, CancellationToken cancellationToken = default)
    {
        if (story.ViewedByMe)
            return true;

        var response = await MizonApi.SendRequestAsync(new StoryViewOperation(new() { StoryPublicId = story.PublicId }), cancellationToken);
        if (response.IsSuccess)
            _dispatcherQueue.TryEnqueue(() =>
            {
                story.ViewedByMe = true;
                foreach (var item in HomeStories.Concat(Stories).Where(item => item.PublicId == story.PublicId))
                    item.ViewedByMe = true;
            });
        return response.IsSuccess;
    }

    public async Task<Mizon.API.Client.Responses.Stories.StoryResponse?> GetStoryDetailsAsync(StoryItemViewModel story, CancellationToken cancellationToken = default)
    {
        var response = await MizonApi.SendRequestAsync(new StoryDetailsOperation(new() { StoryPublicId = story.PublicId }), cancellationToken);
        return response.IsSuccess ? response.Content : null;
    }

    public async Task<string?> PrepareStoryPlaybackAsync(Guid contentMediaPublicId, CancellationToken cancellationToken = default)
    {
        var response = await MizonApi.SendRequestAsync(new MediaOperation(new() { MediaPublicId = contentMediaPublicId }), cancellationToken);
        if (!response.IsSuccess || response.Content is null)
            return null;

        if (!Uri.TryCreate(response.Content.StoragePath, UriKind.Absolute, out var storageUri))
            return null;

        return await _mediaDownloader.DownloadToCacheAsync(response.Content, storageUri, cancellationToken: cancellationToken);
    }

    public async Task<Mizon.API.Client.Responses.Stories.StoryResponse?> SetStoryLikedAsync(Guid storyPublicId, bool liked, CancellationToken cancellationToken)
    {
        var response = await MizonApi.SendRequestAsync(new StoryLikeOperation(new() { StoryPublicId = storyPublicId, Liked = liked }), cancellationToken);
        return response.IsSuccess ? response.Content : null;
    }

    internal async Task<bool> RetryTrackStoriesAsync(Guid musicId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (IsTrackStoriesLoading || !TrackStoriesLoadFailed || _musicLoadCancellationTokenSource is not { } lifetime
            || !IsCurrentMusicLoad(musicId, lifetime.Token)) return false;
        var trackToken = lifetime.Token;
        await GetMusicStoriesAsync(musicId, trackToken, token);
        token.ThrowIfCancellationRequested();
        return IsCurrentMusicLoad(musicId, trackToken) && !TrackStoriesLoadFailed;
    }

    private async Task GetMusicStoriesAsync(Guid musicPublicId, CancellationToken trackToken, CancellationToken requestToken = default)
    {
        if (!IsCurrentMusicLoad(musicPublicId, trackToken)) return;
        using var request = requestToken.CanBeCanceled ? CancellationTokenSource.CreateLinkedTokenSource(trackToken, requestToken) : null;
        var token = request?.Token ?? trackToken;
        IsTrackStoriesLoading = true;
        TrackStoriesLoadFailed = false;
        try
        {
            var response = await MizonApi.SendRequestAsync(new MusicStoriesOperation(new() { MusicPublicId = musicPublicId }), token);
            if (!IsCurrentMusicLoad(musicPublicId, token)) return;
            if (!response.IsSuccess || response.Content is null)
            {
                TrackStoriesLoadFailed = true;
                return;
            }
            var items = response.Content.Stories.Select(story => new StoryItemViewModel
            {
                PublicId = story.PublicId, PreviewMediaPublicId = story.PreviewMediaPublicId,
                CreatorProfileMediaPublicId = story.CreatorProfileMediaPublicId,
                CreatorFirstName = story.CreatorFirstName, CreatorLastName = story.CreatorLastName,
                Title = story.Title, ViewedByMe = story.ViewedByMe
            }).ToArray();
            SynchronizeWidgetItems(Stories, items);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (IsCurrentMusicLoad(musicPublicId, trackToken)) TrackStoriesLoadFailed = true;
        }
        catch (Exception error)
        {
            if (!IsCurrentMusicLoad(musicPublicId, trackToken)) return;
            AppLog.Error("Track stories could not be loaded.", error);
            TrackStoriesLoadFailed = true;
        }
        finally
        {
            if (IsCurrentMusicLoad(musicPublicId, trackToken)) IsTrackStoriesLoading = false;
        }
    }

    private async Task LoadStoryImageSafelyAsync(StoryItemViewModel story, Guid mediaPublicId, bool profile,
        CancellationToken cancellationToken, Func<bool>? canApply = null)
    {
        try { await LoadStoryImageAsync(story, mediaPublicId, profile, cancellationToken, canApply); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) { AppLog.Error("Story preview could not be loaded.", exception); }
    }

    private async Task LoadStoryImageAsync(StoryItemViewModel story, Guid mediaPublicId, bool profile,
        CancellationToken cancellationToken, Func<bool>? canApply = null)
    {
        if (canApply is not null && !await UpdateStoryImagesOnDispatcherAsync(static () => { }, cancellationToken, canApply))
            return;
        var response = await MizonApi.SendRequestAsync(new MediaOperation(new() { MediaPublicId = mediaPublicId }), cancellationToken);
        if (!response.IsSuccess || response.Content is null || !Uri.TryCreate(response.Content.StoragePath, UriKind.Absolute, out var storageUri))
            return;

        var imagePath = await _mediaDownloader.DownloadToCacheAsync(
            response.Content,
            storageUri,
            cancellationToken: cancellationToken);

        await UpdateStoryImagesOnDispatcherAsync(() =>
        {
            if (profile)
                story.CreatorProfileImagePath = imagePath;
            else
                story.PreviewImagePath = imagePath;
        }, cancellationToken, canApply);
    }

    private async Task<bool> UpdateStoryImagesOnDispatcherAsync(Action update, CancellationToken cancellationToken,
        Func<bool>? canApply = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_dispatcherQueue.HasThreadAccess)
        {
            if (canApply?.Invoke() == false) return false;
            update();
            return true;
        }

        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
        if (!_dispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    completion.TrySetCanceled(cancellationToken);
                    return;
                }
                if (canApply?.Invoke() == false)
                {
                    completion.TrySetResult(false);
                    return;
                }
                update();
                completion.TrySetResult(true);
            }
            catch (Exception exception) { completion.TrySetException(exception); }
        })) completion.TrySetResult(false);
        return await completion.Task.ConfigureAwait(false);
    }

    private void MizonSocket_EntityViewersCountChanged(object? sender, MizonSocket.EntityViewersCountChangedEventArgs e)
    {
        // Only update when the event is for current music
        if (string.Equals(e.EntityType, "Music", StringComparison.OrdinalIgnoreCase) && e.EntityId == _musicPublicId)
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                LiveViewsCount = e.Count;
            });
        }
    }

    internal string? GetTrackLink() =>
        AppDeepLinkCatalog.TryCreate("music-details", _musicPublicId, null, null, null, out var route)
            ? route.ToUri() : null;

    internal bool TryCopyTrackLink()
    {
        if (GetTrackLink() is not { } link) return false;

        var data = new DataPackage();
        data.SetText(link);
        Clipboard.SetContent(data);

        var localization = LocalizationService.Current;
        _teachingTipService.ShowMessage(localization.GetString("MusicDetails/CopiedTitle"),
            localization.GetString("MusicDetails/CopiedMessage"), localization.GetString("MusicDetails/Dismiss"));
        return true;
    }

    private Task CopyLinkAsync(object? parameter, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TryCopyTrackLink();
        return Task.CompletedTask;
    }

    internal async Task DesktopShortcutAsync(object? parameter, CancellationToken cancellationToken)
    {
        if (_musicPublicId == Guid.Empty || _isCreatingDesktopShortcut)
            return;

        var musicId = _musicPublicId;
        _isCreatingDesktopShortcut = true;
        DesktopShortcutCommand.RaiseCanExecuteChanged();
        try
        {
            await _shortcutService.CreateMusicDesktopShortcutAsync(musicId, Title, PersianTitle, CoverImagePath);
            var language = LocalizationService.Current;
            _teachingTipService.ShowMessage(language.GetString("MusicDetails/ShortcutCreated"),
                language.GetString("MusicDetails/ShortcutCreatedMessage"), language.GetString("MusicDetails/Dismiss"));
        }
        catch (Exception exception)
        {
            AppLog.Error($"Music desktop shortcut could not be created. MusicPublicId='{musicId}'.", exception);
            var language = LocalizationService.Current;
            _teachingTipService.ShowMessage(language.GetString("MusicDetails/ShortcutFailed"),
                language.GetString("MusicDetails/ShortcutFailedMessage"), language.GetString("MusicDetails/Dismiss"));
        }
        finally
        {
            _isCreatingDesktopShortcut = false;
            DesktopShortcutCommand.RaiseCanExecuteChanged();
        }
    }

    private void MizonSocket_MusicListenersSnapshotReceived(object? sender, MizonSocket.MusicListenersSnapshotEventArgs e)
    {
        if (e.MusicPublicId != _musicPublicId)
            return;

        _dispatcherQueue.TryEnqueue(() =>
        {
            if (e.MusicPublicId != _musicPublicId || _musicLoadCancellationTokenSource?.IsCancellationRequested != false)
                return;
            MusicListeners.Clear();

            foreach (var listener in e.Listeners)
                UpsertMusicListener(listener);
        });
    }

    private void MizonSocket_MusicListenerUpdated(object? sender, MizonSocket.MusicListenerUpdatedEventArgs e)
    {
        if (e.MusicPublicId != _musicPublicId)
            return;

        _dispatcherQueue.TryEnqueue(() =>
        {
            if (e.MusicPublicId == _musicPublicId && _musicLoadCancellationTokenSource?.IsCancellationRequested == false)
                UpsertMusicListener(e.Listener);
        });
    }

    private void MizonSocket_MusicListenerRemoved(object? sender, MizonSocket.MusicListenerRemovedEventArgs e)
    {
        if (e.MusicPublicId != _musicPublicId || e.ClientPublicId == MizonSocket.CurrentClientPublicId)
            return;

        _dispatcherQueue.TryEnqueue(() =>
        {
            if (e.MusicPublicId != _musicPublicId || _musicLoadCancellationTokenSource?.IsCancellationRequested != false)
                return;
            var marker = MusicListeners.FirstOrDefault(x => x.ClientPublicId == e.ClientPublicId);
            if (marker is not null)
                MusicListeners.Remove(marker);
        });
    }

    private void UpsertMusicListener(Mizon.API.MusicListenerPresence listener)
    {
        // The local client must never render itself, even when it has multiple open windows.
        if (listener.ClientPublicId == MizonSocket.CurrentClientPublicId)
            return;

        var now = DateTimeOffset.UtcNow;
        var marker = MusicListeners.FirstOrDefault(x => x.ClientPublicId == listener.ClientPublicId);
        if (marker is null)
        {
            marker = new MusicListenerMarkerItemViewModel
            {
                ClientPublicId = listener.ClientPublicId,
                FirstName = listener.FirstName,
                LastName = listener.LastName,
                Username = listener.Username,
                ProfileMediaPublicId = listener.ProfileMediaPublicId,
                PositionMilliseconds = listener.PositionMilliseconds,
                PositionReceivedAt = now,
                LastServerUpdateAtUtc = listener.UpdatedAtUtc,
                IsPlaying = listener.IsPlaying,
            };

            MusicListeners.Add(marker);
        }
        else
        {
            // SignalR messages can arrive out of order. Never replace a newer presence state
            // with an older one, otherwise the marker visibly jumps back on the waveform.
            if (listener.UpdatedAtUtc < marker.LastServerUpdateAtUtc)
                return;

            marker.FirstName = listener.FirstName;
            marker.LastName = listener.LastName;
            marker.Username = listener.Username;
            marker.ProfileMediaPublicId = listener.ProfileMediaPublicId;
            var predictedPositionMilliseconds = marker.PositionMilliseconds;
            if (marker.IsPlaying)
                predictedPositionMilliseconds += Math.Max(0, (long)(now - marker.PositionReceivedAt).TotalMilliseconds);

            // Regular updates merely refresh the same playback timeline. Preserve its locally
            // interpolated position for small transport-timing differences; meaningful seeks
            // still apply immediately in either direction.
            var positionDifference = listener.PositionMilliseconds - predictedPositionMilliseconds;
            if (marker.IsPlaying && listener.IsPlaying && Math.Abs(positionDifference) <= 750)
                marker.PositionMilliseconds = Math.Max(predictedPositionMilliseconds, listener.PositionMilliseconds);
            else
                marker.PositionMilliseconds = listener.PositionMilliseconds;

            marker.PositionReceivedAt = now;
            marker.LastServerUpdateAtUtc = listener.UpdatedAtUtc;
            marker.IsPlaying = listener.IsPlaying;
        }

        if (listener.ProfileMediaPublicId is Guid profileMediaPublicId
            && _musicListenerAvatarPaths.TryGetValue(profileMediaPublicId, out var cachedImagePath))
        {
            marker.ImageSource = cachedImagePath;
        }
        else if (listener.ProfileMediaPublicId is Guid profileMediaPublicIdToLoad
            && _musicListenerAvatarMediaIds.Add(profileMediaPublicIdToLoad))
        {
            _ = LoadMusicListenerAvatarAsync(profileMediaPublicIdToLoad, CancellationToken.None);
        }

        UpdateMusicListenerMarkerPosition(marker, now);
    }

    private void MusicListenerPositionTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var marker in MusicListeners)
            UpdateMusicListenerMarkerPosition(marker, now);
    }

    private void UpdateMusicListenerMarkerPosition(MusicListenerMarkerItemViewModel marker, DateTimeOffset now)
    {
        var duration = _audioPlayerService.TrackDuration > TimeSpan.Zero
            ? _audioPlayerService.TrackDuration
            : _musicDuration;

        if (duration <= TimeSpan.Zero)
            return;

        var positionMilliseconds = marker.PositionMilliseconds;
        if (marker.IsPlaying)
            positionMilliseconds += Math.Max(0, (long)(now - marker.PositionReceivedAt).TotalMilliseconds);

        marker.CanvasLeft = CalculateMusicListenerCanvasLeft(positionMilliseconds, duration);
    }

    private static double CalculateMusicListenerCanvasLeft(long positionMilliseconds, TimeSpan duration)
    {
        var ratio = Math.Clamp(positionMilliseconds / duration.TotalMilliseconds, 0d, 1d);
        return Math.Clamp(
            (ratio * WaveformContentWidth) - (MusicListenerMarkerSize / 2d),
            0d,
            WaveformContentWidth - MusicListenerMarkerSize);
    }

    private async Task LoadMusicListenerAvatarAsync(Guid mediaPublicId, CancellationToken cancellationToken)
    {
        var mediaResponse = await MizonApi.SendRequestAsync(new MediaOperation(new MediaRequest
        {
            MediaPublicId = mediaPublicId
        }), cancellationToken);

        if (!mediaResponse.IsSuccess || mediaResponse.Content is null)
            return;

        var avatarImagePath = await _mediaDownloader.DownloadToCacheAsync(
            mediaResponse.Content,
            new Uri(mediaResponse.Content.StoragePath),
            cancellationToken: cancellationToken);

        _dispatcherQueue.TryEnqueue(() =>
        {
            _musicListenerAvatarPaths[mediaPublicId] = avatarImagePath;
            foreach (var listener in MusicListeners.Where(x => x.ProfileMediaPublicId == mediaPublicId))
                listener.ImageSource = avatarImagePath;
        });
    }

    internal async Task<bool> ToggleTrackReactionAsync(MusicReactionItemViewModel reaction, CancellationToken cancellationToken = default)
    {
        if (_musicPublicId == Guid.Empty || reaction.IsSaving || !Reactions.Contains(reaction)) return false;

        var track = _musicPublicId;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(
            _musicLoadCancellationTokenSource?.Token ?? CancellationToken.None, cancellationToken);
        var token = request.Token;
        var previous = reaction.ReactedByMe;
        var previousCount = reaction.Count;
        reaction.IsSaving = true;
        reaction.ReactedByMe = !previous;
        reaction.Count = Math.Max(0, previousCount + (previous ? -1 : 1));
        var committed = false;
        try
        {
            var response = await MizonApi.SendRequestAsync(new MusicReactionOperation(new()
            {
                MusicPublicId = track,
                MusicReactionTypePublicId = reaction.MusicReactionTypePublicId,
                Reacted = !previous,
            }), token);
            return committed = response.IsSuccess && !token.IsCancellationRequested;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        catch (Exception error)
        {
            AppLog.Error("Track reaction could not be saved.", error);
            return false;
        }
        finally
        {
            if (!committed)
            {
                reaction.ReactedByMe = previous;
                reaction.Count = previousCount;
            }
            reaction.IsSaving = false;
        }
    }

    private async Task ViewAsync(Guid musicPublicId, CancellationToken cancellationToken)
    {
        await MizonApi.SendRequestAsync(new MusicViewOperation(new()
        {
            MusicPublicId = musicPublicId
        }), cancellationToken);
    }

    private async Task GetMusicContributorsAsync(Guid musicPublicId, CancellationToken cancellationToken)
    {
        IsTrackContributorsLoading = true;
        try
        {
            var response = await MizonApi.SendRequestAsync(new MusicContributorsOperation(new()
            {
                MusicPublicId = musicPublicId,
            }), cancellationToken);
            if (!response.IsSuccess || response.Content is not { } credits ||
                !IsCurrentMusicLoad(musicPublicId, cancellationToken)) return;

            Contributors.Clear();
            foreach (var credit in MusicContributorCredits.Group(credits.Contributors))
            {
                Contributors.Add(new()
                {
                    PersonPublicId = credit.Person.PersonPublicId,
                    FirstName = credit.Person.FirstName ?? string.Empty,
                    LastName = credit.Person.LastName ?? string.Empty,
                    ProfileMediaPublicId = credit.PortraitPublicId,
                    Roles = credit.Roles.Select(role => new MusicContributorRoleViewModel(
                        role.MusicContributorTypePublicId, role.MusicContributorTypeTitle,
                        role.MusicContributorTypePersianTitle)).ToArray()
                });
            }

            IsTrackContributorsLoading = false;
            _nowPlayingCreditsReady = true;
            _ = PublishNowPlayingWhenReadyAsync(musicPublicId, cancellationToken);

            // Share the download and decode if several cards use the same portrait.
            await Task.WhenAll(Contributors.Where(credit => credit.ProfileMediaPublicId.GetValueOrDefault() != Guid.Empty)
                .GroupBy(credit => credit.ProfileMediaPublicId!.Value)
                .Select(group => LoadContributorProfileImageAsync(group, musicPublicId, cancellationToken)));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception error) { AppLog.Error("Music credits could not be loaded.", error); }
        finally
        {
            if (IsCurrentMusicLoad(musicPublicId, cancellationToken))
            {
                IsTrackContributorsLoading = false;
                _nowPlayingCreditsReady = true;
                await PublishNowPlayingWhenReadyAsync(musicPublicId, cancellationToken);
            }
        }
    }

    private async Task LoadContributorProfileImageAsync(IGrouping<Guid, MusicContributorItemViewModel> credits,
        Guid musicPublicId, CancellationToken cancellationToken)
    {
        try
        {
            var response = await MizonApi.SendRequestAsync(new MediaOperation(new MediaRequest
            {
                MediaPublicId = credits.Key
            }), cancellationToken);

            if (!response.IsSuccess || response.Content is not { } media ||
                !Uri.TryCreate(media.StoragePath, UriKind.Absolute, out var uri) ||
                !IsCurrentMusicLoad(musicPublicId, cancellationToken)) return;

            var path = await _mediaDownloader.DownloadToCacheAsync(media, uri, cancellationToken: cancellationToken);
            var portrait = await ImageSourceFactory.LoadNavigationCoverAsync(path, 72, cancellationToken);
            if (!IsCurrentMusicLoad(musicPublicId, cancellationToken)) return;
            foreach (var credit in credits) credit.Portrait = portrait;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception error) { AppLog.Error("A music contributor portrait could not be loaded.", error); }
    }

    private Guid _nowPlayingDetailsTrack;
    private bool _nowPlayingArtworkReady;
    private bool _nowPlayingCreditsReady;
    private bool _nowPlayingPublished;

    private async Task PublishNowPlayingWhenReadyAsync(Guid track, CancellationToken token)
    {
        if (!IsCurrentMusicLoad(track, token) || track != _playingMusicPublicId ||
            track != _nowPlayingDetailsTrack || !_nowPlayingArtworkReady || !_nowPlayingCreditsReady ||
            _nowPlayingPublished || string.IsNullOrWhiteSpace(Title)) return;

        _nowPlayingPublished = true;
        var artist = Contributors.Count > 0
            ? string.Join(", ", Contributors.Select(contributor => $"{contributor.FirstName} {contributor.LastName}".Trim()))
            : null;
        try
        {
            await _audioPlayerService.UpdateNowPlayingAsync(new()
            {
                Title = Title,
                Artist = artist,
                AlbumTitle = AlbumTitle,
                ThumbnailPath = CoverImagePath,
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { AppLog.Error("Unable to publish playback metadata.", error); }
    }

    private async Task PrepareNowPlayingArtworkAsync(Guid track, Guid? media, CancellationToken token)
    {
        try
        {
            if (media.HasValue) await GetMusicCoverFileAsync(track, media.Value, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { AppLog.Error("Unable to load playback artwork.", error); }
        finally
        {
            if (IsCurrentMusicLoad(track, token))
            {
                _nowPlayingArtworkReady = true;
                await PublishNowPlayingWhenReadyAsync(track, token);
            }
        }
    }

    private async Task PlayAsync(object? parameter, CancellationToken cancellationToken)
    {
        if (_isPlaybackTransitioning || _isStemMixerSwitching || _musicPublicId == Guid.Empty ||
            _playlistTransportIntent?.TrackId == _musicPublicId)
            return;

        var musicPublicId = _musicPublicId;
        _isPlaybackTransitioning = true;
        try
        {
            if (HasCurrentTrackSource)
            {
                switch (_audioPlayerService.AudioPlayerState)
                {
                    case AudioPlayerState.Playing:
                        await SetCurrentTrackPlayStateAsync(musicPublicId, false);
                        return;
                    case AudioPlayerState.Paused:
                        await SetCurrentTrackPlayStateAsync(musicPublicId, true);
                        return;
                }
            }

            var startPosition = _playbackSelection.GetStartPosition();
            if (SelectedVoiceVariant is not null || !IsStemMixerEnabled ||
                !await TryStartStemMixAsync(musicPublicId, cancellationToken, startPosition))
            {
                var media = await GetMusicMediaAsync(cancellationToken);
                if (media is null || !IsCurrentMusicLoad(musicPublicId, cancellationToken))
                    return;

                if (!await PlayMainTrackAsync(media, musicPublicId, startPosition, cancellationToken))
                    return;
            }

            if (_audioPlayerService.AudioPlayerState != AudioPlayerState.Playing)
                return;

            if (!IsCurrentMusicLoad(musicPublicId, cancellationToken))
            {
                await _audioPlayerService.StopAsync();
                return;
            }

            OnTrackPlaybackStarted(musicPublicId);
        }
        finally
        {
            _isPlaybackTransitioning = false;
        }
    }

    private void UpdateTrackPlaybackPresentation()
    {
        var state = HasCurrentTrackSource ? _audioPlayerService.AudioPlayerState : AudioPlayerState.Idle;
        IsPlaying = state == AudioPlayerState.Playing;
        PlayType = state switch
        {
            AudioPlayerState.Playing => PlayState.Playing,
            AudioPlayerState.Paused => PlayState.Paused,
            _ => PlayState.Idle
        };
        RefreshTransportPresentation();
    }

    public async Task LoadMusicPlaylistsAsync(bool preserveExistingItems = false, CancellationToken cancellationToken = default)
    {
        if (_musicPublicId == Guid.Empty)
            return;

        var musicId = _musicPublicId;
        var response = await MizonApi.SendRequestAsync(new MusicPlaylistsOperation(new()
        {
            MusicPublicId = musicId
        }), cancellationToken);

        if (!response.IsSuccess || !IsCurrentMusicLoad(musicId, cancellationToken))
            return;

        var existingPlaylists = preserveExistingItems
            ? MusicPlaylists.ToDictionary(x => x.PublicId)
            : [];

        if (!preserveExistingItems)
            MusicPlaylists.Clear();

        foreach (var playlistResponse in response.Content!.MusicPlaylists)
        {
            if (!existingPlaylists.TryGetValue(playlistResponse.PublicId, out var playlist))
            {
                playlist = new()
                {
                    PublicId = playlistResponse.PublicId
                };
                MusicPlaylists.Add(playlist);
            }

            var coverChanged = playlist.LastMusicCoverMediaPublicId != playlistResponse.LastMusicCoverMediaPublicId;
            playlist.Title = playlistResponse.Title;
            playlist.MusicsCount = playlistResponse.MusicsCount;
            playlist.ContainsCurrentMusic = playlistResponse.ContainsCurrentMusic;
            playlist.LastMusicCoverMediaPublicId = playlistResponse.LastMusicCoverMediaPublicId;

            if (!coverChanged)
                continue;

            playlist.LastMusicCoverImagePath = null;
            if (playlistResponse.LastMusicCoverMediaPublicId is Guid coverMediaPublicId)
                _ = LoadMusicPlaylistCoverAsync(playlist, coverMediaPublicId, cancellationToken);
        }

        if (!preserveExistingItems)
            return;

        var responsePlaylistPublicIds = response.Content.MusicPlaylists
            .Select(x => x.PublicId)
            .ToHashSet();

        foreach (var playlist in MusicPlaylists.Where(x => !responsePlaylistPublicIds.Contains(x.PublicId)).ToList())
            MusicPlaylists.Remove(playlist);
    }

    public async Task UpdateMusicPlaylistMembershipAsync(MusicPlaylistItemViewModel? changedPlaylist = null, CancellationToken cancellationToken = default)
    {
        if (_musicPublicId == Guid.Empty)
            return;

        var previousMusicsCount = changedPlaylist?.MusicsCount;
        var previousCoverImagePath = changedPlaylist?.LastMusicCoverImagePath;
        if (changedPlaylist is not null)
        {
            changedPlaylist.MusicsCount = changedPlaylist.ContainsCurrentMusic
                ? changedPlaylist.MusicsCount + 1
                : Math.Max(0, changedPlaylist.MusicsCount - 1);

            if (changedPlaylist.ContainsCurrentMusic && !string.IsNullOrWhiteSpace(CoverImagePath))
                changedPlaylist.LastMusicCoverImagePath = CoverImagePath;
        }

        var selectedPlaylistPublicIds = MusicPlaylists
            .Where(playlist => playlist.ContainsCurrentMusic)
            .Select(playlist => playlist.PublicId)
            .ToList();

        await _musicPlaylistMembershipLock.WaitAsync(cancellationToken);
        try
        {
            var response = await MizonApi.SendRequestAsync(new MusicPlaylistMembershipOperation(new()
            {
                MusicPublicId = _musicPublicId,
                MusicPlaylistPublicIds = selectedPlaylistPublicIds
            }), cancellationToken);

            if (response.IsSuccess)
            {
                HomeLibraryChanged?.Invoke(this, EventArgs.Empty);
                await LoadMusicPlaylistsAsync(true, cancellationToken);
            }
            else if (changedPlaylist is not null && previousMusicsCount is int musicsCount)
            {
                changedPlaylist.MusicsCount = musicsCount;
                changedPlaylist.LastMusicCoverImagePath = previousCoverImagePath;
            }
        }
        finally
        {
            _musicPlaylistMembershipLock.Release();
        }
    }

    public async Task<bool> CreateMusicPlaylistAsync(string title, CancellationToken cancellationToken = default)
    {
        if (_musicPublicId == Guid.Empty)
            return false;

        var response = await MizonApi.SendRequestAsync(new MusicPlaylistCreateOperation(new()
        {
            MusicPublicId = _musicPublicId,
            Title = title
        }), cancellationToken);

        if (!response.IsSuccess)
            return false;

        HomeLibraryChanged?.Invoke(this, EventArgs.Empty);
        await LoadMusicPlaylistsAsync(cancellationToken: cancellationToken);
        return true;
    }

    private async Task LoadMusicPlaylistCoverAsync(
        MusicPlaylistItemViewModel playlist,
        Guid coverMediaPublicId,
        CancellationToken cancellationToken)
    {
        var response = await MizonApi.SendRequestAsync(
            new MediaOperation(new MediaRequest { MediaPublicId = coverMediaPublicId }),
            cancellationToken);

        if (!response.IsSuccess)
            return;

        var media = response.Content!;
        if (!Uri.TryCreate(media.StoragePath, UriKind.Absolute, out var storageUri))
            return;

        try
        {
            var coverImagePath = await _mediaDownloader.DownloadToCacheAsync(
                media,
                storageUri,
                cancellationToken: cancellationToken);

            _dispatcherQueue.TryEnqueue(() => playlist.LastMusicCoverImagePath = coverImagePath);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Music playlist cover could not be downloaded. MediaPublicId='{coverMediaPublicId}'.", exception);
        }
    }

    private async Task<bool> GetMusicAsync(Guid musicPublicId, CancellationToken cancellationToken)
    {
        var baseApiResponse = await MizonApi.SendRequestAsync(new MusicOperation(new()
        {
            MusicPublicId = musicPublicId,
        }), cancellationToken);

        if (baseApiResponse.IsSuccess && IsCurrentMusicLoad(musicPublicId, cancellationToken))
        {
            var musicResponse = baseApiResponse.Content!;
            MusicVideo = musicResponse.MusicVideo;
            if (HasMusicVideo && MusicVideo?.CoverMediaPublicId is Guid coverId && coverId != Guid.Empty)
                _ = LoadMusicVideoCoverAsync(musicPublicId, coverId, cancellationToken);

            Title = musicResponse.Title;
            PrimaryAccentColor = musicResponse.MusicCover?.PrimaryAccentColor;
            _rgbMusicLightingService.PreviewTrack(musicPublicId, PrimaryAccentColor);

            if (!string.IsNullOrWhiteSpace(musicResponse.PersianTitle))
                PersianTitle = $"({musicResponse.PersianTitle})";

            ViewsCount = musicResponse.ViewsCount;
            LikesCount = musicResponse.LikesCount;
            AlbumTitle = musicResponse.MusicAlbum?.Title;
            AlbumPublicId = musicResponse.MusicAlbum?.PublicId;
            ApplyDetailsTabs(_detailsTabs.ResolveAlbum(AlbumPublicId is not null));
            LableTitle = musicResponse.MusicLabel?.Title;
            LablePublicId = musicResponse.MusicLabel?.PublicId;
            
            Genres.Clear();
            musicResponse.MusicGenres.ForEach(g =>
            {
                Genres.Add(new()
                {
                    PublicId = g.PublicId,
                    Title = g.Title,
                    PersianTitle = g.PersianTitle
                });
            });

            // After successfully loading music info, join SignalR entity group
            // so this client will receive live viewer count updates for this music.
            if (NavigationService.CurrentInternalPage is MusicsPage)
                _ = MizonSocket.JoinEntityAsync("Music", musicPublicId, cancellationToken);

            _nowPlayingDetailsTrack = musicPublicId;
            _ = PrepareNowPlayingArtworkAsync(musicPublicId, musicResponse.MusicCover?.MediaPublicId, cancellationToken);
            if (RelatedLoad is { HasFailed: false }) _ = LoadSelectedRelatedTracksAsync(default);
            return IsCurrentMusicLoad(musicPublicId, cancellationToken);
        }

        return false;
    }

    private async Task GetMusicFileAsync(Guid musicPublicId, CancellationToken cancellationToken)
    {
        var baseApiResponse = await MizonApi.SendRequestAsync(new MusicFileOperation(new()
        {
            MusicPublicId = musicPublicId,
        }), cancellationToken);

        if (baseApiResponse.IsSuccess && IsCurrentMusicLoad(musicPublicId, cancellationToken))
        {
            var musicFileResponse = baseApiResponse.Content!;

            _musicFilePublicId = musicFileResponse.MusicFilePublicId;
            _musicMediaPublicId = musicFileResponse.MediaPublicId;
            _musicDuration = musicFileResponse.Duration;
            Duration = _musicDuration.ToString(_musicDuration.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
            _musicMediaResponse = new()
            {
                MediaPublicId = musicFileResponse.MediaPublicId,
                TotalChunks = musicFileResponse.TotalChunks,
                ChunkSize = musicFileResponse.ChunkSize,
                FileHash = musicFileResponse.FileHash,
                FileName = musicFileResponse.FileName,
                FileSize = musicFileResponse.FileSize,
                StoragePath = musicFileResponse.StoragePath,
                Category = "music",
            };
            GetCompletedMusicDownloadPath();
        }
    }

    private async Task GetMusicStemMixAsync(Guid musicPublicId, CancellationToken cancellationToken)
    {
        var response = await MizonApi.SendRequestAsync(new MusicStemMixOperation(new()
        {
            MusicPublicId = musicPublicId
        }), cancellationToken);

        if (!response.IsSuccess || response.Content is null || !IsCurrentMusicLoad(musicPublicId, cancellationToken))
            return;

        var stems = response.Content;
        // The two stems and the original must use the same recording and timeline.
        IsStemMixAvailable = stems.IsAvailable && _musicFilePublicId != Guid.Empty &&
            stems.MusicFilePublicId == _musicFilePublicId &&
            stems.VocalsMediaPublicId.GetValueOrDefault() != Guid.Empty &&
            stems.InstrumentalMediaPublicId.GetValueOrDefault() != Guid.Empty &&
            stems.VocalsMediaPublicId != stems.InstrumentalMediaPublicId;

        if (!IsStemMixAvailable)
            return;

        _vocalsMediaPublicId = stems.VocalsMediaPublicId;
        _instrumentalMediaPublicId = stems.InstrumentalMediaPublicId;

        if (IsStemMixerActive)
        {
            StemMixBalance = _audioPlayerService.StemMixBalance * 100d;
            SetStemMixerEnabled(_playingVoiceVariant is { } playing && playing.MusicId == musicPublicId
                ? playing.ManualMixer
                : SelectedVoiceVariant is null || IsStemMixerEnabled);
        }
    }

    private async Task SwitchStemMixerAsync(bool enable, Guid musicPublicId, CancellationToken token)
    {
        _isStemMixerSwitching = true;
        IsStemMixerLoading = true;
        try
        {
            if (SelectedVoiceVariant is not null && IsStemMixerActive)
            {
                _audioPlayerService.StemMixBalance = enable ? StemMixBalance / 100d : 0d;
                RememberPlayingVoiceVariant(musicPublicId);
            }
            else if (enable)
            {
                var paths = await GetStemCachedPathsAsync(musicPublicId, token);
                if (paths is not null && IsCurrentMusicLoad(musicPublicId, token) && HasCurrentTrackSource)
                {
                    await _audioPlayerService.SwitchStemMixAsync(paths.Value.VocalsPath, paths.Value.InstrumentalPath,
                        StemMixBalance / 100d, token);
                    if (IsCurrentMusicLoad(musicPublicId, token) && IsStemMixerActive)
                        _audioPlayerService.StemMixBalance = StemMixBalance / 100d;
                }
            }
            else
            {
                var media = await GetMusicMediaAsync(token);
                if (media is not null && IsCurrentMusicLoad(musicPublicId, token) && IsStemMixerActive)
                    await _audioPlayerService.SwitchToMainAsync(ResolveTrackSource(media).PlaybackPath, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception)
        {
            AppLog.Error("Unable to switch the active track's stem mix.", exception);
        }
        finally
        {
            if (IsCurrentMusicLoad(musicPublicId, token))
                SetStemMixerEnabled(SelectedVoiceVariant is not null && IsStemMixerActive ? enable : IsStemMixerActive);
            _isStemMixerSwitching = false;
            IsStemMixerLoading = false;
        }
    }

    private async Task<bool> TryStartStemMixAsync(Guid musicPublicId, CancellationToken token, TimeSpan? startPosition = null)
    {
        IsStemMixerLoading = true;
        try
        {
            var paths = await GetStemCachedPathsAsync(musicPublicId, token);
            token.ThrowIfCancellationRequested();
            if (paths is not null && IsCurrentMusicLoad(musicPublicId, token))
            {
                await _audioPlayerService.PlayStemMixAsync(paths.Value.VocalsPath, paths.Value.InstrumentalPath,
                    IsStemMixerEnabled ? StemMixBalance / 100d : 0d, token, startPosition);
                FinishStreamingCache(musicPublicId);
                if (IsCurrentMusicLoad(musicPublicId, token) && _audioPlayerService.IsStemMixing)
                    _audioPlayerService.StemMixBalance = IsStemMixerEnabled ? StemMixBalance / 100d : 0d;
                return _audioPlayerService.IsStemMixing;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            AppLog.Error("Unable to start the track's stem mix.", exception);
        }

        finally
        {
            IsStemMixerLoading = false;
        }

        if (IsCurrentMusicLoad(musicPublicId, token))
            SetStemMixerEnabled(false);
        return false;
    }

    private async Task<(string VocalsPath, string InstrumentalPath)?> GetStemCachedPathsAsync(Guid musicPublicId, CancellationToken token)
    {
        if (_vocalsCachedPath is not null && _instrumentalCachedPath is not null &&
            File.Exists(_vocalsCachedPath) && File.Exists(_instrumentalCachedPath))
            return (_vocalsCachedPath, _instrumentalCachedPath);

        if ((SelectedVoiceVariant?.VocalsMediaPublicId ?? _vocalsMediaPublicId) is not { } vocalsId ||
            (SelectedVoiceVariant?.InstrumentalMediaPublicId ?? _instrumentalMediaPublicId) is not { } instrumentalId)
            return null;

        var vocalsTask = DownloadStemAsync(vocalsId, token);
        var instrumentalTask = DownloadStemAsync(instrumentalId, token);
        await Task.WhenAll(vocalsTask, instrumentalTask);

        if (!IsCurrentMusicLoad(musicPublicId, token) || await vocalsTask is not { } vocalsPath ||
            await instrumentalTask is not { } instrumentalPath ||
            string.Equals(vocalsPath, instrumentalPath, StringComparison.OrdinalIgnoreCase))
            return null;

        _vocalsCachedPath = vocalsPath;
        _instrumentalCachedPath = instrumentalPath;
        return (vocalsPath, instrumentalPath);
    }

    private async Task<string?> DownloadStemAsync(Guid mediaId, CancellationToken token)
    {
        var response = await MizonApi.SendRequestAsync(new MediaOperation(new MediaRequest { MediaPublicId = mediaId }), token);
        if (!response.IsSuccess || response.Content is not { } media ||
            !Uri.TryCreate(media.StoragePath, UriKind.Absolute, out var uri))
            return null;

        var path = await _mediaDownloader.DownloadToCacheAsync(media, uri, cancellationToken: token);
        return File.Exists(path) ? path : null;
    }

    private async Task<MediaResponse?> GetMusicMediaAsync(CancellationToken cancellationToken)
    {
        if (_musicMediaResponse is not null)
            return _musicMediaResponse;

        var musicPublicId = _musicPublicId;
        if (_musicMediaPublicId == Guid.Empty)
        {
            await GetMusicFileAsync(musicPublicId, cancellationToken);
            if (!IsCurrentMusicLoad(musicPublicId, cancellationToken) || _musicMediaPublicId == Guid.Empty)
                return null;
            if (_musicMediaResponse is not null)
                return _musicMediaResponse;
        }

        var baseApiResponse = await MizonApi.SendRequestAsync(
            new MediaOperation(new MediaRequest { MediaPublicId = _musicMediaPublicId }),
            cancellationToken);

        if (!baseApiResponse.IsSuccess || !IsCurrentMusicLoad(musicPublicId, cancellationToken))
            return null;

        _musicMediaResponse = baseApiResponse.Content!;
        return _musicMediaResponse;
    }

    private async Task GetMusicCoverFileAsync(Guid musicPublicId, Guid mediaPublicId, CancellationToken cancellationToken)
    {
        var baseApiResponse = await MizonApi.SendRequestAsync(new MediaOperation(new MediaRequest { MediaPublicId = mediaPublicId }), cancellationToken);


        if (baseApiResponse.IsSuccess && baseApiResponse.Content is { } mediaResponse
            && IsCurrentMusicLoad(musicPublicId, cancellationToken)
            && Uri.TryCreate(mediaResponse.StoragePath, UriKind.Absolute, out var uri))
        {
            var progress = new Progress<MediaDownloader.MediaDownloadProgress>(downloadProgress =>
            {
                if (!IsCurrentMusicLoad(musicPublicId, cancellationToken)) return;
                CoverDownloadProgress = downloadProgress.FileSize > 0
                    ? Math.Min(1d, (double)downloadProgress.TotalDownloaded / downloadProgress.FileSize)
                    : 0d;
                CoverDownloadSpeed = downloadProgress.InstantaneousSpeedBytesPerSecond;
            });

            CoverDownloadProgress = 0;
            var coverImagePath = await _mediaDownloader.DownloadToCacheAsync(
                mediaResponse,
                uri,
                progress: progress,
                cancellationToken: cancellationToken);

            if (!IsCurrentMusicLoad(musicPublicId, cancellationToken)) return;
            CoverDownloadProgress = 1;
            CoverImagePath = coverImagePath;
        }
    }

    private async Task LoadMusicVideoCoverAsync(Guid musicPublicId, Guid coverId, CancellationToken token)
    {
        try
        {
            var cover = await ProfileImageLoader.LoadAsync(MizonApi, _mediaDownloader, coverId, token);
            if (IsCurrentMusicLoad(musicPublicId, token))
                MusicVideoCover = cover.Image;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            AppLog.Error("Unable to load the small music-video cover.", error);
        }
    }

    private async Task LoadWaveformStructuresAsync(Guid musicPublicId, Guid filePublicId, CancellationToken token)
    {
        IsWaveformStructureLoading = true;
        try
        {
            var response = await MizonApi.SendRequestAsync(new MusicFileStructuresOperation(new() { MusicFilePublicId = filePublicId }), token);
            if (IsCurrentMusicLoad(musicPublicId, token) && _musicFilePublicId == filePublicId &&
                response is { IsSuccess: true, Content: { } content } && content.MusicFilePublicId == filePublicId)
            {
                WaveformStructures = content.Segments
                    .Select(segment => MusicFileStructureItemViewModel.Create(segment, _musicDuration))
                    .OfType<MusicFileStructureItemViewModel>()
                    .ToArray();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            AppLog.Error("Unable to load the waveform structure.", error);
        }
        finally
        {
            if (IsCurrentMusicLoad(musicPublicId, token) && _musicFilePublicId == filePublicId)
                IsWaveformStructureLoading = false;
        }
    }

    private async Task GetMusicFileWaveformAsync(Guid musicPublicId, Guid musicFilePublicId, CancellationToken cancellationToken)
    {
        var baseResponse = await MizonApi.SendRequestAsync(new MusicFileWaveformOperation(new MusicFileWaveformRequest
        {
            MusicFilePublicId = musicFilePublicId
        }), cancellationToken);
        if (!IsCurrentMusicLoad(musicPublicId, cancellationToken)) return;

        ClearWaveformBars();
        if (baseResponse.IsSuccess)
        {
            var waveformResponse = baseResponse.Content!;
            var waveforms = waveformResponse.Waveforms.OrderBy(x => x.OffsetInMilliseconds).ToList();
            _waveforms = waveforms;
            if (_musicFilePublicId == musicFilePublicId)
            {
                _rgbMusicLightingService.PreviewTrack(musicPublicId, PrimaryAccentColor ?? waveformResponse.LightingProfile.PrimaryColor);
                _rgbMusicLightingService.ConfigureWaveform(waveforms);
            }

            if (waveforms.Count == 0)
            {
                GenerateFallbackBars();
                return;
            }



            // Use RMS to compute heights. Find max RMS to normalize.
            float maxRms = waveforms.Max(w => Math.Abs(w.RMS));
            if (maxRms <= 0) maxRms = waveforms.Max(w => Math.Abs(w.Peak));
            if (maxRms <= 0) maxRms = 1f;

            var demoSamples = CreateWaveformDemoSamples();
            for (int i = 0; i < BarCount; i++)
            {
                // map i to waveform index (resample)
                int idx = (int)((double)i * waveforms.Count / BarCount);
                if (idx >= waveforms.Count) idx = waveforms.Count - 1;

                var w = waveforms[idx];

                // normalize RMS to height range
                float normalized = Math.Clamp(Math.Abs(w.RMS) / maxRms, 0f, 1f);
                int topHeight = MinHeight + (int)(normalized * (MaxHeight - MinHeight));

                Bars.Add(new EqualizerBarItemViewModel
                {
                    TopHeight = topHeight,
                    BottomHeight = (int)(topHeight * 0.5),
                    TopColor = NormalBrush,
                    DemoIntensityBrush = WaveformDemoBrush,
                    DemoIntensityHeight = WaveformDemoHeight(demoSamples, i, topHeight),
                    BottomColor = BottomNormalBrush
                });
            }
            UpdatePlayedPosition(TrackCursor);
            return;
        }


        // fallback
        GenerateFallbackBars();
    }

    private async Task GetMusicCommentsAsync(Guid musicPublicId, CancellationToken token)
    {
        var response = await MizonApi.SendRequestAsync(new MusicCommentsOperation(new()
        {
            MusicPublicId = musicPublicId,
            PageSize = 100,
            TimedOnly = true
        }), token);

        if (!response.IsSuccess || response.Content is not { } content || !IsCurrentMusicLoad(musicPublicId, token))
            return;

        var loadedIds = EqualizerComments.Select(marker => marker.PublicId).ToHashSet();
        var currentClientId = MizonSocket.CurrentClientPublicId;
        foreach (var comment in content.MusicComments)
        {
            if (!loadedIds.Add(comment.PublicId))
                continue;

            var marker = AddWaveformComment(comment.PublicId, comment.Timestamp, comment.Text,
                MusicWaveformTimeline.IsOwnComment(comment.ClientPublicId, currentClientId));
            if (comment.ProfileMediaPublicId.GetValueOrDefault() != Guid.Empty)
                _ = LoadCommentAvatarAsync(musicPublicId, marker, comment.ProfileMediaPublicId!.Value, token);
        }
    }

    private EqualizerCommentItemViewModel AddWaveformComment(Guid id, TimeSpan? timestamp, string text, bool isOwnComment)
    {
        var stackIndex = 0;
        if (timestamp is { } position)
        {
            _commentStacks.TryGetValue(position, out stackIndex);
            _commentStacks[position] = stackIndex + 1;
        }

        var marker = new EqualizerCommentItemViewModel
        {
            PublicId = id,
            Timestamp = timestamp,
            Text = text,
            CanvasLeft = MusicWaveformTimeline.GetMarkerLeft(timestamp, _musicDuration, EqualizerComments.Count),
            CanvasTop = MusicWaveformTimeline.GetCommentMarkerTop(stackIndex),
            IsOwnComment = isOwnComment
        };

        EqualizerComments.Add(marker);
        return marker;
    }

    private async Task LoadPostedCommentAvatarAsync(Guid musicPublicId, EqualizerCommentItemViewModel marker, CancellationToken token)
    {
        try
        {
            var response = await MizonApi.SendRequestAsync(new MusicCommentsOperation(new()
            {
                MusicPublicId = musicPublicId,
                MusicCommentPublicId = marker.PublicId
            }), token);

            var comment = response.IsSuccess ? response.Content?.MusicComments.FirstOrDefault() : null;
            if (comment?.ProfileMediaPublicId is Guid mediaId && mediaId != Guid.Empty &&
                IsCurrentMusicLoad(musicPublicId, token))
                await LoadCommentAvatarAsync(musicPublicId, marker, mediaId, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception)
        {
            AppLog.Error("Unable to load the new waveform comment's portrait.", exception);
        }
    }

    private async Task LoadCommentAvatarAsync(Guid musicPublicId, EqualizerCommentItemViewModel marker, Guid mediaId, CancellationToken token)
    {
        try
        {
            var profile = await ProfileImageLoader.LoadAsync(MizonApi, _mediaDownloader, mediaId, token);
            if (IsCurrentMusicLoad(musicPublicId, token))
                marker.ImageSource = profile.Image;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception)
        {
            AppLog.Error("Unable to load a waveform comment portrait.", exception);
        }
    }

    private async Task GetMusicLyricsAsync(Guid musicPublicId, CancellationToken cancellationToken)
    {
        try
        {
            var languages = await MizonApi.SendRequestAsync(new MusicLyricOperation(new()
            {
                MusicPublicId = musicPublicId,
            }), cancellationToken);
            if (!languages.IsSuccess || languages.Content is not { } available ||
                !IsCurrentMusicLoad(musicPublicId, cancellationToken))
                return;

            var lyric = available.MusicLyricLanguages.FirstOrDefault(item =>
                item.MusicLyricPublicId == available.OriginalMusicLyricPublicId)
                ?? available.MusicLyricLanguages.FirstOrDefault();
            if (lyric is null)
                return;

            var response = await MizonApi.SendRequestAsync(new MusicLyricLineOperation(new()
            {
                MusicLyricPublicId = lyric.MusicLyricPublicId,
            }), cancellationToken);
            if (!response.IsSuccess || response.Content is not { } content ||
                !IsCurrentMusicLoad(musicPublicId, cancellationToken))
                return;

            foreach (var line in content.MusicLyricLines)
            {
                var item = new MusicLyricLineItemViewModel
                {
                    StartTimeInMilliseconds = line.StartTimeInMilliseconds,
                    EndTimeInMilliseconds = line.EndTimeInMilliseconds,
                    LineOrder = line.LineOrder,
                    Text = line.Text,
                };
                foreach (var word in line.MusicLyricLineWords)
                {
                    item.Words.Add(new()
                    {
                        StartTimeInMilliseconds = word.StartTimeInMilliseconds,
                        EndTimeInMilliseconds = word.EndTimeInMilliseconds,
                        WordOrder = word.WordOrder,
                        Text = word.Text,
                    });
                }
                Lyrics.Add(item);
            }

            var seenLanguages = new HashSet<Guid> { lyric.LanguagePublicId };
            var localization = LocalizationService.Current;
            foreach (var translation in available.MusicLyricLanguages)
            {
                if (!seenLanguages.Add(translation.LanguagePublicId)) continue;
                if (LyricTranslations.Count == 0)
                    LyricTranslations.Add(new(Guid.Empty, localization.GetString("MusicDetails/OriginalLyrics", localization.Revision)));
                var title = localization.IsPersian
                    ? translation.LanguagePersianTitle ?? translation.LanguageTitle
                    : translation.LanguageTitle;
                LyricTranslations.Add(new(translation.MusicLyricPublicId, title));
            }

            UpdateLyricPlaybackState(PlaybackPositionInMilliseconds);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Track navigation or page exit canceled the request.
        }
        catch (Exception exception)
        {
            AppLog.Error($"Unable to load lyrics for track '{musicPublicId}'.", exception);
        }
    }

    public ObservableCollection<LyricTranslationOption> LyricTranslations { get; } = [];



    internal async Task<IReadOnlyDictionary<int, string>?> ReadLyricTranslationAsync(Guid musicId, Guid lyricId, CancellationToken token)
    {
        if (!IsCurrentMusicLoad(musicId, token) || !LyricTranslations.Any(item => item.PublicId == lyricId))
            return null;

        var response = await MizonApi.SendRequestAsync(new MusicLyricLineOperation(new()
        {
            MusicLyricPublicId = lyricId,
        }), token);
        if (!response.IsSuccess || response.Content is not { } lines || !IsCurrentMusicLoad(musicId, token))
            return null;

        var translation = new Dictionary<int, string>();
        foreach (var line in lines.MusicLyricLines) translation.TryAdd(line.LineOrder, line.Text);
        return translation;
    }

    internal int? ActiveLyricLineOrder => _activeLyricLine?.LineOrder;

    private void UpdateLyricPlaybackState(int positionInMilliseconds)
    {
        if (Lyrics.Count == 0)
            return;

        var activeLine = Lyrics.FirstOrDefault(line =>
            positionInMilliseconds >= line.StartTimeInMilliseconds &&
            positionInMilliseconds < Math.Max(line.EndTimeInMilliseconds, line.StartTimeInMilliseconds + 1));

        if (!ReferenceEquals(_activeLyricLine, activeLine))
        {
            if (_activeLyricLine is not null)
                _activeLyricLine.IsActive = false;

            _activeLyricLine = activeLine;
            if (activeLine is not null)
                activeLine.IsActive = true;

            LyricHeader = activeLine is null ? null : LyricHeaderTimeline.Create(activeLine.LineOrder,
                activeLine.Text, activeLine.StartTimeInMilliseconds, activeLine.EndTimeInMilliseconds,
                activeLine.Words.Select(word => new TimedLyricWord(word.Text, word.StartTimeInMilliseconds, word.EndTimeInMilliseconds)));
        }

        var activeWord = activeLine?.Words.FirstOrDefault(word =>
            positionInMilliseconds >= word.StartTimeInMilliseconds &&
            positionInMilliseconds < Math.Max(word.EndTimeInMilliseconds, word.StartTimeInMilliseconds + 1));

        if (!ReferenceEquals(_activeLyricWord, activeWord))
        {
            if (_activeLyricWord is not null)
                _activeLyricWord.IsActive = false;

            _activeLyricWord = activeWord;
            if (_activeLyricWord is not null)
                _activeLyricWord.IsActive = true;
        }

        ActiveLyricHeaderGrapheme = LyricHeader?.FindActiveGrapheme(positionInMilliseconds) ?? -1;
    }

    private async Task GetMusicReactionsAsync(Guid musicPublicId, CancellationToken cancellationToken)
    {
        var typesTask = MizonApi.SendRequestAsync(new MusicReactionTypesOperation(new()), cancellationToken).AsTask();
        var reactionsTask = MizonApi.SendRequestAsync(new MusicReactionsOperation(new() { MusicPublicId = musicPublicId }), cancellationToken).AsTask();
        await Task.WhenAll(typesTask, reactionsTask);
        var reactionTypesResponse = await typesTask;
        var reactionsResponse = await reactionsTask;
        if (cancellationToken.IsCancellationRequested || !reactionTypesResponse.IsSuccess ||
            !reactionsResponse.IsSuccess || _musicPublicId != musicPublicId)
            return;

        var reactions = reactionTypesResponse.Content!.MusicReactionTypes
            .Select(type => new MusicReactionItemViewModel
            {
                Count = 0,
                Emoji = type.Emoji,
                MusicReactionTypePublicId = type.PublicId,
                ReactedByMe = false,
            })
            .ToList();

        foreach (var item in reactionsResponse.Content!.MusicReactionItems)
        {
            var reaction = reactions
                .FirstOrDefault(reaction => reaction.MusicReactionTypePublicId == item.MusicReactionTypePublicId);

            if (reaction is not null)
            {
                reaction.Count = item.Count;
                reaction.ReactedByMe = item.ReactedByMe;
            }
        }

        if (_musicPublicId != musicPublicId)
            return;

        Reactions.Clear();
        foreach (var reaction in reactions)
            Reactions.Add(reaction);
    }
}
