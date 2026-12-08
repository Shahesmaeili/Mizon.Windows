using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Shared.Mvvm;
using Mizon.Windows.Shell.Navigation;
using Microsoft.UI.Xaml;
using Mizon.API;
using Windows.UI;

namespace Mizon.Windows.Shell;

public partial class MainViewModel : ViewModelBase
{
    public readonly IAudioPlayerService _audioPlayerService;

    protected MizonApi MizonApi { get; }

    private readonly Lazy<MizonSocket> _socket;
    protected MizonSocket MizonSocket => _socket.Value;

    public NavigationService NavigationService { get; }

    private Window? _window { get; set; }

    public MainViewModel(MizonApi mizonApi,
        Lazy<MizonSocket> mizonSocket,
        NavigationService navigationService,
        IAudioPlayerService audioPlayerService)
    {
        MizonApi = mizonApi;
        _socket = mizonSocket;
        NavigationService = navigationService;
        _audioPlayerService = audioPlayerService;
    }




    public void InitializeMainWindow(Window window)
    {
        _window = window;
    }

    public void ChangeWindowBorderColor(Color color)
    {
        if (_window is not null)
            _ = global::Mizon.Windows.Shell.WindowNativeInterop.AnimateWindowBorderColor(_window, color);
    }
}
