using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Integrations.Mcp;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using System.ComponentModel;

namespace Mizon.Windows.Shell;

public sealed partial class MainWindow
{
    private bool _mcpAccessClosed;
    private int _mcpPendingCount;

    internal bool IsMcpNoticeFocus(DependencyObject element)
    {
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
            if (ReferenceEquals(current, McpAccessNotice)) return true;
        return false;
    }

    private void InitializeMcpAccess()
    {
        McpAccessService.Current.PropertyChanged += McpAccessChanged;
        LocalizationService.Current.PropertyChanged += McpLocalizationChanged;
        UpdateMcpNotice();
    }

    private void McpAccessChanged(object? sender, PropertyChangedEventArgs args) => UpdateMcpNotice();
    private void McpLocalizationChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LocalizationService.Revision)) UpdateMcpNotice();
    }

    private void UpdateMcpNotice()
    {
        if (_mcpAccessClosed) return;
        var access = McpAccessService.Current;
        var localization = LocalizationService.Current;
        McpAccessNotice.Visibility = access.HasPendingRequests ? Visibility.Visible : Visibility.Collapsed;
        McpAccessNotice.FlowDirection = localization.FlowDirection;
        McpPendingInfo.FontFamily = localization.TextFontFamily;
        McpPendingInfo.Title = localization.GetString("Mcp/AccessRequestedTitle");
        McpPendingInfo.Message = localization.GetString("Mcp/AccessRequestedMessage");
        if (access.PendingCount > _mcpPendingCount) McpPendingInfo.IsOpen = true;
        if (!access.HasPendingRequests) McpPendingInfo.IsOpen = false;
        _mcpPendingCount = access.PendingCount;
    }

    private void DisposeMcpAccess()
    {
        _mcpAccessClosed = true;
        McpAccessService.Current.PropertyChanged -= McpAccessChanged;
        LocalizationService.Current.PropertyChanged -= McpLocalizationChanged;
    }
}
