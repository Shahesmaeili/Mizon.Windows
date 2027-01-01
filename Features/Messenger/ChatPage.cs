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

namespace Mizon.Windows.Messenger;

public sealed partial class ChatPage : Page
{
    private readonly MessengerHost _host = ((App)Application.Current).Messenger;
    private readonly TextBox _search = new() { MaxLength = 100 };
    private readonly StackPanel _rows = new() { Spacing = 5 };
    private readonly TextBlock _status = new() { Opacity = .75, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _title = new() { FontSize = 28, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private bool English => !LocalizationService.Current.IsPersian;

    public ChatPage()
    {
        var panel = new Grid { Padding = new Thickness(24), MaxWidth = 820, RowSpacing = 14,
            XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled };
        panel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        panel.Children.Add(new StackPanel { Spacing = 10, Children = { _title, _search, _status } });
        var scroll = new ScrollViewer { Content = _rows, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        Grid.SetRow(scroll, 1);
        panel.Children.Add(scroll);
        Content = panel;
        _search.TextChanged += (_, _) => Render();
        Loaded += (_, _) =>
        {
            _host.ContactsChanged += Render;
            LocalizationService.Current.PropertyChanged += LanguageChanged;
            Render();
        };
        Unloaded += (_, _) =>
        {
            _host.ContactsChanged -= Render;
            LocalizationService.Current.PropertyChanged -= LanguageChanged;
            _rows.Children.Clear();
        };
    }

    private void LanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args) => Render();

    private void Render()
    {
        var state = _host.State;
        var en = English;
        FlowDirection = LocalizationService.Current.FlowDirection;
        FontFamily = LocalizationService.Current.TextFontFamily;
        _title.Text = (en ? "Chat" : "گفتگوها") + (state?.TotalUnread > 0 ? $"  ·  {state.TotalUnread}" : "");
        _search.PlaceholderText = en ? "Search conversations" : "جستجو در گفتگوها";
        AutomationProperties.SetName(_search, _search.PlaceholderText);
        var focus = _rows.Children.OfType<FeatureButton>().FirstOrDefault(b => b.FocusState != FocusState.Unfocused)?.Tag;
        _rows.Children.Clear();
        if (state == null) { _status.Text = en ? "Waiting for Messenger…" : "در انتظار اتصال به پیام‌رسان…"; return; }
        foreach (var peer in state.Peers.Where(p => p.Pinned || p.LastSequence > 0)
            .Where(p => p.DisplayName.Contains(_search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .OrderByDescending(p => p.Pinned).ThenByDescending(p => p.LastSequence))
        {
            var presence = peer.Presence(en);
            var avatar = new PresenceAvatar { Width = 48, Height = 48, DisplayName = peer.DisplayName,
                IsOnline = peer.Online, StatusText = presence };
            if (peer.AvatarPath != null && Uri.TryCreate(peer.AvatarPath, UriKind.Absolute, out var uri) && uri.IsFile)
                avatar.Source = new BitmapImage(uri) { DecodePixelWidth = 112 };
            var row = new Grid { ColumnSpacing = 14 };
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            row.Children.Add(avatar);
            var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 3, Children =
            {
                new TextBlock { Text = peer.DisplayName, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = presence, FontSize = 12, Opacity = .76, TextTrimming = TextTrimming.CharacterEllipsis }
            } };
            Grid.SetColumn(details, 1);
            row.Children.Add(details);
            var end = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            if (peer.Pinned) end.Children.Add(new FluentIcons.WinUI.SymbolIcon { Symbol = FluentIcons.Common.Symbol.Pin, FontSize = 15 });
            if (peer.Unread > 0) end.Children.Add(new Border { CornerRadius = new(12), Padding = new(8,2,8,2),
                Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(255,196,26,58)),
                Child = new TextBlock { Text = peer.Unread.ToString(), Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) } });
            Grid.SetColumn(end, 2);
            row.Children.Add(end);
            var button = new FeatureButton { Tag = peer.PeerId, Content = row, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new(14,10,14,10), CornerRadius = new(10) };
            AutomationProperties.SetName(button, $"{peer.DisplayName} · {presence} · {peer.Unread}");
            button.Click += (_, _) =>
            {
                if (!_host.Select(peer.PeerId, true)) _status.Text = en ? "Quick Chat is unavailable." : "گفتگوی سریع در دسترس نیست.";
            };
            _rows.Children.Add(button);
            if (Equals(focus, peer.PeerId)) button.Focus(FocusState.Keyboard);
        }
        _status.Text = !state.Connected ? en ? "Connecting…" : "در حال اتصال…"
            : _rows.Children.Count == 0 ? en ? "No conversations found." : "گفتگویی پیدا نشد."
            : en ? "Select a conversation to open Quick Chat" : "برای باز کردن گفتگوی سریع، یک گفتگو را انتخاب کنید";
    }
}
