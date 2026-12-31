using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Mizon.Windows.Features.Profiles;
using Mizon.Windows.Messenger;
using Mizon.Windows.Shared.Controls;
using Windows.Storage;
using Windows.UI;
using WinRT;

namespace Mizon.Windows.Taskbar;

internal sealed class TaskbarContact : IDisposable
{
    private readonly PresenceAvatar _avatar = new() { Width = 32, Height = 32 };
    private readonly TextBlock _count = new()
    {
        FontSize = 10.5, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
        Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
        IsTextScaleFactorEnabled = false, VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Border _badge = new()
    {
        MinWidth = 17, Height = 17, CornerRadius = new(9), Padding = new(4, 0, 4, 0),
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        Background = new SolidColorBrush(Color.FromArgb(255, 208, 30, 60)),
        IsHitTestVisible = false, Visibility = Visibility.Collapsed
    };
    private readonly Action<Guid> _open;
    private readonly Action _imageChanged;
    private string? _imagePath;
    private CancellationTokenSource? _photo;
    private bool _english;

    internal TaskbarContact(Guid id, Action<Guid> open, Action imageChanged)
    {
        Id = id;
        _open = open;
        _imageChanged = imageChanged;
        _count.HorizontalAlignment = HorizontalAlignment.Center;
        _badge.Child = _count;
        AutomationProperties.SetAccessibilityView(_avatar, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(_badge, AccessibilityView.Raw);
        var content = new Grid { IsHitTestVisible = false, FlowDirection = FlowDirection.LeftToRight };
        content.Children.Add(_avatar);
        content.Children.Add(_badge);
        Button = new AuthActionButton
        {
            Style = Application.Current.Resources["ProfileAvatarButtonStyle"].As<Style>(),
            Width = QuickChatPlacement.Slot, Height = QuickChatPlacement.Slot, Padding = new(0),
            FocusVisualMargin = new(-2), CornerRadius = new(20), HoverScale = 1.07, PressedScale = .91,
            Content = content, AnimationTarget = _avatar.AnimationTarget, UseSystemFocusVisuals = true
        };
        Button.Click += Open;
        AutomationProperties.SetLiveSetting(Button, AutomationLiveSetting.Polite);
    }

    internal Guid Id { get; }
    internal AuthActionButton Button { get; }
    internal ImageSource? Source => _avatar.Source;
    internal ChatPeer? Peer { get; private set; }

    internal void Update(ChatPeer peer, bool english, bool ringing)
    {
        var changed = Peer?.Unread != peer.Unread;
        Peer = peer;
        _english = english;
        var status = ringing ? english ? "Incoming call" : "تماس ورودی"
            : peer.Online ? english ? "Online" : "آنلاین" : english ? "Offline" : "آفلاین";
        _avatar.DisplayName = peer.DisplayName;
        _avatar.StatusText = status;
        _avatar.IsOnline = peer.Online;
        _count.Text = peer.Unread > 99 ? "99+" : peer.Unread.ToString();
        _badge.Visibility = peer.Unread > 0 ? Visibility.Visible : Visibility.Collapsed;
        var unread = peer.Unread <= 0 ? "" : english ? $" · {peer.Unread} unread" : $" · {peer.Unread} خوانده‌نشده";
        var label = $"{peer.DisplayName} · {status}{unread}";
        AutomationProperties.SetName(Button, label);
        AutomationProperties.SetHelpText(Button, _english ? "Open chat. A to select." : "باز کردن گفتگو با دکمه A");
        AutomationProperties.SetItemStatus(Button, status + unread);
        ToolTipService.SetToolTip(Button, label);
        if (changed && Button.IsLoaded)
        {
            FrameworkElementAutomationPeer.FromElement(Button)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            if (peer.Unread > 0) QuickChatMotion.Reveal(_badge);
        }
        if (_imagePath == peer.AvatarPath) return;
        _photo?.Cancel();
        _photo = null;
        _avatar.Source = null;
        _imagePath = peer.AvatarPath;
        if (!string.IsNullOrWhiteSpace(_imagePath) && Path.IsPathFullyQualified(_imagePath)
            && !_imagePath.StartsWith(@"\\", StringComparison.Ordinal))
            _ = LoadPhotoAsync(_imagePath, _photo = new());
    }

    private async Task LoadPhotoAsync(string path, CancellationTokenSource lifetime)
    {
        try
        {
            var token = lifetime.Token;
            var file = await StorageFile.GetFileFromPathAsync(path).AsTask(token);
            using var stream = await file.OpenReadAsync().AsTask(token);
            var image = new BitmapImage { DecodePixelWidth = 160 };
            await image.SetSourceAsync(stream).AsTask(token);
            if (token.IsCancellationRequested || _photo != lifetime) return;
            _avatar.Source = image;
            _imageChanged();
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { TaskbarPaths.Log($"Contact photo unavailable ({error.GetType().Name})."); }
        finally
        {
            if (_photo == lifetime) _photo = null;
            lifetime.Dispose();
        }
    }

    private void Open(object sender, RoutedEventArgs args) => _open(Id);

    public void Dispose()
    {
        Button.Click -= Open;
        Button.ContextFlyout = null;
        _photo?.Cancel();
        _photo = null;
        _avatar.Source = null;
    }
}
