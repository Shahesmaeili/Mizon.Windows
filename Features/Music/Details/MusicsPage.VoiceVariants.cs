using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private void VoiceVariantMenu_Opening(object sender, object args)
    {
        if (sender is not MenuFlyout menu) return;
        menu.Items.Clear();
        AddVoiceVariantItem(menu, Text("OriginalVoice"), null);
        foreach (var variant in ViewModel.VoiceVariants)
            AddVoiceVariantItem(menu, variant.Name, variant.PublicId);
    }

    private void AddVoiceVariantItem(MenuFlyout menu, string title, Guid? variantId)
    {
        var item = new RadioMenuFlyoutItem
        {
            Text = title,
            FontFamily = Localization.TextFontFamily,
            Language = Localization.LanguageTag,
            GroupName = "TrackVoice",
            IsChecked = ViewModel.SelectedVoiceVariant?.PublicId == variantId
        };
        var musicId = ViewModel.CurrentMusicPublicId;
        item.Click += async (_, _) => await ViewModel.SelectVoiceVariantAsync(musicId, variantId);
        menu.Items.Add(item);
    }
}
