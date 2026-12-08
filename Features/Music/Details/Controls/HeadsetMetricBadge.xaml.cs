using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Symbol = FluentIcons.Common.Symbol;

namespace Mizon.Windows.Features.Music.Details.Controls;

public sealed partial class HeadsetMetricBadge : UserControl
{
    public HeadsetMetricBadge() => InitializeComponent();

    internal void Update(Symbol symbol, string? value, string accessibleName, FontFamily font, string? hint = null)
    {
        Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
        if (value is null) return;
        MetricIcon.Symbol = symbol;
        MetricValue.FontFamily = font;
        MetricValue.Text = value;
        AutomationProperties.SetName(MetricValue, accessibleName);
        AutomationProperties.SetHelpText(MetricValue, hint ?? string.Empty);
        ToolTipService.SetToolTip(this, hint);
    }
}
