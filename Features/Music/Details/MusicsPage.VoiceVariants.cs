using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Mizon.Windows.Features.Music.Details;

public sealed partial class MusicsPage
{
    private void VoiceVariantMenu_Opening(object sender, object args)
    {
        if (sender is not Flyout menu) return;
        var musicId = ViewModel.CurrentMusicPublicId;
        var pitch = new Slider
        {
            Header = Text("VocalPitch"),
            FontFamily = Localization.TextFontFamily,
            Language = Localization.LanguageTag,
            Minimum = -6,
            Maximum = 6,
            StepFrequency = 1,
            Value = ViewModel.VocalPitch,
            IsEnabled = ViewModel.SelectedVoiceVariant is not null && !ViewModel.IsVoiceVariantLoading
        };
        AutomationProperties.SetName(pitch, Text("VocalPitch"));
        pitch.ValueChanged += (_, change) => ViewModel.TrySetVocalPitch(musicId, change.NewValue);
        var voices = new StackPanel { Spacing = 2 };
        AddVoice(Text("OriginalVoice"), null);
        foreach (var variant in ViewModel.VoiceVariants)
            AddVoice(variant.Name, variant.PublicId);

        menu.Content = new StackPanel
        {
            MinWidth = 210,
            Spacing = 8,
            Children =
            {
                pitch,
                new ScrollViewer
                {
                    MaxHeight = 250,
                    HorizontalScrollMode = ScrollMode.Disabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = voices
                }
            }
        };

        void AddVoice(string title, Guid? id)
        {
            var choice = new RadioButton
            {
                Content = title,
                FontFamily = Localization.TextFontFamily,
                Language = Localization.LanguageTag,
                IsChecked = ViewModel.SelectedVoiceVariant?.PublicId == id,
                GroupName = "TrackVoice"
            };
            choice.Click += async (_, _) =>
            {
                menu.Hide();
                await ViewModel.SelectVoiceVariantAsync(musicId, id);
            };
            voices.Children.Add(choice);
        }
    }

    private void VoiceVariantMenu_Closed(object sender, object args)
    {
        if (sender is Flyout menu) menu.Content = null;
    }
}
