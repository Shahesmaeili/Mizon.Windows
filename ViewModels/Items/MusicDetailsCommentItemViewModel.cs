using Mizon.Windows.Services;
using System;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Mizon.Windows.Common;
using Mizon.API.Client.Responses.Musics;
using System.Collections.Generic;

namespace Mizon.Windows.ViewModels.Items;

public sealed class MusicDetailsCommentItemViewModel : ViewModelBase
{
    public Guid PublicId { get; init; }
    public Guid ClientPublicId { get; init; }
    public string FirstName { get; init; } = string.Empty;
    public string LastName { get; init; } = string.Empty;
    public string? Username { get; init; }
    public string Text { get; init; } = string.Empty;
    public TimeSpan? Timestamp { get; init; }
    public Guid? ProfileMediaPublicId { get; init; }
    public Guid? ParentPublicId { get; init; }
    public string? Platform
    {
        get;
        init
        {
            field = value?.Trim();
            var platform = field?.ToLowerInvariant();
            IsWebPlatform = platform is "web" or "browser" or "web browser";
            PlatformLogo = platform switch
            {
                "windows" or "windows desktop" or "winui" => _windowsLogo ??= LoadPlatformLogo("windows"),
                "mac" or "macos" or "mac os" or "os x" or "ios" or "iphone" or "ipados" or "ipad" or "watchos" or "apple watch" or "tvos" =>
                    _appleLogo ??= LoadPlatformLogo("apple"),
                "android" or "android tv" or "google tv" or "wear os" or "wearos" =>
                    _androidLogo ??= LoadPlatformLogo("android2"),
                _ => null
            };
        }
    }

    private static SvgImageSource? _windowsLogo, _appleLogo, _androidLogo;
    private static SvgImageSource LoadPlatformLogo(string name) => new(new Uri($"ms-appx:///Assets/PlatformLogos/{name}.svg"));
    public ImageSource? PlatformLogo { get; private init; }
    public bool IsWebPlatform { get; private init; }
    public bool HasPlatformIcon => PlatformLogo is not null || IsWebPlatform;
    public string PlatformLabel => Platform ?? string.Empty;
    public DateTimeOffset CreatedAt { get; init; }
    public int ReplyCount { get; init; }
    public bool HasReplies => ReplyCount > 0;
    public bool HasTimestamp => Timestamp.HasValue;
    public bool HasTags => Tags.Count != 0;
    public List<MusicCommentTagItem> Tags { get; init; } = [];
    public int Likes { get => field; set => SetField(ref field, value); }
    public int Dislikes { get => field; set => SetField(ref field, value); }
    public int MyVote
    {
        get => field;
        set
        {
            if (!SetField(ref field, value)) return;
            OnPropertyChanged(nameof(Liked));
            OnPropertyChanged(nameof(Disliked));
        }
    }
    public bool Liked => MyVote == 1;
    public bool Disliked => MyVote == -1;
    public bool IsVoting
    {
        get => field;
        set { if (SetField(ref field, value)) OnPropertyChanged(nameof(CanVote)); }
    }
    public bool CanVote => !IsVoting;
    public void ApplyVotes(int likes, int dislikes, int mine)
    {
        Likes = likes;
        Dislikes = dislikes;
        MyVote = mine;
        OnPropertyChanged(nameof(Liked));
        OnPropertyChanged(nameof(Disliked));
    }
    public string CommentDate(int revision) => CreatedAt == default ? string.Empty :
        CreatedAt.ToLocalTime().ToString("g", System.Globalization.CultureInfo.GetCultureInfo(Localization.LanguageTag));
    public bool IsActivityTarget
    {
        get => field;
        set
        {
            if (!SetField(ref field, value)) return;
            OnPropertyChanged(nameof(ActivityHighlightOpacity));
        }
    }
    public double ActivityHighlightOpacity => IsActivityTarget ? 1 : 0;
    public LocalizationService Localization => LocalizationService.Current;
    public string Label(string key, int revision) => Localization.GetString("MusicDetails/" + key, revision);
    public string RepliesLabel(int revision) => Localization.Format("MusicDetails/CommentReplies", ReplyCount);
    public string OpenRepliesLabel(int revision) => Localization.Format("MusicDetails/CommentOpenReplies", ReplyCount);
    public string TimestampAutomationName(int revision) => Localization.Format("MusicDetails/CommentPlayAt", TimestampText);
    public string AutomationName(int revision) => Timestamp is null
        ? Localization.Format("MusicDetails/CommentBy", FullName, Text)
        : Localization.Format("MusicDetails/TimedCommentBy", FullName, Text, TimestampText);

    public string FullName => $"{FirstName} {LastName}".Trim();
    public string TimestampText => Timestamp is not { } position ? string.Empty :
        position.ToString(position.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");

    internal void SetProfileImage(ImageSource image) => ProfileImage = image;

    public ImageSource? ProfileImage
    {
        get => field;
        private set => SetField(ref field, value);
    }
}
