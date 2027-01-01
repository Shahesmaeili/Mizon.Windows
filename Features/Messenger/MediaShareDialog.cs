using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Mizon.Windows.Features.Profiles;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Shared.Controls;
using System.Linq;
using System.Collections.Generic;

namespace Mizon.Windows.Messenger;

internal static class MediaShareDialog
{
    private static bool _open;

    internal static async Task ShowAsync(FrameworkElement owner, MessengerMediaLink item, Action? windows = null,
        ImageSource? cover = null, Func<bool>? valid = null)
    {
        if (_open || !owner.IsLoaded || owner.XamlRoot is null) return;
        var host = ((App)Application.Current).Messenger;
        var session = host.Session;
        var language = LocalizationService.Current;
        bool fa = language.IsPersian;
        string T(string en, string faText) => fa ? faText : en;
        using var lifetime = new CancellationTokenSource();
        var token = lifetime.Token;
        var panel = new StackPanel { Spacing = 14, XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled };
        var dialog = new ContentDialog
        {
            XamlRoot = owner.XamlRoot, RequestedTheme = owner.ActualTheme, FontFamily = language.TextFontFamily,
            FlowDirection = language.FlowDirection, Title = T("Share", "اشتراک‌گذاری"), Content = panel,
            CloseButtonText = T("Close", "بستن"), PrimaryButtonText = T("Send", "ارسال"), IsPrimaryButtonEnabled = false
        };
        var preview = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        if (cover != null) preview.Children.Add(new Border { CornerRadius = new(8), Child =
            new Image { Source = cover, Width = 54, Height = 54, Stretch = Stretch.UniformToFill } });
        preview.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 300, Children =
        {
            new TextBlock { Text = item.Title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
            new TextBlock { Text = item.Caption, FontSize = 12, Opacity = .76, TextTrimming = TextTrimming.CharacterEllipsis }
        } });
        panel.Children.Add(preview);
        panel.Children.Add(new TextBlock { Text = T("Recent chats and people you follow", "گفتگوهای اخیر و دنبال‌شده‌ها"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var contacts = new GridView { MaxHeight = 285, MinHeight = 112, SelectionMode = ListViewSelectionMode.Single,
            HorizontalAlignment = HorizontalAlignment.Stretch, XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled };
        AutomationProperties.SetName(contacts, T("Recipients", "گیرندگان"));
        panel.Children.Add(contacts);
        var busy = new ProgressRing { Width = 24, Height = 24, IsActive = true };
        var info = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        AutomationProperties.SetLiveSetting(info, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        var more = new FeatureButton { Content = T("More people", "افراد بیشتر"), Visibility = Visibility.Collapsed };
        panel.Children.Add(busy);
        panel.Children.Add(info);
        panel.Children.Add(more);
        if (windows != null) dialog.SecondaryButtonText = T("Windows Share", "اشتراک‌گذاری ویندوز");
        var people = new Dictionary<Guid, PresenceAvatar>();
        var keys = new Dictionary<Guid, Guid>();
        int offset = 0;
        bool sending = false;
        bool Current() => !token.IsCancellationRequested && owner.IsLoaded && session == host.Session && (valid?.Invoke() ?? true);
        void Refresh()
        {
            if (!Current()) { dialog.Hide(); return; }
            if (host.State is not { } state) return;
            foreach (var peer in state.Peers)
                if (people.TryGetValue(peer.PeerId, out var avatar))
                {
                    avatar.IsOnline = peer.Online;
                    avatar.StatusText = peer.Presence(!fa);
                }
            dialog.IsPrimaryButtonEnabled = !sending && state.Connected && contacts.SelectedItem != null;
        }
        async Task PhotoAsync(ChatPeer peer, PresenceAvatar avatar)
        {
            try
            {
                var path = peer.AvatarPath ?? await session!.RecipientPhotoAsync(peer.PeerId, token);
                if (path != null && Current()) avatar.Source = new BitmapImage(new Uri(path)) { DecodePixelWidth = 128 };
            }
            catch (Exception) { /* The avatar keeps its initials. */ }
        }
        async void Load(object? sender, RoutedEventArgs? args)
        {
            more.Visibility = Visibility.Collapsed;
            busy.IsActive = true;
            try
            {
                if (session == null) { info.Text = T("Sign in to send messages.", "برای ارسال پیام وارد شوید."); return; }
                var rows = await session.RecipientsAsync(offset, token);
                if (!Current()) return;
                offset += rows.Length;
                foreach (var peer in rows)
                {
                    var avatar = new PresenceAvatar { Width = 54, Height = 54, DisplayName = peer.DisplayName,
                        HorizontalAlignment = HorizontalAlignment.Center, IsOnline = peer.Online, StatusText = peer.Presence(!fa) };
                    if (!people.TryAdd(peer.PeerId, avatar)) continue;
                    var tile = new GridViewItem { Tag = peer.PeerId, Width = 96, Height = 116,
                        HorizontalContentAlignment = HorizontalAlignment.Center, Content = new StackPanel { Spacing = 6,
                        Children = { avatar, new TextBlock { Text = peer.DisplayName, TextAlignment = TextAlignment.Center,
                            Width = 86, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis } } } };
                    AutomationProperties.SetName(tile, peer.DisplayName + " · " + avatar.StatusText);
                    ToolTipService.SetToolTip(tile, avatar.StatusText);
                    contacts.Items.Add(tile);
                    _ = PhotoAsync(peer, avatar);
                }
                info.Text = people.Count == 0 ? T("No contacts yet.", "هنوز مخاطبی ندارید.") : "";
                more.Content = T("More people", "افراد بیشتر");
                if (rows.Length == 24) more.Visibility = Visibility.Visible;
                Refresh();
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                more.Content = T("Retry", "تلاش دوباره");
                more.Visibility = Visibility.Visible;
                info.Text = T("Could not load contacts.", "دریافت مخاطبان ناموفق بود.");
            }
            catch (Exception) { }
            finally { busy.IsActive = false; }
        }
        void Close(object sender, RoutedEventArgs args) => dialog.Hide();
        contacts.SelectionChanged += (_, _) => Refresh();
        more.Click += Load;
        dialog.Opened += (_, _) => Load(panel, null);
        dialog.PrimaryButtonClick += async (_, e) =>
        {
            e.Cancel = true;
            if (sending || !Current() || session == null || contacts.SelectedItem is not GridViewItem { Tag: Guid peer }) return;
            var deferral = e.GetDeferral();
            try
            {
                sending = busy.IsActive = true;
                contacts.IsEnabled = more.IsEnabled = dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = false;
                keys.TryAdd(peer, Guid.NewGuid());
                await session.ShareAsync(peer, keys[peer], item, token);
                e.Cancel = false;
            }
            catch (Exception) { info.Text = T("Could not send. Try again.", "ارسال نشد. دوباره تلاش کنید."); }
            finally
            {
                sending = busy.IsActive = false;
                contacts.IsEnabled = more.IsEnabled = dialog.IsSecondaryButtonEnabled = true;
                deferral.Complete();
                if (Current()) Refresh();
            }
        };
        _open = true;
        owner.Unloaded += Close;
        host.ContactsChanged += Refresh;
        try
        {
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Secondary && Current()) windows?.Invoke();
        }
        catch (Exception error) { Infrastructure.Diagnostics.AppLog.Information($"Share dialog unavailable ({error.GetType().Name})."); }
        finally
        {
            host.ContactsChanged -= Refresh;
            owner.Unloaded -= Close;
            lifetime.Cancel();
            _open = false;
        }
    }
}
