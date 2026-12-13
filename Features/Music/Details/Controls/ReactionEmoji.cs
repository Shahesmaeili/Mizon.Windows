using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Mizon.Windows.Features.Profiles.Mood;

namespace Mizon.Windows.Features.Music.Details.Controls;

public sealed partial class ReactionEmoji : Grid
{
    private static Task<MoodEmojiAtlas?>? _atlas;
    private readonly SymbolIcon _placeholder = new() { Symbol = Symbol.Emoji, Opacity = .45 };
    private readonly MatrixTransform _transform = new();
    private readonly ImageBrush _brush;

    public static readonly DependencyProperty EmojiProperty = DependencyProperty.Register(
        nameof(Emoji), typeof(string), typeof(ReactionEmoji),
        new PropertyMetadata(string.Empty, static (sender, _) => ((ReactionEmoji)sender).Refresh()));

    public string Emoji
    {
        get => (string)GetValue(EmojiProperty);
        set => SetValue(EmojiProperty, value);
    }

    public ReactionEmoji()
    {
        _brush = new ImageBrush { Stretch = Stretch.Fill, RelativeTransform = _transform };
        Children.Add(_placeholder);
        Loaded += (_, _) => Refresh();
        Unloaded += (_, _) => Background = null;
    }

    internal static string Key(string emoji) => emoji.Replace("\uFE0F", string.Empty, StringComparison.Ordinal);

    private async void Refresh()
    {
        if (!IsLoaded) return;
        var emoji = Emoji;
        Background = null;
        _placeholder.Visibility = Visibility.Visible;
        var atlas = await (_atlas ??= MoodEmojiAtlas.LoadAsync(CancellationToken.None));
        if (!IsLoaded || Emoji != emoji || atlas is null) return;
        if (!atlas.TryGetCell(emoji, out var source, out var transform) &&
            !atlas.TryGetCell(Key(emoji), out source, out transform)) return;
        _transform.Matrix = transform;
        _brush.ImageSource = source;
        Background = _brush;
        _placeholder.Visibility = Visibility.Collapsed;
    }
}
