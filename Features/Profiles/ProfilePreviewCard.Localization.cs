using Mizon.Windows.Infrastructure.Localization;
using System.ComponentModel;

namespace Mizon.Windows.Features.Profiles;

public sealed partial class ProfilePreviewCard
{
    public LocalizationService Localization => LocalizationService.Current;
    private void LanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LocalizationService.Revision) && IsLoaded) SetProfile(_profile);
    }
}
