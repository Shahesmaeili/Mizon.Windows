using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Shell;
using Mizon.Windows.Shell.Navigation;
using Mizon.API;

namespace Mizon.Windows.Features.Music.Discovery;

public class MusicsPageViewModel : MainViewModel
{
    public MusicsPageViewModel(MizonApi mizonApi,
        Lazy<MizonSocket> mizonSocket,
        NavigationService navigationService,
        IAudioPlayerService audioPlayerService) : base(mizonApi, mizonSocket, navigationService, audioPlayerService)
    {
        NavigationService.MainNavigationChanged += NavigationService_NavigationChanged;

    }



    private void NavigationService_NavigationChanged(object? sender, NavigationChangedEventArgs e)
    {
        if (e.IsEnteringPage)
        {

        }
    }




}
